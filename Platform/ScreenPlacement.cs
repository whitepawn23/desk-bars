using System.Runtime.InteropServices;
using System.Text;

namespace DesktopBars;

/// <summary>Encapsulates Windows monitor geometry, taskbar z-order, and AppBar reservations.</summary>
internal static class ScreenPlacement
{
    /// <summary>The message sent by Explorer when reserved desktop space changes.</summary>
    internal const uint AppBarNotify = 0x8040;
    /// <summary>The message broadcast when the desktop display configuration changes.</summary>
    internal const int DisplayChanged = 0x007E;
    private const uint AddBar = 0, RemoveBar = 1, QueryBar = 2, PositionBar = 3;
    private const uint LeftEdge = 0, RightEdge = 2;
    /// <summary>The registered message broadcast when Explorer recreates the taskbar.</summary>
    internal static readonly uint ExplorerRestarted = RegisterWindowMessage("TaskbarCreated");

    /// <summary>The last enumerated desktop displays.</summary>
    internal static IReadOnlyList<DisplayMonitor> Displays { get; private set; } = [];

    /// <summary>Refreshes the connected screen geometry and reports a change to the desktop topology.</summary>
    internal static bool RefreshDisplays()
    {
        var found = new List<DisplayMonitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfoEx(handle, ref info) || info.Screen.Width <= 0 || info.Screen.Height <= 0 ||
                string.IsNullOrWhiteSpace(info.DeviceName))
                return true;

            var id = GetDisplayId(info.DeviceName);
            if (found.Any(display => string.Equals(display.Id, id, StringComparison.OrdinalIgnoreCase)))
                id = info.DeviceName;
            const string prefix = @"\\.\DISPLAY";
            var number = info.DeviceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(info.DeviceName.AsSpan(prefix.Length), out var index) ? index : found.Count + 1;
            found.Add(new DisplayMonitor(id, number, (info.Flags & 1) != 0, info.Screen));
            return true;
        }, IntPtr.Zero);

        var ordered = found.OrderBy(display => display.Number).ToArray();
        if (Displays.SequenceEqual(ordered)) return false;
        Displays = ordered;
        return true;
    }

    /// <summary>Returns the chosen display or temporarily falls back to the primary display.</summary>
    internal static DisplayMonitor? ResolveDockDisplay(string? id)
    {
        if (Displays.Count == 0) RefreshDisplays();
        return Displays.FirstOrDefault(display => string.Equals(display.Id, id, StringComparison.OrdinalIgnoreCase)) ??
            Displays.FirstOrDefault(display => display.IsPrimary) ?? Displays.FirstOrDefault();
    }

    /// <summary>Uses the active monitor's device interface when Windows exposes one.</summary>
    private static string GetDisplayId(string deviceName)
    {
        const uint deviceInterface = 1;
        const uint active = 1;
        for (uint index = 0; ; index++)
        {
            var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(deviceName, index, ref device, deviceInterface)) return deviceName;
            if ((device.Flags & active) != 0 && !string.IsNullOrWhiteSpace(device.Id)) return device.Id;
        }
    }

    /// <summary>Finds the monitor and usable desktop area nearest the supplied screen point.</summary>
    internal static MonitorBounds GetBounds(int? x = null, int? y = null)
    {
        var monitor = MonitorFromPoint(new Point(x ?? 0, y ?? 0), 2);
        var bounds = new MonitorBounds { Size = Marshal.SizeOf<MonitorBounds>() };
        if (!GetMonitorInfo(monitor, ref bounds)) throw new InvalidOperationException("No se pudieron consultar los límites del monitor.");
        return bounds;
    }

    /// <summary>Reads the current window bounds in physical pixels.</summary>
    internal static Rect GetWindowBounds(IntPtr window)
    {
        GetWindowRect(window, out var bounds);
        return bounds;
    }

    /// <summary>Converts a device-independent measurement for the window's current DPI.</summary>
    internal static int Pixels(IntPtr window, double value)
    {
        var dpi = GetDpiForWindow(window);
        return (int)Math.Round(value * (dpi == 0 ? 96 : dpi) / 96);
    }

    /// <summary>Registers an edge bar with the Windows shell.</summary>
    internal static bool RegisterBar(IntPtr window)
    {
        var data = AppBar(window);
        return SHAppBarMessage(AddBar, ref data) != UIntPtr.Zero;
    }

    /// <summary>Releases the bar's reservation in the Windows shell.</summary>
    internal static void UnregisterBar(IntPtr window)
    {
        var data = AppBar(window);
        SHAppBarMessage(RemoveBar, ref data);
    }

    /// <summary>Reserves a vertical screen edge and positions the visible part of the bar.</summary>
    internal static Rect PlaceOnEdge(IntPtr window, Rect monitor, bool right, int width, int height, Rect? previous)
    {
        // Keep most of the desktop available even if a large width is entered.
        width = Math.Min(width, Math.Max(1, monitor.Width / 3));
        var data = AppBar(window);
        data.Edge = right ? RightEdge : LeftEdge;
        data.Area = monitor;
        if (right) data.Area.Left = data.Area.Right - width;
        else data.Area.Right = data.Area.Left + width;
        SHAppBarMessage(QueryBar, ref data);
        if (right) data.Area.Left = data.Area.Right - width;
        else data.Area.Right = data.Area.Left + width;
        if (data.Area != previous) SHAppBarMessage(PositionBar, ref data);

        // Explorer reserves the edge while the visible panel can use a shorter height.
        var panel = data.Area with { Bottom = Math.Min(data.Area.Bottom, data.Area.Top + height) };
        Move(window, panel);
        return data.Area;
    }

    /// <summary>Updates a window's native bounds without activating it.</summary>
    internal static void Move(IntPtr window, Rect rect, bool raise = false)
    {
        if (!raise && GetWindowRect(window, out var current) && current.Equals(rect)) return;
        // Keep floating panels over the native taskbar when they intentionally overlap it.
        SetWindowPos(window, raise ? new IntPtr(-1) : IntPtr.Zero, rect.Left, rect.Top, rect.Width, rect.Height,
            raise ? 0x0210u : 0x0214u);
    }

    /// <summary>Disables the dashboard's maximize action while preserving ordinary resizing.</summary>
    internal static void DisableMaximize(IntPtr window)
    {
        const int styleIndex = -16;
        const int maximizeBox = 0x00010000;
        var style = GetWindowLong(window, styleIndex);
        if ((style & maximizeBox) == 0) return;

        SetWindowLong(window, styleIndex, style & ~maximizeBox);
        const uint refreshFrame = 0x0020, noActivate = 0x0010, noZOrder = 0x0004, noMove = 0x0002, noSize = 0x0001;
        SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, refreshFrame | noActivate | noZOrder | noMove | noSize);
    }

    /// <summary>Checks whether the Windows taskbar currently overlaps and covers the bar.</summary>
    internal static bool IsCoveredByTaskbar(IntPtr window)
    {
        if (!GetWindowRect(window, out var panel)) return false;

        // GW_HWNDPREV visits the windows above this bar in z-order.
        const uint above = 3;
        var className = new StringBuilder(64);
        var candidate = GetWindow(window, above);
        for (var visited = 0; candidate != IntPtr.Zero && candidate != window && visited < 256; visited++)
        {
            if (IsWindowVisible(candidate) && GetWindowRect(candidate, out var rect) && panel.Intersects(rect) &&
                IsTaskbar(candidate, className))
                return true;

            candidate = GetWindow(candidate, above);
        }
        return false;
    }

    /// <summary>Identifies the Windows taskbar on the primary or a secondary monitor.</summary>
    internal static bool IsTaskbar(IntPtr window) => IsTaskbar(window, new StringBuilder(64));

    /// <summary>Finds the native taskbar with the largest overlap with the proposed bar bounds.</summary>
    internal static IntPtr FindOverlappingTaskbar(Rect panel)
    {
        IntPtr best = IntPtr.Zero;
        long largestOverlap = 0;
        foreach (var className in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            var taskbar = IntPtr.Zero;
            while ((taskbar = FindWindowEx(IntPtr.Zero, taskbar, className, null)) != IntPtr.Zero)
            {
                if (!IsWindowVisible(taskbar) || !GetWindowRect(taskbar, out var rect) || !panel.Intersects(rect))
                    continue;
                var overlap = (long)(Math.Min(panel.Right, rect.Right) - Math.Max(panel.Left, rect.Left)) *
                    (Math.Min(panel.Bottom, rect.Bottom) - Math.Max(panel.Top, rect.Top));
                if (overlap <= largestOverlap) continue;
                largestOverlap = overlap;
                best = taskbar;
            }
        }
        return best;
    }

    /// <summary>Reads the native owner of a top-level window.</summary>
    internal static IntPtr WindowOwner(IntPtr window) => GetWindow(window, 4); // GW_OWNER

    /// <summary>Changes the owner of a top-level window and verifies Windows accepted it.</summary>
    internal static bool SetWindowOwner(IntPtr window, IntPtr owner)
    {
        // GWLP_HWNDPARENT refers to the owner for a top-level window.
        SetWindowLongPtr(window, -8, owner);
        return WindowOwner(window) == owner;
    }

    /// <summary>Matches a shell taskbar class using the supplied scratch buffer.</summary>
    private static bool IsTaskbar(IntPtr window, StringBuilder className) =>
        GetClassName(window, className, className.Capacity) != 0 &&
        className.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    /// <summary>Raises a bar in z-order without activating it.</summary>
    internal static void Raise(IntPtr window, bool topmost) =>
        SetWindowPos(window, topmost ? new IntPtr(-1) : IntPtr.Zero, 0, 0, 0, 0, 0x0213);

    /// <summary>Creates the shell registration payload for the supplied bar window.</summary>
    private static AppBarData AppBar(IntPtr window) => new()
    {
        Size = Marshal.SizeOf<AppBarData>(), Window = window, Message = AppBarNotify, Edge = LeftEdge
    };

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Point(int X, int Y);

    /// <summary>Represents native screen bounds in physical pixels.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal record struct Rect(int Left, int Top, int Right, int Bottom)
    {
        internal readonly int Width => Right - Left;
        internal readonly int Height => Bottom - Top;
        /// <summary>Tests whether the rectangles overlap with a positive width and height.</summary>
        internal readonly bool Intersects(Rect other) =>
            Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;
        /// <summary>Tests whether the other rectangle fits entirely inside these bounds.</summary>
        internal readonly bool Contains(Rect other) =>
            other.Left >= Left && other.Top >= Top && other.Right <= Right && other.Bottom <= Bottom;
    }

    /// <summary>Holds the full monitor and usable work-area rectangles returned by Windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorBounds
    {
        internal int Size;
        internal Rect Screen;
        internal Rect Work;
        internal uint Flags;
    }

    /// <summary>Identifies one desktop display and its bounds in physical pixels.</summary>
    internal sealed record DisplayMonitor(string Id, int Number, bool IsPrimary, Rect Screen);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        internal int Size;
        internal Rect Screen;
        internal Rect Work;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        internal int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string Description;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        internal int Size;
        internal IntPtr Window;
        internal uint Message, Edge;
        internal Rect Area;
        internal IntPtr Parameter;
    }

    /// <summary>Sends an AppBar registration or placement command to Explorer.</summary>
    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    /// <summary>Receives each monitor in the virtual desktop.</summary>
    private delegate bool MonitorEnumerator(IntPtr monitor, IntPtr dc, IntPtr bounds, IntPtr context);

    /// <summary>Enumerates the native monitors in the current desktop session.</summary>
    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr bounds, MonitorEnumerator callback, IntPtr context);

    /// <summary>Fills a monitor's geometry and GDI device name.</summary>
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfoEx(IntPtr monitor, ref MonitorInfoEx info);

    /// <summary>Finds the device interface associated with a desktop monitor.</summary>
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string deviceName, uint index, ref DisplayDevice device, uint flags);

    /// <summary>Finds the monitor associated with a physical screen point.</summary>
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point point, uint flags);

    /// <summary>Fills the native monitor geometry and work area.</summary>
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorBounds info);

    /// <summary>Reads the effective DPI for a native window handle.</summary>
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    /// <summary>Reads the position and dimensions of a native window.</summary>
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    /// <summary>Updates native bounds or z-order using the supplied window flags.</summary>
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    /// <summary>Reads a native window style or other selected window value.</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    /// <summary>Updates a native window style or other selected window value.</summary>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    /// <summary>Finds the related native window identified by the requested relation.</summary>
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? windowName);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    /// <summary>Checks the native visibility state of a window.</summary>
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    /// <summary>Reads the registered class name for a native window.</summary>
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);

    /// <summary>Registers a shared Windows message name and returns its runtime identifier.</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string text);
}
