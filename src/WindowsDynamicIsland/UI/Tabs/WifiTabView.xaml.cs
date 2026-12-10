using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WindowsDynamicIsland.Core;
using WindowsDynamicIsland.Services;

namespace WindowsDynamicIsland.UI.Tabs;

public partial class WifiTabView : UserControl
{
    private readonly WifiService _wifiService;
    private readonly HardwareTelemetryService _hardwareService;
    private readonly Func<Color> _getAccentColor;
    private readonly Func<bool> _isMonochrome;
    private readonly Action<ToastPayload> _triggerToast;
    private readonly Action _refreshHardwareUi;
    private readonly Action<Control?> _focusControl;

    private bool _isUpdatingWifiToggle;
    private bool _wifiLastRadioOn = true;
    private bool _isWifiPasswordRevealed;
    private bool _isSyncingWifiPassword;
    private WifiNetworkItem? _pendingPasswordWifiItem;

    public WifiTabView(
        WifiService wifiService,
        HardwareTelemetryService hardwareService,
        Func<Color> getAccentColor,
        Func<bool> isMonochrome,
        Action<ToastPayload> triggerToast,
        Action refreshHardwareUi,
        Action<Control?> focusControl)
    {
        InitializeComponent();
        _wifiService = wifiService;
        _hardwareService = hardwareService;
        _getAccentColor = getAccentColor;
        _isMonochrome = isMonochrome;
        _triggerToast = triggerToast;
        _refreshHardwareUi = refreshHardwareUi;
        _focusControl = focusControl;
    }

    private Geometry GetVectorGeometry(string key) => TryFindResource(key) as Geometry ?? Geometry.Empty;

    public async Task RefreshAsync(bool triggerScan)
    {
        var loc = LocalizationService.Instance;
        var snap = await _wifiService.GetSnapshotAsync(triggerScan);
        _wifiLastRadioOn = snap.IsRadioOn;
        Color accent = _getAccentColor();

        _isUpdatingWifiToggle = true;
        WifiMasterToggleCheck.IsChecked = snap.IsRadioOn;
        _isUpdatingWifiToggle = false;

        if (!snap.IsRadioOn)
        {
            WifiTabHeaderIcon.Data = GetVectorGeometry("GeomWifiOff");
            WifiTabHeaderIcon.Fill = BrushCache.Get(Color.FromRgb(148, 163, 184));
            WifiStatusBadgeText.Text = loc.Get("Wifi_StatusOff", "Wi-Fi Off");
            WifiStatusBadgeText.Foreground = BrushCache.Get(Color.FromRgb(148, 163, 184));
            WifiStatusBadgeBorder.Background = BrushCache.Get(Color.FromArgb(24, 148, 163, 184));
            WifiStatusBadgeBorder.BorderBrush = BrushCache.Get(Color.FromArgb(48, 148, 163, 184));

            WifiNetworksStack.Children.Clear();
            EmptyWifiIconPath.Data = GetVectorGeometry("GeomWifiOff");
            EmptyWifiTitleText.Text = loc.Get("Wifi_StatusOff", "Wi-Fi Off");
            EmptyWifiActionText.Text = loc.Get("Wifi_EnableBtn", "Turn On Wi-Fi");
            EmptyWifiPanel.Visibility = Visibility.Visible;
            return;
        }

        WifiTabHeaderIcon.Data = GetVectorGeometry("GeomWifi");
        WifiTabHeaderIcon.Fill = BrushCache.Get(accent);

        if (!string.IsNullOrWhiteSpace(snap.ConnectedSsid))
        {
            WifiStatusBadgeText.Text = loc.Format("Wifi_StatusConnectedFmt", snap.ConnectedSignalPercent);
            WifiStatusBadgeText.Foreground = BrushCache.Get(Color.FromRgb(34, 197, 94));
            WifiStatusBadgeBorder.Background = BrushCache.Get(Color.FromArgb(30, 34, 197, 94));
            WifiStatusBadgeBorder.BorderBrush = BrushCache.Get(Color.FromArgb(60, 34, 197, 94));
        }
        else
        {
            WifiStatusBadgeText.Text = loc.Get("Wifi_StatusReady", "Ready to Scan");
            WifiStatusBadgeText.Foreground = BrushCache.Get(accent);
            WifiStatusBadgeBorder.Background = BrushCache.Get(Color.FromArgb(32, accent.R, accent.G, accent.B));
            WifiStatusBadgeBorder.BorderBrush = BrushCache.Get(Color.FromArgb(56, accent.R, accent.G, accent.B));
        }

        WifiNetworksStack.Children.Clear();

        if (snap.Networks.Count == 0 && string.IsNullOrWhiteSpace(snap.ConnectedSsid))
        {
            EmptyWifiIconPath.Data = GetVectorGeometry("GeomWifi");
            EmptyWifiTitleText.Text = loc.Get("Wifi_NoNetworks", "No nearby Wi-Fi networks detected yet.");
            EmptyWifiActionText.Text = loc.IsEnglish ? "Scan Again" : "Pindai Ulang";
            EmptyWifiPanel.Visibility = Visibility.Visible;
            return;
        }

        EmptyWifiPanel.Visibility = Visibility.Collapsed;

        bool connectedInList = snap.Networks.Any(n => n.IsConnected);
        if (!string.IsNullOrWhiteSpace(snap.ConnectedSsid) && !connectedInList)
        {
            var activeFallback = new WifiNetworkItem(
                Ssid: snap.ConnectedSsid,
                SignalPercent: snap.ConnectedSignalPercent,
                IsSecured: !string.IsNullOrWhiteSpace(snap.ConnectedSecurity) && !snap.ConnectedSecurity.Equals("Open", StringComparison.OrdinalIgnoreCase),
                SecurityText: snap.ConnectedSecurity,
                IsConnected: true,
                IsSavedProfile: true,
                BandText: snap.ConnectedBand);
            WifiNetworksStack.Children.Add(BuildWifiNetworkCard(activeFallback, snap));
        }

        foreach (var net in snap.Networks)
        {
            WifiNetworksStack.Children.Add(BuildWifiNetworkCard(net, snap));
        }
    }

    private Border BuildWifiNetworkCard(WifiNetworkItem item, WifiSnapshot snap)
    {
        var loc = LocalizationService.Instance;
        bool isMono = _isMonochrome();
        Color accent = _getAccentColor();
        Color signalColor = item.IsConnected
            ? (isMono ? Color.FromRgb(244, 244, 245) : Color.FromRgb(34, 197, 94))
            : item.SignalPercent >= 70
                ? accent
                : item.SignalPercent >= 40
                    ? Color.FromRgb(251, 191, 36)
                    : Color.FromRgb(148, 163, 184);

        var card = new Border
        {
            Background = item.IsConnected
                ? BrushCache.Get(Color.FromArgb(26, signalColor.R, signalColor.G, signalColor.B))
                : BrushCache.Get(Color.FromArgb(14, 255, 255, 255)),
            BorderBrush = item.IsConnected
                ? BrushCache.Get(Color.FromArgb(78, signalColor.R, signalColor.G, signalColor.B))
                : BrushCache.Get(Color.FromArgb(24, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 0, 0, 4)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var sigStack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0),
            Width = 28
        };
        sigStack.Children.Add(new Path
        {
            Data = GetVectorGeometry("GeomWifi"),
            Width = 13,
            Height = 13,
            Stretch = Stretch.Uniform,
            Fill = BrushCache.Get(signalColor),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        sigStack.Children.Add(new TextBlock
        {
            Text = $"{item.SignalPercent}%",
            Foreground = BrushCache.Get(Color.FromRgb(148, 163, 184)),
            FontSize = 8.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 1, 0, 0)
        });
        Grid.SetColumn(sigStack, 0);
        grid.Children.Add(sigStack);

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new TextBlock
        {
            Text = item.Ssid,
            Foreground = BrushCache.Get(Color.FromRgb(248, 250, 252)),
            FontSize = 11.5,
            FontWeight = item.IsConnected ? FontWeights.Bold : FontWeights.SemiBold,
            MaxWidth = 240,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (item.IsSecured)
        {
            titleRow.Children.Add(new Path
            {
                Data = GetVectorGeometry("GeomLock"),
                Width = 9.5,
                Height = 9.5,
                Stretch = Stretch.Uniform,
                Fill = BrushCache.Get(Color.FromRgb(148, 163, 184)),
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        infoStack.Children.Add(titleRow);

        var metaParts = new List<string>();
        if (item.IsConnected) metaParts.Add(loc.Get("Wifi_ConnectedTag", "Connected"));
        else if (item.IsSavedProfile) metaParts.Add(loc.Get("Wifi_SavedTag", "Saved"));

        metaParts.Add(item.IsSecured
            ? (string.IsNullOrWhiteSpace(item.SecurityText) ? loc.Get("Wifi_SecuredTag", "Secured") : item.SecurityText)
            : loc.Get("Wifi_OpenTag", "Open"));

        if (!string.IsNullOrWhiteSpace(item.BandText)) metaParts.Add(item.BandText);
        if (item.IsConnected && !string.IsNullOrWhiteSpace(snap.IpAddress)) metaParts.Add(snap.IpAddress);

        infoStack.Children.Add(new TextBlock
        {
            Text = string.Join(" • ", metaParts),
            Foreground = BrushCache.Get(item.IsConnected ? Color.FromRgb(134, 239, 172) : Color.FromRgb(148, 163, 184)),
            FontSize = 9.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 1, 0, 0)
        });
        Grid.SetColumn(infoStack, 1);
        grid.Children.Add(infoStack);

        if (!item.IsConnected && item.IsSavedProfile)
        {
            var forgetBtn = new Button
            {
                Style = TryFindResource("IslandIconButtonStyle") as Style,
                Padding = new Thickness(7, 3.5, 7, 3.5),
                Margin = new Thickness(6, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Content = new TextBlock
                {
                    Text = loc.Get("Wifi_ForgetBtn", "Forget"),
                    Foreground = BrushCache.Get(Color.FromRgb(148, 163, 184)),
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold
                }
            };
            forgetBtn.Click += async (_, _) =>
            {
                await _wifiService.ForgetProfileAsync(item.Ssid);
                await RefreshAsync(triggerScan: false);
            };
            Grid.SetColumn(forgetBtn, 2);
            grid.Children.Add(forgetBtn);
        }

        var actionBtn = new Button
        {
            Style = TryFindResource("IslandIconButtonStyle") as Style,
            Padding = new Thickness(9, 4, 9, 4),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = item.IsConnected
                ? BrushCache.Get(Color.FromArgb(26, 251, 113, 133))
                : BrushCache.Get(Color.FromArgb(36, accent.R, accent.G, accent.B)),
            BorderBrush = item.IsConnected
                ? BrushCache.Get(Color.FromArgb(72, 251, 113, 133))
                : BrushCache.Get(Color.FromArgb(80, accent.R, accent.G, accent.B)),
            Content = new TextBlock
            {
                Text = item.IsConnected ? loc.Get("Wifi_DisconnectBtn", "Disconnect") : loc.Get("Wifi_ConnectBtn", "Connect"),
                Foreground = BrushCache.Get(item.IsConnected ? Color.FromRgb(253, 164, 175) : Color.FromRgb(248, 250, 252)),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold
            }
        };

        actionBtn.Click += async (_, _) =>
        {
            if (item.IsConnected)
            {
                await _wifiService.DisconnectAsync();
                _hardwareService.RefreshFullTelemetry(emitToasts: false);
                _refreshHardwareUi();
                await RefreshAsync(triggerScan: false);
                return;
            }

            if (item.IsSecured && !item.IsSavedProfile)
            {
                OpenWifiPasswordPrompt(item);
                return;
            }

            _triggerToast(new ToastPayload(
                Icon: "WIFI",
                Title: "Wi-Fi",
                Subtitle: loc.Format("Wifi_ConnectingToast", item.Ssid),
                AccentHex: "#38BDF8",
                Duration: TimeSpan.FromSeconds(2.0)));

            var (ok, err) = await _wifiService.ConnectAsync(item);
            if (!ok && item.IsSecured)
            {
                OpenWifiPasswordPrompt(item, err);
                return;
            }

            await Task.Delay(700);
            _hardwareService.RefreshFullTelemetry(emitToasts: false);
            _refreshHardwareUi();
            await RefreshAsync(triggerScan: false);
        };

        Grid.SetColumn(actionBtn, 3);
        grid.Children.Add(actionBtn);

        card.Child = grid;
        return card;
    }

    private void OpenWifiPasswordPrompt(WifiNetworkItem item, string? initialError = null)
    {
        _pendingPasswordWifiItem = item;
        _isWifiPasswordRevealed = false;
        _isSyncingWifiPassword = true;
        WifiPasswordTargetText.Text = item.Ssid;
        WifiPasswordInputBox.Password = string.Empty;
        WifiPasswordInputBox.Visibility = Visibility.Visible;
        WifiPasswordVisibleBox.Text = string.Empty;
        WifiPasswordVisibleBox.Visibility = Visibility.Collapsed;
        WifiPasswordEyeIcon.Data = GetVectorGeometry("GeomEye");
        WifiPasswordEyeIcon.Fill = BrushCache.Get(Color.FromRgb(148, 163, 184));
        WifiPasswordEyeBtn.ToolTip = LocalizationService.Instance.Get("Wifi_ShowPwdTip", "Tampilkan kata sandi");
        _isSyncingWifiPassword = false;

        WifiPasswordPlaceholder.Visibility = Visibility.Visible;
        if (!string.IsNullOrWhiteSpace(initialError))
        {
            WifiPasswordErrorText.Text = initialError;
            WifiPasswordErrorText.Visibility = Visibility.Visible;
        }
        else
        {
            WifiPasswordErrorText.Visibility = Visibility.Collapsed;
        }
        WifiPasswordOverlay.Visibility = Visibility.Visible;
        _focusControl(WifiPasswordInputBox);
    }

    private async void OnWifiRefreshScanClick(object sender, RoutedEventArgs e)
        => await RefreshAsync(triggerScan: true);

    private void OnWifiOpenWindowsSettingsClick(object sender, RoutedEventArgs e)
        => WifiService.OpenWindowsWifiSettings();

    private async void OnWifiMasterToggleClick(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingWifiToggle) return;
        bool nextState = WifiMasterToggleCheck.IsChecked == true;
        bool ok = await _wifiService.SetRadioAsync(nextState);
        if (!ok)
        {
            WifiService.OpenWindowsWifiSettings();
        }
        await Task.Delay(350);
        _hardwareService.RefreshFullTelemetry(emitToasts: false);
        _refreshHardwareUi();
        await RefreshAsync(triggerScan: nextState);
    }

    private async void OnWifiEmptyActionClick(object sender, RoutedEventArgs e)
    {
        if (!_wifiLastRadioOn)
        {
            bool ok = await _wifiService.SetRadioAsync(true);
            if (!ok)
            {
                WifiService.OpenWindowsWifiSettings();
            }
            await Task.Delay(450);
            _hardwareService.RefreshFullTelemetry(emitToasts: false);
            _refreshHardwareUi();
        }

        await RefreshAsync(triggerScan: true);
    }

    private void OnWifiPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncingWifiPassword) return;
        _isSyncingWifiPassword = true;
        WifiPasswordVisibleBox.Text = WifiPasswordInputBox.Password;
        _isSyncingWifiPassword = false;

        WifiPasswordPlaceholder.Visibility = string.IsNullOrEmpty(WifiPasswordInputBox.Password)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnWifiVisiblePasswordTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncingWifiPassword) return;
        _isSyncingWifiPassword = true;
        WifiPasswordInputBox.Password = WifiPasswordVisibleBox.Text;
        _isSyncingWifiPassword = false;

        WifiPasswordPlaceholder.Visibility = string.IsNullOrEmpty(WifiPasswordVisibleBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnWifiPasswordEyeClick(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        _isWifiPasswordRevealed = !_isWifiPasswordRevealed;

        _isSyncingWifiPassword = true;
        if (_isWifiPasswordRevealed)
        {
            WifiPasswordVisibleBox.Text = WifiPasswordInputBox.Password;
            WifiPasswordInputBox.Visibility = Visibility.Collapsed;
            WifiPasswordVisibleBox.Visibility = Visibility.Visible;
            WifiPasswordEyeIcon.Data = GetVectorGeometry("GeomEyeOff");
            WifiPasswordEyeIcon.Fill = BrushCache.Get(_getAccentColor());
            WifiPasswordEyeBtn.ToolTip = loc.Get("Wifi_HidePwdTip", "Sembunyikan kata sandi");
            _focusControl(WifiPasswordVisibleBox);
            WifiPasswordVisibleBox.CaretIndex = WifiPasswordVisibleBox.Text.Length;
        }
        else
        {
            WifiPasswordInputBox.Password = WifiPasswordVisibleBox.Text;
            WifiPasswordVisibleBox.Visibility = Visibility.Collapsed;
            WifiPasswordInputBox.Visibility = Visibility.Visible;
            WifiPasswordEyeIcon.Data = GetVectorGeometry("GeomEye");
            WifiPasswordEyeIcon.Fill = BrushCache.Get(Color.FromRgb(148, 163, 184));
            WifiPasswordEyeBtn.ToolTip = loc.Get("Wifi_ShowPwdTip", "Tampilkan kata sandi");
            _focusControl(WifiPasswordInputBox);
        }
        _isSyncingWifiPassword = false;
    }

    private void OnWifiPasswordKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SubmitWifiPasswordConnect();
        }
        else if (e.Key == Key.Escape)
        {
            WifiPasswordOverlay.Visibility = Visibility.Collapsed;
            _pendingPasswordWifiItem = null;
        }
    }

    private void OnWifiPasswordCancelClick(object sender, RoutedEventArgs e)
    {
        WifiPasswordOverlay.Visibility = Visibility.Collapsed;
        _pendingPasswordWifiItem = null;
    }

    private void OnWifiPasswordSubmitClick(object sender, RoutedEventArgs e)
        => SubmitWifiPasswordConnect();

    private async void SubmitWifiPasswordConnect()
    {
        if (_pendingPasswordWifiItem == null) return;
        string pwd = _isWifiPasswordRevealed
            ? WifiPasswordVisibleBox.Text
            : WifiPasswordInputBox.Password;
        if (string.IsNullOrEmpty(pwd))
        {
            WifiPasswordErrorText.Text = LocalizationService.Instance.Get("Wifi_ErrNeedPassword", "Kata sandi Wi-Fi diperlukan.");
            WifiPasswordErrorText.Visibility = Visibility.Visible;
            return;
        }

        var item = _pendingPasswordWifiItem;
        WifiPasswordErrorText.Visibility = Visibility.Collapsed;
        var (ok, err) = await _wifiService.ConnectAsync(item, pwd);
        if (!ok)
        {
            WifiPasswordErrorText.Text = string.IsNullOrWhiteSpace(err)
                ? LocalizationService.Instance.Get("Wifi_ErrConnectFailed", "Gagal terhubung ke jaringan Wi-Fi.")
                : err;
            WifiPasswordErrorText.Visibility = Visibility.Visible;
            return;
        }

        WifiPasswordOverlay.Visibility = Visibility.Collapsed;
        _pendingPasswordWifiItem = null;
        await Task.Delay(700);
        _hardwareService.RefreshFullTelemetry(emitToasts: false);
        _refreshHardwareUi();
        await RefreshAsync(triggerScan: false);
    }
}
