using System.Runtime.InteropServices;
using System.Text;

namespace WindowsDynamicIsland.Core;

public static class Win32Interop
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_TOPMOST = 0x00000008;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_TRANSPARENT = 0x00000020;

    public const int WM_NCHITTEST = 0x0084;
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int MA_ACTIVATE = 1;
    public const int WM_USER_TRAY = 0x0400 + 101;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_LBUTTONDBLCLK = 0x0203;
    public const int WM_DESTROY = 0x0002;
    public const int WM_CLOSE = 0x0010;
    public const int WM_QUERYENDSESSION = 0x0011;
    public const int WM_ENDSESSION = 0x0016;
    public const int WM_DISPLAYCHANGE = 0x007E;
    public const int WM_DPICHANGED = 0x02E0;
    public const int WM_SETTINGCHANGE = 0x001A;
    public const int WM_POWERBROADCAST = 0x0218;
    public const int WM_HOTKEY = 0x0312;

    // Keep Awake / Caffeine Mode (Native Win32 Power Execution State)
    public const uint ES_CONTINUOUS = 0x80000000;
    public const uint ES_SYSTEM_REQUIRED = 0x00000001;
    public const uint ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint SetThreadExecutionState(uint esFlags);

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_NOREPEAT = 0x4000;
    public const int VK_SPACE = 0x20;

    public const int HOTKEY_ID_SPOTLIGHT = 9001;

    public const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    public const int HTTRANSPARENT = -1;

    public const uint WDA_NONE = 0x00000000;
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    private static IntPtr _lastCheckedFgHwnd;
    private static bool _lastCheckedFgIsScreenshot;
    private static long _lastCheckedFgTick;
    private static long _lastFindWindowTick;
    private static bool _cachedFindWindowResult;

    /// <summary>
    /// Detects whether a screenshot overlay or snipping application is currently active
    /// via non-intrusive window class and foreground process checks (zero keyboard hooks/polling).
    /// </summary>
    public static bool IsScreenshotSessionActive()
    {
        long nowTick = Environment.TickCount64;

        // 1. Check known Windows 10/11 Snipping Overlay window classes directly (cached 150ms for zero lag & low CPU)
        if ((nowTick - _lastFindWindowTick) > 150)
        {
            _lastFindWindowTick = nowTick;
            IntPtr clipWnd = FindWindow("ScreenClippingWindowClass", null);
            if (clipWnd != IntPtr.Zero && IsWindowVisible(clipWnd))
            {
                _cachedFindWindowResult = true;
                return true;
            }

            IntPtr snipToolbarWnd = FindWindow("Microsoft-Windows-SnipperToolbar", null);
            if (snipToolbarWnd != IntPtr.Zero && IsWindowVisible(snipToolbarWnd))
            {
                _cachedFindWindowResult = true;
                return true;
            }
            _cachedFindWindowResult = false;
        }
        else if (_cachedFindWindowResult)
        {
            return true;
        }

        // 2. Check Foreground Window process & class name (cached per HWND — an HWND never changes its owning process)
        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            if (fg == _lastCheckedFgHwnd)
            {
                if (_lastCheckedFgIsScreenshot) return true;
            }
            else
            {
                _lastCheckedFgHwnd = fg;
                _lastCheckedFgTick = nowTick;
                _lastCheckedFgIsScreenshot = IsWindowScreenshotTool(fg);
                if (_lastCheckedFgIsScreenshot) return true;
            }
        }

        return false;
    }

    private static bool IsWindowScreenshotTool(IntPtr hWnd)
    {
        try
        {
            var classSb = new StringBuilder(64);
            GetClassName(hWnd, classSb, 64);
            string cls = classSb.ToString();

            if (cls is "ScreenClippingWindowClass" or "Microsoft-Windows-SnipperToolbar" or "Lightshot.MainWindow")
                return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == 0) return false;

            // Fast native OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION) instead of heavy Process.GetProcessById
            string? exePath = GetProcessExecutablePath((int)pid);
            if (string.IsNullOrEmpty(exePath)) return false;

            string name = System.IO.Path.GetFileNameWithoutExtension(exePath);
            if (string.IsNullOrEmpty(name)) return false;

            return name.Equals("ScreenClippingHost", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("ScreenSketch", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Lightshot", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("ShareX", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Greenshot", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Flameshot", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public sealed record MonitorBoundsInfo(
        IntPtr HMonitor,
        RECT BoundsPx,
        RECT WorkAreaPx,
        bool IsPrimary,
        double ScaleFactor);

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private static IReadOnlyList<MonitorBoundsInfo>? _cachedMonitors;
    private static long _cachedMonitorsTick;

    public static void InvalidateMonitorCache()
    {
        _cachedMonitors = null;
        _cachedMonitorsTick = 0;
    }

    public static IReadOnlyList<MonitorBoundsInfo> GetAllMonitors()
    {
        long now = Environment.TickCount64;
        var cached = _cachedMonitors;
        if (cached != null && (now - _cachedMonitorsTick) < 30_000)
        {
            return cached;
        }

        var list = new List<MonitorBoundsInfo>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(hMon, ref mi))
                {
                    bool isPrimary = (mi.dwFlags & 1) != 0;
                    double scale = 1.0;
                    try
                    {
                        if (GetDpiForMonitor(hMon, 0, out uint dpiX, out _) == 0 && dpiX > 0)
                        {
                            scale = dpiX / 96.0;
                        }
                    }
                    catch
                    {
                        scale = 1.0;
                    }

                    list.Add(new MonitorBoundsInfo(hMon, mi.rcMonitor, mi.rcWork, isPrimary, scale));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // Ignore display enumeration fallback failures
        }

        // Keep primary first, then left-to-right physical order
        var ordered = list
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.BoundsPx.Left)
            .ThenBy(m => m.BoundsPx.Top)
            .ToList();

        if (ordered.Count > 0)
        {
            _cachedMonitors = ordered;
            _cachedMonitorsTick = now;
        }
        return ordered;
    }

    public static MonitorBoundsInfo? ResolveTargetMonitor(string mode)
    {
        var monitors = GetAllMonitors();
        if (monitors.Count == 0) return null;

        if (string.Equals(mode, "FollowCursor", StringComparison.OrdinalIgnoreCase) &&
            GetCursorPos(out var pt))
        {
            IntPtr hCursorMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
            var hit = monitors.FirstOrDefault(m => m.HMonitor == hCursorMon);
            if (hit != null) return hit;
        }

        if (string.Equals(mode, "Monitor2", StringComparison.OrdinalIgnoreCase) && monitors.Count >= 2)
        {
            return monitors[1];
        }

        if (string.Equals(mode, "Monitor3", StringComparison.OrdinalIgnoreCase) && monitors.Count >= 3)
        {
            return monitors[2];
        }

        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    /// <summary>
    /// Checks if the user's active foreground application has its titlebar/tabs at the top center of the monitor
    /// where the Dynamic Island resides.
    /// </summary>
    public static bool IsForegroundAppOccupyingTopBar(IntPtr ownHwnd, RECT monitorBoundsPx)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == ownHwnd) return false;

        var classSb = new StringBuilder(64);
        GetClassName(fg, classSb, 64);
        string cls = classSb.ToString();

        // Ignore desktop background and taskbar shells
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        if (GetWindowRect(fg, out var rect))
        {
            int centerPx = monitorBoundsPx.Left + ((monitorBoundsPx.Right - monitorBoundsPx.Left) / 2);
            bool coversTopEdge = rect.Top <= (monitorBoundsPx.Top + 48) && rect.Bottom > (monitorBoundsPx.Top + 120);
            bool coversHorizontalCenter = rect.Left <= (centerPx + 120) && rect.Right >= (centerPx - 120);
            return coversTopEdge && coversHorizontalCenter;
        }

        return false;
    }

    public static bool IsForegroundAppOccupyingTopBar(IntPtr ownHwnd, int screenWidthPx)
        => IsForegroundAppOccupyingTopBar(ownHwnd, new RECT { Left = 0, Top = 0, Right = screenWidthPx, Bottom = 1080 });

    // Full-screen game & presentation detection
    public enum QUERY_USER_NOTIFICATION_STATE
    {
        QUNS_NOT_PRESENT = 1,
        QUNS_BUSY = 2,
        QUNS_RUNNING_D3D_FULL_SCREEN = 3,
        QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5,
        QUNS_QUIET_TIME = 6,
        QUNS_APP = 7
    }

    [DllImport("shell32.dll")]
    public static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    public static bool IsFullScreenAppActive(IntPtr ownHwnd = default, IntPtr targetMonitor = default)
    {
        // Always inspect the active foreground window FIRST so a stale QUNS_RUNNING_D3D_FULL_SCREEN
        // flag after exiting/alt-tabbing out of a non-native resolution game never keeps the island hidden on Desktop.
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == ownHwnd || IsIconic(fg) || !IsWindowVisible(fg))
        {
            return false;
        }

        var classSb = new StringBuilder(64);
        GetClassName(fg, classSb, 64);
        string cls = classSb.ToString();
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
        {
            return false;
        }

        IntPtr fgMonitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        if (fgMonitor == IntPtr.Zero) return false;
        if (targetMonitor != IntPtr.Zero && fgMonitor != targetMonitor)
        {
            return false;
        }

        if (SHQueryUserNotificationState(out var state) == 0 &&
            state == QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
        {
            return true;
        }

        // Detect Borderless Fullscreen (games, YouTube/MPC-HC/VLC fullscreen, Remote Desktop, etc.)
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(fgMonitor, ref mi) || !GetWindowRect(fg, out var rect))
        {
            return false;
        }

        int monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
        int monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
        int winW = rect.Right - rect.Left;
        int winH = rect.Bottom - rect.Top;

        return monW > 0 && monH > 0 &&
               rect.Left <= mi.rcMonitor.Left + 2 &&
               rect.Top <= mi.rcMonitor.Top + 2 &&
               winW >= monW - 4 &&
               winH >= monH - 4;
    }

    // System Power Status (Battery)
    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    // Shell_NotifyIcon for ultra-lightweight native System Tray Icon
    public const int NIF_MESSAGE = 0x00000001;
    public const int NIF_ICON = 0x00000002;
    public const int NIF_TIP = 0x00000004;
    public const int NIM_ADD = 0x00000000;
    public const int NIM_DELETE = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int ExtractIconEx(string lpszFile, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, int nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    public static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

    public static readonly IntPtr IDI_APPLICATION = new(32512);

    // System CPU & Physical RAM Telemetry (Zero-Overhead Native Win32)
    [StructLayout(LayoutKind.Sequential)]
    public struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;

        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    // SHGetFileInfo for extracting icons from .exe, .lnk, and folders
    public const uint SHGFI_ICON = 0x000000100;
    public const uint SHGFI_LARGEICON = 0x000000000;
    public const uint SHGFI_SMALLICON = 0x000000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    // Process image name helper for sandboxed/protected child processes
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, [Out] System.Text.StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    public static string? GetProcessExecutablePath(int processId)
    {
        if (processId <= 0) return null;
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new System.Text.StringBuilder(1024);
            int size = sb.Capacity;
            if (QueryFullProcessImageName(h, 0, sb, ref size))
            {
                return sb.ToString();
            }
            return null;
        }
        finally
        {
            CloseHandle(h);
        }
    }
}
