using System.Runtime.InteropServices;
using WindowsDynamicIsland.Core;

namespace WindowsDynamicIsland.Services;

public enum FocusSoundscape
{
    None = 0,
    Rain = 1,
    BrownNoise = 2,
    WarmBreeze = 3
}

/// <summary>
/// 100% free, zero-dependency procedural focus ambient audio generator via native WinMM waveOut.
/// Generates soothing Soft Rain, Deep Brown Noise, and Warm Breeze mathematically in ~20KB RAM with zero external files.
/// </summary>
public sealed class FocusAmbientAudioService : IDisposable
{
    private const int SampleRate = 22050;
    private const int Channels = 2;
    private const int BitsPerSample = 16;
    private const int BufferCount = 3;
    private const int FramesPerBuffer = 2205; // 100ms per buffer
    private const int SamplesPerBuffer = FramesPerBuffer * Channels;

    private const uint WAVE_MAPPER = 0xFFFFFFFF;
    private const int WAVE_FORMAT_PCM = 1;
    private const int WHDR_DONE = 0x00000001;

    public struct DspState
    {
        public uint Rng;
        public double B0, B1, B2, B3, B4, B5, B6; // Pink noise filter banks
        public double BrownL, BrownR;              // Brown noise integrators
        public double LpL, LpR;                    // Low-pass smoothing states
        public double LfoPhase;                    // Gentle breeze/rain swell oscillator
        public double DropletEnv;                  // Soft rain micro-droplet shimmer
        public double FadeGain;                    // Click-free fade-in envelope

        public static DspState CreateDefault() => new() { Rng = 0x6D2B79F5u, FadeGain = 0.0 };
    }

    private readonly object _sync = new();
    private volatile FocusSoundscape _activeSoundscape = FocusSoundscape.None;
    private volatile float _volume = 0.34f;
    private volatile bool _stopRequested;
    private bool _disposed;
    private Thread? _playbackThread;

    public FocusSoundscape ActiveSoundscape => _activeSoundscape;
    public bool IsPlaying => _activeSoundscape != FocusSoundscape.None;

    public float Volume
    {
        get => _volume;
        set
        {
            float clamped = Math.Clamp(value, 0.05f, 1.0f);
            if (Math.Abs(_volume - clamped) < 0.005f) return;
            _volume = clamped;
            StateChanged?.Invoke();
        }
    }

    public event Action? StateChanged;

    public void ToggleSoundscape(FocusSoundscape mode)
    {
        if (_activeSoundscape == mode)
        {
            Stop();
        }
        else
        {
            SetSoundscape(mode);
        }
    }

    public void SetSoundscape(FocusSoundscape mode)
    {
        if (_disposed) return;
        if (mode == FocusSoundscape.None)
        {
            Stop();
            return;
        }

        lock (_sync)
        {
            _activeSoundscape = mode;
            if (_playbackThread == null || !_playbackThread.IsAlive)
            {
                _stopRequested = false;
                _playbackThread = new Thread(PlaybackLoop)
                {
                    Name = "FocusAmbientAudioThread",
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal
                };
                _playbackThread.Start();
            }
        }

        StateChanged?.Invoke();
    }

    public void Stop()
    {
        Thread? threadToWait;
        lock (_sync)
        {
            if (_activeSoundscape == FocusSoundscape.None && (_playbackThread == null || !_playbackThread.IsAlive))
            {
                return;
            }
            _activeSoundscape = FocusSoundscape.None;
            _stopRequested = true;
            threadToWait = _playbackThread;
            _playbackThread = null;
        }

        if (threadToWait != null && threadToWait.IsAlive && Thread.CurrentThread != threadToWait)
        {
            try { threadToWait.Join(350); } catch { }
        }

        StateChanged?.Invoke();
    }

    public static string GetDisplayName(FocusSoundscape mode)
    {
        bool en = LocalizationService.Instance.IsEnglish;
        return mode switch
        {
            FocusSoundscape.Rain => en ? "Soft Rain" : "Hujan Lembut",
            FocusSoundscape.BrownNoise => en ? "Brown Noise" : "Brown Noise",
            FocusSoundscape.WarmBreeze => en ? "Warm Breeze" : "Angin Malam",
            _ => en ? "Off" : "Mati"
        };
    }

    private void PlaybackLoop()
    {
        IntPtr hWaveOut = IntPtr.Zero;
        GCHandle[] pcmHandles = new GCHandle[BufferCount];
        GCHandle[] hdrHandles = new GCHandle[BufferCount];
        short[][] buffers = new short[BufferCount][];
        WAVEHDR[] headers = new WAVEHDR[BufferCount];

        try
        {
            var fmt = new WAVEFORMATEX
            {
                wFormatTag = WAVE_FORMAT_PCM,
                nChannels = Channels,
                nSamplesPerSec = SampleRate,
                wBitsPerSample = BitsPerSample,
                nBlockAlign = (ushort)(Channels * (BitsPerSample / 8)),
                nAvgBytesPerSec = SampleRate * Channels * (BitsPerSample / 8),
                cbSize = 0
            };

            int openRes = waveOutOpen(out hWaveOut, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
            if (openRes != 0 || hWaveOut == IntPtr.Zero)
            {
                AppLogger.LogWarning("FocusAmbientAudio", $"waveOutOpen failed with code {openRes}");
                _activeSoundscape = FocusSoundscape.None;
                return;
            }

            var dsp = DspState.CreateDefault();
            int byteLen = SamplesPerBuffer * sizeof(short);

            for (int i = 0; i < BufferCount; i++)
            {
                buffers[i] = new short[SamplesPerBuffer];
                pcmHandles[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
                headers[i] = new WAVEHDR
                {
                    lpData = pcmHandles[i].AddrOfPinnedObject(),
                    dwBufferLength = (uint)byteLen
                };
                hdrHandles[i] = GCHandle.Alloc(headers[i], GCHandleType.Pinned);
                waveOutPrepareHeader(hWaveOut, hdrHandles[i].AddrOfPinnedObject(), (uint)Marshal.SizeOf<WAVEHDR>());

                GenerateSamples(_activeSoundscape, buffers[i], ref dsp, _volume);
                waveOutWrite(hWaveOut, hdrHandles[i].AddrOfPinnedObject(), (uint)Marshal.SizeOf<WAVEHDR>());
            }

            while (!_stopRequested && _activeSoundscape != FocusSoundscape.None)
            {
                bool refilledAny = false;
                for (int i = 0; i < BufferCount; i++)
                {
                    if (_stopRequested || _activeSoundscape == FocusSoundscape.None) break;

                    IntPtr hdrPtr = hdrHandles[i].AddrOfPinnedObject();
                    var hdr = Marshal.PtrToStructure<WAVEHDR>(hdrPtr);
                    if ((hdr.dwFlags & WHDR_DONE) != 0)
                    {
                        GenerateSamples(_activeSoundscape, buffers[i], ref dsp, _volume);
                        waveOutWrite(hWaveOut, hdrPtr, (uint)Marshal.SizeOf<WAVEHDR>());
                        refilledAny = true;
                    }
                }

                Thread.Sleep(refilledAny ? 12 : 25);
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("FocusAmbientAudio", "Playback loop error", ex);
        }
        finally
        {
            if (hWaveOut != IntPtr.Zero)
            {
                try { waveOutReset(hWaveOut); } catch { }
                for (int i = 0; i < BufferCount; i++)
                {
                    if (hdrHandles[i].IsAllocated)
                    {
                        try { waveOutUnprepareHeader(hWaveOut, hdrHandles[i].AddrOfPinnedObject(), (uint)Marshal.SizeOf<WAVEHDR>()); } catch { }
                    }
                }
                try { waveOutClose(hWaveOut); } catch { }
            }

            for (int i = 0; i < BufferCount; i++)
            {
                if (hdrHandles[i].IsAllocated) hdrHandles[i].Free();
                if (pcmHandles[i].IsAllocated) pcmHandles[i].Free();
            }
        }
    }

    internal static void GenerateSamples(FocusSoundscape mode, short[] stereoBuffer, ref DspState s, float volume)
    {
        if (mode == FocusSoundscape.None)
        {
            Array.Clear(stereoBuffer, 0, stereoBuffer.Length);
            return;
        }

        double masterGain = Math.Clamp(volume, 0.0, 1.0) * 18500.0;
        double lfoStep = (2.0 * Math.PI * 0.11) / SampleRate; // ~9-second gentle swell

        for (int i = 0; i < stereoBuffer.Length; i += 2)
        {
            // Fast xorshift32 PRNG in [-1, 1]
            double wL = NextWhite(ref s.Rng);
            double wR = NextWhite(ref s.Rng);

            // Smooth click-free fade-in over ~250ms
            if (s.FadeGain < 1.0)
            {
                s.FadeGain = Math.Min(1.0, s.FadeGain + (1.0 / (SampleRate * 0.25)));
            }

            s.LfoPhase += lfoStep;
            if (s.LfoPhase > 2.0 * Math.PI) s.LfoPhase -= 2.0 * Math.PI;

            double outL;
            double outR;

            if (mode == FocusSoundscape.BrownNoise)
            {
                // Deep warm Brownian noise with gentle stereo decorrelation
                s.BrownL = (s.BrownL + (0.022 * wL)) / 1.022;
                s.BrownR = (s.BrownR + (0.022 * wR)) / 1.022;
                outL = s.BrownL * 2.4;
                outR = s.BrownR * 2.4;
            }
            else
            {
                // Paul Kellet pink noise bank (shared base + stereo decorrelated shimmer)
                double monoW = (wL + wR) * 0.5;
                s.B0 = 0.99886 * s.B0 + monoW * 0.0555179;
                s.B1 = 0.99332 * s.B1 + monoW * 0.0750759;
                s.B2 = 0.96900 * s.B2 + monoW * 0.1538520;
                s.B3 = 0.86650 * s.B3 + monoW * 0.3104856;
                s.B4 = 0.55000 * s.B4 + monoW * 0.5329522;
                s.B5 = -0.7616 * s.B5 - monoW * 0.0168980;
                double pink = (s.B0 + s.B1 + s.B2 + s.B3 + s.B4 + s.B5 + s.B6 + monoW * 0.5362) * 0.11;
                s.B6 = monoW * 0.115926;

                if (mode == FocusSoundscape.Rain)
                {
                    // Occasional gentle soft droplet envelope
                    if ((s.Rng & 0x1FFF) == 0) s.DropletEnv = 0.22;
                    s.DropletEnv *= 0.994;

                    double swell = 0.88 + (0.12 * Math.Sin(s.LfoPhase));
                    double rawL = (pink + (wL * 0.055) + (wL * s.DropletEnv * 0.12)) * swell;
                    double rawR = (pink + (wR * 0.055) + (wR * s.DropletEnv * 0.12)) * swell;

                    // Soft 1-pole lowpass so rain sounds cozy, never harsh
                    s.LpL += 0.38 * (rawL - s.LpL);
                    s.LpR += 0.38 * (rawR - s.LpR);
                    outL = s.LpL * 1.15;
                    outR = s.LpR * 1.15;
                }
                else
                {
                    // Warm Breeze: deeply filtered breathing LFO swell
                    double breezeSwell = 0.62 + (0.38 * Math.Sin(s.LfoPhase));
                    double cutoff = 0.07 + (0.09 * breezeSwell);
                    double rawL = (pink * 0.95 + wL * 0.04) * breezeSwell;
                    double rawR = (pink * 0.95 + wR * 0.04) * breezeSwell;
                    s.LpL += cutoff * (rawL - s.LpL);
                    s.LpR += cutoff * (rawR - s.LpR);
                    outL = s.LpL * 1.65;
                    outR = s.LpR * 1.65;
                }
            }

            double gain = masterGain * s.FadeGain;
            stereoBuffer[i] = (short)Math.Clamp(outL * gain, short.MinValue, short.MaxValue);
            stereoBuffer[i + 1] = (short)Math.Clamp(outR * gain, short.MinValue, short.MaxValue);
        }
    }

    private static double NextWhite(ref uint state)
    {
        uint x = state;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        state = x;
        return ((x / (double)uint.MaxValue) * 2.0) - 1.0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr hWaveOut, uint uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr hWaveOut);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr hWaveOut);
}
