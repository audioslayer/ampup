using System.Runtime.InteropServices;

namespace AmpUp;

internal static class NativeMethods
{
    // user32.dll — GetLastInputInfo for system-wide keyboard/mouse idle detection.
    [StructLayout(LayoutKind.Sequential)]
    internal struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    /// <summary>Returns milliseconds since the last keyboard/mouse input at the system level.</summary>
    internal static uint GetIdleMilliseconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return 0;
        return (uint)Environment.TickCount - info.dwTime;
    }

    // dwmapi.dll — DWM window attributes (border color, corner preference)
    [DllImport("dwmapi.dll", PreserveSig = true)]
    internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    internal const int DWMWA_BORDER_COLOR = 34;
    internal const int DWMWA_CAPTION_COLOR = 35;
    internal const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);

    /// <summary>Remove the DWM border on Win11 windows by setting it to match the dark background.</summary>
    internal static void RemoveDwmBorder(IntPtr hwnd)
    {
        // Set border color to our dark background (#0F0F0F) so it's invisible
        // COLORREF format: 0x00BBGGRR
        int darkBg = 0x000F0F0F;
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref darkBg, sizeof(int));
        // Also set caption/title bar color to match
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref darkBg, sizeof(int));
    }

    // user32.dll — shared across AudioMixer, ButtonHandler, TrayApp
    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    internal const int SW_RESTORE = 9;
    internal const int SW_MINIMIZE = 6;

    [DllImport("user32.dll")]
    internal static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern void SwitchToThisWindow(IntPtr hWnd, bool turnOn);

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>
    /// Returns true if the foreground window covers the entire screen (fullscreen game/app).
    /// Checks both screen coverage AND window style — a maximized window with a title bar
    /// (browser, editor) is NOT fullscreen. Only borderless/exclusive fullscreen counts.
    /// </summary>
    internal static bool IsForegroundFullscreen() => IsForegroundFullscreen(-1);

    /// <param name="monitorIndex">Screen.AllScreens index the window must be on, or -1 for any.</param>
    internal static bool IsForegroundFullscreen(int monitorIndex)
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        if (!GetWindowRect(hwnd, out var rect)) return false;
        var screen = System.Windows.Forms.Screen.FromHandle(hwnd);
        if (monitorIndex >= 0)
        {
            var all = System.Windows.Forms.Screen.AllScreens;
            if (monitorIndex < all.Length && all[monitorIndex].DeviceName != screen.DeviceName) return false;
        }
        bool coversScreen = rect.Left <= screen.Bounds.Left
            && rect.Top <= screen.Bounds.Top
            && rect.Right >= screen.Bounds.Right
            && rect.Bottom >= screen.Bounds.Bottom;
        if (!coversScreen) return false;

        // A real fullscreen app (game) has no title bar (WS_CAPTION).
        // Maximized windows with taskbar auto-hide still have WS_CAPTION.
        const int GWL_STYLE = -16;
        const uint WS_CAPTION = 0x00C00000;
        uint style = (uint)GetWindowLongPtr(hwnd, GWL_STYLE);
        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
        return !hasCaption;
    }

    /// <summary>
    /// True while <paramref name="hwnd"/> still covers the monitor and the user only went to a window
    /// on another monitor. False once it's closed, minimized, or something else is in front of it.
    /// </summary>
    internal static bool IsStillFullscreen(IntPtr hwnd, int monitorIndex)
    {
        var all = System.Windows.Forms.Screen.AllScreens;
        if (hwnd == IntPtr.Zero || monitorIndex < 0 || monitorIndex >= all.Length) return false;
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || !GetWindowRect(hwnd, out var rect)) return false;
        var bounds = all[monitorIndex].Bounds;
        if (rect.Left > bounds.Left || rect.Top > bounds.Top || rect.Right < bounds.Right || rect.Bottom < bounds.Bottom) return false;
        var front = GetForegroundWindow();
        return front == hwnd || (front != IntPtr.Zero
            && System.Windows.Forms.Screen.FromHandle(front).DeviceName != all[monitorIndex].DeviceName);
    }

    internal const int GWL_EXSTYLE = -20;
    internal const long WS_EX_LAYERED = 0x00080000L;
    internal const uint LWA_ALPHA = 0x00000002;

    [DllImport("user32.dll")]
    internal static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    internal static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    internal static extern bool SetLayeredWindowAttributes(
        IntPtr hwnd,
        uint colorKey,
        byte alpha,
        uint flags);

    [DllImport("user32.dll")]
    internal static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    internal static extern bool LockWorkStation();

    [DllImport("user32.dll")]
    internal static extern bool ExitWindowsEx(uint uFlags, uint dwReason);

    [DllImport("user32.dll")]
    internal static extern short VkKeyScan(char ch);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    internal static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool RegisterRawInputDevices(
        [In] RAWINPUTDEVICE[] pRawInputDevices,
        uint uiNumDevices,
        uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint GetRawInputData(
        IntPtr hRawInput,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize,
        uint cbSizeHeader);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern uint GetRawInputDeviceInfo(
        IntPtr hDevice,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize);

    internal const int WM_INPUT = 0x00FF;
    internal const uint RID_INPUT = 0x10000003;
    internal const uint RIDI_DEVICENAME = 0x20000007;
    internal const uint RIM_TYPEKEYBOARD = 1;
    internal const uint RIDEV_INPUTSINK = 0x00000100;
    internal const uint RIDEV_DEVNOTIFY = 0x00002000;
    internal const int WM_KEYDOWN = 0x0100;
    internal const int WM_KEYUP = 0x0101;
    internal const int WM_SYSKEYDOWN = 0x0104;
    internal const int WM_SYSKEYUP = 0x0105;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct RAWINPUTUNION
    {
        [FieldOffset(0)]
        public RAWKEYBOARD keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWINPUT
    {
        public RAWINPUTHEADER header;
        public RAWINPUTUNION data;
    }

    // PowrProf.dll — replaces WinForms Application.SetSuspendState
    [DllImport("PowrProf.dll", SetLastError = true)]
    internal static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    // DisplayConfig API — get friendly monitor names (e.g. "DELL U2723QE")
    [DllImport("user32.dll")]
    internal static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    internal static extern int QueryDisplayConfig(uint flags,
        ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathInfoArray,
        ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    internal static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

    [DllImport("user32.dll")]
    internal static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

    internal const uint QDC_ONLY_ACTIVE_PATHS = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DISPLAYCONFIG_PATH_SOURCE_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public DISPLAYCONFIG_RATIONAL refreshRate;
        public uint scanLineOrdering;
        public bool targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DISPLAYCONFIG_MODE_INFO
    {
        public uint infoType;
        public uint id;
        public LUID adapterId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public byte[] modeInfo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string monitorDevicePath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DISPLAYCONFIG_DEVICE_INFO_HEADER
    {
        public uint type;
        public uint size;
        public LUID adapterId;
        public uint id;
    }

    /// <summary>
    /// Get friendly monitor names mapped by GDI device name (e.g. \\.\DISPLAY1 → "DELL U2723QE").
    /// </summary>
    internal sealed class MonitorDisplayConfigInfo
    {
        public string GdiDeviceName { get; init; } = "";
        /// <summary>Monitor name; a mirrored screen joins its monitors' names ("ASUS VG278HE + DENON-AVAMP").</summary>
        public string FriendlyName { get; init; } = "";
        /// <summary>Hardware path to save in config. For a mirrored screen, always the same one of its
        /// monitors (Windows' path order can change between boots).</summary>
        public string DevicePath { get; init; } = "";
        /// <summary>Every monitor showing this screen; one entry unless the screen is mirrored.
        /// Saved ids match any of them.</summary>
        public IReadOnlyList<string> AllDevicePaths { get; init; } = Array.Empty<string>();
    }

    internal static Dictionary<string, MonitorDisplayConfigInfo> GetMonitorDisplayConfigInfo()
    {
        var result = new Dictionary<string, MonitorDisplayConfigInfo>(StringComparer.OrdinalIgnoreCase);
        var targetsByScreen = new Dictionary<string, List<(string Friendly, string Path)>>(StringComparer.OrdinalIgnoreCase);

        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0)
            return result;

        var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
        var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];

        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
            return result;

        for (int i = 0; i < pathCount; i++)
        {
            // Get friendly name from target
            var targetName = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            targetName.header.type = 2; // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME
            targetName.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
            targetName.header.adapterId = paths[i].targetInfo.adapterId;
            targetName.header.id = paths[i].targetInfo.id;

            if (DisplayConfigGetDeviceInfo(ref targetName) != 0)
                continue;

            // Get GDI device name from source
            var sourceName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            sourceName.header.type = 1; // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
            sourceName.header.size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
            sourceName.header.adapterId = paths[i].sourceInfo.adapterId;
            sourceName.header.id = paths[i].sourceInfo.id;

            if (DisplayConfigGetDeviceInfo(ref sourceName) != 0)
                continue;

            var friendly = targetName.monitorFriendlyDeviceName?.Trim('\0');
            var devicePath = targetName.monitorDevicePath?.Trim('\0');
            var gdiName = sourceName.viewGdiDeviceName?.Trim('\0');

            if (!string.IsNullOrEmpty(gdiName))
            {
                if (!targetsByScreen.TryGetValue(gdiName, out var targets))
                    targetsByScreen[gdiName] = targets = new();
                targets.Add((friendly ?? "", devicePath ?? ""));
            }
        }

        // Several paths share one GDI screen when monitors are mirrored (e.g. a monitor plus an
        // AV receiver on HDMI). Sort by path so the saved path and the name order don't depend
        // on the order Windows lists them in.
        foreach (var (gdiName, targets) in targetsByScreen)
        {
            var sorted = targets.OrderBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();
            result[gdiName] = new MonitorDisplayConfigInfo
            {
                GdiDeviceName = gdiName,
                FriendlyName = string.Join(" + ", sorted.Select(t => t.Friendly).Where(f => f.Length > 0).Distinct()),
                DevicePath = sorted[0].Path,
                AllDevicePaths = sorted.Select(t => t.Path).Where(p => p.Length > 0).ToList(),
            };
        }

        return result;
    }

    /// <summary>
    /// Get friendly monitor names mapped by GDI device name (e.g. \\.\DISPLAY1 -> "DELL U2723QE").
    /// </summary>
    internal static Dictionary<string, string> GetMonitorFriendlyNames()
        => GetMonitorDisplayConfigInfo()
            .Where(kvp => !string.IsNullOrWhiteSpace(kvp.Value.FriendlyName))
            .ToDictionary(kvp => kvp.Key, kvp => kvp.Value.FriendlyName, StringComparer.OrdinalIgnoreCase);
}
