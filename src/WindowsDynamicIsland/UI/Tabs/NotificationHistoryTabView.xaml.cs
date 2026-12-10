using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WindowsDynamicIsland.Services;

namespace WindowsDynamicIsland.UI.Tabs;

public partial class NotificationHistoryTabView : UserControl
{
    private readonly NotificationHistoryService _notificationHistoryService;

    public NotificationHistoryTabView(NotificationHistoryService notificationHistoryService)
    {
        InitializeComponent();
        _notificationHistoryService = notificationHistoryService;
        ApplyLocalization();
        Refresh();
    }

    public void ApplyLocalization()
    {
        var loc = LocalizationService.Instance;
        EmptyNotifTitleText.Text = loc.Get("Notif_EmptyTitle");
        EmptyNotifSubtitleText.Text = loc.Get("Notif_EmptySub");
    }

    private void OnClearNotifHistoryClick(object sender, RoutedEventArgs e)
        => _notificationHistoryService.Clear();

    public void Refresh()
    {
        var loc = LocalizationService.Instance;
        int count = _notificationHistoryService.Items.Count;
        NotifCountBadgeText.Text = loc.IsEnglish ? $"{count} This Session" : $"{count} Sesi Ini";
        NotificationHistoryStack.Children.Clear();

        if (count == 0)
        {
            EmptyNotifHistoryPanel.Visibility = Visibility.Visible;
            return;
        }

        EmptyNotifHistoryPanel.Visibility = Visibility.Collapsed;

        foreach (var it in _notificationHistoryService.Items)
        {
            var card = new Border
            {
                Background = BrushCache.Get(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
                BorderBrush = BrushCache.Get(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 5)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconBorder = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(8),
                Background = BrushCache.Get(Color.FromArgb(0x20, 0x38, 0xBD, 0xF8)),
                BorderBrush = BrushCache.Get(Color.FromArgb(0x35, 0x38, 0xBD, 0xF8)),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 9, 0)
            };
            iconBorder.Child = new Path
            {
                Data = TryFindResource(it.IconKey) as Geometry ?? (TryFindResource("GeomBellNotif") as Geometry),
                Width = 13,
                Height = 13,
                Stretch = Stretch.Uniform,
                Fill = BrushCache.Get(Color.FromRgb(0x38, 0xBD, 0xF8)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(iconBorder);
            Grid.SetColumn(iconBorder, 0);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var headerRow = new StackPanel { Orientation = Orientation.Horizontal };
            headerRow.Children.Add(new TextBlock
            {
                Text = it.AppName,
                Foreground = BrushCache.Get(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                FontSize = 11,
                FontWeight = FontWeights.Bold
            });
            headerRow.Children.Add(new TextBlock
            {
                Text = $" • {it.RelativeTime}",
                Foreground = BrushCache.Get(Color.FromRgb(0x64, 0x74, 0x8B)),
                FontSize = 9.5,
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            textStack.Children.Add(headerRow);

            if (!string.IsNullOrWhiteSpace(it.Message))
            {
                textStack.Children.Add(new TextBlock
                {
                    Text = it.Message,
                    Foreground = BrushCache.Get(Color.FromRgb(0xCB, 0xD5, 0xE1)),
                    FontSize = 10,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0),
                    LineHeight = 13.5
                });
            }

            grid.Children.Add(textStack);
            Grid.SetColumn(textStack, 1);

            var dismissBtn = new Button
            {
                Style = TryFindResource("IslandIconButtonStyle") as Style,
                Padding = new Thickness(5, 3, 5, 3),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Hapus Notifikasi"
            };
            dismissBtn.Click += (_, _) => _notificationHistoryService.Remove(it);
            dismissBtn.Content = new Path
            {
                Data = TryFindResource("GeomClosePower") as Geometry,
                Width = 8,
                Height = 8,
                Stretch = Stretch.Uniform,
                Fill = BrushCache.Get(Color.FromRgb(0x64, 0x74, 0x8B))
            };
            grid.Children.Add(dismissBtn);
            Grid.SetColumn(dismissBtn, 2);

            card.Child = grid;
            NotificationHistoryStack.Children.Add(card);
        }
    }
}
