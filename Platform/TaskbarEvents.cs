using System.Runtime.InteropServices;

namespace DesktopBars;

/// <summary>Observes Windows events that can put a taskbar above a desktop bar.</summary>
internal sealed class TaskbarEvents : IDisposable
{
    private const uint ForegroundChanged = 0x0003;
    private const uint ObjectReordered = 0x8004;
    private const uint SkipOwnProcess = 0x0002;
    private readonly Action refresh;
    private readonly WinEventCallback callback;
    private readonly nint foregroundHook;
    private readonly nint reorderHook;
    private readonly nint desktopWindow = GetDesktopWindow();

    /// <summary>Registers callbacks on the dashboard's Windows message thread.</summary>
    internal TaskbarEvents(Action refresh)
    {
        this.refresh = refresh;
        callback = OnWindowsEvent;
        foregroundHook = SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, callback, 0, 0, SkipOwnProcess);
        reorderHook = SetWinEventHook(ObjectReordered, ObjectReordered, 0, callback, 0, 0, SkipOwnProcess);
    }

    /// <summary>Checks shell windows and desktop z-order changes without taking focus.</summary>
    private void OnWindowsEvent(nint hook, uint eventType, nint window, int objectId, int childId, uint eventThread, uint eventTime)
    {
        if (window == 0 || objectId != 0 || childId != 0) return;
        if ((eventType == ObjectReordered && window == desktopWindow) || ScreenPlacement.IsTaskbar(window))
            refresh();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (foregroundHook != 0) UnhookWinEvent(foregroundHook);
        if (reorderHook != 0) UnhookWinEvent(reorderHook);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void WinEventCallback(nint hook, uint eventType, nint window, int objectId, int childId, uint eventThread, uint eventTime);

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint module, WinEventCallback callback,
        uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(nint hook);
}
