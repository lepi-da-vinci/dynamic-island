using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WindowsDynamicIsland.Services;

namespace WindowsDynamicIsland.UI;

public partial class SettingsWindow : Window
{
    private readonly AppSettingsService _settings;
    private readonly UpdateCheckerService _updateService;
    private readonly HardwareTelemetryService _hardwareService;
    private readonly AudioService _audioService;
    private readonly BrightnessService _brightnessService;
    private readonly TodoAndWaterService _todoAndWaterService;
    private readonly FileShelfService _fileShelfService;
    private readonly Action _onTuckRequested;
    private readonly Action? _onResyncDisplay;
    private readonly BatteryChargeLimitService _batteryLimitService;
    private readonly DispatcherTimer _liveTelemetryTimer;
    private readonly List<Border> _primaryCardBorders = [];
    private readonly List<Border> _subCardBorders = [];
    private bool _cardsIndexed;
    private bool _isLoadingUi;
    private bool _isDraggingVol;
    private bool _isDraggingBrt;

    private class SegmentedSliderGroup
    {
        public UniformGrid Grid { get; set; } = null!;
        public FrameworkElement HostGrid { get; set; } = null!;
        public Border Pill { get; set; } = null!;
        public TranslateTransform Translate { get; set; } = null!;
        public List<RadioButton> Buttons { get; } = [];
    }

    private readonly List<SegmentedSliderGroup> _segmentedGroups = [];
    private bool _isSegmentedSlidersSetup;

    public SettingsWindow(
        AppSettingsService settings,
        UpdateCheckerService updateService,
        HardwareTelemetryService hardwareService,
        AudioService audioService,
        BrightnessService brightnessService,
        TodoAndWaterService todoAndWaterService,
        FileShelfService fileShelfService,
        Action onTuckRequested,
        BatteryChargeLimitService? batteryLimitService = null,
        Action? onResyncDisplay = null)
    {
        InitializeComponent();
        SetupAllSegmentedSliders();

        _settings = settings;
        _updateService = updateService;
        _hardwareService = hardwareService;
        _audioService = audioService;
        _brightnessService = brightnessService;
        _todoAndWaterService = todoAndWaterService;
        _fileShelfService = fileShelfService;
        _onTuckRequested = onTuckRequested;
        _onResyncDisplay = onResyncDisplay;
        _batteryLimitService = batteryLimitService ?? new();

        _liveTelemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };
        _liveTelemetryTimer.Tick += (_, _) =>
        {
            if (!_isDraggingVol && !_isDraggingBrt)
            {
                RefreshSystemControlCenterCard();
            }
        };

        void OnSettingsChangedHandler() => Dispatcher.InvokeAsync(ApplyThemeToSettingsWindow);
        _settings.SettingsChanged += OnSettingsChangedHandler;

        Action<BatteryChargeLimitMode> onLimitChanged = _ => Dispatcher.InvokeAsync(RefreshBatteryLimitControls);
        _batteryLimitService.LimitModeChanged += onLimitChanged;

        PreviewKeyDown += OnSettingsPreviewKeyDown;

        Loaded += (_, _) =>
        {
            ApplyThemeToSettingsWindow();
            RefreshBatteryLimitControls();
            PlayDropletEntranceAnimation();

            // Defer pill positioning to Loaded priority so visual tree is measured
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (NavGeneralBtn.IsChecked == true) AnimateNavPillTo(NavGeneralBtn);

                foreach (var g in _segmentedGroups)
                {
                    UpdateSegmentedPill(g, animate: false);
                }
            });

            // Defer telemetry query so the UI thread stays 100% free during the opening entrance animation
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                RefreshSystemControlCenterCard();
                _liveTelemetryTimer.Start();
            });
        };

        Closed += (_, _) =>
        {
            _liveTelemetryTimer.Stop();
            _settings.SettingsChanged -= OnSettingsChangedHandler;
            _batteryLimitService.LimitModeChanged -= onLimitChanged;
        };

        LoadSettingsIntoControls();
        ApplyThemeToSettingsWindow();
        RefreshUpdateCard(_updateService.LastResult);
        RefreshBluetoothCard();
        RefreshWaterCard();
        RefreshSystemControlCenterCard();
        RefreshBatteryLimitControls();
    }

    public void SelectCategory(int index)
    {
        RadioButton? target = index switch
        {
            0 => NavGeneralBtn,
            1 => NavDisplayBtn,
            2 => NavAppearanceBtn,
            3 => NavMusicBtn,
            4 => NavTodoBtn,
            5 => NavCalendarBtn,
            6 => NavPomodoroBtn,
            7 => NavWaterBtn,
            8 => NavShelfBtn,
            9 => NavHudBtn,
            _ => NavGeneralBtn
        };
        if (target != null)
        {
            target.IsChecked = true;
            AnimateNavPillTo(target);
        }
    }

    private void LoadSettingsIntoControls()
    {
        _isLoadingUi = true;
        try
        {
            // Page 0: General
            if (_settings.AppLanguage == "en")
            {
                LangEnBtn.IsChecked = true;
            }
            else
            {
                LangIdBtn.IsChecked = true;
            }

            ChkStartWithWindows.IsChecked = _settings.StartWithWindows;
            ChkMinimalNotch.IsChecked = _settings.MinimalNotchEnabled;
            ChkAutoTuck.IsChecked = _settings.AutoTuckEnabled;
            ChkScreenshotMode.IsChecked = _settings.ScreenshotAutoTuckEnabled;

            RebuildTabCustomizationRows();

            switch (_settings.NotchSizePercent)
            {
                case 100: Size100Btn.IsChecked = true; break;
                case 115: Size115Btn.IsChecked = true; break;
                case 130: Size130Btn.IsChecked = true; break;
                case 150: Size150Btn.IsChecked = true; break;
                default: SizeAutoBtn.IsChecked = true; break;
            }

            switch (_settings.IdleCycleSeconds)
            {
                case 5: Tuck5sBtn.IsChecked = true; break;
                case 15: Tuck15sBtn.IsChecked = true; break;
                case 30: Tuck30sBtn.IsChecked = true; break;
                default: Tuck10sBtn.IsChecked = true; break;
            }

            // Page 1: Display
            ChkAutoHideFullScreen.IsChecked = _settings.AutoHideFullScreen;
            ChkExcludeFromCapture.IsChecked = _settings.ExcludeFromScreenCapture;
            switch (_settings.TargetMonitorMode)
            {
                case "Monitor2": Monitor2Btn.IsChecked = true; break;
                case "Monitor3": Monitor3Btn.IsChecked = true; break;
                case "FollowCursor": MonitorCursorBtn.IsChecked = true; break;
                default: MonitorPrimaryBtn.IsChecked = true; break;
            }
            switch (_settings.TopOffsetPx)
            {
                case 2: Offset2Btn.IsChecked = true; break;
                case 4: Offset4Btn.IsChecked = true; break;
                case 8: Offset8Btn.IsChecked = true; break;
                case 12: Offset12Btn.IsChecked = true; break;
                default: Offset0Btn.IsChecked = true; break;
            }

            // Page 2: Appearance
            ChkShowContourRim.IsChecked = _settings.ShowContourRim;

            if (_settings.IslandPlacementStyle == "PunchHole")
                ModePunchHoleBtn.IsChecked = true;
            else
                ModeNotchBtn.IsChecked = true;

            switch (_settings.IslandSurfaceTheme)
            {
                case "LiquidGlass": SurfLiquidGlassBtn.IsChecked = true; break;
                case "Monochrome": SurfMonochromeBtn.IsChecked = true; break;
                case "MidnightCarbon": SurfCarbonBtn.IsChecked = true; break;
                case "FrostedGraphite": SurfGraphiteBtn.IsChecked = true; break;
                case "CyberMatrix": SurfMatrixBtn.IsChecked = true; break;
                case "RoyalAmethyst": SurfAmethystBtn.IsChecked = true; break;
                case "CrimsonObsidian": SurfCrimsonBtn.IsChecked = true; break;
                case "AuroraOcean": SurfAuroraBtn.IsChecked = true; break;
                default: SurfOledBtn.IsChecked = true; break;
            }

            switch (_settings.NotchCornerStyle)
            {
                case "UltraPill": CornerUltraPillBtn.IsChecked = true; break;
                case "Sharp": CornerSharpBtn.IsChecked = true; break;
                default: CornerSquircleBtn.IsChecked = true; break;
            }

            if (_settings.NotchBackgroundOpacity <= 0.89) Opacity86Btn.IsChecked = true;
            else if (_settings.NotchBackgroundOpacity <= 0.96) Opacity94Btn.IsChecked = true;
            else Opacity100Btn.IsChecked = true;

            switch (_settings.AccentTheme)
            {
                case "Monochrome": ThemeMonochromeBtn.IsChecked = true; break;
                case "Cyan": ThemeCyanBtn.IsChecked = true; break;
                case "Green": ThemeGreenBtn.IsChecked = true; break;
                case "Purple": ThemePurpleBtn.IsChecked = true; break;
                case "Orange": ThemeOrangeBtn.IsChecked = true; break;
                case "Rose": ThemeRoseBtn.IsChecked = true; break;
                case "Gold": ThemeGoldBtn.IsChecked = true; break;
                case "White": ThemeWhiteBtn.IsChecked = true; break;
                default: ThemeAutoBtn.IsChecked = true; break;
            }

            switch (_settings.RimGlowStyle)
            {
                case "PrismGlass": RimPrismBtn.IsChecked = true; break;
                case "AccentNeon": RimNeonBtn.IsChecked = true; break;
                case "Hidden": RimHiddenBtn.IsChecked = true; break;
                default: RimSubtleBtn.IsChecked = true; break;
            }

            if (_settings.GlowIntensity <= 0.05) GlowOffBtn.IsChecked = true;
            else if (_settings.GlowIntensity <= 0.65) GlowLowBtn.IsChecked = true;
            else if (_settings.GlowIntensity >= 1.3) GlowHighBtn.IsChecked = true;
            else GlowNormBtn.IsChecked = true;

            // Page 3: Music and lyrics
            ChkLyricsEnabled.IsChecked = _settings.LyricsEnabled;
            ChkSlowLyricPan.IsChecked = _settings.SlowLyricPanEnabled;
            ChkTrackChangeToast.IsChecked = _settings.MediaTrackChangeToastEnabled;
            ChkAudioVisualizer.IsChecked = _settings.AudioVisualizerEnabled;
            ChkAppVolumeMixer.IsChecked = _settings.AppVolumeMixerEnabled;

            // Page 4: To-do
            ChkShowTodoBadge.IsChecked = _settings.ShowTodoBadgeOnIdle;

            // Page 5: Calendar
            ChkShowDateOnIdle.IsChecked = _settings.ShowDateOnIdle;
            ChkUse24HourClock.IsChecked = _settings.Use24HourClock;
            ChkShowSeconds.IsChecked = _settings.ShowSecondsOnClock;

            // Page 6: Pomodoro
            ChkShowPomodoroOnIdle.IsChecked = _settings.ShowPomodoroOnIdle;
            switch (_settings.DefaultFocusMinutes)
            {
                case 15: Focus15Btn.IsChecked = true; break;
                case 45: Focus45Btn.IsChecked = true; break;
                case 60: Focus60Btn.IsChecked = true; break;
                default: Focus25Btn.IsChecked = true; break;
            }

            switch (_settings.DefaultBreakMinutes)
            {
                case 10: Break10Btn.IsChecked = true; break;
                case 15: Break15Btn.IsChecked = true; break;
                default: Break5Btn.IsChecked = true; break;
            }

            // Page 7: Water
            double waterTarget = _settings.WaterDailyTargetLiters;
            if (Math.Abs(waterTarget - 1.0) < 0.1) Water10Btn.IsChecked = true;
            else if (Math.Abs(waterTarget - 2.0) < 0.1) Water20Btn.IsChecked = true;
            else if (Math.Abs(waterTarget - 2.5) < 0.1) Water25Btn.IsChecked = true;
            else if (Math.Abs(waterTarget - 3.0) < 0.1) Water30Btn.IsChecked = true;
            else Water15Btn.IsChecked = true;

            // Page 8: Shelf
            ChkAutoOpenShelf.IsChecked = _settings.AutoOpenShelfOnDrag;

            // Page 9: HUD & popups
            ChkVolumeBrightnessHud.IsChecked = _settings.VolumeBrightnessHudEnabled;
            ChkSuppressWindowsNativeOsd.IsChecked = _settings.SuppressWindowsNativeOsd;
            ChkBatteryToast.IsChecked = _settings.BatteryToastEnabled;
            ChkBluetoothToast.IsChecked = _settings.BluetoothToastEnabled;
            ChkSystemNotifToast.IsChecked = _settings.SystemNotificationToastEnabled;
            ChkSpotlightHotkey.IsChecked = _settings.SpotlightHotkeyEnabled;
            ChkBattery80Alert.IsChecked = _settings.Battery80PercentAlertEnabled;
            ChkAutoBatteryEco.IsChecked = _settings.AutoBatteryEcoMode;

            double toastDur = _settings.ToastDurationSeconds;
            if (Math.Abs(toastDur - 2.0) < 0.2) Toast20Btn.IsChecked = true;
            else if (Math.Abs(toastDur - 4.0) < 0.2) Toast40Btn.IsChecked = true;
            else if (Math.Abs(toastDur - 5.0) < 0.2) Toast50Btn.IsChecked = true;
            else Toast28Btn.IsChecked = true;

            // Battery Limit & Smart Charge
            RefreshBatteryLimitControls();

            ApplyLocalization();
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    private void OnSleepButtonClicked(object sender, RoutedEventArgs e)
    {
        SystemPowerService.Sleep();
    }

    private void OnHibernateButtonClicked(object sender, RoutedEventArgs e)
    {
        SystemPowerService.Hibernate();
    }

    private void RefreshBatteryLimitControls()
    {
        // Replaced by System Power Control (Sleep & Hibernate)
    }

    private void OnLanguageClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        _settings.AppLanguage = tagStr;
        LocalizationService.Instance.SetLanguage(tagStr);
        var group = _segmentedGroups.FirstOrDefault(g => g.HostGrid == LanguageHostGrid);
        if (group != null) UpdateSegmentedPill(group, animate: !_isLoadingUi);
        ApplyLocalization();
    }

    public void ApplyLocalization()
    {
        try
        {
            var loc = LocalizationService.Instance;
            Title = loc.Get("Settings_Title", "Pengaturan — Windows Dynamic Island");

            if (NavText0 != null) NavText0.Text = loc.Get("Nav_General");
            if (NavText1 != null) NavText1.Text = loc.Get("Nav_Display");
            if (NavText2 != null) NavText2.Text = loc.Get("Nav_Appearance");
            if (NavText3 != null) NavText3.Text = loc.Get("Nav_Music");
            if (NavText4 != null) NavText4.Text = loc.Get("Nav_Todo");
            if (NavText5 != null) NavText5.Text = loc.Get("Nav_Calendar");
            if (NavText6 != null) NavText6.Text = loc.Get("Nav_Pomodoro");
            if (NavText7 != null) NavText7.Text = loc.Get("Nav_Water");
            if (NavText8 != null) NavText8.Text = loc.Get("Nav_Shelf");
            if (NavText9 != null) NavText9.Text = loc.Get("Nav_Hud");

            if (SettingsDoneBtnText != null) SettingsDoneBtnText.Text = loc.Get("Settings_DoneBtn", "Done");
            if (SettingsExitBtnText != null) SettingsExitBtnText.Text = loc.Get("Status_Exit");
            if (SettingsCheckUpdateBtnText != null) SettingsCheckUpdateBtnText.Text = loc.Get("Settings_CheckUpdateBtn", "Check Update");
            if (_updateService?.LastResult != null) RefreshUpdateCard(_updateService.LastResult);

            if (SettingsLangHeader != null) SettingsLangHeader.Text = loc.Get("Settings_HeaderLangSection");
            if (SettingsLangTitle != null) SettingsLangTitle.Text = loc.Get("Settings_Language");
            if (SettingsLangSub != null) SettingsLangSub.Text = loc.Get("Settings_LanguageSub");

            RefreshSystemControlCenterCard();
            RefreshBluetoothCard();
            RefreshWaterCard();
            RebuildTabCustomizationRows();

            int currentCategory = 0;
            if (NavDisplayBtn?.IsChecked == true) currentCategory = 1;
            else if (NavAppearanceBtn?.IsChecked == true) currentCategory = 2;
            else if (NavMusicBtn?.IsChecked == true) currentCategory = 3;
            else if (NavTodoBtn?.IsChecked == true) currentCategory = 4;
            else if (NavCalendarBtn?.IsChecked == true) currentCategory = 5;
            else if (NavPomodoroBtn?.IsChecked == true) currentCategory = 6;
            else if (NavWaterBtn?.IsChecked == true) currentCategory = 7;
            else if (NavShelfBtn?.IsChecked == true) currentCategory = 8;
            else if (NavHudBtn?.IsChecked == true) currentCategory = 9;

            if (PageHeaderTitleText != null)
            {
                PageHeaderTitleText.Text = currentCategory switch
                {
                    1 => loc.Get("Nav_Display"),
                    2 => loc.Get("Nav_Appearance"),
                    3 => loc.Get("Nav_Music"),
                    4 => loc.Get("Nav_Todo"),
                    5 => loc.Get("Nav_Calendar"),
                    6 => loc.Get("Nav_Pomodoro"),
                    7 => loc.Get("Nav_Water"),
                    8 => loc.Get("Nav_Shelf"),
                    9 => loc.Get("Nav_Hud"),
                    _ => loc.Get("Nav_General")
                };
            }
        }
        catch { }
    }

    private void OnNavCategoryChecked(object sender, RoutedEventArgs e)
    {
        if (PageGeneral == null || sender is not RadioButton rb || rb.Tag is not string tagStr)
            return;

        if (!int.TryParse(tagStr, out int idx))
            return;

        PageGeneral.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageDisplay.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageAppearance.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageMusic.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageTodo.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
        PageCalendar.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;
        PagePomodoro.Visibility = idx == 6 ? Visibility.Visible : Visibility.Collapsed;
        PageWater.Visibility = idx == 7 ? Visibility.Visible : Visibility.Collapsed;
        PageShelf.Visibility = idx == 8 ? Visibility.Visible : Visibility.Collapsed;
        PageHud.Visibility = idx == 9 ? Visibility.Visible : Visibility.Collapsed;

        var loc = LocalizationService.Instance;
        PageHeaderTitleText.Text = idx switch
        {
            1 => loc.Get("Nav_Display"),
            2 => loc.Get("Nav_Appearance"),
            3 => loc.Get("Nav_Music"),
            4 => loc.Get("Nav_Todo"),
            5 => loc.Get("Nav_Calendar"),
            6 => loc.Get("Nav_Pomodoro"),
            7 => loc.Get("Nav_Water"),
            8 => loc.Get("Nav_Shelf"),
            9 => loc.Get("Nav_Hud"),
            _ => loc.Get("Nav_General")
        };

        if (idx == 7) RefreshWaterCard();
        if (idx == 9) RefreshBluetoothCard();

        AnimateNavPillTo(rb);
        AnimatePageContentTransition();

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            foreach (var g in _segmentedGroups)
            {
                UpdateSegmentedPill(g, animate: false);
            }
        });
    }

    private void AnimatePageContentTransition()
    {
        try
        {
            var slide = new DoubleAnimation
            {
                From = 14.0,
                To = 0.0,
                Duration = TimeSpan.FromMilliseconds(240),
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            };
            var fade = new DoubleAnimation
            {
                From = 0.25,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(200),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            SettingsPageTranslate.BeginAnimation(TranslateTransform.YProperty, slide);
            SettingsPagesHostGrid.BeginAnimation(UIElement.OpacityProperty, fade);
        }
        catch { }
    }

    private void OnSettingToggleClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;

        _settings.StartWithWindows = ChkStartWithWindows.IsChecked == true;
        _settings.MinimalNotchEnabled = ChkMinimalNotch.IsChecked == true;
        _settings.AutoTuckEnabled = ChkAutoTuck.IsChecked == true;
        _settings.ScreenshotAutoTuckEnabled = ChkScreenshotMode.IsChecked == true;
        _settings.AutoHideFullScreen = ChkAutoHideFullScreen.IsChecked == true;
        _settings.ExcludeFromScreenCapture = ChkExcludeFromCapture.IsChecked == true;
        _settings.ShowContourRim = ChkShowContourRim.IsChecked == true;
        _settings.LyricsEnabled = ChkLyricsEnabled.IsChecked == true;
        _settings.SlowLyricPanEnabled = ChkSlowLyricPan.IsChecked == true;
        _settings.MediaTrackChangeToastEnabled = ChkTrackChangeToast.IsChecked == true;
        _settings.AudioVisualizerEnabled = ChkAudioVisualizer.IsChecked == true;
        _settings.AppVolumeMixerEnabled = ChkAppVolumeMixer.IsChecked == true;
        _settings.ShowTodoBadgeOnIdle = ChkShowTodoBadge.IsChecked == true;
        _settings.ShowDateOnIdle = ChkShowDateOnIdle.IsChecked == true;
        _settings.Use24HourClock = ChkUse24HourClock.IsChecked == true;
        _settings.ShowSecondsOnClock = ChkShowSeconds.IsChecked == true;
        _settings.ShowPomodoroOnIdle = ChkShowPomodoroOnIdle.IsChecked == true;
        _settings.AutoOpenShelfOnDrag = ChkAutoOpenShelf.IsChecked == true;
        _settings.VolumeBrightnessHudEnabled = ChkVolumeBrightnessHud.IsChecked == true;
        _settings.SuppressWindowsNativeOsd = ChkSuppressWindowsNativeOsd.IsChecked == true;
        _settings.BatteryToastEnabled = ChkBatteryToast.IsChecked == true;
        _settings.BluetoothToastEnabled = ChkBluetoothToast.IsChecked == true;
        _settings.SystemNotificationToastEnabled = ChkSystemNotifToast.IsChecked == true;
        _settings.SpotlightHotkeyEnabled = ChkSpotlightHotkey.IsChecked == true;
        _settings.Battery80PercentAlertEnabled = ChkBattery80Alert.IsChecked == true;
        _settings.AutoBatteryEcoMode = ChkAutoBatteryEco.IsChecked == true;
        UpdateLiveThemePreview();
    }

    private Point _tabDragStartPoint;

    private void RebuildTabCustomizationRows()
    {
        if (TabCustomizationStack == null) return;
        TabCustomizationStack.Children.Clear();

        var loc = LocalizationService.Instance;
        var order = _settings.GetNormalizedTabOrder();

        for (int i = 0; i < order.Count; i++)
        {
            string tabKey = order[i];
            if (i > 0)
            {
                TabCustomizationStack.Children.Add(new Border
                {
                    Height = 1,
                    Background = BrushCache.Get(Color.FromArgb(20, 255, 255, 255)),
                    Margin = new Thickness(0, 9, 0, 9)
                });
            }

            var (titleKey, subKey) = tabKey switch
            {
                "MediaLyrics" => ("Settings_TabMusic", "Settings_TabMusicSub"),
                "TodoAndWater" => ("Settings_TabTodo", "Settings_TabTodoSub"),
                "Pomodoro" => ("Settings_TabFocus", "Settings_TabFocusSub"),
                "QuickNotes" => ("Settings_TabNotes", "Settings_TabNotesSub"),
                "CalendarSchedule" => ("Settings_TabCalendar", "Settings_TabCalendarSub"),
                "Weather" => ("Settings_TabWeather", "Settings_TabWeatherSub"),
                "NotificationHistory" => ("Settings_TabNotifications", "Settings_TabNotificationsSub"),
                "AppShortcuts" => ("Settings_TabShortcuts", "Settings_TabShortcutsSub"),
                "PerformanceMonitor" => ("Settings_TabPerf", "Settings_TabPerfSub"),
                "FileShelf" => ("Settings_TabShelf", "Settings_TabShelfSub"),
                _ => ("Settings_TabWifi", "Settings_TabWifiSub")
            };

            bool isChecked = tabKey switch
            {
                "MediaLyrics" => _settings.ShowTabMedia,
                "TodoAndWater" => _settings.ShowTabTodo,
                "Pomodoro" => _settings.ShowTabPomodoro,
                "QuickNotes" => _settings.ShowTabNotes,
                "CalendarSchedule" => _settings.ShowTabCalendar,
                "Weather" => _settings.ShowTabWeather,
                "NotificationHistory" => _settings.ShowTabNotifications,
                "AppShortcuts" => _settings.ShowTabShortcuts,
                "PerformanceMonitor" => _settings.ShowTabPerformance,
                "FileShelf" => _settings.ShowTabShelf,
                _ => _settings.ShowTabWifi
            };

            var rowBorder = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(4, 2, 4, 2),
                AllowDrop = true,
                Tag = tabKey,
                Cursor = Cursors.SizeAll
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Drag handle + Up/Down micro arrows
            var moveStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            var upBtn = new Button
            {
                Style = TryFindResource("IslandIconButtonStyle") as Style,
                Padding = new Thickness(4, 3, 4, 3),
                Margin = new Thickness(0, 0, 2, 0),
                IsEnabled = i > 0,
                Opacity = i > 0 ? 0.9 : 0.3,
                Content = new System.Windows.Shapes.Path
                {
                    Data = TryFindResource("GeomChevronUp") as Geometry,
                    Width = 8,
                    Height = 8,
                    Stretch = Stretch.Uniform,
                    Fill = BrushCache.Get(Color.FromRgb(148, 163, 184))
                }
            };
            string keyCapture = tabKey;
            upBtn.Click += (_, _) => MoveTabInOrder(keyCapture, -1);

            var downBtn = new Button
            {
                Style = TryFindResource("IslandIconButtonStyle") as Style,
                Padding = new Thickness(4, 3, 4, 3),
                IsEnabled = i < order.Count - 1,
                Opacity = i < order.Count - 1 ? 0.9 : 0.3,
                Content = new System.Windows.Shapes.Path
                {
                    Data = TryFindResource("GeomChevronUp") as Geometry,
                    Width = 8,
                    Height = 8,
                    Stretch = Stretch.Uniform,
                    Fill = BrushCache.Get(Color.FromRgb(148, 163, 184)),
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = new RotateTransform(180)
                }
            };
            downBtn.Click += (_, _) => MoveTabInOrder(keyCapture, 1);

            moveStack.Children.Add(upBtn);
            moveStack.Children.Add(downBtn);
            Grid.SetColumn(moveStack, 0);
            grid.Children.Add(moveStack);

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            labelStack.Children.Add(new TextBlock
            {
                Text = loc.Get(titleKey),
                Foreground = BrushCache.Get(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold
            });
            labelStack.Children.Add(new TextBlock
            {
                Text = loc.Get(subKey),
                Foreground = BrushCache.Get(Color.FromRgb(0x94, 0xA3, 0xB8)),
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 0)
            });
            Grid.SetColumn(labelStack, 1);
            grid.Children.Add(labelStack);

            var toggle = new CheckBox
            {
                Style = TryFindResource("AppleToggleSwitchStyle") as Style,
                VerticalAlignment = VerticalAlignment.Center,
                IsChecked = isChecked
            };
            toggle.Click += (_, _) =>
            {
                bool next = toggle.IsChecked == true;
                switch (keyCapture)
                {
                    case "MediaLyrics": _settings.ShowTabMedia = next; toggle.IsChecked = _settings.ShowTabMedia; break;
                    case "TodoAndWater": _settings.ShowTabTodo = next; toggle.IsChecked = _settings.ShowTabTodo; break;
                    case "Pomodoro": _settings.ShowTabPomodoro = next; toggle.IsChecked = _settings.ShowTabPomodoro; break;
                    case "QuickNotes": _settings.ShowTabNotes = next; toggle.IsChecked = _settings.ShowTabNotes; break;
                    case "CalendarSchedule": _settings.ShowTabCalendar = next; toggle.IsChecked = _settings.ShowTabCalendar; break;
                    case "Weather": _settings.ShowTabWeather = next; toggle.IsChecked = _settings.ShowTabWeather; break;
                    case "NotificationHistory": _settings.ShowTabNotifications = next; toggle.IsChecked = _settings.ShowTabNotifications; break;
                    case "AppShortcuts": _settings.ShowTabShortcuts = next; toggle.IsChecked = _settings.ShowTabShortcuts; break;
                    case "PerformanceMonitor": _settings.ShowTabPerformance = next; toggle.IsChecked = _settings.ShowTabPerformance; break;
                    case "FileShelf": _settings.ShowTabShelf = next; toggle.IsChecked = _settings.ShowTabShelf; break;
                    case "Wifi": _settings.ShowTabWifi = next; toggle.IsChecked = _settings.ShowTabWifi; break;
                }
            };
            Grid.SetColumn(toggle, 3);
            grid.Children.Add(toggle);

            rowBorder.Child = grid;

            rowBorder.PreviewMouseLeftButtonDown += (_, e) => _tabDragStartPoint = e.GetPosition(rowBorder);
            rowBorder.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                if (e.OriginalSource is DependencyObject dep && FindParentButtonOrCheckBox(dep)) return;
                Point pos = e.GetPosition(rowBorder);
                if (Math.Abs(pos.X - _tabDragStartPoint.X) > 6 || Math.Abs(pos.Y - _tabDragStartPoint.Y) > 6)
                {
                    DragDrop.DoDragDrop(rowBorder, new DataObject("DynamicIslandTabKey", keyCapture), DragDropEffects.Move);
                }
            };
            rowBorder.DragOver += (_, e) =>
            {
                if (e.Data.GetDataPresent("DynamicIslandTabKey"))
                {
                    e.Effects = DragDropEffects.Move;
                    rowBorder.Background = BrushCache.Get(Color.FromArgb(24, 56, 189, 248));
                    e.Handled = true;
                }
            };
            rowBorder.DragLeave += (_, _) => rowBorder.Background = Brushes.Transparent;
            rowBorder.Drop += (_, e) =>
            {
                rowBorder.Background = Brushes.Transparent;
                if (e.Data.GetDataPresent("DynamicIslandTabKey") &&
                    e.Data.GetData("DynamicIslandTabKey") is string sourceKey &&
                    sourceKey != keyCapture)
                {
                    var nextOrder = _settings.GetNormalizedTabOrder();
                    int srcIdx = nextOrder.IndexOf(sourceKey);
                    int dstIdx = nextOrder.IndexOf(keyCapture);
                    if (srcIdx >= 0 && dstIdx >= 0)
                    {
                        nextOrder.RemoveAt(srcIdx);
                        nextOrder.Insert(dstIdx, sourceKey);
                        _settings.SetDashboardTabOrder(nextOrder);
                        RebuildTabCustomizationRows();
                    }
                }
            };

            TabCustomizationStack.Children.Add(rowBorder);
        }
    }

    private static bool FindParentButtonOrCheckBox(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is Button or CheckBox) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    private void MoveTabInOrder(string tabKey, int delta)
    {
        var order = _settings.GetNormalizedTabOrder();
        int idx = order.IndexOf(tabKey);
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= order.Count) return;

        order.RemoveAt(idx);
        order.Insert(target, tabKey);
        _settings.SetDashboardTabOrder(order);
        RebuildTabCustomizationRows();
    }

    private bool IsMonochromeTheme =>
        _settings.IslandSurfaceTheme == "Monochrome" ||
        _settings.AccentTheme == "Monochrome";

    public void RefreshSystemControlCenterCard()
    {
        try
        {
            bool mono = IsMonochromeTheme;
            int vol = _audioService.GetMasterVolumePercent();
            bool soundMuted = _audioService.IsMuted();
            bool micMuted = _audioService.IsMicrophoneMuted();
            bool isHeadphones = _audioService.IsHeadphoneOrTws;
            int brt = _brightnessService.GetBrightnessPercent();

            SettingsVolPercentText.Text = soundMuted ? "MUTED" : $"{vol}%";
            Color volColor = mono
                ? (soundMuted ? Color.FromRgb(113, 113, 122) : Color.FromRgb(228, 228, 231))
                : soundMuted
                    ? Color.FromRgb(248, 113, 113)
                    : isHeadphones
                        ? Color.FromRgb(192, 132, 252)
                        : Color.FromRgb(56, 189, 248);
            var volBrush = BrushCache.Get(volColor);
            SettingsVolPercentText.Foreground = volBrush;
            SettingsVolIconPath.Fill = volBrush;
            SettingsVolIconPath.Data = soundMuted
                ? (TryFindResource("GeomSpeakerMuted") as Geometry ?? Geometry.Empty)
                : isHeadphones
                    ? (TryFindResource("GeomHeadphones") as Geometry ?? Geometry.Empty)
                    : (TryFindResource("GeomSpeakerOn") as Geometry ?? Geometry.Empty);

            SettingsVolLabelText.Text = soundMuted
                ? "AUDIO MUTED"
                : _audioService.ActiveOutputDeviceName.ToUpperInvariant();

            double volTrackW = SettingsVolTrackBorder.ActualWidth > 10 ? SettingsVolTrackBorder.ActualWidth : 195.0;
            if (!_isDraggingVol)
            {
                SettingsVolFillBorder.Width = volTrackW * (soundMuted ? 0.0 : Math.Clamp(vol / 100.0, 0.0, 1.0));
            }
            SettingsVolFillBorder.Background = volBrush;

            var brtBrush = BrushCache.Get(mono ? Color.FromRgb(228, 228, 231) : Color.FromRgb(251, 191, 36));
            SettingsBrtIconPath.Fill = brtBrush;
            SettingsBrtPercentText.Text = $"{brt}%";
            SettingsBrtPercentText.Foreground = brtBrush;
            double brtTrackW = SettingsBrtTrackBorder.ActualWidth > 10 ? SettingsBrtTrackBorder.ActualWidth : 195.0;
            if (!_isDraggingBrt)
            {
                SettingsBrtFillBorder.Width = brtTrackW * Math.Clamp(brt / 100.0, 0.0, 1.0);
            }
            SettingsBrtFillBorder.Background = brtBrush;

            var hw = _hardwareService.Current;
            var loc = LocalizationService.Instance;
            SettingsSysBoltIcon.Fill = BrushCache.Get(
                mono
                    ? Color.FromRgb(228, 228, 231)
                    : (hw.IsCharging || hw.BatteryPercent > 65
                        ? Color.FromRgb(34, 197, 94)
                        : hw.BatteryPercent <= 20
                            ? Color.FromRgb(239, 68, 68)
                            : Color.FromRgb(249, 115, 22)));
            SettingsSysBatteryText.Text = hw.IsCharging
                ? $"{loc.Get("Status_Charging")} • {hw.BatteryPercent}%"
                : $"{loc.Get("Status_Battery")} • {hw.BatteryPercent}%";
            if (!hw.IsNetworkConnected)
            {
                SettingsSysNetworkText.Text = loc.Get("Status_Disconnected");
            }
            else
            {
                string netName = hw.NetworkName ?? loc.Get("Status_Connected");
                SettingsSysNetworkText.Text = netName.StartsWith("Wi-Fi", StringComparison.OrdinalIgnoreCase) ||
                                              netName.StartsWith("Ethernet", StringComparison.OrdinalIgnoreCase)
                    ? netName
                    : $"Wi-Fi: {netName}";
            }

            if (hw.IsCameraInUse || hw.IsMicrophoneInUse)
            {
                string active = hw.IsCameraInUse && hw.IsMicrophoneInUse
                    ? (loc.IsEnglish ? "Camera & Mic Active!" : "Kamera & Mic Sedang Aktif!")
                    : hw.IsCameraInUse
                        ? loc.Get("Toast_CamInUse")
                        : loc.Get("Toast_MicInUse");
                SettingsSysPrivacyText.Text = active;
                var warnBrush = BrushCache.Get(mono ? Color.FromRgb(250, 250, 250) : Color.FromRgb(251, 191, 36));
                SettingsSysPrivacyText.Foreground = warnBrush;
                SettingsSysPrivacyIcon.Fill = warnBrush;
            }
            else
            {
                SettingsSysPrivacyText.Text = loc.Get("Status_MicSafe");
                var safeBrush = BrushCache.Get(mono ? Color.FromRgb(212, 212, 216) : Color.FromRgb(34, 197, 94));
                SettingsSysPrivacyText.Foreground = safeBrush;
                SettingsSysPrivacyIcon.Fill = safeBrush;
            }

            SettingsSysMemoryText.Text = $"RAM: {hw.AppMemoryMb:F1} MB • CPU {hw.CpuUsagePercent}%";

            // Quick Action Buttons (Icon-only with dynamic glowing glass tint)
            SettingsMuteBtnIcon.Data = soundMuted
                ? (TryFindResource("GeomSpeakerMuted") as Geometry ?? Geometry.Empty)
                : (TryFindResource("GeomSpeakerOn") as Geometry ?? Geometry.Empty);
            var soundBtnBrush = BrushCache.Get(
                mono
                    ? (soundMuted ? Color.FromRgb(113, 113, 122) : Color.FromRgb(228, 228, 231))
                    : (soundMuted ? Color.FromRgb(248, 113, 113) : Color.FromRgb(56, 189, 248)));
            SettingsMuteBtnIcon.Fill = soundBtnBrush;
            SettingsMuteBtn.ToolTip = soundMuted
                ? (loc.IsEnglish ? "Sound: Muted (Click to Unmute)" : "Sound: Muted (Klik untuk Nyalakan)")
                : (loc.IsEnglish ? "Sound: ON (Click to Mute)" : "Sound: ON (Klik untuk Mute)");
            SettingsMuteBtnBg.Background = BrushCache.Get(
                soundMuted ? Color.FromArgb(0x28, 0xF8, 0x71, 0x71) : Color.FromArgb(0x20, 0x38, 0xBD, 0xF8));
            SettingsMuteBtnBg.BorderBrush = BrushCache.Get(
                soundMuted ? Color.FromArgb(0x45, 0xF8, 0x71, 0x71) : Color.FromArgb(0x35, 0x38, 0xBD, 0xF8));

            SettingsMicBtnIcon.Data = micMuted
                ? (TryFindResource("GeomMicMuted") as Geometry ?? Geometry.Empty)
                : (TryFindResource("GeomMicOn") as Geometry ?? Geometry.Empty);
            var micBtnBrush = BrushCache.Get(
                mono
                    ? (micMuted ? Color.FromRgb(113, 113, 122) : Color.FromRgb(228, 228, 231))
                    : (micMuted ? Color.FromRgb(248, 113, 113) : Color.FromRgb(34, 197, 94)));
            SettingsMicBtnIcon.Fill = micBtnBrush;
            SettingsMicBtn.ToolTip = micMuted
                ? (loc.IsEnglish ? "Microphone: Muted (Click to Unmute)" : "Mikrofon: Muted (Klik untuk Nyalakan)")
                : (loc.IsEnglish ? "Microphone: ON (Click to Mute)" : "Mikrofon: ON (Klik untuk Mute)");
            SettingsMicBtnBg.Background = BrushCache.Get(
                micMuted ? Color.FromArgb(0x28, 0xF8, 0x71, 0x71) : Color.FromArgb(0x20, 0x22, 0xC5, 0x5E));
            SettingsMicBtnBg.BorderBrush = BrushCache.Get(
                micMuted ? Color.FromArgb(0x45, 0xF8, 0x71, 0x71) : Color.FromArgb(0x35, 0x22, 0xC5, 0x5E));

            bool btOn = hw.IsBluetoothRadioOn;
            bool btConnected = !string.IsNullOrWhiteSpace(hw.ConnectedBluetoothName);
            Color btColor = mono
                ? (!btOn ? Color.FromRgb(113, 113, 122) : Color.FromRgb(228, 228, 231))
                : !btOn
                    ? Color.FromRgb(148, 163, 184)
                    : btConnected
                        ? Color.FromRgb(34, 197, 94)
                        : Color.FromRgb(56, 189, 248);
            var btBrush = BrushCache.Get(btColor);
            SettingsBtBtnIcon.Data = btOn
                ? (TryFindResource("GeomBluetooth") as Geometry ?? Geometry.Empty)
                : (TryFindResource("GeomBluetoothOff") as Geometry ?? Geometry.Empty);
            SettingsBtBtnIcon.Fill = btBrush;
            SettingsBtBtn.ToolTip = !btOn
                ? (loc.IsEnglish ? "Bluetooth: OFF (Click to Turn On)" : "Bluetooth: OFF (Klik untuk Nyalakan)")
                : (btConnected ? $"Bluetooth: {hw.ConnectedBluetoothName}" : (loc.IsEnglish ? "Bluetooth: ON (Click to Turn Off)" : "Bluetooth: ON (Klik untuk Matikan)"));
            SettingsBtBtnBg.Background = BrushCache.Get(
                !btOn
                    ? Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF)
                    : (btConnected ? Color.FromArgb(0x25, 0x22, 0xC5, 0x5E) : Color.FromArgb(0x20, 0x38, 0xBD, 0xF8)));
            SettingsBtBtnBg.BorderBrush = BrushCache.Get(
                !btOn
                    ? Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)
                    : (btConnected ? Color.FromArgb(0x35, 0x22, 0xC5, 0x5E) : Color.FromArgb(0x35, 0x38, 0xBD, 0xF8)));

            var exitBrush = BrushCache.Get(mono ? Color.FromRgb(161, 161, 170) : Color.FromRgb(248, 113, 113));
            SettingsExitBtnIcon.Fill = exitBrush;
            SettingsExitBtnText.Foreground = mono
                ? BrushCache.Get(Color.FromRgb(212, 212, 216))
                : exitBrush;
        }
        catch { }
    }

    private void OnSettingsVolumeMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingVol = true;
        SettingsVolSliderHitArea.CaptureMouse();
        ApplySettingsVolumeFromMouse(e.GetPosition(SettingsVolTrackBorder).X);
        e.Handled = true;
    }

    private void OnSettingsVolumeMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingVol) return;
        ApplySettingsVolumeFromMouse(e.GetPosition(SettingsVolTrackBorder).X);
        e.Handled = true;
    }

    private void OnSettingsVolumeMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingVol) return;
        _isDraggingVol = false;
        SettingsVolSliderHitArea.ReleaseMouseCapture();
        ApplySettingsVolumeFromMouse(e.GetPosition(SettingsVolTrackBorder).X);
        e.Handled = true;
    }

    private void ApplySettingsVolumeFromMouse(double mouseX)
    {
        double trackW = Math.Max(1.0, SettingsVolTrackBorder.ActualWidth);
        double ratio = Math.Clamp(mouseX / trackW, 0.0, 1.0);
        int pct = (int)Math.Round(ratio * 100.0);
        SettingsVolFillBorder.Width = trackW * ratio;
        _audioService.SetMasterVolumePercent(pct);
        RefreshSystemControlCenterCard();
    }

    private void OnSettingsVolumeMouseWheel(object sender, MouseWheelEventArgs e)
    {
        int step = e.Delta > 0 ? 2 : -2;
        int target = Math.Clamp(_audioService.GetMasterVolumePercent() + step, 0, 100);
        _audioService.SetMasterVolumePercent(target);
        RefreshSystemControlCenterCard();
        e.Handled = true;
    }

    private void OnSettingsBrightnessMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingBrt = true;
        SettingsBrtSliderHitArea.CaptureMouse();
        ApplySettingsBrightnessFromMouse(e.GetPosition(SettingsBrtTrackBorder).X);
        e.Handled = true;
    }

    private void OnSettingsBrightnessMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingBrt) return;
        ApplySettingsBrightnessFromMouse(e.GetPosition(SettingsBrtTrackBorder).X);
        e.Handled = true;
    }

    private void OnSettingsBrightnessMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingBrt) return;
        _isDraggingBrt = false;
        SettingsBrtSliderHitArea.ReleaseMouseCapture();
        ApplySettingsBrightnessFromMouse(e.GetPosition(SettingsBrtTrackBorder).X);
        e.Handled = true;
    }

    private void ApplySettingsBrightnessFromMouse(double mouseX)
    {
        double trackW = Math.Max(1.0, SettingsBrtTrackBorder.ActualWidth);
        double ratio = Math.Clamp(mouseX / trackW, 0.0, 1.0);
        int pct = (int)Math.Round(ratio * 100.0);
        SettingsBrtFillBorder.Width = trackW * ratio;
        _brightnessService.SetBrightnessPercent(pct);
        RefreshSystemControlCenterCard();
    }

    private void OnSettingsBrightnessMouseWheel(object sender, MouseWheelEventArgs e)
    {
        int step = e.Delta > 0 ? 2 : -2;
        int target = Math.Clamp(_brightnessService.GetBrightnessPercent() + step, 0, 100);
        _brightnessService.SetBrightnessPercent(target);
        RefreshSystemControlCenterCard();
        e.Handled = true;
    }

    private void OnSettingsToggleMuteClick(object sender, RoutedEventArgs e)
    {
        _audioService.ToggleMute();
        RefreshSystemControlCenterCard();
    }

    private void OnSettingsToggleMicClick(object sender, RoutedEventArgs e)
    {
        _audioService.ToggleMicrophoneMute();
        RefreshSystemControlCenterCard();
    }

    private async void OnSettingsToggleBluetoothClick(object sender, RoutedEventArgs e)
    {
        await _hardwareService.ToggleBluetoothRadioAsync();
        _hardwareService.RefreshFullTelemetry(emitToasts: false);
        RefreshSystemControlCenterCard();
        RefreshBluetoothCard();
    }

    private void OnSettingsBluetoothRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        HardwareTelemetryService.OpenWindowsBluetoothSettings();
    }

    private void OnSettingsTuckIslandClick(object sender, RoutedEventArgs e)
    {
        _onTuckRequested?.Invoke();
    }

    private void OnSettingsExitAppClick(object sender, RoutedEventArgs e)
    {
        Application.Current.Shutdown();
    }

    private void OnNotchSizeClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (int.TryParse(tagStr, out int sizePct))
        {
            _settings.NotchSizePercent = sizePct;
            int col = sizePct switch
            {
                100 => 1,
                115 => 2,
                130 => 3,
                150 => 4,
                _ => 0
            };
            AnimateNotchSizePill(col);
        }
    }

    private void OnTuckDelayClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (int.TryParse(tagStr, out int sec))
        {
            _settings.IdleCycleSeconds = sec;
            int col = sec switch
            {
                5 => 0,
                15 => 2,
                30 => 3,
                _ => 1
            };
            AnimateTuckDelayPill(col);
        }
    }

    private void OnResyncDisplayClicked(object sender, RoutedEventArgs e)
    {
        _onResyncDisplay?.Invoke();
    }

    private void OnTargetMonitorClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string mode) return;
        _settings.TargetMonitorMode = mode;
    }

    private void OnTopOffsetClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (int.TryParse(tagStr, out int px))
        {
            _settings.TopOffsetPx = px;
        }
    }

    private void OnPlacementStyleClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string style) return;
        _settings.IslandPlacementStyle = style;
        UpdateLiveThemePreview();
    }

    private void OnSurfaceThemeClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string surf) return;
        _settings.IslandSurfaceTheme = surf;
        ApplyThemeToSettingsWindow();
    }

    private void OnCornerStyleClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string corner) return;
        _settings.NotchCornerStyle = corner;
        UpdateLiveThemePreview();
    }

    private void OnNotchOpacityClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (double.TryParse(tagStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double op))
        {
            _settings.NotchBackgroundOpacity = op;
            UpdateLiveThemePreview();
        }
    }

    private void OnAccentThemeClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string theme) return;
        _settings.AccentTheme = theme;
        ApplyThemeToSettingsWindow();
    }

    private void OnThemePresetClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not Button btn || btn.Tag is not string preset) return;

        switch (preset)
        {
            case "LiquidGlass":
                _settings.IslandSurfaceTheme = "LiquidGlass";
                _settings.AccentTheme = "Auto";
                _settings.RimGlowStyle = "PrismGlass";
                _settings.ShowContourRim = true;
                _settings.NotchCornerStyle = "Squircle";
                _settings.NotchBackgroundOpacity = 0.94;
                _settings.GlowIntensity = 1.0;
                break;
            case "Titanium":
                _settings.IslandSurfaceTheme = "FrostedGraphite";
                _settings.AccentTheme = "Cyan";
                _settings.RimGlowStyle = "PrismGlass";
                _settings.ShowContourRim = true;
                _settings.NotchCornerStyle = "Squircle";
                _settings.NotchBackgroundOpacity = 0.94;
                _settings.GlowIntensity = 1.0;
                break;
            case "OledStealth":
                _settings.IslandSurfaceTheme = "OledBlack";
                _settings.AccentTheme = "Auto";
                _settings.RimGlowStyle = "Subtle";
                _settings.ShowContourRim = true;
                _settings.NotchCornerStyle = "Squircle";
                _settings.NotchBackgroundOpacity = 1.0;
                _settings.GlowIntensity = 0.5;
                break;
            case "CyberNeon":
                _settings.IslandSurfaceTheme = "MidnightCarbon";
                _settings.AccentTheme = "Purple";
                _settings.RimGlowStyle = "AccentNeon";
                _settings.ShowContourRim = true;
                _settings.NotchCornerStyle = "UltraPill";
                _settings.NotchBackgroundOpacity = 0.94;
                _settings.GlowIntensity = 1.5;
                break;
            case "PureMono":
                _settings.IslandSurfaceTheme = "Monochrome";
                _settings.AccentTheme = "Monochrome";
                _settings.RimGlowStyle = "Subtle";
                _settings.ShowContourRim = true;
                _settings.NotchCornerStyle = "Squircle";
                _settings.NotchBackgroundOpacity = 1.0;
                _settings.GlowIntensity = 0.5;
                break;
        }

        LoadSettingsIntoControls();
        foreach (var g in _segmentedGroups)
        {
            UpdateSegmentedPill(g, animate: true);
        }
        ApplyThemeToSettingsWindow();
    }

    private void EnsureThemeCardsIndexed()
    {
        if (_cardsIndexed || SettingsPagesHostGrid == null) return;
        _cardsIndexed = true;

        void Traverse(DependencyObject node)
        {
            foreach (object? child in LogicalTreeHelper.GetChildren(node))
            {
                if (child is Border b && b.Background is SolidColorBrush scb)
                {
                    Color c = scb.Color;
                    // #1F1F25 (31, 31, 37) = Primary Settings Card
                    if (c.A == 255 && c.R == 31 && c.G == 31 && c.B == 37)
                    {
                        _primaryCardBorders.Add(b);
                    }
                    // #141418 (20, 20, 24) or #151519 (21, 21, 25) = Recessed Sub-Card / Segmented Well
                    else if (c.A == 255 && ((c.R == 20 && c.G == 20 && c.B == 24) || (c.R == 21 && c.G == 21 && c.B == 25)))
                    {
                        _subCardBorders.Add(b);
                    }
                }

                if (child is DependencyObject depChild)
                {
                    Traverse(depChild);
                }
            }
        }

        Traverse(SettingsPagesHostGrid);
    }

    public void ApplyThemeToSettingsWindow()
    {
        try
        {
            EnsureThemeCardsIndexed();

            bool isMonochrome = IsMonochromeTheme;
            MonochromeThemeHelper.ApplyToSubtree(SettingsOuterFrame, isMonochrome);

            var (winBg, sidebarBg, cardBg, subCardBg, frameBorder) = _settings.IslandSurfaceTheme switch
            {
                "LiquidGlass" => (
                    Color.FromRgb(9, 13, 22),
                    Color.FromRgb(6, 9, 16),
                    Color.FromRgb(18, 25, 40),
                    Color.FromRgb(11, 16, 28),
                    Color.FromArgb(64, 186, 230, 253)),
                "OledBlack" => (
                    Color.FromRgb(6, 6, 8),
                    Color.FromRgb(2, 2, 4),
                    Color.FromRgb(15, 15, 19),
                    Color.FromRgb(9, 9, 12),
                    Color.FromArgb(46, 255, 255, 255)),
                "Monochrome" => (
                    Color.FromRgb(15, 15, 17),
                    Color.FromRgb(10, 10, 12),
                    Color.FromRgb(24, 24, 27),
                    Color.FromRgb(16, 16, 19),
                    Color.FromArgb(52, 228, 228, 231)),
                "MidnightCarbon" => (
                    Color.FromRgb(12, 17, 29),
                    Color.FromRgb(8, 12, 21),
                    Color.FromRgb(20, 28, 45),
                    Color.FromRgb(13, 19, 32),
                    Color.FromArgb(52, 56, 189, 248)),
                "CyberMatrix" => (
                    Color.FromRgb(7, 21, 17),
                    Color.FromRgb(4, 14, 11),
                    Color.FromRgb(13, 34, 27),
                    Color.FromRgb(8, 23, 18),
                    Color.FromArgb(52, 34, 197, 94)),
                "RoyalAmethyst" => (
                    Color.FromRgb(18, 11, 31),
                    Color.FromRgb(12, 7, 22),
                    Color.FromRgb(30, 19, 49),
                    Color.FromRgb(19, 12, 33),
                    Color.FromArgb(54, 168, 85, 247)),
                "CrimsonObsidian" => (
                    Color.FromRgb(25, 10, 15),
                    Color.FromRgb(17, 6, 10),
                    Color.FromRgb(39, 17, 25),
                    Color.FromRgb(26, 11, 16),
                    Color.FromArgb(54, 244, 63, 94)),
                "AuroraOcean" => (
                    Color.FromRgb(8, 22, 33),
                    Color.FromRgb(5, 15, 23),
                    Color.FromRgb(14, 35, 51),
                    Color.FromRgb(9, 24, 36),
                    Color.FromArgb(54, 45, 212, 191)),
                _ => ( // FrostedGraphite / Default macOS Dark
                    Color.FromRgb(22, 22, 26),
                    Color.FromRgb(17, 17, 20),
                    Color.FromRgb(31, 31, 37),
                    Color.FromRgb(20, 20, 24),
                    Color.FromArgb(38, 255, 255, 255))
            };

            if (isMonochrome)
            {
                frameBorder = Color.FromArgb(frameBorder.A, 228, 228, 231);
            }

            Color accent = _settings.AccentTheme switch
            {
                "Monochrome" => Color.FromRgb(212, 212, 216), // Zinc-300
                "Cyan" => Color.FromRgb(56, 189, 248),
                "Green" => Color.FromRgb(34, 197, 94),
                "Purple" => Color.FromRgb(168, 85, 247),
                "Orange" => Color.FromRgb(249, 115, 22),
                "Rose" => Color.FromRgb(244, 63, 94),
                "Gold" => Color.FromRgb(251, 191, 36),
                "White" => Color.FromRgb(241, 245, 249),
                _ => isMonochrome
                    ? Color.FromRgb(212, 212, 216)
                    : Color.FromRgb(34, 197, 94) // Default iOS/macOS Green switch when Auto
            };

            if (isMonochrome)
            {
                accent = Color.FromRgb(212, 212, 216);
                winBg = MonochromeThemeHelper.ToMonochromeColor(winBg);
                sidebarBg = MonochromeThemeHelper.ToMonochromeColor(sidebarBg);
                cardBg = MonochromeThemeHelper.ToMonochromeColor(cardBg);
                subCardBg = MonochromeThemeHelper.ToMonochromeColor(subCardBg);
            }

            Color winBgBottom = Color.FromRgb(
                (byte)Math.Max(0, winBg.R - 4),
                (byte)Math.Max(0, winBg.G - 4),
                (byte)Math.Max(0, winBg.B - 4));
            var winGrad = new LinearGradientBrush(winBg, winBgBottom, new Point(0.5, 0.0), new Point(0.5, 1.0));
            winGrad.Freeze();

            SettingsOuterFrame.Background = winGrad;
            SettingsOuterFrame.BorderBrush = BrushCache.Get(frameBorder);
            SettingsSidebarBorder.Background = BrushCache.Get(sidebarBg);
            SettingsContentPaneGrid.Background = winGrad;
            SettingsDividerBorder.Background = BrushCache.Get(Color.FromArgb(32, frameBorder.R, frameBorder.G, frameBorder.B));

            var primaryCardBrush = BrushCache.Get(cardBg);
            var primaryBorderBrush = BrushCache.Get(Color.FromArgb(32, frameBorder.R, frameBorder.G, frameBorder.B));
            foreach (var card in _primaryCardBorders)
            {
                card.Background = primaryCardBrush;
                card.BorderBrush = primaryBorderBrush;
            }

            var subCardBrush = BrushCache.Get(subCardBg);
            var subBorderBrush = BrushCache.Get(Color.FromArgb(28, 255, 255, 255));
            foreach (var sub in _subCardBorders)
            {
                sub.Background = subCardBrush;
                sub.BorderBrush = subBorderBrush;
            }

            bool lightAccent = isMonochrome || _settings.AccentTheme is "White" or "Monochrome" or "Gold";

            Color toggleBg = isMonochrome
                ? Color.FromRgb(212, 212, 216)
                : accent;
            Color toggleThumb = lightAccent
                ? Color.FromRgb(15, 15, 18)
                : Colors.White;

            Color segBg = isMonochrome
                ? Color.FromRgb(63, 63, 70)
                : (_settings.AccentTheme == "Auto"
                    ? Color.FromRgb(72, 72, 82)
                    : Color.FromArgb(115, accent.R, accent.G, accent.B));

            Color navBg = isMonochrome
                ? Color.FromArgb(46, 255, 255, 255)
                : (_settings.AccentTheme == "Auto"
                    ? Color.FromArgb(38, 255, 255, 255)
                    : Color.FromArgb(52, accent.R, accent.G, accent.B));

            Resources["SettingsToggleActiveBgBrush"] = BrushCache.Get(toggleBg);
            Resources["SettingsToggleActiveBorderBrush"] = BrushCache.Get(Color.FromArgb(120, toggleBg.R, toggleBg.G, toggleBg.B));
            Resources["SettingsToggleThumbBrush"] = BrushCache.Get(toggleThumb);
            Resources["SettingsSegmentActiveBgBrush"] = BrushCache.Get(segBg);
            Resources["SettingsSegmentActiveFgBrush"] = Brushes.White;
            Resources["SettingsNavActiveBgBrush"] = BrushCache.Get(navBg);

            // Top-Left macOS Traffic Lights: Graphite Monochrome vs Red/Amber
            Resources["SettingsTrafficCloseBgBrush"] = BrushCache.Get(
                isMonochrome ? Color.FromRgb(212, 212, 216) : Color.FromRgb(255, 95, 86));
            Resources["SettingsTrafficCloseHoverBrush"] = BrushCache.Get(
                isMonochrome ? Color.FromRgb(250, 250, 250) : Color.FromRgb(255, 59, 48));
            Resources["SettingsTrafficMinBgBrush"] = BrushCache.Get(
                isMonochrome ? Color.FromRgb(113, 113, 122) : Color.FromRgb(255, 189, 46));
            Resources["SettingsTrafficMinHoverBrush"] = BrushCache.Get(
                isMonochrome ? Color.FromRgb(161, 161, 170) : Color.FromRgb(245, 158, 11));

            // Sync Sidebar Squircle Badges (Monochrome vs Full-Spectrum macOS HIG)
            (Border Badge, Color DefaultColor)[] navBadges =
            [
                (NavBadge0, Color.FromRgb(100, 116, 139)),
                (NavBadge1, Color.FromRgb(139, 92, 246)),
                (NavBadge2, Color.FromRgb(71, 85, 105)),
                (NavBadge3, Color.FromRgb(244, 63, 94)),
                (NavBadge4, Color.FromRgb(34, 197, 94)),
                (NavBadge5, Color.FromRgb(239, 68, 68)),
                (NavBadge6, Color.FromRgb(249, 115, 22)),
                (NavBadge7, Color.FromRgb(59, 130, 246)),
                (NavBadge8, Color.FromRgb(245, 158, 11)),
                (NavBadge9, Color.FromRgb(14, 165, 233)),
            ];

            var monoBadgeBrush = BrushCache.Get(Color.FromRgb(52, 52, 58));
            foreach (var (badge, defColor) in navBadges)
            {
                badge.Background = isMonochrome ? monoBadgeBrush : BrushCache.Get(defColor);
            }

            RefreshSystemControlCenterCard();
            RefreshBluetoothCard();
            RefreshUpdateCard(_updateService.LastResult);
            UpdateLiveThemePreview();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsTheme", "Error applying theme to SettingsWindow", ex);
        }
    }

    private void UpdateLiveThemePreview()
    {
        try
        {
            if (PreviewIslandBody == null) return;

            bool isMono = IsMonochromeTheme;
            byte alpha = (byte)Math.Clamp((int)Math.Round(_settings.NotchBackgroundOpacity * 255.0), 200, 255);

            (Color surfTop, Color surfBottom, string surfLabel) = _settings.IslandSurfaceTheme switch
            {
                "LiquidGlass" => (Color.FromArgb(alpha, 6, 10, 18), Color.FromArgb(alpha, 16, 23, 38), "Liquid Glass"),
                "MidnightCarbon" => (Color.FromArgb(alpha, 5, 8, 15), Color.FromArgb(alpha, 16, 25, 44), "Midnight Carbon"),
                "FrostedGraphite" => (Color.FromArgb(alpha, 13, 14, 19), Color.FromArgb(alpha, 28, 30, 39), "Titanium Graphite"),
                "CyberMatrix" => (Color.FromArgb(alpha, 3, 12, 10), Color.FromArgb(alpha, 9, 32, 25), "Cyber Matrix"),
                "RoyalAmethyst" => (Color.FromArgb(alpha, 10, 6, 19), Color.FromArgb(alpha, 26, 14, 46), "Royal Amethyst"),
                "CrimsonObsidian" => (Color.FromArgb(alpha, 14, 5, 9), Color.FromArgb(alpha, 35, 11, 20), "Crimson Obsidian"),
                "AuroraOcean" => (Color.FromArgb(alpha, 4, 13, 21), Color.FromArgb(alpha, 10, 33, 48), "Aurora Ocean"),
                "Monochrome" => (Color.FromArgb(alpha, 10, 10, 12), Color.FromArgb(alpha, 23, 23, 27), "Monochrome"),
                _ => (Color.FromArgb(alpha, 0, 0, 0), Color.FromArgb(alpha, 8, 8, 12), "OLED Black")
            };

            if (isMono && _settings.IslandSurfaceTheme != "Monochrome")
            {
                surfTop = MonochromeThemeHelper.ToMonochromeColor(surfTop);
                surfBottom = MonochromeThemeHelper.ToMonochromeColor(surfBottom);
            }

            var islandGrad = new LinearGradientBrush(surfTop, surfBottom, new Point(0.5, 0.0), new Point(0.5, 1.0));
            islandGrad.Freeze();
            PreviewIslandBody.Background = islandGrad;

            (Color previewAccent, string accentLabel) = _settings.AccentTheme switch
            {
                "Monochrome" => (Color.FromRgb(226, 232, 240), "Monochrome"),
                "Cyan" => (Color.FromRgb(56, 189, 248), "Cyan"),
                "Green" => (Color.FromRgb(34, 197, 94), "Emerald"),
                "Purple" => (Color.FromRgb(168, 85, 247), "Purple"),
                "Orange" => (Color.FromRgb(249, 115, 22), "Amber"),
                "Rose" => (Color.FromRgb(244, 63, 94), "Rose"),
                "Gold" => (Color.FromRgb(251, 191, 36), "Gold"),
                "White" => (Color.FromRgb(248, 250, 252), "Starlight"),
                _ => isMono
                    ? (Color.FromRgb(226, 232, 240), "Monochrome")
                    : (Color.FromRgb(56, 189, 248), "Auto")
            };

            bool isPunchHole = _settings.IslandPlacementStyle == "PunchHole";
            double radiusVal = _settings.NotchCornerStyle switch
            {
                "UltraPill" => 18.0,
                "Sharp" => 8.0,
                _ => 15.0
            };

            PreviewIslandBody.CornerRadius = isPunchHole
                ? new CornerRadius(radiusVal)
                : new CornerRadius(0, 0, radiusVal, radiusVal);
            PreviewIslandBody.Margin = isPunchHole ? new Thickness(0, 10, 0, 0) : new Thickness(0);

            PreviewAmbientGlow.CornerRadius = PreviewIslandBody.CornerRadius;
            PreviewAmbientGlow.Margin = PreviewIslandBody.Margin;
            PreviewAmbientGlow.Background = BrushCache.Get(previewAccent);
            PreviewAmbientGlow.Opacity = Math.Clamp(_settings.GlowIntensity * 0.32, 0.0, 0.65);

            bool showRim = _settings.ShowContourRim && _settings.RimGlowStyle != "Hidden";
            string rimLabel = _settings.RimGlowStyle switch
            {
                "PrismGlass" => "Prism Glass",
                "AccentNeon" => "Neon",
                "Hidden" => "Hidden",
                _ => "Subtle"
            };

            if (!showRim)
            {
                PreviewIslandBody.BorderThickness = new Thickness(0);
            }
            else if (_settings.RimGlowStyle == "AccentNeon")
            {
                PreviewIslandBody.BorderThickness = isPunchHole ? new Thickness(1.4) : new Thickness(1.4, 0, 1.4, 1.4);
                PreviewIslandBody.BorderBrush = BrushCache.Get(Color.FromArgb(200, previewAccent.R, previewAccent.G, previewAccent.B));
            }
            else if (_settings.RimGlowStyle == "PrismGlass")
            {
                var prism = new LinearGradientBrush(
                    Color.FromArgb(140, 255, 255, 255),
                    Color.FromArgb(165, previewAccent.R, previewAccent.G, previewAccent.B),
                    new Point(0.0, 0.0),
                    new Point(1.0, 1.0));
                prism.Freeze();
                PreviewIslandBody.BorderThickness = isPunchHole ? new Thickness(1.3) : new Thickness(1.3, 0, 1.3, 1.3);
                PreviewIslandBody.BorderBrush = prism;
            }
            else
            {
                PreviewIslandBody.BorderThickness = isPunchHole ? new Thickness(1.0) : new Thickness(1.0, 0, 1.0, 1.0);
                PreviewIslandBody.BorderBrush = BrushCache.Get(Color.FromArgb(52, 255, 255, 255));
            }

            var accentBrush = BrushCache.Get(previewAccent);
            PreviewLivePulseDot.Fill = accentBrush;
            PreviewAccentMiniDot.Fill = accentBrush;
            PreviewAccentBadge.Background = BrushCache.Get(Color.FromArgb(36, previewAccent.R, previewAccent.G, previewAccent.B));
            PreviewAccentBadge.BorderBrush = BrushCache.Get(Color.FromArgb(90, previewAccent.R, previewAccent.G, previewAccent.B));
            PreviewCameraLens.BorderBrush = BrushCache.Get(Color.FromArgb(85, previewAccent.R, previewAccent.G, previewAccent.B));
            PreviewEqBar1.Background = accentBrush;
            PreviewEqBar2.Background = accentBrush;
            PreviewEqBar3.Background = accentBrush;
            PreviewEqBar4.Background = accentBrush;
            PreviewBatteryFill.Background = isMono ? BrushCache.Get(Color.FromRgb(228, 228, 231)) : BrushCache.Get(Color.FromRgb(34, 197, 94));
            PreviewClockText.Text = DateTime.Now.ToString(_settings.Use24HourClock ? "HH:mm" : "h:mm");
            PreviewThemeSummaryText.Text = $"{surfLabel} • {accentLabel} • {rimLabel}";
        }
        catch { }
    }

    private void OnRimStyleClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string rim) return;
        _settings.RimGlowStyle = rim;
        if (rim == "Hidden")
        {
            ChkShowContourRim.IsChecked = false;
            _settings.ShowContourRim = false;
        }
        else if (!_settings.ShowContourRim)
        {
            ChkShowContourRim.IsChecked = true;
            _settings.ShowContourRim = true;
        }
        UpdateLiveThemePreview();
    }

    private void OnGlowIntensityClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (double.TryParse(tagStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
        {
            _settings.GlowIntensity = val;
            UpdateLiveThemePreview();
        }
    }

    private void OnFocusDurationClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (int.TryParse(tagStr, out int mins))
        {
            _settings.DefaultFocusMinutes = mins;
        }
    }

    private void OnBreakDurationClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (int.TryParse(tagStr, out int mins))
        {
            _settings.DefaultBreakMinutes = mins;
        }
    }

    private void OnWaterTargetClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (double.TryParse(tagStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double liters))
        {
            _settings.WaterDailyTargetLiters = liters;
            _todoAndWaterService.SetWaterTargetLiters(liters);
            RefreshWaterCard();
        }
    }

    private void OnToastDurationClicked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi || sender is not RadioButton rb || rb.Tag is not string tagStr) return;
        if (double.TryParse(tagStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double secs))
        {
            _settings.ToastDurationSeconds = secs;
        }
    }

    private void OnDrinkWaterSettingsClick(object sender, RoutedEventArgs e)
    {
        _todoAndWaterService.DrinkWater(_settings.WaterCupSizeLiters);
        RefreshWaterCard();
    }

    private void OnResetWaterSettingsClick(object sender, RoutedEventArgs e)
    {
        _todoAndWaterService.ResetWater();
        RefreshWaterCard();
    }

    private void RefreshWaterCard()
    {
        string baseText = LocalizationService.Instance.Format("Settings_WaterProgressFmt",
            _todoAndWaterService.WaterCurrentLiters,
            _todoAndWaterService.WaterTargetLiters);
        SettingsWaterProgressText.Text = $"{baseText} ({_todoAndWaterService.WaterPercentage:0}%)";
    }

    private void OnClearCompletedTodosSettingsClick(object sender, RoutedEventArgs e)
    {
        var completed = _todoAndWaterService.Todos.Where(t => t.IsDone).ToList();
        foreach (var item in completed)
        {
            _todoAndWaterService.DeleteTodo(item.Id);
        }
    }

    private void OnClearShelfSettingsClick(object sender, RoutedEventArgs e)
    {
        _fileShelfService.Clear();
    }

    public void RefreshBluetoothCard()
    {
        bool mono = IsMonochromeTheme;
        var hw = _hardwareService.Current;
        var loc = LocalizationService.Instance;
        BtStatusTitleText.Text = hw.IsBluetoothRadioOn
            ? (loc.IsEnglish ? "Bluetooth Radio: ON" : "Bluetooth Radio: ON (Aktif)")
            : (loc.IsEnglish ? "Bluetooth Radio: OFF" : "Bluetooth Radio: OFF (Mati)");
        BtToggleBtnText.Text = hw.IsBluetoothRadioOn
            ? (loc.IsEnglish ? "Turn Off BT" : "Matikan BT")
            : (loc.IsEnglish ? "Turn On BT" : "Nyalakan BT");

        if (!hw.IsBluetoothRadioOn)
        {
            BtConnectedDevicesText.Text = loc.IsEnglish
                ? "Bluetooth radio is turned off"
                : "Radio Bluetooth sedang dinonaktifkan";
            BtConnectedDevicesText.Foreground = BrushCache.Get(
                mono ? Color.FromRgb(161, 161, 170) : Color.FromRgb(148, 163, 184));
        }
        else if (!string.IsNullOrWhiteSpace(hw.ConnectedBluetoothName))
        {
            BtConnectedDevicesText.Text = loc.IsEnglish
                ? $"Connected: {hw.ConnectedBluetoothName}"
                : $"Terhubung: {hw.ConnectedBluetoothName}";
            BtConnectedDevicesText.Foreground = BrushCache.Get(
                mono ? Color.FromRgb(228, 228, 231) : Color.FromRgb(34, 197, 94));
        }
        else
        {
            BtConnectedDevicesText.Text = loc.IsEnglish
                ? "No active device • Click Pair Device to connect"
                : "Tidak ada perangkat aktif • Klik Pair Perangkat untuk menyambungkan";
            BtConnectedDevicesText.Foreground = BrushCache.Get(
                mono ? Color.FromRgb(212, 212, 216) : Color.FromRgb(56, 189, 248));
        }
    }

    private async void OnToggleBluetoothRadioClick(object sender, RoutedEventArgs e)
    {
        await _hardwareService.ToggleBluetoothRadioAsync();
        _hardwareService.RefreshFullTelemetry(emitToasts: false);
        RefreshBluetoothCard();
    }

    private void OnOpenBluetoothSettingsClick(object sender, RoutedEventArgs e)
    {
        HardwareTelemetryService.OpenWindowsBluetoothSettings();
    }

    public void RefreshUpdateCard(UpdateCheckResult res)
    {
        bool mono = IsMonochromeTheme;
        var loc = LocalizationService.Instance;
        SidebarVersionText.Text = $"{res.CurrentVersion} • macOS Edition";

        if (res.IsUpdateAvailable)
        {
            SettingsUpdateTitleText.Text = loc.Format("Updater_Available", res.LatestVersion);
            SettingsUpdateTitleText.Foreground = BrushCache.Get(
                mono ? Color.FromRgb(250, 250, 250) : Color.FromRgb(34, 197, 94));
            SettingsUpdateSubText.Text = loc.IsEnglish
                ? $"Current version: {res.CurrentVersion} • Click Update Now to install"
                : $"Versi saat ini: {res.CurrentVersion} • Klik Update Sekarang untuk memasang";
            SettingsInstallUpdateBtn.Visibility = Visibility.Visible;
        }
        else
        {
            SettingsUpdateTitleText.Text = $"Windows Dynamic Island {res.CurrentVersion}";
            SettingsUpdateTitleText.Foreground = BrushCache.Get(
                mono ? Color.FromRgb(244, 244, 245) : Color.FromRgb(248, 250, 252));
            SettingsUpdateSubText.Text = loc.Format("Updater_UpToDate", res.CurrentVersion);
            SettingsInstallUpdateBtn.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnCheckUpdateClicked(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        SettingsCheckUpdateBtnText.Text = loc.Get("Updater_Checking", "Checking...");
        SettingsCheckUpdateBtn.IsEnabled = false;
        try
        {
            var res = await _updateService.CheckForUpdatesAsync(isBackgroundCheck: false);
            RefreshUpdateCard(res);
        }
        finally
        {
            SettingsCheckUpdateBtnText.Text = loc.Get("Settings_CheckUpdateBtn", "Check Update");
            SettingsCheckUpdateBtn.IsEnabled = true;
        }
    }

    private void OnInstallUpdateClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var updaterWin = new SetupWindow(SetupWindowMode.Update, _updateService)
            {
                Owner = this
            };
            updaterWin.ShowDialog();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsWindow.OnInstallUpdateClicked", ex.Message, ex);
        }
    }

    private void OnTitleBarDragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void OnMinimizeButtonClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
    {
        CloseWithAnimation();
    }

    private void OnSettingsPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseWithAnimation();
        }
    }

    public Action? ClosedCallback { get; set; }

    public void AnimateNavPillTo(RadioButton targetBtn)
    {
        try
        {
            if (targetBtn == null || NavHostGrid == null || NavActivePill == null || NavActivePillTranslate == null) return;

            if (!IsLoaded)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => AnimateNavPillTo(targetBtn));
                return;
            }

            GeneralTransform transform = targetBtn.TransformToVisual(NavHostGrid);
            Point p = transform.Transform(new Point(0, 0));
            double targetY = Math.Max(0.0, p.Y);
            double targetHeight = targetBtn.ActualHeight > 20 ? targetBtn.ActualHeight : 35.0;

            var animY = new DoubleAnimation
            {
                To = targetY,
                Duration = TimeSpan.FromMilliseconds(280),
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            };

            var animH = new DoubleAnimation
            {
                To = targetHeight,
                Duration = TimeSpan.FromMilliseconds(280),
                EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
            };

            NavActivePillTranslate.BeginAnimation(TranslateTransform.YProperty, animY);
            NavActivePill.BeginAnimation(FrameworkElement.HeightProperty, animH);
        }
        catch { }
    }

    public void AnimateNotchSizePill(int colIndex)
    {
        var group = _segmentedGroups.FirstOrDefault(g => g.HostGrid == NotchSizeHostGrid);
        if (group != null) UpdateSegmentedPill(group, animate: !_isLoadingUi);
    }

    public void AnimateTuckDelayPill(int colIndex)
    {
        var group = _segmentedGroups.FirstOrDefault(g => g.HostGrid == TuckDelayHostGrid);
        if (group != null) UpdateSegmentedPill(group, animate: !_isLoadingUi);
    }

    private void SetupAllSegmentedSliders()
    {
        if (_isSegmentedSlidersSetup) return;
        _isSegmentedSlidersSetup = true;

        try
        {
            var uniformGrids = new List<UniformGrid>();
            FindAllUniformGridsLogical(SettingsPagesHostGrid, uniformGrids);

            foreach (var ug in uniformGrids)
            {
                var rbs = ug.Children.OfType<RadioButton>().ToList();
                if (rbs.Count == 0) continue;

                Grid hostGrid;
                Border pill;
                TranslateTransform translate;

                if (ug.Parent is Grid existingGrid &&
                    existingGrid.Children.OfType<Border>().FirstOrDefault(b => b.Name != null && b.Name.Contains("Pill")) is Border existingPill)
                {
                    hostGrid = existingGrid;
                    pill = existingPill;
                    translate = (TranslateTransform)pill.RenderTransform;
                }
                else if (ug.Parent is Border parentBorder)
                {
                    parentBorder.Child = null;

                    hostGrid = new Grid
                    {
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        VerticalAlignment = VerticalAlignment.Stretch
                    };

                    translate = new TranslateTransform(0, 0);
                    pill = new Border
                    {
                        BorderBrush = BrushCache.Get(Color.FromArgb(0x25, 0xFF, 0xFF, 0xFF)),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6.5),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Stretch,
                        IsHitTestVisible = false,
                        RenderTransform = translate
                    };
                    pill.SetResourceReference(Border.BackgroundProperty, "SettingsSegmentActiveBgBrush");

                    hostGrid.Children.Add(pill);
                    hostGrid.Children.Add(ug);
                    parentBorder.Child = hostGrid;
                }
                else
                {
                    continue;
                }

                var group = new SegmentedSliderGroup
                {
                    Grid = ug,
                    HostGrid = hostGrid,
                    Pill = pill,
                    Translate = translate
                };
                group.Buttons.AddRange(rbs);
                _segmentedGroups.Add(group);

                hostGrid.SizeChanged += (_, _) =>
                {
                    UpdateSegmentedPill(group, animate: false);
                };

                foreach (var rb in rbs)
                {
                    rb.Checked += (_, _) =>
                    {
                        UpdateSegmentedPill(group, animate: !_isLoadingUi);
                    };
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsWindow", "Failed to setup segmented sliders", ex);
        }
    }

    private void FindAllUniformGridsLogical(DependencyObject parent, List<UniformGrid> results)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is UniformGrid ug)
            {
                results.Add(ug);
            }
            else if (child is DependencyObject dep)
            {
                FindAllUniformGridsLogical(dep, results);
            }
        }
    }

    private void UpdateSegmentedPill(SegmentedSliderGroup group, bool animate)
    {
        try
        {
            if (group.HostGrid.ActualWidth < 10 || group.HostGrid.ActualHeight < 5) return;

            int cols = group.Grid.Columns;
            if (cols <= 0) cols = group.Buttons.Count;

            int rows = group.Grid.Rows;
            if (rows <= 0) rows = (int)Math.Ceiling((double)group.Buttons.Count / cols);
            if (rows <= 0) rows = 1;

            double colW = group.HostGrid.ActualWidth / cols;
            double rowH = group.HostGrid.ActualHeight / rows;

            group.Pill.Width = colW;
            if (rows > 1)
            {
                group.Pill.VerticalAlignment = VerticalAlignment.Top;
                group.Pill.Height = rowH;
            }
            else
            {
                group.Pill.VerticalAlignment = VerticalAlignment.Stretch;
            }

            int checkedIndex = group.Buttons.FindIndex(b => b.IsChecked == true);
            if (checkedIndex < 0) checkedIndex = 0;

            int col = checkedIndex % cols;
            int row = checkedIndex / cols;

            double targetX = col * colW;
            double targetY = row * rowH;

            if (!animate)
            {
                group.Translate.BeginAnimation(TranslateTransform.XProperty, null);
                group.Translate.BeginAnimation(TranslateTransform.YProperty, null);
                group.Translate.X = targetX;
                group.Translate.Y = targetY;
            }
            else
            {
                var animX = new DoubleAnimation
                {
                    To = targetX,
                    Duration = TimeSpan.FromMilliseconds(260),
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
                };
                group.Translate.BeginAnimation(TranslateTransform.XProperty, animX);

                if (rows > 1)
                {
                    var animY = new DoubleAnimation
                    {
                        To = targetY,
                        Duration = TimeSpan.FromMilliseconds(260),
                        EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
                    };
                    group.Translate.BeginAnimation(TranslateTransform.YProperty, animY);
                }
                else
                {
                    group.Translate.Y = 0;
                }
            }
        }
        catch { }
    }

    public void PlayDropletEntranceAnimation()
    {
        try
        {
            SettingsOuterFrame.Opacity = 0.0;
            SettingsWindowScale.ScaleX = 0.84;
            SettingsWindowScale.ScaleY = 0.65;
            SettingsWindowTranslate.Y = -30.0;

            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(320);

            var scaleXAnim = new DoubleAnimation(0.84, 1.0, duration) { EasingFunction = ease };
            var scaleYAnim = new DoubleAnimation(0.65, 1.0, duration) { EasingFunction = ease };
            var translateYAnim = new DoubleAnimation(-30.0, 0.0, duration) { EasingFunction = ease };
            var opacityAnim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            SettingsWindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
            SettingsWindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim);
            SettingsWindowTranslate.BeginAnimation(TranslateTransform.YProperty, translateYAnim);
            SettingsOuterFrame.BeginAnimation(UIElement.OpacityProperty, opacityAnim);
        }
        catch { }
    }

    private bool _isClosing;
    public void CloseWithAnimation()
    {
        if (_isClosing) return;
        _isClosing = true;

        try
        {
            _liveTelemetryTimer.Stop();

            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var duration = TimeSpan.FromMilliseconds(200);

            var scaleXAnim = new DoubleAnimation(0.85, duration) { EasingFunction = ease };
            var scaleYAnim = new DoubleAnimation(0.65, duration) { EasingFunction = ease };
            var translateYAnim = new DoubleAnimation(-30.0, duration) { EasingFunction = ease };
            var opacityAnim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };

            opacityAnim.Completed += (_, _) =>
            {
                Hide();
                _isClosing = false;
                ClosedCallback?.Invoke();
            };

            SettingsWindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
            SettingsWindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim);
            SettingsWindowTranslate.BeginAnimation(TranslateTransform.YProperty, translateYAnim);
            SettingsOuterFrame.BeginAnimation(UIElement.OpacityProperty, opacityAnim);
        }
        catch
        {
            Hide();
            _isClosing = false;
            ClosedCallback?.Invoke();
        }
    }
}

