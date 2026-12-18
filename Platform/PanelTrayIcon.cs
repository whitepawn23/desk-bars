using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Interop;

namespace DesktopBars;

/// <summary>Owns the notification-area icon and dispatches its dashboard commands.</summary>
internal sealed class PanelTrayIcon : IDisposable
{
    private const int Callback = 0x8001;
    private const uint Add = 0, Modify = 1, Delete = 2, SetFocus = 3, SetVersion = 4;
    private const uint IdentifyByGuid = 0x20;
    private readonly HwndSource window;
    private readonly Action open;
    private readonly Action exit;
    private readonly Guid identity;
    private readonly nint icon;
    private bool added;
    private bool showingMenu;

    /// <summary>Creates the tray icon with callbacks for opening the panel and exiting.</summary>
    internal PanelTrayIcon(Action open, Action exit)
    {
        this.open = open;
        this.exit = exit;
        var path = Environment.ProcessPath!;
        // A stable ID per installation lets Explorer remember the user's tray visibility preference.
        identity = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("DeskBars.Tray|" + path.ToUpperInvariant())).AsSpan(0, 16));
        ExtractIconEx(path, 0, IntPtr.Zero, out icon, 1);
        window = new HwndSource(new HwndSourceParameters("DeskBars notification icon")
        {
            WindowStyle = unchecked((int)0x80000000), // A hidden top-level window receives Explorer restart messages.
            ExtendedWindowStyle = 0x80,
            Width = 1,
            Height = 1
        });
        window.AddHook(WindowMessage);
    }

    /// <summary>Ensures that Explorer has registered the notification-area icon.</summary>
    internal bool EnsureVisible()
    {
        if (added) return true;
        if (icon == 0) return false;

        var data = IconData();
        data.Flags |= 0x87; // NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP
        data.CallbackMessage = Callback;
        data.Icon = icon;
        if (!ShellNotifyIcon(Add, ref data)) return false;
        data.Version = 4;
        added = ShellNotifyIcon(SetVersion, ref data);
        if (!added) ShellNotifyIcon(Delete, ref data);
        return added;
    }

    /// <summary>Displays a desktop notification through the app's tray icon.</summary>
    internal void Notify(string title, string message)
    {
        if (!EnsureVisible()) return;
        var data = IconData();
        data.Flags |= 0x10; // NIF_INFO
        data.InfoTitle = Truncate(title, 63);
        data.Info = Truncate(message, 255);
        data.InfoFlags = 0x11; // NIIF_INFO | NIIF_NOSOUND
        ShellNotifyIcon(Modify, ref data);
    }

    /// <summary>Limits tray notification text to the native buffer without splitting a surrogate pair.</summary>
    private static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength) return text;
        var length = maxLength - (char.IsHighSurrogate(text[maxLength - 1]) ? 1 : 0);
        return text[..length];
    }

    /// <summary>Builds the native tray payload with the stable icon identity.</summary>
    private NotifyIconData IconData() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = window.Handle,
        Id = 1,
        Flags = IdentifyByGuid,
        Tooltip = "DeskBars",
        Info = "",
        InfoTitle = "",
        Guid = identity
    };

    /// <summary>Restores the icon after Explorer restarts and routes selection and context-menu notifications.</summary>
    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == ScreenPlacement.ExplorerRestarted)
        {
            added = false;
            EnsureVisible();
        }
        else if (message == Callback)
        {
            var notification = lParam.ToInt64() & 0xffff;
            if (notification is 0x400 or 0x401 && !showingMenu) open(); // NIN_SELECT / NIN_KEYSELECT
            else if (notification == 0x7b && !showingMenu)
            {
                // Version 4 packs signed screen coordinates into the low and high words.
                var x = unchecked((short)wParam.ToInt64());
                var y = unchecked((short)(wParam.ToInt64() >> 16));
                ShowMenu(x, y);
            }
            handled = true;
        }
        return 0;
    }

    /// <summary>Displays the tray commands at the shell-supplied position and dispatches the selection.</summary>
    private void ShowMenu(int x, int y)
    {
        var menu = CreatePopupMenu();
        if (menu == 0) return;

        showingMenu = true;
        uint command;
        try
        {
            AppendMenu(menu, 0, 1, "Open DeskBars");
            AppendMenu(menu, 0x800, 0, null);
            AppendMenu(menu, 0, 2, "Exit");
            SetForegroundWindow(window.Handle);
            command = TrackPopupMenu(menu, 0x182, x, y, 0, window.Handle, IntPtr.Zero);
            PostMessage(window.Handle, 0, IntPtr.Zero, IntPtr.Zero);
            if (command == 0 && added)
            {
                var data = IconData();
                ShellNotifyIcon(SetFocus, ref data);
            }
        }
        finally
        {
            showingMenu = false;
            DestroyMenu(menu);
        }

        if (command == 1) open();
        else if (command == 2) window.Dispatcher.BeginInvoke(exit);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (added)
        {
            var data = IconData();
            ShellNotifyIcon(Delete, ref data);
            added = false;
        }
        window.Dispose();
        if (icon != 0) DestroyIcon(icon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, CallbackMessage;
        internal nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tooltip;
        internal uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
        internal uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;
    }

    /// <summary>Registers, updates, or removes a shell notification-area icon.</summary>
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);

    /// <summary>Extracts the small tray icon from the application executable.</summary>
    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string path, int index, nint largeIcon, out nint smallIcon, uint count);

    /// <summary>Releases a native icon handle.</summary>
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    /// <summary>Allocates the native tray context menu.</summary>
    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    /// <summary>Adds a command or separator to the native menu.</summary>
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? title);

    /// <summary>Activates the hidden menu owner so the native menu can dismiss normally.</summary>
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    /// <summary>Displays the native context menu and returns the selected command.</summary>
    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rect);

    /// <summary>Queues a window message so the shell can finish dismissing the tray menu.</summary>
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    /// <summary>Releases the native menu and its items.</summary>
    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint menu);
}
