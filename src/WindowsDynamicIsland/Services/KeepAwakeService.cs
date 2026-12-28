using WindowsDynamicIsland.Core;

namespace WindowsDynamicIsland.Services;

/// <summary>
/// Native Win32 Keep-Awake (Caffeine) controller using kernel32 SetThreadExecutionState.
/// Prevents display dimming and system sleep cleanly with zero polling overhead.
/// </summary>
public sealed class KeepAwakeService : IDisposable
{
    private bool _isActive;
    private DateTime? _expiresAtUtc;
    private bool _disposed;

    public bool IsActive => _isActive;
    public DateTime? ExpiresAtUtc => _expiresAtUtc;

    public event Action<bool>? StateChanged;

    public bool Toggle(TimeSpan? duration = null)
    {
        if (_isActive && duration == null)
        {
            Disable();
            return false;
        }

        Enable(duration);
        return true;
    }

    public void Enable(TimeSpan? duration = null)
    {
        if (_disposed) return;
        _isActive = true;
        _expiresAtUtc = duration.HasValue && duration.Value > TimeSpan.Zero
            ? DateTime.UtcNow.Add(duration.Value)
            : null;

        ApplyExecutionState(active: true);
        StateChanged?.Invoke(true);
    }

    public void Disable()
    {
        if (!_isActive && _expiresAtUtc == null) return;
        _isActive = false;
        _expiresAtUtc = null;
        ApplyExecutionState(active: false);
        StateChanged?.Invoke(false);
    }

    /// <summary>
    /// Called from the 1-second timer to enforce optional timed expiration and refresh Win32 execution state.
    /// </summary>
    public void TickOneSecond()
    {
        if (!_isActive) return;

        if (_expiresAtUtc.HasValue && DateTime.UtcNow >= _expiresAtUtc.Value)
        {
            Disable();
            return;
        }

        // Re-assert display + system active on the UI thread (same thread that owns ES_CONTINUOUS)
        ApplyExecutionState(active: true);
    }

    public string GetStatusLabel()
    {
        if (!_isActive)
        {
            return LocalizationService.Instance.IsEnglish ? "Off" : "Mati";
        }

        if (_expiresAtUtc.HasValue)
        {
            TimeSpan rem = _expiresAtUtc.Value - DateTime.UtcNow;
            if (rem.TotalMinutes >= 1)
            {
                return $"{(int)Math.Ceiling(rem.TotalMinutes)}m";
            }
            return $"{Math.Max(1, (int)rem.TotalSeconds)}s";
        }

        return LocalizationService.Instance.IsEnglish ? "Awake" : "Aktif";
    }

    private static void ApplyExecutionState(bool active)
    {
        try
        {
            uint flags = active
                ? (Win32Interop.ES_CONTINUOUS | Win32Interop.ES_DISPLAY_REQUIRED | Win32Interop.ES_SYSTEM_REQUIRED)
                : Win32Interop.ES_CONTINUOUS;
            Win32Interop.SetThreadExecutionState(flags);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disable();
    }
}
