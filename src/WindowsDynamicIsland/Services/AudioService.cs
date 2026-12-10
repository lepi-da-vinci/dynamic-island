using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WindowsDynamicIsland.Core;

namespace WindowsDynamicIsland.Services;

public sealed class AudioOutputDeviceInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string ShortName { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
    public bool IsHeadphone { get; init; }
}

public sealed class AudioAppSession
{
    public int ProcessId { get; init; }
    public string AppName { get; init; } = string.Empty;
    public ImageSource? IconImage { get; set; }
    public int VolumePercent { get; set; } = 100;
    public bool IsMuted { get; set; }
}

/// <summary>
/// Zero-dependency Windows Core Audio service using native COM interfaces (WASAPI Loopback PCM Capture,
/// IAudioEndpointVolume, and IAudioMeterInformation) for real-time 5-band frequency spectrum analysis
/// synchronized to the actual song audio, dynamic TWS/earphone switching, speaker volume/mute, and mic mute.
/// </summary>
public sealed class AudioService : IDisposable
{
    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _speakerVolume;
    private IAudioEndpointVolumeCallback? _speakerVolumeCallback;
    private IAudioEndpointVolume? _registeredVolumeEndpoint;
    private IAudioMeterInformation? _speakerMeter;
    private IAudioEndpointVolume? _micVolume;
    private readonly IAudioEndpointVolume?[] _micVolumeRoles = new IAudioEndpointVolume?[3];
    private IAudioSessionManager2? _sessionManager;
    private readonly Dictionary<int, (string Name, ImageSource? Icon)> _appInfoCache = new();
    private readonly Guid _appVolumeContextGuid = Guid.NewGuid();

    // Real-time WASAPI Loopback PCM capture for true song-synced frequency bars (started on-demand)
    private IAudioClient? _loopbackClient;
    private IAudioCaptureClient? _captureClient;
    private bool _isLoopbackRunning;
    private int _loopbackChannels = 2;
    private int _loopbackSampleRate = 48000;
    private int _loopbackBitsPerSample = 32;
    private DateTime _lastEndpointVerifyUtc = DateTime.MinValue;
    private bool _disposed;

    // 5-band real-time frequency filter states & envelopes (Bass -> Treble)
    private readonly double[] _bandEnvelopes = new double[5];
    private double _lpState1;
    private double _lpState2;
    private double _lpState3;
    private double _prevSample;
    private double _rollingPeakMax = 0.12;
    private float _latestRealtimePeak;

    private string _activeSpeakerDeviceId = string.Empty;
    private string _activeCaptureDeviceId = string.Empty;

    public string ActiveOutputDeviceName { get; private set; } = "Speaker";
    public bool IsHeadphoneOrTws { get; private set; }

    private bool _baselineCaptured;
    private int _lastPolledVolume = -1;
    private bool _lastPolledSpeakerMute;
    private bool _lastPolledMicMute;
    private DateTime _suppressExternalNotifyUntilUtc = DateTime.MinValue;

    public event Action<int, bool, bool>? SpeakerVolumeOrMuteChanged;
    public event Action<bool>? MicrophoneMuteChanged;
    public event Action<string, bool>? OutputDeviceChanged;

    public AudioService()
    {
        try
        {
            Windows.Media.Devices.MediaDevice.DefaultAudioRenderDeviceChanged += OnDefaultRenderDeviceChanged;
            Windows.Media.Devices.MediaDevice.DefaultAudioCaptureDeviceChanged += OnDefaultCaptureDeviceChanged;
        }
        catch { }

        InitializeCoreAudio();
    }

    private void OnDefaultRenderDeviceChanged(object? sender, Windows.Media.Devices.DefaultAudioRenderDeviceChangedEventArgs e)
    {
        if (!_disposed) ReinitializeEndpoints();
    }

    private void OnDefaultCaptureDeviceChanged(object? sender, Windows.Media.Devices.DefaultAudioCaptureDeviceChangedEventArgs e)
    {
        if (!_disposed) ReinitializeEndpoints();
    }

    public void ReinitializeEndpoints()
    {
        InitializeCoreAudio();
        _baselineCaptured = false;
        PollExternalChanges();
    }

    private void InitializeCoreAudio()
    {
        try
        {
            StopLoopbackCapture();

            if (_enumerator == null)
            {
                var enumeratorType = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
                if (enumeratorType == null) return;
                _enumerator = (IMMDeviceEnumerator?)Activator.CreateInstance(enumeratorType);
            }

            if (_enumerator == null) return;

            Guid iidVolume = typeof(IAudioEndpointVolume).GUID;
            Guid iidMeter = typeof(IAudioMeterInformation).GUID;

            // 1. Speaker / Headphone / TWS Output Endpoint (eRender = 0, eMultimedia = 1)
            UnregisterVolumeCallback();
            if (_enumerator.GetDefaultAudioEndpoint(0, 1, out var renderDevice) == 0 && renderDevice != null)
            {
                if (renderDevice.GetId(out string devId) == 0)
                {
                    _activeSpeakerDeviceId = devId ?? string.Empty;
                }

                if (renderDevice.Activate(ref iidVolume, 23, IntPtr.Zero, out var volObj) == 0)
                {
                    _speakerVolume = volObj as IAudioEndpointVolume;
                    RegisterVolumeCallback();
                }

                if (renderDevice.Activate(ref iidMeter, 23, IntPtr.Zero, out var meterObj) == 0)
                {
                    _speakerMeter = meterObj as IAudioMeterInformation;
                }

                Guid iidSessionManager = typeof(IAudioSessionManager2).GUID;
                if (renderDevice.Activate(ref iidSessionManager, 23, IntPtr.Zero, out var sessionMgrObj) == 0)
                {
                    _sessionManager = sessionMgrObj as IAudioSessionManager2;
                }

                InitializeLoopbackCapture(renderDevice);
            }

            // 2. Microphone Capture Endpoint across roles (cache all 3 role endpoints to avoid 30Hz COM activations)
            _activeCaptureDeviceId = string.Empty;
            _micVolume = null;
            for (int role = 0; role < 3; role++)
            {
                _micVolumeRoles[role] = null;
                if (_enumerator.GetDefaultAudioEndpoint(1, role, out var captureDev) == 0 && captureDev != null)
                {
                    if (string.IsNullOrEmpty(_activeCaptureDeviceId) && captureDev.GetId(out string capId) == 0)
                    {
                        _activeCaptureDeviceId = capId ?? string.Empty;
                    }

                    if (captureDev.Activate(ref iidVolume, 23, IntPtr.Zero, out var micVolObj) == 0 &&
                        micVolObj is IAudioEndpointVolume micVol)
                    {
                        _micVolumeRoles[role] = micVol;
                        _micVolume ??= micVol;
                    }
                }
            }

            RefreshDeviceNameAsync();
        }
        catch
        {
            // Fallback gracefully if audio devices are unavailable
        }
    }

    private void InitializeLoopbackCapture(IMMDevice renderDevice)
    {
        try
        {
            Guid iidClient = typeof(IAudioClient).GUID;
            if (renderDevice.Activate(ref iidClient, 23, IntPtr.Zero, out var clientObj) != 0 ||
                clientObj is not IAudioClient audioClient)
            {
                return;
            }

            if (audioClient.GetMixFormat(out IntPtr fmtPtr) != 0 || fmtPtr == IntPtr.Zero)
                return;

            _loopbackChannels = Math.Max(1, (int)Marshal.ReadInt16(fmtPtr, 2));
            _loopbackSampleRate = Math.Max(8000, Marshal.ReadInt32(fmtPtr, 4));
            _loopbackBitsPerSample = Marshal.ReadInt16(fmtPtr, 14);

            // Initialize 50ms shared loopback buffer (500,000 hns)
            int hrInit = audioClient.Initialize(
                AUDCLNT_SHAREMODE_SHARED,
                AUDCLNT_STREAMFLAGS_LOOPBACK,
                500_000,
                0,
                fmtPtr,
                IntPtr.Zero);

            Marshal.FreeCoTaskMem(fmtPtr);

            if (hrInit != 0)
                return;

            Guid iidCapture = typeof(IAudioCaptureClient).GUID;
            if (audioClient.GetService(ref iidCapture, out var capObj) == 0 &&
                capObj is IAudioCaptureClient captureClient)
            {
                // Keep stream initialized but stopped until visualizer actually renders playing audio
                _loopbackClient = audioClient;
                _captureClient = captureClient;
                _isLoopbackRunning = false;
            }
            else
            {
                SafeReleaseCom(audioClient);
            }
        }
        catch
        {
            StopLoopbackCapture();
        }
    }

    public void SetVisualizerLoopbackActive(bool active)
    {
        if (_disposed || _loopbackClient == null) return;
        if (active == _isLoopbackRunning) return;

        try
        {
            if (active)
            {
                _loopbackClient.Reset();
                if (_loopbackClient.Start() == 0)
                {
                    _isLoopbackRunning = true;
                }
            }
            else
            {
                _loopbackClient.Stop();
                _loopbackClient.Reset();
                _isLoopbackRunning = false;
            }
        }
        catch
        {
            _isLoopbackRunning = false;
        }
    }

    private void StopLoopbackCapture()
    {
        try
        {
            if (_isLoopbackRunning)
            {
                _loopbackClient?.Stop();
            }
        }
        catch { }
        _isLoopbackRunning = false;
        SafeReleaseCom(_captureClient);
        SafeReleaseCom(_loopbackClient);
        _captureClient = null;
        _loopbackClient = null;
    }

    private static void SafeReleaseCom(object? comObj)
    {
        if (comObj != null && Marshal.IsComObject(comObj))
        {
            try { Marshal.ReleaseComObject(comObj); } catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            Windows.Media.Devices.MediaDevice.DefaultAudioRenderDeviceChanged -= OnDefaultRenderDeviceChanged;
            Windows.Media.Devices.MediaDevice.DefaultAudioCaptureDeviceChanged -= OnDefaultCaptureDeviceChanged;
        }
        catch { }

        UnregisterVolumeCallback();
        StopLoopbackCapture();

        SafeReleaseCom(_speakerVolume);
        SafeReleaseCom(_speakerMeter);
        SafeReleaseCom(_sessionManager);
        _speakerVolume = null;
        _speakerMeter = null;
        _sessionManager = null;

        for (int i = 0; i < _micVolumeRoles.Length; i++)
        {
            SafeReleaseCom(_micVolumeRoles[i]);
            _micVolumeRoles[i] = null;
        }
        _micVolume = null;

        SafeReleaseCom(_enumerator);
        _enumerator = null;
    }

    private async void RefreshDeviceNameAsync()
    {
        try
        {
            string id = Windows.Media.Devices.MediaDevice.GetDefaultAudioRenderId(Windows.Media.Devices.AudioDeviceRole.Default);
            if (!string.IsNullOrWhiteSpace(id))
            {
                var info = await Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(id);
                if (info != null && !string.IsNullOrWhiteSpace(info.Name))
                {
                    string rawName = info.Name.Trim();
                    IsHeadphoneOrTws = CheckIfHeadphoneOrTws(rawName);
                    ActiveOutputDeviceName = CleanDeviceDisplayName(rawName, IsHeadphoneOrTws);
                    OutputDeviceChanged?.Invoke(ActiveOutputDeviceName, IsHeadphoneOrTws);
                    return;
                }
            }
        }
        catch { }

        IsHeadphoneOrTws = CheckIfHeadphoneOrTws(_activeSpeakerDeviceId);
        ActiveOutputDeviceName = IsHeadphoneOrTws ? "Earphone / TWS" : "Speaker";
        OutputDeviceChanged?.Invoke(ActiveOutputDeviceName, IsHeadphoneOrTws);
    }

    /// <summary>
    /// Extracts a clean, concise hardware name (e.g. "Headphones (EDIFIER X2 Plus)" -> "EDIFIER X2 Plus").
    /// </summary>
    private static string CleanDeviceDisplayName(string rawName, bool isHeadphone)
    {
        var match = Regex.Match(rawName, @"\(([^()]+)\)\s*$");
        if (match.Success)
        {
            string inner = match.Groups[1].Value.Trim();
            if (!inner.Contains("Realtek", StringComparison.OrdinalIgnoreCase) &&
                !inner.Contains("High Definition", StringComparison.OrdinalIgnoreCase) &&
                !inner.Contains("Audio Device", StringComparison.OrdinalIgnoreCase) &&
                inner.Length >= 3)
            {
                return inner.Length > 20 ? inner[..20].Trim() : inner;
            }
        }

        if (rawName.StartsWith("Speakers", StringComparison.OrdinalIgnoreCase) ||
            rawName.StartsWith("Speaker", StringComparison.OrdinalIgnoreCase))
        {
            return "Speaker";
        }

        if (rawName.StartsWith("Headphones", StringComparison.OrdinalIgnoreCase))
        {
            return isHeadphone ? "Headphones" : "Speaker";
        }

        return rawName.Length > 20 ? rawName[..20].Trim() : rawName;
    }

    private static bool CheckIfHeadphoneOrTws(string str)
    {
        if (string.IsNullOrWhiteSpace(str)) return false;
        return str.Contains("buds", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("airpod", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("edifier", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("sony", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("jbl", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("anker", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("soundcore", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("sennheiser", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("bose", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("headphone", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("earphone", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("headset", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("tws", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("wireless", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("bluetooth", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("wh-", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("wf-", StringComparison.OrdinalIgnoreCase);
    }

    public void PollExternalChanges()
    {
        if (_disposed) return;

        // Default device changes are primarily event-driven (DefaultAudioRender/CaptureDeviceChanged);
        // run COM endpoint verification as a lightweight fallback every 2.5s instead of 10Hz.
        DateTime nowUtc = DateTime.UtcNow;
        if (_enumerator != null && (nowUtc - _lastEndpointVerifyUtc).TotalMilliseconds >= 2500)
        {
            _lastEndpointVerifyUtc = nowUtc;
            if (_enumerator.GetDefaultAudioEndpoint(0, 1, out var checkRender) == 0 && checkRender != null)
            {
                try
                {
                    if (checkRender.GetId(out string curRenderId) == 0 && !string.Equals(curRenderId, _activeSpeakerDeviceId, StringComparison.OrdinalIgnoreCase))
                    {
                        ReinitializeEndpoints();
                        return;
                    }
                }
                finally
                {
                    SafeReleaseCom(checkRender);
                }
            }

            if (_enumerator.GetDefaultAudioEndpoint(1, 2, out var checkCapture) == 0 && checkCapture != null)
            {
                try
                {
                    if (checkCapture.GetId(out string curCaptureId) == 0 && !string.Equals(curCaptureId, _activeCaptureDeviceId, StringComparison.OrdinalIgnoreCase))
                    {
                        ReinitializeEndpoints();
                        return;
                    }
                }
                finally
                {
                    SafeReleaseCom(checkCapture);
                }
            }
        }

        int currentVol = GetMasterVolumePercent();
        bool currentMute = IsMuted();
        bool currentMicMute = IsMicrophoneMuted();

        if (!_baselineCaptured)
        {
            _lastPolledVolume = currentVol;
            _lastPolledSpeakerMute = currentMute;
            _lastPolledMicMute = currentMicMute;
            _baselineCaptured = true;
            return;
        }

        bool suppressed = DateTime.UtcNow < _suppressExternalNotifyUntilUtc;

        if (currentMute != _lastPolledSpeakerMute)
        {
            _lastPolledSpeakerMute = currentMute;
            _lastPolledVolume = currentVol;
            if (!suppressed)
            {
                SpeakerVolumeOrMuteChanged?.Invoke(currentVol, currentMute, true);
            }
        }
        else if (Math.Abs(currentVol - _lastPolledVolume) >= 1)
        {
            _lastPolledVolume = currentVol;
            if (!suppressed)
            {
                SpeakerVolumeOrMuteChanged?.Invoke(currentVol, currentMute, false);
            }
        }

        if (currentMicMute != _lastPolledMicMute)
        {
            _lastPolledMicMute = currentMicMute;
            if (!suppressed)
            {
                MicrophoneMuteChanged?.Invoke(currentMicMute);
            }
        }
    }

    /// <summary>
    /// Drains all available WASAPI loopback PCM packets and decomposes them into 5 real frequency bands
    /// (Sub-Bass, Low-Mid, Vocal Mid, Upper-Mid/Snare, Treble/Hi-Hat) so the equalizer bars match the exact song!
    /// </summary>
    private bool ProcessLoopbackPcmPackets()
    {
        if (_captureClient == null || _loopbackBitsPerSample != 32)
            return false;

        bool readAnyPacket = false;
        double sumBand0 = 0, sumBand1 = 0, sumBand2 = 0, sumBand3 = 0, sumBand4 = 0;
        int totalSamplesProcessed = 0;

        try
        {
            // Cutoffs scaled to sample rate (~120Hz, ~420Hz, ~1800Hz)
            double alpha1 = Math.Clamp(2.0 * Math.PI * 130.0 / _loopbackSampleRate, 0.01, 0.45);
            double alpha2 = Math.Clamp(2.0 * Math.PI * 480.0 / _loopbackSampleRate, 0.03, 0.65);
            double alpha3 = Math.Clamp(2.0 * Math.PI * 2100.0 / _loopbackSampleRate, 0.08, 0.88);

            while (_captureClient.GetNextPacketSize(out uint packetFrames) == 0 && packetFrames > 0)
            {
                if (_captureClient.GetBuffer(
                        out IntPtr dataPtr,
                        out uint numFrames,
                        out uint flags,
                        out _,
                        out _) != 0)
                {
                    break;
                }

                readAnyPacket = true;
                bool isSilent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero;

                if (!isSilent && numFrames > 0)
                {
                    int channels = _loopbackChannels;
                    int step = Math.Max(1, (int)numFrames / 128); // Subsample up to 128 frames per packet for <0.02ms CPU

                    for (int f = 0; f < (int)numFrames; f += step)
                    {
                        int idx = f * channels;
                        double mono = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(dataPtr, idx * 4));
                        if (channels >= 2)
                        {
                            double right = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(dataPtr, (idx + 1) * 4));
                            mono = 0.5 * (mono + right);
                        }

                        // Cascaded 1-pole IIR filter bank splitting into 5 musical frequency bands
                        _lpState1 += alpha1 * (mono - _lpState1);
                        _lpState2 += alpha2 * (mono - _lpState2);
                        _lpState3 += alpha3 * (mono - _lpState3);

                        double subBass = _lpState1;                       // Band 0: < 130 Hz (Kick & Sub-Bass)
                        double bassMid = _lpState2 - _lpState1;           // Band 1: 130 - 480 Hz (Bassline & Warmth)
                        double vocalMid = _lpState3 - _lpState2;          // Band 2: 480 - 2100 Hz (Lead Vocals & Piano)
                        double upperMid = mono - _lpState3;               // Band 3: > 2100 Hz (Snare & Presence)
                        double trebleDiff = mono - _prevSample;           // Band 4: High-frequency transient / Hi-Hat
                        _prevSample = mono;

                        sumBand0 += subBass * subBass;
                        sumBand1 += bassMid * bassMid;
                        sumBand2 += vocalMid * vocalMid;
                        sumBand3 += upperMid * upperMid;
                        sumBand4 += trebleDiff * trebleDiff;
                        totalSamplesProcessed++;
                    }
                }

                _captureClient.ReleaseBuffer(numFrames);
            }

            if (totalSamplesProcessed > 0)
            {
                // Convert RMS energy per band with musical weighting
                Span<double> instantBands =
                [
                    Math.Sqrt(sumBand0 / totalSamplesProcessed) * 2.1,
                    Math.Sqrt(sumBand1 / totalSamplesProcessed) * 2.5,
                    Math.Sqrt(sumBand2 / totalSamplesProcessed) * 2.8,
                    Math.Sqrt(sumBand3 / totalSamplesProcessed) * 3.1,
                    Math.Sqrt(sumBand4 / totalSamplesProcessed) * 2.6
                ];

                double frameMax = 0.01;
                for (int i = 0; i < 5; i++)
                {
                    if (instantBands[i] > frameMax) frameMax = instantBands[i];
                }

                // Dynamic AGC (Automatic Gain Control) so both quiet & loud mastered tracks show full dynamic range
                if (frameMax > _rollingPeakMax)
                {
                    _rollingPeakMax = _rollingPeakMax + (frameMax - _rollingPeakMax) * 0.45;
                }
                else
                {
                    _rollingPeakMax = Math.Max(0.06, _rollingPeakMax * 0.985);
                }

                double maxEnv = 0;
                for (int i = 0; i < 5; i++)
                {
                    double normalized = Math.Clamp(instantBands[i] / _rollingPeakMax, 0.0, 1.0);
                    // Power curve (1.45) expands beat punch and drops near-silent gaps down to zero
                    double shaped = Math.Pow(normalized, 1.45);

                    double rate = shaped > _bandEnvelopes[i] ? 0.62 : 0.22; // Fast attack on beats, smooth decay
                    _bandEnvelopes[i] += (shaped - _bandEnvelopes[i]) * rate;

                    if (_bandEnvelopes[i] > maxEnv) maxEnv = _bandEnvelopes[i];
                }

                _latestRealtimePeak = (float)maxEnv;
                return true;
            }
            else if (readAnyPacket)
            {
                // Silent packets
                for (int i = 0; i < 5; i++)
                {
                    _bandEnvelopes[i] *= 0.75;
                }
                _latestRealtimePeak *= 0.75f;
                return true;
            }
        }
        catch
        {
            // Ignore transient loopback errors
        }

        return false;
    }

    public void UpdateSpectrumBars(Span<double> barHeights, bool isMediaPlaying, double maxBarHeight = 18.0)
    {
        const double minBarHeight = 3.5;

        if (!isMediaPlaying || IsMuted())
        {
            SetVisualizerLoopbackActive(false);
            for (int i = 0; i < barHeights.Length; i++)
            {
                if (Math.Abs(barHeights[i] - minBarHeight) > 0.05)
                {
                    barHeights[i] += (minBarHeight - barHeights[i]) * 0.35;
                }
                else
                {
                    barHeights[i] = minBarHeight;
                }
            }
            _latestRealtimePeak = 0f;
            return;
        }

        SetVisualizerLoopbackActive(true);
        bool hasLoopback = ProcessLoopbackPcmPackets();

        if (!hasLoopback && _speakerMeter != null && _speakerMeter.GetPeakValue(out float rawMeterPeak) == 0)
        {
            // Fallback using dynamic contrast curve on hardware peak meter if loopback unavailable
            double shaped = Math.Pow(Math.Clamp(rawMeterPeak, 0f, 1f), 2.2);
            _latestRealtimePeak = (float)shaped;
            for (int i = 0; i < 5; i++)
            {
                _bandEnvelopes[i] += (shaped - _bandEnvelopes[i]) * 0.4;
            }
        }

        for (int i = 0; i < barHeights.Length; i++)
        {
            double bandLevel = _bandEnvelopes[i % 5];
            double target = minBarHeight + (maxBarHeight - minBarHeight) * Math.Clamp(bandLevel, 0.0, 1.0);
            barHeights[i] = target;
        }
    }

    public bool AreBarsResting(ReadOnlySpan<double> barHeights, double tolerance = 0.1)
    {
        const double minBarHeight = 3.5;
        for (int i = 0; i < barHeights.Length; i++)
        {
            if (Math.Abs(barHeights[i] - minBarHeight) > tolerance) return false;
        }
        return true;
    }

    public int GetMasterVolumePercent()
    {
        try
        {
            if (_speakerVolume != null && _speakerVolume.GetMasterVolumeLevelScalar(out float level) == 0)
            {
                return (int)Math.Round(Math.Clamp(level, 0f, 1f) * 100);
            }
        }
        catch { }
        return 65;
    }

    public int SetMasterVolumePercent(int targetPercent)
    {
        try
        {
            _suppressExternalNotifyUntilUtc = DateTime.UtcNow.AddMilliseconds(250);
            float scalar = Math.Clamp(targetPercent / 100f, 0f, 1f);
            if (_speakerVolume != null)
            {
                Guid ctx = _appVolumeContextGuid;
                _speakerVolume.SetMasterVolumeLevelScalar(scalar, ref ctx);
                if (scalar > 0f)
                {
                    _speakerVolume.SetMute(false, ref ctx);
                    _lastPolledSpeakerMute = false;
                }
                _lastPolledVolume = (int)Math.Round(scalar * 100);
                return _lastPolledVolume;
            }
        }
        catch { }
        return GetMasterVolumePercent();
    }

    public bool IsMuted()
    {
        try
        {
            if (_speakerVolume != null && _speakerVolume.GetMute(out bool muted) == 0)
            {
                return muted;
            }
        }
        catch { }
        return false;
    }

    public bool ToggleMute()
    {
        try
        {
            _suppressExternalNotifyUntilUtc = DateTime.UtcNow.AddMilliseconds(250);
            if (_speakerVolume != null && _speakerVolume.GetMute(out bool muted) == 0)
            {
                bool next = !muted;
                Guid ctx = _appVolumeContextGuid;
                _speakerVolume.SetMute(next, ref ctx);
                _lastPolledSpeakerMute = next;
                return next;
            }
        }
        catch { }
        return false;
    }

    public bool IsMicrophoneMuted()
    {
        try
        {
            for (int role = 0; role < _micVolumeRoles.Length; role++)
            {
                var vol = _micVolumeRoles[role];
                if (vol != null && vol.GetMute(out bool isMuted) == 0 && isMuted)
                {
                    return true;
                }
            }

            if (_micVolume != null && _micVolume.GetMute(out bool cachedMuted) == 0 && cachedMuted)
            {
                return true;
            }
        }
        catch { }
        return false;
    }

    public bool ToggleMicrophoneMute()
    {
        try
        {
            _suppressExternalNotifyUntilUtc = DateTime.UtcNow.AddMilliseconds(250);
            bool currentMuted = IsMicrophoneMuted();
            bool targetMute = !currentMuted;
            Guid ctx = Guid.Empty;
            bool toggledAny = false;

            for (int role = 0; role < _micVolumeRoles.Length; role++)
            {
                var vol = _micVolumeRoles[role];
                if (vol != null && vol.SetMute(targetMute, ref ctx) == 0)
                {
                    toggledAny = true;
                }
            }

            if (!toggledAny && _enumerator != null)
            {
                Guid iidVolume = typeof(IAudioEndpointVolume).GUID;
                for (int role = 0; role < 3; role++)
                {
                    if (_enumerator.GetDefaultAudioEndpoint(1, role, out var dev) == 0 && dev != null &&
                        dev.Activate(ref iidVolume, 23, IntPtr.Zero, out var volObj) == 0 &&
                        volObj is IAudioEndpointVolume vol)
                    {
                        vol.SetMute(targetMute, ref ctx);
                    }
                }
            }

            if (_micVolume != null)
            {
                _micVolume.SetMute(targetMute, ref ctx);
            }

            _lastPolledMicMute = targetMute;
            return targetMute;
        }
        catch { }
        return false;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection? ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? ppEndpoint);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice? ppDevice);
    }

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? ppInterface);
        [PreserveSig]
        int OpenPropertyStore(int stgmAccess, out IPropertyStore? ppProperties);
        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig]
        int GetState(out int pdwState);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int ShareMode, uint StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig] int GetStreamLatency(out long phnsLatency);
        [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig] int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        [PreserveSig] int ReleaseBuffer(uint NumFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    [ComImport]
    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float pfPeak);
    }

    [ComImport]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr pNotify);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify([MarshalAs(UnmanagedType.Interface)] IAudioEndpointVolumeCallback pNotify);
        [PreserveSig] int UnregisterControlChangeNotify([MarshalAs(UnmanagedType.Interface)] IAudioEndpointVolumeCallback pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
        [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr MixFormat);
        [PreserveSig] int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bVisible);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr pwszVal;
        public IntPtr padding;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIO_VOLUME_NOTIFICATION_DATA
    {
        public Guid guidEventContext;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bMuted;
        public float fMasterVolume;
        public uint nChannels;
        public float afChannelVolumes;
    }

    private sealed class VolumeCallbackSink : IAudioEndpointVolumeCallback
    {
        private readonly AudioService _owner;
        public VolumeCallbackSink(AudioService owner) => _owner = owner;

        public int OnNotify(IntPtr pNotify)
        {
            if (pNotify != IntPtr.Zero)
            {
                try
                {
                    var data = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(pNotify);
                    _owner.HandleNativeVolumeCallback(data);
                }
                catch { }
            }
            return 0;
        }
    }

    private void RegisterVolumeCallback()
    {
        if (_speakerVolume == null) return;
        try
        {
            _speakerVolumeCallback ??= new VolumeCallbackSink(this);
            if (_speakerVolume.RegisterControlChangeNotify(_speakerVolumeCallback) == 0)
            {
                _registeredVolumeEndpoint = _speakerVolume;
            }
        }
        catch { }
    }

    private void UnregisterVolumeCallback()
    {
        try
        {
            if (_registeredVolumeEndpoint != null && _speakerVolumeCallback != null)
            {
                _registeredVolumeEndpoint.UnregisterControlChangeNotify(_speakerVolumeCallback);
            }
        }
        catch { }
        _registeredVolumeEndpoint = null;
    }

    private void HandleNativeVolumeCallback(AUDIO_VOLUME_NOTIFICATION_DATA data)
    {
        // Always suppress Windows native volume flyout immediately when an external volume change happens
        if (data.guidEventContext != _appVolumeContextGuid)
        {
            WindowsFlyoutSuppressor.TriggerSuppressionBurst(durationMs: 650, intervalMs: 18);
            WindowsFlyoutSuppressor.SuppressOnce();
        }

        if (DateTime.UtcNow < _suppressExternalNotifyUntilUtc || data.guidEventContext == _appVolumeContextGuid)
        {
            return;
        }

        int volPct = (int)Math.Round(Math.Clamp(data.fMasterVolume, 0f, 1f) * 100);
        bool isMuteToggle = data.bMuted != _lastPolledSpeakerMute;
        if (!isMuteToggle && Math.Abs(volPct - _lastPolledVolume) < 1)
        {
            return;
        }

        _lastPolledVolume = volPct;
        _lastPolledSpeakerMute = data.bMuted;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => SpeakerVolumeOrMuteChanged?.Invoke(volPct, data.bMuted, isMuteToggle));
        }
        else
        {
            SpeakerVolumeOrMuteChanged?.Invoke(volPct, data.bMuted, isMuteToggle);
        }
    }

    public List<AudioOutputDeviceInfo> GetOutputDevices()
    {
        var devices = new List<AudioOutputDeviceInfo>();
        try
        {
            if (_enumerator == null) InitializeCoreAudio();
            if (_enumerator == null) return devices;

            // DEVICE_STATE_ACTIVE = 0x1, eRender = 0
            if (_enumerator.EnumAudioEndpoints(0, 1, out var collection) != 0 || collection == null)
                return devices;

            if (collection.GetCount(out uint count) != 0) return devices;

            var friendlyNameKey = new PROPERTYKEY
            {
                fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
                pid = 14
            };

            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var dev) != 0 || dev == null) continue;
                if (dev.GetId(out string id) != 0 || string.IsNullOrWhiteSpace(id)) continue;

                string name = "Audio Output";
                if (dev.OpenPropertyStore(0, out var propStore) == 0 && propStore != null)
                {
                    if (propStore.GetValue(ref friendlyNameKey, out var pv) == 0)
                    {
                        try
                        {
                            if (pv.vt == 31 && pv.pwszVal != IntPtr.Zero) // VT_LPWSTR
                            {
                                name = Marshal.PtrToStringUni(pv.pwszVal) ?? name;
                            }
                        }
                        finally
                        {
                            PropVariantClear(ref pv);
                        }
                    }
                }

                bool isHp = CheckIfHeadphoneOrTws(name);
                devices.Add(new AudioOutputDeviceInfo
                {
                    Id = id,
                    Name = name,
                    ShortName = CleanDeviceDisplayName(name, isHp),
                    IsDefault = string.Equals(id, _activeSpeakerDeviceId, StringComparison.OrdinalIgnoreCase),
                    IsHeadphone = isHp
                });
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("GetOutputDevices", "Failed enumerating audio output devices", ex);
        }

        return devices;
    }

    public bool SetDefaultOutputDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        try
        {
            var policyType = Type.GetTypeFromCLSID(new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9"));
            if (policyType == null) return false;

            if (Activator.CreateInstance(policyType) is IPolicyConfig policy)
            {
                // Set Console (0), Multimedia (1), Communications (2)
                int r0 = policy.SetDefaultEndpoint(deviceId, 0);
                int r1 = policy.SetDefaultEndpoint(deviceId, 1);
                int r2 = policy.SetDefaultEndpoint(deviceId, 2);
                if (r0 == 0 || r1 == 0 || r2 == 0)
                {
                    ReinitializeEndpoints();
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SetDefaultOutputDevice", $"Failed switching output endpoint to {deviceId}", ex);
        }
        return false;
    }

    public List<AudioAppSession> GetAppAudioSessions()
    {
        var list = new List<AudioAppSession>();
        try
        {
            if (_sessionManager == null)
            {
                InitializeCoreAudio();
            }

            if (_sessionManager == null) return list;

            if (_sessionManager.GetSessionEnumerator(out var sessionEnum) != 0 || sessionEnum == null)
                return list;

            try
            {
                if (sessionEnum.GetCount(out int count) != 0)
                    return list;

                int currentPid = Environment.ProcessId;

                for (int i = 0; i < count; i++)
                {
                    if (sessionEnum.GetSession(i, out var control) != 0 || control == null)
                        continue;

                    try
                    {
                        uint pid = 0;
                        if (control is IAudioSessionControl2 ctl2)
                        {
                            ctl2.GetProcessId(out pid);
                        }

                        control.GetState(out AudioSessionState state);

                        if (state == AudioSessionState.Expired)
                            continue;

                        if (pid == (uint)currentPid)
                            continue;

                        int volPct = 100;
                        bool isMuted = false;
                        if (control is ISimpleAudioVolume simpleVol)
                        {
                            if (simpleVol.GetMasterVolume(out float vol) == 0)
                            {
                                volPct = (int)Math.Round(Math.Clamp(vol, 0f, 1f) * 100);
                            }
                            simpleVol.GetMute(out isMuted);
                        }

                        string name = "Audio Sistem";
                        ImageSource? icon = null;

                        if (pid > 0)
                        {
                            if (_appInfoCache.TryGetValue((int)pid, out var cached))
                            {
                                name = cached.Name;
                                icon = cached.Icon;
                            }
                            else
                            {
                                try
                                {
                                    using var proc = Process.GetProcessById((int)pid);
                                    string rawName = proc.ProcessName;
                                    string? path = null;
                                    try { path = proc.MainModule?.FileName; } catch { }
                                    if (string.IsNullOrEmpty(path))
                                    {
                                        path = Win32Interop.GetProcessExecutablePath((int)pid);
                                    }

                                    name = rawName.ToLowerInvariant() switch
                                    {
                                        "chrome" => "Google Chrome",
                                        "msedge" => "Microsoft Edge",
                                        "brave" => "Brave Browser",
                                        "firefox" => "Firefox",
                                        "spotify" => "Spotify",
                                        "discord" => "Discord",
                                        "vlc" => "VLC Media Player",
                                        "telegram" => "Telegram",
                                        "whatsapp" => "WhatsApp",
                                        "steam" => "Steam",
                                        "msedgewebview2" => "Edge WebView",
                                        _ => char.ToUpper(rawName[0]) + rawName[1..]
                                    };

                                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                                    {
                                        var shfi = new Win32Interop.SHFILEINFO();
                                        IntPtr res = Win32Interop.SHGetFileInfo(
                                            path,
                                            0,
                                            ref shfi,
                                            (uint)Marshal.SizeOf(shfi),
                                            Win32Interop.SHGFI_ICON | Win32Interop.SHGFI_SMALLICON);

                                        if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                                        {
                                            try
                                            {
                                                var bmp = Imaging.CreateBitmapSourceFromHIcon(
                                                    shfi.hIcon,
                                                    Int32Rect.Empty,
                                                    BitmapSizeOptions.FromEmptyOptions());
                                                bmp.Freeze();
                                                icon = bmp;
                                            }
                                            finally
                                            {
                                                Win32Interop.DestroyIcon(shfi.hIcon);
                                            }
                                        }
                                    }

                                    _appInfoCache[(int)pid] = (name, icon);
                                }
                                catch { }
                            }
                        }

                        if (list.All(x => x.ProcessId != (int)pid))
                        {
                            list.Add(new AudioAppSession
                            {
                                ProcessId = (int)pid,
                                AppName = name,
                                IconImage = icon,
                                VolumePercent = volPct,
                                IsMuted = isMuted
                            });
                        }
                    }
                    finally
                    {
                        SafeReleaseCom(control);
                    }
                }
            }
            finally
            {
                SafeReleaseCom(sessionEnum);
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("GetAppAudioSessions", "Error enumerating app audio sessions", ex);
        }

        return list;
    }

    public void SetAppVolume(int processId, int volumePercent)
    {
        try
        {
            if (_sessionManager == null) InitializeCoreAudio();
            if (_sessionManager == null) return;
            if (_sessionManager.GetSessionEnumerator(out var sessionEnum) != 0 || sessionEnum == null) return;
            try
            {
                if (sessionEnum.GetCount(out int count) != 0) return;

                float scalar = Math.Clamp(volumePercent / 100f, 0f, 1f);
                Guid ctx = Guid.Empty;

                for (int i = 0; i < count; i++)
                {
                    if (sessionEnum.GetSession(i, out var control) != 0 || control == null) continue;
                    try
                    {
                        uint pid = 0;
                        if (control is IAudioSessionControl2 ctl2)
                        {
                            ctl2.GetProcessId(out pid);
                        }

                        if ((int)pid == processId && control is ISimpleAudioVolume simpleVol)
                        {
                            simpleVol.SetMasterVolume(scalar, ref ctx);
                            if (scalar > 0f)
                            {
                                simpleVol.SetMute(false, ref ctx);
                            }
                        }
                    }
                    finally
                    {
                        SafeReleaseCom(control);
                    }
                }
            }
            finally
            {
                SafeReleaseCom(sessionEnum);
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SetAppVolume", $"Error setting app volume for PID {processId}", ex);
        }
    }

    public bool ToggleAppMute(int processId)
    {
        try
        {
            if (_sessionManager == null) InitializeCoreAudio();
            if (_sessionManager == null) return false;
            if (_sessionManager.GetSessionEnumerator(out var sessionEnum) != 0 || sessionEnum == null) return false;
            try
            {
                if (sessionEnum.GetCount(out int count) != 0) return false;

                Guid ctx = Guid.Empty;
                for (int i = 0; i < count; i++)
                {
                    if (sessionEnum.GetSession(i, out var control) != 0 || control == null) continue;
                    try
                    {
                        uint pid = 0;
                        if (control is IAudioSessionControl2 ctl2)
                        {
                            ctl2.GetProcessId(out pid);
                        }

                        if ((int)pid == processId && control is ISimpleAudioVolume simpleVol)
                        {
                            if (simpleVol.GetMute(out bool muted) == 0)
                            {
                                bool next = !muted;
                                simpleVol.SetMute(next, ref ctx);
                                return next;
                            }
                        }
                    }
                    finally
                    {
                        SafeReleaseCom(control);
                    }
                }
            }
            finally
            {
                SafeReleaseCom(sessionEnum);
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("ToggleAppMute", $"Error toggling app mute for PID {processId}", ex);
        }
        return false;
    }

    [ComImport]
    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(ref Guid AudioSessionGuid, uint StreamFlags, out IntPtr SessionControl);
        [PreserveSig] int GetSimpleAudioVolume(ref Guid AudioSessionGuid, uint StreamFlags, out ISimpleAudioVolume AudioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        [PreserveSig] int RegisterSessionNotification(IntPtr NewSessionNotifications);
        [PreserveSig] int UnregisterSessionNotification(IntPtr NewSessionNotifications);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionID, IntPtr duckNotification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
    }

    [ComImport]
    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int SessionCount);
        [PreserveSig] int GetSession(int SessionIndex, out IAudioSessionControl Session);
    }

    [ComImport]
    [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out AudioSessionState pRetVal);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
        [PreserveSig] int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] int SetGroupingParam(ref Guid Override, ref Guid EventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
    }

    [ComImport]
    [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2 : IAudioSessionControl
    {
        [PreserveSig] new int GetState(out AudioSessionState pRetVal);
        [PreserveSig] new int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] new int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
        [PreserveSig] new int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] new int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
        [PreserveSig] new int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] new int SetGroupingParam(ref Guid Override, ref Guid EventContext);
        [PreserveSig] new int RegisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] new int UnregisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetProcessId(out uint pRetVal);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport]
    [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float fLevel, ref Guid EventContext);
        [PreserveSig] int GetMasterVolume(out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid EventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    private enum AudioSessionState
    {
        Inactive = 0,
        Active = 1,
        Expired = 2
    }
}
