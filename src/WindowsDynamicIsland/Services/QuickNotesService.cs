using System.IO;
using System.Text.Json;
using WindowsDynamicIsland.Core;

namespace WindowsDynamicIsland.Services;

public sealed class QuickNoteItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string AccentHex { get; set; } = "#38BDF8";
    public bool IsPinned { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class QuickNotesService : IDisposable
{
    public static readonly string[] PaletteHexes =
    [
        "#38BDF8", // Cyan
        "#34D399", // Emerald
        "#FBBF24", // Amber
        "#FB7185", // Rose
        "#C084FC"  // Violet
    ];

    private readonly string _notesPath;
    private readonly object _lock = new();
    private readonly List<QuickNoteItem> _notes = [];
    private CancellationTokenSource? _saveDebounceCts;
    private bool _disposed;

    public event Action? NotesChanged;

    public QuickNotesService(string? customPath = null)
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsDynamicIsland");
        Directory.CreateDirectory(dir);
        _notesPath = customPath ?? Path.Combine(dir, "quick_notes.json");
        Load();
    }

    public IReadOnlyList<QuickNoteItem> GetOrderedNotes()
    {
        lock (_lock)
        {
            return _notes
                .OrderByDescending(n => n.IsPinned)
                .ThenByDescending(n => n.UpdatedAtUtc)
                .ToList();
        }
    }

    public QuickNoteItem? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (_lock)
        {
            return _notes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));
        }
    }

    public QuickNoteItem CreateNote(string title = "", string content = "", string? accentHex = null)
    {
        string color = !string.IsNullOrWhiteSpace(accentHex) ? accentHex : PaletteHexes[_notes.Count % PaletteHexes.Length];
        var item = new QuickNoteItem
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            Title = title.Trim(),
            Content = content,
            AccentHex = color,
            IsPinned = false,
            UpdatedAtUtc = DateTime.UtcNow
        };

        lock (_lock)
        {
            _notes.Insert(0, item);
        }

        ScheduleSave();
        NotesChanged?.Invoke();
        return item;
    }

    public QuickNoteItem AddQuickNoteFromText(string rawText)
    {
        string trimmed = (rawText ?? string.Empty).Trim();
        string title;
        string body;
        int nl = trimmed.IndexOf('\n');
        if (nl > 0)
        {
            title = trimmed[..nl].Trim();
            body = trimmed[(nl + 1)..].Trim();
        }
        else
        {
            title = trimmed.Length > 34 ? trimmed[..34].Trim() + "..." : trimmed;
            body = trimmed;
        }

        return CreateNote(title, body);
    }

    public void UpdateNote(string id, string title, string content, string? accentHex = null)
    {
        bool changed = false;
        lock (_lock)
        {
            var note = _notes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));
            if (note != null)
            {
                string nextTitle = (title ?? string.Empty).Trim();
                string nextContent = content ?? string.Empty;
                string nextAccent = !string.IsNullOrWhiteSpace(accentHex) ? accentHex : note.AccentHex;

                if (note.Title != nextTitle || note.Content != nextContent || note.AccentHex != nextAccent)
                {
                    note.Title = nextTitle;
                    note.Content = nextContent;
                    note.AccentHex = nextAccent;
                    note.UpdatedAtUtc = DateTime.UtcNow;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            ScheduleSave();
            NotesChanged?.Invoke();
        }
    }

    public bool TogglePin(string id)
    {
        bool newPin = false;
        bool found = false;
        lock (_lock)
        {
            var note = _notes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));
            if (note != null)
            {
                note.IsPinned = !note.IsPinned;
                note.UpdatedAtUtc = DateTime.UtcNow;
                newPin = note.IsPinned;
                found = true;
            }
        }

        if (found)
        {
            ScheduleSave();
            NotesChanged?.Invoke();
        }
        return newPin;
    }

    public bool DeleteNote(string id)
    {
        bool removed;
        lock (_lock)
        {
            int idx = _notes.FindIndex(n => string.Equals(n.Id, id, StringComparison.Ordinal));
            removed = idx >= 0;
            if (removed)
            {
                _notes.RemoveAt(idx);
            }
        }

        if (removed)
        {
            ScheduleSave();
            NotesChanged?.Invoke();
        }
        return removed;
    }

    public string? ExportNoteToDesktop(string id)
    {
        QuickNoteItem? note = GetById(id);
        if (note == null) return null;

        try
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string safeTitle = string.Concat((string.IsNullOrWhiteSpace(note.Title) ? "QuickNote" : note.Title)
                .Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
            if (safeTitle.Length > 36) safeTitle = safeTitle[..36];
            string filePath = Path.Combine(desktop, $"{safeTitle}_{DateTime.Now:yyyyMMdd_HHmm}.txt");
            string text = string.IsNullOrWhiteSpace(note.Title)
                ? note.Content
                : $"{note.Title}{Environment.NewLine}{new string('-', Math.Min(40, note.Title.Length))}{Environment.NewLine}{note.Content}";
            File.WriteAllText(filePath, text);
            return filePath;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("QuickNotesService", "Failed exporting note", ex);
            return null;
        }
    }

    public void FlushSave()
    {
        try
        {
            _saveDebounceCts?.Cancel();
            SaveImmediate();
        }
        catch { }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_notesPath))
            {
                string json = File.ReadAllText(_notesPath);
                var loaded = JsonSerializer.Deserialize<List<QuickNoteItem>>(json);
                if (loaded != null)
                {
                    lock (_lock)
                    {
                        _notes.Clear();
                        _notes.AddRange(loaded);
                    }
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("QuickNotesService", "Failed loading quick notes", ex);
        }

        // Seed 1 crisp welcome note when empty
        lock (_lock)
        {
            if (_notes.Count == 0)
            {
                bool en = LocalizationService.Instance.IsEnglish;
                _notes.Add(new QuickNoteItem
                {
                    Title = en ? "Quick Scratchpad" : "Catatan Cepat",
                    Content = en
                        ? "Jot down ideas, links, or reminders right inside Dynamic Island.\nTip: Press Alt+Space and type 'note <text>' to capture instantly."
                        : "Catat ide, tautan, atau pengingat langsung di Dynamic Island.\nTip: Tekan Alt+Spasi lalu ketik 'note <teks>' untuk menyimpan instan.",
                    AccentHex = "#38BDF8",
                    IsPinned = true,
                    UpdatedAtUtc = DateTime.UtcNow
                });
            }
        }
    }

    private void ScheduleSave()
    {
        if (_disposed) return;
        try
        {
            _saveDebounceCts?.Cancel();
            _saveDebounceCts?.Dispose();
            var cts = new CancellationTokenSource();
            _saveDebounceCts = cts;
            CancellationToken token = cts.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(350, token).ConfigureAwait(false);
                    if (!token.IsCancellationRequested)
                    {
                        SaveImmediate();
                    }
                }
                catch (OperationCanceledException) { }
            }, token);
        }
        catch { }
    }

    private void SaveImmediate()
    {
        try
        {
            List<QuickNoteItem> snapshot;
            lock (_lock)
            {
                snapshot = _notes.ToList();
            }

            string json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
            string tmp = _notesPath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _notesPath, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("QuickNotesService", "Failed saving quick notes", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        FlushSave();
        try { _saveDebounceCts?.Dispose(); } catch { }
    }
}
