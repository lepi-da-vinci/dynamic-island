using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WindowsDynamicIsland.Services;

namespace WindowsDynamicIsland.UI.Tabs;

public partial class CalendarScheduleTabView : UserControl
{
    private readonly CalendarScheduleService _calendarService;
    private readonly Func<Color> _getAccentColor;

    private DateOnly _selectedCalendarDate = DateOnly.FromDateTime(DateTime.Now);
    private int _displayedCalendarYear = DateTime.Now.Year;
    private int _displayedCalendarMonth = DateTime.Now.Month;

    public CalendarScheduleTabView(CalendarScheduleService calendarService, Func<Color> getAccentColor)
    {
        InitializeComponent();
        _calendarService = calendarService;
        _getAccentColor = getAccentColor;
        ApplyLocalization();
        Refresh();
    }

    public void ApplyLocalization()
    {
        var loc = LocalizationService.Instance;
        ScheduleSaveBtnText.Text = loc.Get("Cal_Save");
        AgendaHeaderTitleText.Text = loc.Get("Cal_AgendaTitle");
        QuickAddScheduleBtnText.Text = loc.Get("Cal_Add");
    }

    public void Refresh()
    {
        RefreshCalendarMonthGrid();
        RefreshScheduleUi();
    }

    private void OnQuickAddScheduleClick(object sender, RoutedEventArgs e)
    {
        ScheduleAddInputPanel.Visibility = ScheduleAddInputPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (ScheduleAddInputPanel.Visibility == Visibility.Visible)
        {
            ScheduleInputTitleText.Focus();
        }
    }

    private void OnSaveScheduleItemClick(object sender, RoutedEventArgs e) => SaveCurrentScheduleInput();

    private void OnScheduleInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SaveCurrentScheduleInput();
        }
        else if (e.Key == Key.Escape)
        {
            ScheduleAddInputPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void SaveCurrentScheduleInput()
    {
        string title = ScheduleInputTitleText.Text.Trim();
        string time = ScheduleInputTimeText.Text.Trim();
        if (!string.IsNullOrWhiteSpace(title))
        {
            _calendarService.AddScheduleItem(title, time, "Kuliah", _selectedCalendarDate);
            ScheduleInputTitleText.Text = string.Empty;
            ScheduleAddInputPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void OnCalendarPrevMonthClick(object sender, RoutedEventArgs e)
    {
        var prev = new DateOnly(_displayedCalendarYear, _displayedCalendarMonth, 1).AddMonths(-1);
        _displayedCalendarYear = prev.Year;
        _displayedCalendarMonth = prev.Month;
        RefreshCalendarMonthGrid();
    }

    private void OnCalendarNextMonthClick(object sender, RoutedEventArgs e)
    {
        var next = new DateOnly(_displayedCalendarYear, _displayedCalendarMonth, 1).AddMonths(1);
        _displayedCalendarYear = next.Year;
        _displayedCalendarMonth = next.Month;
        RefreshCalendarMonthGrid();
    }

    private void OnCalendarJumpTodayClick(object sender, MouseButtonEventArgs e)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        _selectedCalendarDate = today;
        _displayedCalendarYear = today.Year;
        _displayedCalendarMonth = today.Month;
        Refresh();
    }

    private void RefreshCalendarMonthGrid()
    {
        var loc = LocalizationService.Instance;
        var calCulture = loc.IsEnglish
            ? new System.Globalization.CultureInfo("en-US")
            : new System.Globalization.CultureInfo("id-ID");
        var monthStart = new DateTime(_displayedCalendarYear, _displayedCalendarMonth, 1);
        CalendarMonthTitleText.Text = monthStart.ToString("MMMM yyyy", calCulture);

        CalendarDayHeadersGrid.Children.Clear();
        string[] dayLetters = loc.IsEnglish
            ? ["S", "M", "T", "W", "T", "F", "S"]
            : ["M", "S", "S", "R", "K", "J", "S"];
        foreach (var d in dayLetters)
        {
            CalendarDayHeadersGrid.Children.Add(new TextBlock
            {
                Text = d,
                Foreground = BrushCache.Get(Color.FromRgb(0x64, 0x74, 0x8B)),
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center
            });
        }

        CalendarDaysMatrix.Children.Clear();
        var cells = _calendarService.GenerateMonthGrid(_displayedCalendarYear, _displayedCalendarMonth, _selectedCalendarDate);
        Color accent = _getAccentColor();

        foreach (var cell in cells)
        {
            var border = new Border
            {
                Width = 26,
                Height = 23,
                CornerRadius = new CornerRadius(cell.IsToday || cell.IsSelected ? 7 : 5),
                Margin = new Thickness(1),
                Cursor = Cursors.Hand,
                Background = cell.IsToday
                    ? BrushCache.Get(accent)
                    : (cell.IsSelected
                        ? BrushCache.Get(Color.FromArgb(46, accent.R, accent.G, accent.B))
                        : Brushes.Transparent),
                BorderBrush = cell.IsSelected && !cell.IsToday
                    ? BrushCache.Get(Color.FromArgb(145, accent.R, accent.G, accent.B))
                    : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            stack.Children.Add(new TextBlock
            {
                Text = cell.DayNumber.ToString(),
                FontSize = 9.5,
                FontWeight = cell.IsToday || cell.IsSelected ? FontWeights.Bold : FontWeights.Normal,
                Foreground = cell.IsToday
                    ? Brushes.Black
                    : (cell.IsCurrentMonth
                        ? BrushCache.Get(Color.FromRgb(0xF8, 0xFA, 0xFC))
                        : BrushCache.Get(Color.FromRgb(0x47, 0x55, 0x69))),
                HorizontalAlignment = HorizontalAlignment.Center
            });

            if (cell.HasEvents)
            {
                stack.Children.Add(new Ellipse
                {
                    Width = 3.2,
                    Height = 3.2,
                    Margin = new Thickness(0, 1, 0, 0),
                    Fill = cell.IsToday ? Brushes.Black : BrushCache.Get(accent),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            border.Child = stack;
            DateOnly clickedDate = cell.Date;
            border.MouseLeftButtonUp += (_, _) =>
            {
                _selectedCalendarDate = clickedDate;
                _displayedCalendarYear = clickedDate.Year;
                _displayedCalendarMonth = clickedDate.Month;
                Refresh();
            };

            CalendarDaysMatrix.Children.Add(border);
        }
    }

    private void RefreshScheduleUi()
    {
        ScheduleItemsStack.Children.Clear();

        var loc = LocalizationService.Instance;
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_selectedCalendarDate == today)
        {
            AgendaHeaderTitleText.Text = loc.Get("Cal_AgendaTitle");
        }
        else
        {
            var calCulture = loc.IsEnglish
                ? new System.Globalization.CultureInfo("en-US")
                : new System.Globalization.CultureInfo("id-ID");
            string dateLabel = _selectedCalendarDate.ToDateTime(TimeOnly.MinValue).ToString("dd MMM yyyy", calCulture);
            AgendaHeaderTitleText.Text = loc.IsEnglish ? $"Agenda • {dateLabel}" : $"Jadwal • {dateLabel}";
        }

        var itemsForDay = _calendarService.GetItemsForDate(_selectedCalendarDate);
        if (itemsForDay.Count == 0)
        {
            ScheduleItemsStack.Children.Add(new TextBlock
            {
                Text = loc.IsEnglish
                    ? "No agenda for this date yet. Click '+ Add' to create a schedule."
                    : "Belum ada agenda untuk tanggal ini. Klik '+ Tambah' untuk membuat jadwal.",
                Foreground = BrushCache.Get(Color.FromRgb(0x94, 0xA3, 0xB8)),
                FontSize = 10.5,
                Margin = new Thickness(0, 10, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var item in itemsForDay)
        {
            var card = new Border
            {
                Background = BrushCache.Get(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
                BorderBrush = BrushCache.Get(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 5)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var topRow = new StackPanel { Orientation = Orientation.Horizontal };

            var catBorder = new Border
            {
                Background = BrushCache.Get(Color.FromArgb(0x22, 0x38, 0xBD, 0xF8)),
                BorderBrush = BrushCache.Get(Color.FromArgb(0x40, 0x38, 0xBD, 0xF8)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 6, 0)
            };
            catBorder.Child = new TextBlock
            {
                Text = item.Category,
                Foreground = BrushCache.Get(Color.FromRgb(0x38, 0xBD, 0xF8)),
                FontSize = 9,
                FontWeight = FontWeights.Bold
            };
            topRow.Children.Add(catBorder);

            topRow.Children.Add(new TextBlock
            {
                Text = item.Time,
                Foreground = BrushCache.Get(Color.FromRgb(0x94, 0xA3, 0xB8)),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            leftStack.Children.Add(topRow);

            var titleTb = new TextBlock
            {
                Text = item.Title,
                Foreground = item.IsCompleted
                    ? BrushCache.Get(Color.FromRgb(0x64, 0x74, 0x8B))
                    : BrushCache.Get(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (item.IsCompleted) titleTb.TextDecorations = TextDecorations.Strikethrough;
            leftStack.Children.Add(titleTb);

            grid.Children.Add(leftStack);
            Grid.SetColumn(leftStack, 0);

            var actionsStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var checkBtn = new Button
            {
                Style = TryFindResource("IslandIconButtonStyle") as Style,
                Padding = new Thickness(5, 3, 5, 3),
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = item.IsCompleted ? "Tandai Belum Selesai" : "Tandai Selesai"
            };
            checkBtn.Click += (_, _) => _calendarService.ToggleScheduleItem(item.Id);
            checkBtn.Content = new Path
            {
                Data = TryFindResource(item.IsCompleted ? "GeomCheckCircle" : "GeomCircleOutline") as Geometry,
                Width = 11,
                Height = 11,
                Stretch = Stretch.Uniform,
                Fill = item.IsCompleted
                    ? BrushCache.Get(Color.FromRgb(0x22, 0xC5, 0x5E))
                    : BrushCache.Get(Color.FromRgb(0x94, 0xA3, 0xB8))
            };
            actionsStack.Children.Add(checkBtn);

            var delBtn = new Button
            {
                Style = TryFindResource("IslandIconButtonStyle") as Style,
                Padding = new Thickness(5, 3, 5, 3),
                ToolTip = "Hapus Jadwal"
            };
            delBtn.Click += (_, _) => _calendarService.DeleteScheduleItem(item.Id);
            delBtn.Content = new Path
            {
                Data = TryFindResource("GeomTrash") as Geometry,
                Width = 10,
                Height = 10,
                Stretch = Stretch.Uniform,
                Fill = BrushCache.Get(Color.FromRgb(0xFB, 0x71, 0x85))
            };
            actionsStack.Children.Add(delBtn);

            grid.Children.Add(actionsStack);
            Grid.SetColumn(actionsStack, 1);

            card.Child = grid;
            ScheduleItemsStack.Children.Add(card);
        }
    }
}
