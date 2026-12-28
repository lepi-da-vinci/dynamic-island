using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WindowsDynamicIsland.Core;
using WindowsDynamicIsland.Services;

namespace WindowsDynamicIsland.UI.Tabs;

public partial class QuickNotesTabView : UserControl
{
    private readonly QuickNotesService _notesService;
    private readonly Action<ToastPayload> _triggerToast;
    private readonly Action<Control?> _forceActivateAndFocus;

    private string? _selectedNoteId;
    private bool _suppressEditorEvents;

    public QuickNotesTabView(
        QuickNotesService notesService,
        Action<ToastPayload> triggerToast,
        Action<Control?> forceActivateAndFocus)
    {
        _notesService = notesService;
        _triggerToast = triggerToast;
        _forceActivateAndFocus = forceActivateAndFocus;
        InitializeComponent();
        BuildColorSwatches();
        Refresh();
    }

    public void Refresh()
    {
        var notes = _notesService.GetOrderedNotes();
        if (notes.Count == 0)
        {
            var fresh = _notesService.CreateNote(string.Empty, string.Empty, "#38BDF8");
            notes = [fresh];
        }

        if (string.IsNullOrWhiteSpace(_selectedNoteId) || notes.All(n => n.Id != _selectedNoteId))
        {
            _selectedNoteId = notes[0].Id;
        }

        RebuildNotesList(notes);
        BindSelectedNote(notes.First(n => n.Id == _selectedNoteId));
    }

    public void SelectNote(string noteId)
    {
        _selectedNoteId = noteId;
        Refresh();
    }

    private void RebuildNotesList(IReadOnlyList<QuickNoteItem> notes)
    {
        NotesListPanel.Children.Clear();
        bool en = LocalizationService.Instance.IsEnglish;

        foreach (var note in notes)
        {
            bool isSelected = string.Equals(note.Id, _selectedNoteId, StringComparison.Ordinal);
            Color accentColor = ParseHex(note.AccentHex);

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 5.5, 7, 5.5),
                Margin = new Thickness(0, 0, 0, 4.5),
                Cursor = Cursors.Hand,
                Background = isSelected
                    ? BrushCache.Get(Color.FromArgb(44, accentColor.R, accentColor.G, accentColor.B))
                    : BrushCache.Get(Color.FromArgb(14, 255, 255, 255)),
                BorderBrush = isSelected
                    ? BrushCache.Get(Color.FromArgb(120, accentColor.R, accentColor.G, accentColor.B))
                    : BrushCache.Get(Color.FromArgb(24, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Fill = BrushCache.Get(accentColor),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(dot, 0);
            row.Children.Add(dot);

            string titleDisplay = !string.IsNullOrWhiteSpace(note.Title)
                ? note.Title
                : (!string.IsNullOrWhiteSpace(note.Content)
                    ? note.Content.Split('\n')[0].Trim()
                    : (en ? "Untitled Note" : "Tanpa Judul"));

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock
            {
                Text = titleDisplay,
                Foreground = isSelected ? Brushes.White : BrushCache.Get(Color.FromRgb(226, 232, 240)),
                FontSize = 10.2,
                FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            textStack.Children.Add(new TextBlock
            {
                Text = note.UpdatedAtUtc.ToLocalTime().ToString("HH:mm • d MMM"),
                Foreground = BrushCache.Get(Color.FromRgb(100, 116, 139)),
                FontSize = 8.5,
                Margin = new Thickness(0, 1, 0, 0)
            });
            Grid.SetColumn(textStack, 1);
            row.Children.Add(textStack);

            if (note.IsPinned)
            {
                var pinGeom = Application.Current?.TryFindResource("GeomPin") as Geometry;
                if (pinGeom != null)
                {
                    var pinPath = new Path
                    {
                        Data = pinGeom,
                        Width = 8.5,
                        Height = 8.5,
                        Stretch = Stretch.Uniform,
                        Fill = BrushCache.Get(accentColor),
                        Margin = new Thickness(4, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(pinPath, 2);
                    row.Children.Add(pinPath);
                }
            }

            card.Child = row;
            string capturedId = note.Id;
            card.MouseLeftButtonUp += (_, _) =>
            {
                _selectedNoteId = capturedId;
                Refresh();
            };

            NotesListPanel.Children.Add(card);
        }
    }

    private void BindSelectedNote(QuickNoteItem note)
    {
        _suppressEditorEvents = true;
        try
        {
            Color accent = ParseHex(note.AccentHex);
            ActiveNoteAccentDot.Fill = BrushCache.Get(accent);
            NoteTitleTextBox.Text = note.Title;
            NoteBodyTextBox.Text = note.Content;

            NoteTitlePlaceholder.Visibility = string.IsNullOrEmpty(note.Title) ? Visibility.Visible : Visibility.Collapsed;
            NoteBodyPlaceholder.Visibility = string.IsNullOrEmpty(note.Content) ? Visibility.Visible : Visibility.Collapsed;

            PinNoteIcon.Fill = note.IsPinned
                ? BrushCache.Get(accent)
                : BrushCache.Get(Color.FromRgb(148, 163, 184));

            UpdateStats(note.Content);
            HighlightActiveSwatch(note.AccentHex);
        }
        finally
        {
            _suppressEditorEvents = false;
        }
    }

    private void BuildColorSwatches()
    {
        ColorSwatchesPanel.Children.Clear();
        foreach (string hex in QuickNotesService.PaletteHexes)
        {
            Color c = ParseHex(hex);
            var btn = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                Background = BrushCache.Get(c),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1.6),
                Margin = new Thickness(0, 0, 5, 0),
                Cursor = Cursors.Hand,
                Tag = hex
            };

            string capturedHex = hex;
            btn.MouseLeftButtonUp += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(_selectedNoteId)) return;
                _notesService.UpdateNote(_selectedNoteId, NoteTitleTextBox.Text, NoteBodyTextBox.Text, capturedHex);
                Refresh();
            };

            ColorSwatchesPanel.Children.Add(btn);
        }
    }

    private void HighlightActiveSwatch(string activeHex)
    {
        foreach (var child in ColorSwatchesPanel.Children)
        {
            if (child is Border b && b.Tag is string hex)
            {
                bool active = string.Equals(hex, activeHex, StringComparison.OrdinalIgnoreCase);
                b.BorderBrush = active ? Brushes.White : Brushes.Transparent;
                b.Opacity = active ? 1.0 : 0.62;
            }
        }
    }

    private void UpdateStats(string content)
    {
        string text = content ?? string.Empty;
        int chars = text.Length;
        int words = string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Length;
        bool en = LocalizationService.Instance.IsEnglish;
        NoteStatsText.Text = en ? $"{words}w • {chars}c" : $"{words} kata • {chars} kar";
    }

    private void OnEditorBoxMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Control ctrl)
        {
            _forceActivateAndFocus(ctrl);
        }
    }

    private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEditorEvents || string.IsNullOrWhiteSpace(_selectedNoteId)) return;

        NoteTitlePlaceholder.Visibility = string.IsNullOrEmpty(NoteTitleTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        NoteBodyPlaceholder.Visibility = string.IsNullOrEmpty(NoteBodyTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        _notesService.UpdateNote(_selectedNoteId, NoteTitleTextBox.Text, NoteBodyTextBox.Text);
        UpdateStats(NoteBodyTextBox.Text);
        RebuildNotesList(_notesService.GetOrderedNotes());
    }

    private void OnNewNoteClick(object sender, RoutedEventArgs e)
    {
        var created = _notesService.CreateNote(string.Empty, string.Empty);
        _selectedNoteId = created.Id;
        Refresh();
        _forceActivateAndFocus(NoteTitleTextBox);
    }

    private void OnPinNoteClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedNoteId)) return;
        _notesService.TogglePin(_selectedNoteId);
        Refresh();
    }

    private void OnCopyNoteClick(object sender, RoutedEventArgs e)
    {
        string payload = string.IsNullOrWhiteSpace(NoteTitleTextBox.Text)
            ? NoteBodyTextBox.Text
            : $"{NoteTitleTextBox.Text}\n{NoteBodyTextBox.Text}".Trim();

        if (string.IsNullOrWhiteSpace(payload)) return;
        try
        {
            Clipboard.SetText(payload);
            _triggerToast(new ToastPayload(
                Icon: "CLIPBOARD",
                Title: LocalizationService.Instance.Get("Notes_CopiedToast", "Note copied to clipboard"),
                Subtitle: NoteTitleTextBox.Text.Length > 0 ? NoteTitleTextBox.Text : "Quick Notes",
                AccentHex: "#38BDF8",
                Duration: TimeSpan.FromSeconds(2.0)));
        }
        catch { }
    }

    private void OnExportNoteClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedNoteId)) return;
        string? exported = _notesService.ExportNoteToDesktop(_selectedNoteId);
        if (!string.IsNullOrWhiteSpace(exported))
        {
            _triggerToast(new ToastPayload(
                Icon: "FOLDER",
                Title: LocalizationService.Instance.Get("Notes_ExportedToast", "Note exported to Desktop"),
                Subtitle: System.IO.Path.GetFileName(exported),
                AccentHex: "#34D399",
                Duration: TimeSpan.FromSeconds(2.6)));
        }
    }

    private void OnDeleteNoteClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedNoteId)) return;
        _notesService.DeleteNote(_selectedNoteId);
        _selectedNoteId = null;
        Refresh();
    }

    private static Color ParseHex(string hex)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return Color.FromRgb(56, 189, 248);
        }
    }
}
