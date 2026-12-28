using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace WindowsDynamicIsland.Services;

public sealed class AppSettingsData
{
    // General - Language
    public string AppLanguage { get; set; } = "id"; // "id" (Bahasa Indonesia), "en" (English)

    // General - Startup
    public bool StartWithWindows { get; set; } = true;

    // General - Notch
    public int NotchSizePercent { get; set; } = 0; // 0 = Auto (100%), 100, 115, 130, 150
    public bool MinimalNotchEnabled { get; set; } = false;
    public bool AutoTuckEnabled { get; set; } = true;
    public int IdleCycleSeconds { get; set; } = 10;

    // General - Notch Tabs Customization
    public bool ShowTabMedia { get; set; } = true;
    public bool ShowTabTodo { get; set; } = true;
    public bool ShowTabPomodoro { get; set; } = true;
    public bool ShowTabCalendar { get; set; } = true;
    public bool ShowTabWeather { get; set; } = true;
    public bool ShowTabNotifications { get; set; } = true;
    public bool ShowTabShortcuts { get; set; } = true;
    public bool ShowTabPerformance { get; set; } = true;
    public bool ShowTabShelf { get; set; } = true;
    public bool ShowTabWifi { get; set; } = true;
    public bool ShowTabNotes { get; set; } = true;
    public List<string> DashboardTabOrder { get; set; } = [];

    // Weather Preferences
    public string WeatherManualCity { get; set; } = string.Empty;
    public double? WeatherManualLat { get; set; }
    public double? WeatherManualLon { get; set; }
    public bool UseFahrenheit { get; set; } = false;

    // Display & Screenshot Mode
    public bool AutoHideFullScreen { get; set; } = true;
    public bool ScreenshotAutoTuckEnabled { get; set; } = true;
    public bool ExcludeFromScreenCapture { get; set; } = false;
    public int TopOffsetPx { get; set; } = 0;
    public string TargetMonitorMode { get; set; } = "Primary"; // Primary, Monitor2, Monitor3, FollowCursor

    // Appearance & Design Themes
    public string IslandPlacementStyle { get; set; } = "Notch"; // Notch (Top-Attached), PunchHole (Floating Capsule)
    public string IslandSurfaceTheme { get; set; } = "LiquidGlass"; // LiquidGlass, OledBlack, MidnightCarbon, FrostedGraphite, CyberMatrix, RoyalAmethyst, CrimsonObsidian, AuroraOcean, Monochrome
    public string AccentTheme { get; set; } = "Auto"; // Auto, Cyan, Green, Purple, Orange, Rose, Gold, White, Monochrome
    public string NotchCornerStyle { get; set; } = "Squircle"; // Squircle, UltraPill, Sharp
    public string RimGlowStyle { get; set; } = "PrismGlass"; // PrismGlass, Subtle, AccentNeon, Hidden
    public double NotchBackgroundOpacity { get; set; } = 1.0; // 1.0, 0.94, 0.86
    public double GlowIntensity { get; set; } = 1.0; // 0.0, 0.5, 1.0, 1.4
    public bool ShowContourRim { get; set; } = true;

    // Music and lyrics
    public bool LyricsEnabled { get; set; } = true;
    public bool SlowLyricPanEnabled { get; set; } = true;
    public bool MediaTrackChangeToastEnabled { get; set; } = true;
    public bool AudioVisualizerEnabled { get; set; } = true;

    // To-do
    public bool ShowTodoBadgeOnIdle { get; set; } = true;

    // Calendar & Clock
    public bool ShowDateOnIdle { get; set; } = true;
    public bool Use24HourClock { get; set; } = true;
    public bool ShowSecondsOnClock { get; set; } = false;

    // Pomodoro
    public int DefaultFocusMinutes { get; set; } = 25;
    public int DefaultBreakMinutes { get; set; } = 5;
    public bool ShowPomodoroOnIdle { get; set; } = true;

    // Water
    public double WaterDailyTargetLiters { get; set; } = 1.5;
    public double WaterCupSizeLiters { get; set; } = 0.25;

    // Shelf
    public bool AutoOpenShelfOnDrag { get; set; } = true;

    // HUD, Popups & Smart Features
    public bool VolumeBrightnessHudEnabled { get; set; } = true;
    public bool SuppressWindowsNativeOsd { get; set; } = true;
    public bool BatteryToastEnabled { get; set; } = true;
    public bool Battery80PercentAlertEnabled { get; set; } = true;
    public bool AutoBatteryEcoMode { get; set; } = true;
    public bool BluetoothToastEnabled { get; set; } = true;
    public bool SystemNotificationToastEnabled { get; set; } = true;
    public double ToastDurationSeconds { get; set; } = 2.8;

    // Spotlight & Quick Features
    public bool SpotlightHotkeyEnabled { get; set; } = true;
    public bool AppVolumeMixerEnabled { get; set; } = true;
}

public sealed class AppSettingsService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRegistryValueName = "WindowsDynamicIsland";

    private readonly string _settingsPath;
    private AppSettingsData _data = new();

    public event Action? SettingsChanged;

    public AppSettingsData Data => _data;

    public string AppLanguage
    {
        get => _data.AppLanguage;
        set
        {
            if (_data.AppLanguage == value) return;
            _data.AppLanguage = value;
            LocalizationService.Instance.SetLanguage(value);
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool StartWithWindows
    {
        get => _data.StartWithWindows;
        set
        {
            if (_data.StartWithWindows == value) return;
            _data.StartWithWindows = value;
            ApplyStartWithWindowsRegistry(value);
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public int NotchSizePercent
    {
        get => _data.NotchSizePercent;
        set
        {
            if (_data.NotchSizePercent == value) return;
            _data.NotchSizePercent = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public double EffectiveNotchScale => _data.NotchSizePercent switch
    {
        100 => 1.0,
        115 => 1.15,
        130 => 1.30,
        150 => 1.50,
        _ => 1.0 // Auto (0)
    };

    public bool MinimalNotchEnabled
    {
        get => _data.MinimalNotchEnabled;
        set
        {
            if (_data.MinimalNotchEnabled == value) return;
            _data.MinimalNotchEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool AutoTuckEnabled
    {
        get => _data.AutoTuckEnabled;
        set
        {
            if (_data.AutoTuckEnabled == value) return;
            _data.AutoTuckEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public int IdleCycleSeconds
    {
        get => Math.Clamp(_data.IdleCycleSeconds, 3, 60);
        set
        {
            int clamped = Math.Clamp(value, 3, 60);
            if (_data.IdleCycleSeconds == clamped) return;
            _data.IdleCycleSeconds = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool AutoHideFullScreen
    {
        get => _data.AutoHideFullScreen;
        set
        {
            if (_data.AutoHideFullScreen == value) return;
            _data.AutoHideFullScreen = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool ScreenshotAutoTuckEnabled
    {
        get => _data.ScreenshotAutoTuckEnabled;
        set
        {
            if (_data.ScreenshotAutoTuckEnabled == value) return;
            _data.ScreenshotAutoTuckEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool ExcludeFromScreenCapture
    {
        get => _data.ExcludeFromScreenCapture;
        set
        {
            if (_data.ExcludeFromScreenCapture == value) return;
            _data.ExcludeFromScreenCapture = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public string TargetMonitorMode
    {
        get => _data.TargetMonitorMode;
        set
        {
            string normalized = value switch
            {
                "Monitor2" or "Monitor3" or "FollowCursor" => value,
                _ => "Primary"
            };
            if (string.Equals(_data.TargetMonitorMode, normalized, StringComparison.Ordinal)) return;
            _data.TargetMonitorMode = normalized;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public static readonly string[] DefaultTabKeys =
    [
        "MediaLyrics",
        "TodoAndWater",
        "Pomodoro",
        "QuickNotes",
        "CalendarSchedule",
        "Weather",
        "NotificationHistory",
        "AppShortcuts",
        "PerformanceMonitor",
        "FileShelf",
        "Wifi"
    ];

    private int EnabledTabCount()
    {
        int count = 0;
        if (_data.ShowTabMedia) count++;
        if (_data.ShowTabTodo) count++;
        if (_data.ShowTabPomodoro) count++;
        if (_data.ShowTabNotes) count++;
        if (_data.ShowTabCalendar) count++;
        if (_data.ShowTabWeather) count++;
        if (_data.ShowTabNotifications) count++;
        if (_data.ShowTabShortcuts) count++;
        if (_data.ShowTabPerformance) count++;
        if (_data.ShowTabShelf) count++;
        if (_data.ShowTabWifi) count++;
        return count;
    }

    public List<string> GetNormalizedTabOrder()
    {
        var result = new List<string>(DefaultTabKeys.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (_data.DashboardTabOrder != null)
        {
            foreach (var key in _data.DashboardTabOrder)
            {
                if (DefaultTabKeys.Contains(key, StringComparer.Ordinal) && seen.Add(key))
                {
                    result.Add(key);
                }
            }
        }
        foreach (var key in DefaultTabKeys)
        {
            if (seen.Add(key)) result.Add(key);
        }
        return result;
    }

    public void SetDashboardTabOrder(IEnumerable<string> orderedKeys)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var next = new List<string>(DefaultTabKeys.Length);
        foreach (var k in orderedKeys)
        {
            if (DefaultTabKeys.Contains(k, StringComparer.Ordinal) && seen.Add(k))
            {
                next.Add(k);
            }
        }
        foreach (var k in DefaultTabKeys)
        {
            if (seen.Add(k)) next.Add(k);
        }

        _data.DashboardTabOrder = next;
        Save();
        SettingsChanged?.Invoke();
    }

    public bool ShowTabMedia
    {
        get => _data.ShowTabMedia;
        set => SetTabFlag(v => _data.ShowTabMedia = v, _data.ShowTabMedia, value);
    }

    public bool ShowTabTodo
    {
        get => _data.ShowTabTodo;
        set => SetTabFlag(v => _data.ShowTabTodo = v, _data.ShowTabTodo, value);
    }

    public bool ShowTabPomodoro
    {
        get => _data.ShowTabPomodoro;
        set => SetTabFlag(v => _data.ShowTabPomodoro = v, _data.ShowTabPomodoro, value);
    }

    public bool ShowTabCalendar
    {
        get => _data.ShowTabCalendar;
        set => SetTabFlag(v => _data.ShowTabCalendar = v, _data.ShowTabCalendar, value);
    }

    public bool ShowTabWeather
    {
        get => _data.ShowTabWeather;
        set => SetTabFlag(v => _data.ShowTabWeather = v, _data.ShowTabWeather, value);
    }

    public bool ShowTabNotifications
    {
        get => _data.ShowTabNotifications;
        set => SetTabFlag(v => _data.ShowTabNotifications = v, _data.ShowTabNotifications, value);
    }

    public bool ShowTabShortcuts
    {
        get => _data.ShowTabShortcuts;
        set => SetTabFlag(v => _data.ShowTabShortcuts = v, _data.ShowTabShortcuts, value);
    }

    public bool ShowTabPerformance
    {
        get => _data.ShowTabPerformance;
        set => SetTabFlag(v => _data.ShowTabPerformance = v, _data.ShowTabPerformance, value);
    }

    public bool ShowTabShelf
    {
        get => _data.ShowTabShelf;
        set => SetTabFlag(v => _data.ShowTabShelf = v, _data.ShowTabShelf, value);
    }

    public bool ShowTabWifi
    {
        get => _data.ShowTabWifi;
        set => SetTabFlag(v => _data.ShowTabWifi = v, _data.ShowTabWifi, value);
    }

    public bool ShowTabNotes
    {
        get => _data.ShowTabNotes;
        set => SetTabFlag(v => _data.ShowTabNotes = v, _data.ShowTabNotes, value);
    }

    private void SetTabFlag(Action<bool> setter, bool current, bool next)
    {
        if (current == next) return;
        if (!next && EnabledTabCount() <= 1) return;
        setter(next);
        Save();
        SettingsChanged?.Invoke();
    }

    public string WeatherManualCity => _data.WeatherManualCity;
    public double? WeatherManualLat => _data.WeatherManualLat;
    public double? WeatherManualLon => _data.WeatherManualLon;

    public void SetWeatherManualLocation(string? city, double? lat, double? lon)
    {
        _data.WeatherManualCity = city?.Trim() ?? string.Empty;
        _data.WeatherManualLat = lat;
        _data.WeatherManualLon = lon;
        Save();
        SettingsChanged?.Invoke();
    }

    public bool UseFahrenheit
    {
        get => _data.UseFahrenheit;
        set
        {
            if (_data.UseFahrenheit == value) return;
            _data.UseFahrenheit = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool AutoBatteryEcoMode
    {
        get => _data.AutoBatteryEcoMode;
        set
        {
            if (_data.AutoBatteryEcoMode == value) return;
            _data.AutoBatteryEcoMode = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public int TopOffsetPx
    {
        get => Math.Clamp(_data.TopOffsetPx, 0, 24);
        set
        {
            int clamped = Math.Clamp(value, 0, 24);
            if (_data.TopOffsetPx == clamped) return;
            _data.TopOffsetPx = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public string IslandPlacementStyle
    {
        get => string.IsNullOrWhiteSpace(_data.IslandPlacementStyle) ? "Notch" : _data.IslandPlacementStyle;
        set
        {
            string normalized = value == "PunchHole" ? "PunchHole" : "Notch";
            if (_data.IslandPlacementStyle == normalized) return;
            _data.IslandPlacementStyle = normalized;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public string IslandSurfaceTheme
    {
        get => string.IsNullOrWhiteSpace(_data.IslandSurfaceTheme) ? "OledBlack" : _data.IslandSurfaceTheme;
        set
        {
            if (_data.IslandSurfaceTheme == value) return;
            _data.IslandSurfaceTheme = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public string AccentTheme
    {
        get => _data.AccentTheme;
        set
        {
            if (_data.AccentTheme == value) return;
            _data.AccentTheme = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public string NotchCornerStyle
    {
        get => string.IsNullOrWhiteSpace(_data.NotchCornerStyle) ? "Squircle" : _data.NotchCornerStyle;
        set
        {
            if (_data.NotchCornerStyle == value) return;
            _data.NotchCornerStyle = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public string RimGlowStyle
    {
        get => string.IsNullOrWhiteSpace(_data.RimGlowStyle) ? "Subtle" : _data.RimGlowStyle;
        set
        {
            if (_data.RimGlowStyle == value) return;
            _data.RimGlowStyle = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public double NotchBackgroundOpacity
    {
        get => Math.Clamp(_data.NotchBackgroundOpacity, 0.75, 1.0);
        set
        {
            double clamped = Math.Clamp(value, 0.75, 1.0);
            if (Math.Abs(_data.NotchBackgroundOpacity - clamped) < 0.005) return;
            _data.NotchBackgroundOpacity = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public double GlowIntensity
    {
        get => Math.Clamp(_data.GlowIntensity, 0.0, 2.0);
        set
        {
            double clamped = Math.Clamp(value, 0.0, 2.0);
            if (Math.Abs(_data.GlowIntensity - clamped) < 0.01) return;
            _data.GlowIntensity = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool ShowContourRim
    {
        get => _data.ShowContourRim;
        set
        {
            if (_data.ShowContourRim == value) return;
            _data.ShowContourRim = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool LyricsEnabled
    {
        get => _data.LyricsEnabled;
        set
        {
            if (_data.LyricsEnabled == value) return;
            _data.LyricsEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool SlowLyricPanEnabled
    {
        get => _data.SlowLyricPanEnabled;
        set
        {
            if (_data.SlowLyricPanEnabled == value) return;
            _data.SlowLyricPanEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool MediaTrackChangeToastEnabled
    {
        get => _data.MediaTrackChangeToastEnabled;
        set
        {
            if (_data.MediaTrackChangeToastEnabled == value) return;
            _data.MediaTrackChangeToastEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool AudioVisualizerEnabled
    {
        get => _data.AudioVisualizerEnabled;
        set
        {
            if (_data.AudioVisualizerEnabled == value) return;
            _data.AudioVisualizerEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool ShowTodoBadgeOnIdle
    {
        get => _data.ShowTodoBadgeOnIdle;
        set
        {
            if (_data.ShowTodoBadgeOnIdle == value) return;
            _data.ShowTodoBadgeOnIdle = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool ShowDateOnIdle
    {
        get => _data.ShowDateOnIdle;
        set
        {
            if (_data.ShowDateOnIdle == value) return;
            _data.ShowDateOnIdle = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool Use24HourClock
    {
        get => _data.Use24HourClock;
        set
        {
            if (_data.Use24HourClock == value) return;
            _data.Use24HourClock = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool ShowSecondsOnClock
    {
        get => _data.ShowSecondsOnClock;
        set
        {
            if (_data.ShowSecondsOnClock == value) return;
            _data.ShowSecondsOnClock = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public int DefaultFocusMinutes
    {
        get => Math.Clamp(_data.DefaultFocusMinutes, 5, 120);
        set
        {
            int clamped = Math.Clamp(value, 5, 120);
            if (_data.DefaultFocusMinutes == clamped) return;
            _data.DefaultFocusMinutes = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public int DefaultBreakMinutes
    {
        get => Math.Clamp(_data.DefaultBreakMinutes, 1, 60);
        set
        {
            int clamped = Math.Clamp(value, 1, 60);
            if (_data.DefaultBreakMinutes == clamped) return;
            _data.DefaultBreakMinutes = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool ShowPomodoroOnIdle
    {
        get => _data.ShowPomodoroOnIdle;
        set
        {
            if (_data.ShowPomodoroOnIdle == value) return;
            _data.ShowPomodoroOnIdle = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public double WaterDailyTargetLiters
    {
        get => Math.Clamp(_data.WaterDailyTargetLiters, 0.5, 5.0);
        set
        {
            double clamped = Math.Round(Math.Clamp(value, 0.5, 5.0), 2);
            if (Math.Abs(_data.WaterDailyTargetLiters - clamped) < 0.01) return;
            _data.WaterDailyTargetLiters = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public double WaterCupSizeLiters
    {
        get => Math.Clamp(_data.WaterCupSizeLiters, 0.05, 1.0);
        set
        {
            double clamped = Math.Round(Math.Clamp(value, 0.05, 1.0), 2);
            if (Math.Abs(_data.WaterCupSizeLiters - clamped) < 0.01) return;
            _data.WaterCupSizeLiters = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool AutoOpenShelfOnDrag
    {
        get => _data.AutoOpenShelfOnDrag;
        set
        {
            if (_data.AutoOpenShelfOnDrag == value) return;
            _data.AutoOpenShelfOnDrag = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool VolumeBrightnessHudEnabled
    {
        get => _data.VolumeBrightnessHudEnabled;
        set
        {
            if (_data.VolumeBrightnessHudEnabled == value) return;
            _data.VolumeBrightnessHudEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool SuppressWindowsNativeOsd
    {
        get => _data.SuppressWindowsNativeOsd;
        set
        {
            if (_data.SuppressWindowsNativeOsd == value) return;
            _data.SuppressWindowsNativeOsd = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool BatteryToastEnabled
    {
        get => _data.BatteryToastEnabled;
        set
        {
            if (_data.BatteryToastEnabled == value) return;
            _data.BatteryToastEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool Battery80PercentAlertEnabled
    {
        get => _data.Battery80PercentAlertEnabled;
        set
        {
            if (_data.Battery80PercentAlertEnabled == value) return;
            _data.Battery80PercentAlertEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool SpotlightHotkeyEnabled
    {
        get => _data.SpotlightHotkeyEnabled;
        set
        {
            if (_data.SpotlightHotkeyEnabled == value) return;
            _data.SpotlightHotkeyEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool AppVolumeMixerEnabled
    {
        get => _data.AppVolumeMixerEnabled;
        set
        {
            if (_data.AppVolumeMixerEnabled == value) return;
            _data.AppVolumeMixerEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool BluetoothToastEnabled
    {
        get => _data.BluetoothToastEnabled;
        set
        {
            if (_data.BluetoothToastEnabled == value) return;
            _data.BluetoothToastEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public bool SystemNotificationToastEnabled
    {
        get => _data.SystemNotificationToastEnabled;
        set
        {
            if (_data.SystemNotificationToastEnabled == value) return;
            _data.SystemNotificationToastEnabled = value;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public double ToastDurationSeconds
    {
        get => Math.Clamp(_data.ToastDurationSeconds, 1.5, 8.0);
        set
        {
            double clamped = Math.Round(Math.Clamp(value, 1.5, 8.0), 1);
            if (Math.Abs(_data.ToastDurationSeconds - clamped) < 0.05) return;
            _data.ToastDurationSeconds = clamped;
            Save();
            SettingsChanged?.Invoke();
        }
    }

    public AppSettingsService()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string folder = Path.Combine(localAppData, "WindowsDynamicIsland");
        Directory.CreateDirectory(folder);
        _settingsPath = Path.Combine(folder, "settings.json");

        Load();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                string json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettingsData>(json);
                if (loaded != null)
                {
                    _data = loaded;
                    LocalizationService.Instance.SetLanguage(_data.AppLanguage);
                }
            }
            else
            {
                Save();
            }

            // Synchronize startup state with Windows Registry
            ApplyStartWithWindowsRegistry(_data.StartWithWindows);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("AppSettingsService", "Failed to load settings.json", ex);
        }
    }

    public void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsPath, json);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("AppSettingsService", "Failed to save settings.json", ex);
        }
    }

    private static void ApplyStartWithWindowsRegistry(bool enable)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key == null) return;

            if (enable)
            {
                string installedExe = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs",
                    "WindowsDynamicIsland",
                    "WindowsDynamicIsland.exe");

                string exePath = File.Exists(installedExe)
                    ? installedExe
                    : (Environment.ProcessPath ?? installedExe);

                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppRegistryValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                if (key.GetValue(AppRegistryValueName) != null)
                {
                    key.DeleteValue(AppRegistryValueName, throwOnMissingValue: false);
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("AppSettingsService", "Failed to update Windows startup registry", ex);
        }
    }
}
