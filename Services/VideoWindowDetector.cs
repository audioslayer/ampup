using System.Runtime.InteropServices;
using System.Text;
using AmpUp.Core;

namespace AmpUp.Services;

/// <summary>
/// Answers "is a browser or video player fullscreen on this monitor right now?" for
/// Screen Sync's Auto crop. It looks at the window on top of that monitor rather than
/// the active window, so a video keeps its crop while you work on another screen.
/// </summary>
internal static class VideoWindowDetector
{
    /// <summary>Browsers and video players whose fullscreen video gets pillarbox / letterbox bars.</summary>
    internal static readonly HashSet<string> VideoProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc", "librewolf", "waterfox",
        "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "mpv", "potplayer", "potplayermini64",
        "wmplayer", "video.ui", "microsoft.media.player", "netflix", "plex", "plex htpc", "kodi", "stremio", "jellyfin media player",
    };

    // Shell / overlay windows that can span a monitor without being what you're looking at.
    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "textinputhost", "shellexperiencehost", "searchhost", "startmenuexperiencehost",
        "nvidia overlay", "nvcontainer", "gamebar", "gamebarftserver",
    };

    private static readonly Dictionary<uint, string> _processNames = new();

    /// <param name="monitorIndex">Index into Screen.AllScreens.</param>
    public static bool IsVideoFullscreenOn(int monitorIndex)
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (monitorIndex < 0 || monitorIndex >= screens.Length) return false;
        var mon = screens[monitorIndex].Bounds;
        long monArea = (long)mon.Width * mon.Height;
        if (monArea <= 0) return false;

        IntPtr top = IntPtr.Zero;
        uint ownPid = (uint)Environment.ProcessId;

        // Top-level windows come back in z-order, topmost first. The first sizable window
        // covering this monitor is what's on screen there.
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || IsCloaked(hwnd)) return true;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((ex & (WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW)) != 0) return true;
            if (!GetWindowRect(hwnd, out var r)) return true;

            long w = Math.Min(r.Right, mon.Right) - Math.Max(r.Left, mon.Left);
            long h = Math.Min(r.Bottom, mon.Bottom) - Math.Max(r.Top, mon.Top);
            if (w <= 0 || h <= 0 || w * h * 2 < monArea) return true; // covers less than half

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == ownPid) return true;
            if (IgnoredProcesses.Contains(ProcessName(pid))) return true;

            top = hwnd;
            return false;
        }, IntPtr.Zero);

        if (top == IntPtr.Zero || !GetWindowRect(top, out var rect)) return false;

        // Fullscreen = covers the whole monitor with no title bar (a maximized browser has one)
        bool coversMonitor = rect.Left <= mon.Left && rect.Top <= mon.Top
            && rect.Right >= mon.Right && rect.Bottom >= mon.Bottom;
        long style = GetWindowLongPtr(top, GWL_STYLE).ToInt64();
        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
        if (!coversMonitor || hasCaption) return false;

        GetWindowThreadProcessId(top, out uint topPid);
        return VideoProcesses.Contains(ProcessName(topPid));
    }

    private static string ProcessName(uint pid)
    {
        lock (_processNames)
        {
            if (_processNames.TryGetValue(pid, out var cached)) return cached;
            string name;
            try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); name = p.ProcessName; }
            catch { name = ""; }
            if (_processNames.Count > 256) _processNames.Clear(); // PIDs get reused; keep it small
            _processNames[pid] = name;
            return name;
        }
    }

    private static bool IsCloaked(IntPtr hwnd)
        => DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_CAPTION = 0x00C00000;
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const int DWMWA_CLOAKED = 14;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
}
