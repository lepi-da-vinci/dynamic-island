using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WindowsDynamicIsland.Services;

namespace WindowsDynamicIsland.UI.Tabs;

public partial class WeatherTabView : UserControl
{
    private readonly WeatherService _weatherService;
    private readonly AppSettingsService _settingsService;
    private readonly Action<Control?> _focusControl;

    public WeatherTabView(
        WeatherService weatherService,
        AppSettingsService settingsService,
        Action<Control?> focusControl)
    {
        InitializeComponent();
        _weatherService = weatherService;
        _settingsService = settingsService;
        _focusControl = focusControl;
        Refresh();
    }

    public async void Refresh()
    {
        var w = await _weatherService.GetWeatherAsync();
        if (w == null) return;

        bool useF = _settingsService.UseFahrenheit;
        string unit = useF ? "F" : "C";
        WeatherUnitBtnText.Text = $"°{unit}";

        double tempDisp = WeatherService.ConvertTemperature(w.TempC, useF);
        double appDisp = WeatherService.ConvertTemperature(w.ApparentTempC, useF);

        WeatherTempLargeText.Text = $"{Math.Round(tempDisp)}°";
        WeatherConditionText.Text = w.ConditionText;
        WeatherCityText.Text = w.City;
        var loc = LocalizationService.Instance;
        WeatherFeelsLikeText.Text = loc.IsEnglish
            ? $"Feels like: {Math.Round(appDisp)}°{unit} • UV {w.UvIndex}"
            : $"Terasa: {Math.Round(appDisp)}°{unit} • UV {w.UvIndex}";
        string aqiPart = w.UsAqi > 0 ? $" • AQI {w.UsAqi}" : string.Empty;
        WeatherStatsDetailText.Text = loc.IsEnglish
            ? $"Hum: {w.Humidity}% • {w.WindSpeedKmh} km/h{aqiPart}"
            : $"Lembap: {w.Humidity}% • {w.WindSpeedKmh} km/j{aqiPart}";
        WeatherMainIconPath.Data = TryFindResource(w.IconKey) as Geometry
            ?? (TryFindResource("GeomWeatherSunCloud") as Geometry);

        WeatherHourlyUniformGrid.Children.Clear();
        foreach (var h in w.HourlyForecast)
        {
            var hCard = new Border
            {
                Background = BrushCache.Get(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
                BorderBrush = BrushCache.Get(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4, 5, 4, 5),
                Margin = new Thickness(3, 0, 3, 0)
            };

            var hStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            hStack.Children.Add(new TextBlock
            {
                Text = h.HourText,
                Foreground = BrushCache.Get(Color.FromRgb(0x94, 0xA3, 0xB8)),
                FontSize = 9.5,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            hStack.Children.Add(new Path
            {
                Data = TryFindResource(h.IconKey) as Geometry ?? (TryFindResource("GeomWeatherSunCloud") as Geometry),
                Width = 15,
                Height = 15,
                Stretch = Stretch.Uniform,
                Fill = BrushCache.Get(Color.FromRgb(0x38, 0xBD, 0xF8)),
                Margin = new Thickness(0, 4, 0, 4),
                HorizontalAlignment = HorizontalAlignment.Center
            });

            hStack.Children.Add(new TextBlock
            {
                Text = $"{Math.Round(WeatherService.ConvertTemperature(h.TempC, useF))}°",
                Foreground = BrushCache.Get(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            hCard.Child = hStack;
            WeatherHourlyUniformGrid.Children.Add(hCard);
        }
    }

    private void OnWeatherRefreshClick(object sender, RoutedEventArgs e)
        => _ = _weatherService.GetWeatherAsync(forceRefresh: true);

    private void OnWeatherUnitToggleClick(object sender, RoutedEventArgs e)
    {
        _settingsService.UseFahrenheit = !_settingsService.UseFahrenheit;
        Refresh();
    }

    private void OnWeatherSearchToggleClick(object sender, RoutedEventArgs e)
    {
        bool opening = WeatherCitySearchOverlay.Visibility != Visibility.Visible;
        WeatherCitySearchOverlay.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        if (opening)
        {
            WeatherCitySearchBox.Text = string.Empty;
            WeatherCityResultsStack.Children.Clear();
            WeatherCitySearchPlaceholder.Visibility = Visibility.Visible;
            _focusControl(WeatherCitySearchBox);
        }
    }

    private void OnWeatherAutoLocationClick(object sender, RoutedEventArgs e)
    {
        _settingsService.SetWeatherManualLocation(null, null, null);
        _weatherService.ClearManualLocation();
        WeatherCitySearchOverlay.Visibility = Visibility.Collapsed;
        _ = _weatherService.GetWeatherAsync(forceRefresh: true);
    }

    private async void OnWeatherCitySearchTextChanged(object sender, TextChangedEventArgs e)
    {
        WeatherCitySearchPlaceholder.Visibility = string.IsNullOrWhiteSpace(WeatherCitySearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        string q = WeatherCitySearchBox.Text.Trim();
        if (q.Length < 2)
        {
            WeatherCityResultsStack.Children.Clear();
            return;
        }

        var cities = await _weatherService.SearchCitiesAsync(q);
        if (WeatherCitySearchBox.Text.Trim() != q) return;
        PopulateWeatherCityResults(cities);
    }

    private async void OnWeatherCitySearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            var cities = await _weatherService.SearchCitiesAsync(WeatherCitySearchBox.Text);
            PopulateWeatherCityResults(cities);
        }
        else if (e.Key == Key.Escape)
        {
            WeatherCitySearchOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void PopulateWeatherCityResults(List<GeocodingCityResult> cities)
    {
        WeatherCityResultsStack.Children.Clear();

        foreach (var city in cities)
        {
            var btn = new Button
            {
                Style = TryFindResource("IslandIconButtonStyle") as Style,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 3),
                Background = BrushCache.Get(Color.FromArgb(20, 255, 255, 255)),
                BorderBrush = BrushCache.Get(Color.FromArgb(32, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Content = new TextBlock
                {
                    Text = city.DisplayLabel,
                    Foreground = Brushes.White,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };

            btn.Click += (_, _) =>
            {
                _settingsService.SetWeatherManualLocation(city.Name, city.Latitude, city.Longitude);
                _weatherService.SetManualLocation(city.Name, city.Latitude, city.Longitude);
                WeatherCitySearchOverlay.Visibility = Visibility.Collapsed;
                _ = _weatherService.GetWeatherAsync(forceRefresh: true);
            };
            WeatherCityResultsStack.Children.Add(btn);
        }
    }
}
