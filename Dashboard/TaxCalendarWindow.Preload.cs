using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopBars;

internal sealed partial class TaxCalendarWindow
{
    private sealed record CalendarInventory(IReadOnlyList<TaxCalendarFiles.Entry> Files,
        IReadOnlyList<TaxCalendarFiles.Entry> SystemFiles, string? RemoteRevisions);

    internal static Func<IDisposable?>? InventoryRequestScope { get; set; }

    private static DispatcherOperation? pendingPreload;
    private static TaskCompletionSource? preloadCompletion;
    private Task<CalendarInventory>? inventory;
    private readonly List<FileSystemWatcher> inventoryWatchers = [];
    private DispatcherTimer? inventoryRefresh;
    private static DispatcherTimer? systemUpdateTimer;
    private static TimeSpan systemUpdateInterval;
    private static bool systemUpdateInProgress;
    private string? remoteScheduleRevisions;
    private DispatcherTimer? preloadDeadline;
    private Border? loadingShell;
    private WidgetLoader? shellLoader;
    private TextBlock? shellStatus;
    private bool openRequested;
    private bool inventoryReady;
    private bool parkAfterExit;
    private string? loadError;

    /// <summary>Shares a single preload completion across bars that host the calendar. The last removal disposes the WebView.</summary>
    internal static Task? SetPreloadEnabled(bool enabled, TimeSpan? syncInterval = null)
    {
        SetSystemUpdatesEnabled(enabled ? syncInterval : null);
        if (enabled)
        {
            if (current is null && pendingPreload is null)
            {
                preloadCompletion ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                pendingPreload = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    pendingPreload = null;
                    if (current is null) CreatePanel();
                }));
            }
            return preloadCompletion?.Task;
        }
        pendingPreload?.Abort();
        pendingPreload = null;
        if (current is { } closingPanel) closingPanel.openRequested = false;
        if (administration is { } editor)
        {
            editor.closeCommitted = true;
            editor.Close();
        }
        CompletePreload();
        if (current is { } panel)
        {
            panel.closeCommitted = true;
            panel.Close();
        }
        return null;
    }

    private static TaxCalendarWindow CreatePanel()
    {
        var panel = new TaxCalendarWindow(false)
        {
            Title = "Calendario Tributario", WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            AllowsTransparency = true, Background = Brushes.Transparent,
            Width = PanelWidth, Height = PanelHeight, IsHitTestVisible = false
        };
        current = panel;
        preloadCompletion ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        panel.StartInventoryWatch();
        panel.preloadDeadline = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        panel.preloadDeadline.Tick += (_, _) => panel.HandlePanelLoadError("No se pudo cargar el calendario a tiempo.");
        panel.preloadDeadline.Start();
        // A composition control needs a connected visual to render. Until a click, the
        // entire layered window is transparent, non-interactive and never activated.
        panel.Show();
        return panel;
    }

    private void OpenPanel()
    {
        var alreadyOpen = openRequested;
        openRequested = true;
        parkAfterExit = false;
        IsHitTestVisible = true;
        Topmost = true;
        if (!IsVisible) Show();
        if (surfaceReady)
        {
            if (!alreadyOpen || closing) ShowReadySurface();
        }
        else
        {
            loadingShell!.IsHitTestVisible = true;
            loadingShell.Visibility = Visibility.Visible;
            shellStatus!.Text = loadError ?? "Cargando calendario…";
            shellLoader!.SetLoading(loadError is null);
        }
        Activate();
    }

    private void ShowReadySurface()
    {
        if (!admin)
        {
            loadingShell!.IsHitTestVisible = false;
            shellLoader!.SetLoading(false);
            bridge.Post(new { type = "tax-panel-activity", active = true });
        }
        RevealSurface();
    }

    private void DismissPanel()
    {
        if (!openRequested || closing) return;
        if (surfaceReady && SystemParameters.ClientAreaAnimation && !dragging)
        {
            parkAfterExit = true;
            closing = true;
            surface.IsHitTestVisible = false;
            AnimateSurface(show: false);
        }
        else ParkPanel();
    }

    // Detaching the owner keeps the warmed page reusable when its previous bar is removed or replaced.
    private void ParkPanel()
    {
        openRequested = false;
        parkAfterExit = false;
        closing = false;
        IsHitTestVisible = false;
        FinishMotion();
        surface.Opacity = 0;
        surface.IsHitTestVisible = false;
        loadingShell!.Visibility = Visibility.Collapsed;
        shellLoader!.SetLoading(false);
        bridge.Post(new { type = "tax-panel-activity", active = false });
        Detach();
        Owner = null;
        anchor = null;
        Topmost = false;
        if (inventoryReady) Hide();
    }

    private void FinishPreload()
    {
        preloadDeadline?.Stop();
        inventoryReady = true;
        CompletePreload();
        if (!openRequested && IsVisible) Hide();
    }

    private static void CompletePreload()
    {
        preloadCompletion?.TrySetResult();
        preloadCompletion = null;
    }

    private void HandlePanelLoadError(string message)
    {
        loadError = message;
        FinishPreload();
        if (!openRequested) return;
        shellStatus!.Text = message;
        shellLoader!.SetLoading(false);
    }

    private void InitializePanelContent()
    {
        static SolidColorBrush Color(string value) => (SolidColorBrush)new BrushConverter().ConvertFromString(value)!;
        var stack = new DockPanel();
        var close = new Button
        {
            Content = "×", Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        System.Windows.Automation.AutomationProperties.SetName(close, "Cerrar");
        close.Click += (_, _) => DismissPanel();
        var heading = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        heading.Children.Add(new TextBlock { Text = "Calendario Tributario", FontSize = 27, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(heading, Dock.Top);
        stack.Children.Add(heading);
        shellLoader = new WidgetLoader(Color("#566044"));
        shellStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 0) };
        var status = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        status.Children.Add(shellLoader);
        status.Children.Add(shellStatus);
        stack.Children.Add(status);
        loadingShell = new Border
        {
            Child = stack, Padding = new Thickness(16), Background = Color("#EFF3F4"),
            BorderBrush = Color("#D3DBDD"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(19), Visibility = Visibility.Collapsed
        };
        TextElement.SetForeground(loadingShell, Color("#151B1C"));
        var grid = new Grid();
        grid.Children.Add(loadingShell);
        grid.Children.Add(surface);
        Content = grid;
        PreviewKeyDown += (_, e) =>
        {
            if (surfaceReady || e.Key != Key.Escape || !openRequested) return;
            e.Handled = true;
            DismissPanel();
        };
    }

    // The panel and administration page share the in-flight inventory. Filesystem changes clear it on the dispatcher.
    private Task<CalendarInventory> GetInventory(IReadOnlyList<TaxCalendarFiles.Entry>? savedFiles) =>
        inventory ??= LoadInventoryAsync(savedFiles);

    private static async Task<CalendarInventory> LoadInventoryAsync(IReadOnlyList<TaxCalendarFiles.Entry>? savedFiles)
    {
        using var request = InventoryRequestScope?.Invoke();
        return await Task.Run(() =>
        {
            var systemFiles = SystemUpdates.Overlay(SystemFiles.Read(), out var revisions);
            return new CalendarInventory(savedFiles ?? UserFiles.Read(), systemFiles, revisions);
        }).ConfigureAwait(false);
    }

    private void StartInventoryWatch()
    {
        inventoryRefresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        inventoryRefresh.Tick += (_, _) =>
        {
            inventoryRefresh.Stop();
            inventory = null;
            if (surfaceReady) _ = ReadCalendarsAsync();
            if (administration is { surfaceReady: true } editor) _ = editor.ReadCalendarsAsync();
        };

        foreach (var directory in new[] { UserDirectory, SystemDirectory })
        {
            var parent = Path.GetDirectoryName(directory)!;
            while (!Directory.Exists(parent) && Path.GetDirectoryName(parent) is { } ancestor) parent = ancestor;
            try
            {
                var watcher = new FileSystemWatcher(parent)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                bool AffectsInventory(string path) =>
                    directory.StartsWith(Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    path.Equals(directory, StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase));
                void Changed(string path)
                {
                    if (AffectsInventory(path)) QueueInventoryRefresh();
                }
                watcher.Changed += (_, e) => Changed(e.FullPath);
                watcher.Created += (_, e) => Changed(e.FullPath);
                watcher.Deleted += (_, e) => Changed(e.FullPath);
                watcher.Renamed += (_, e) => { Changed(e.OldFullPath); Changed(e.FullPath); };
                watcher.Error += (_, _) => QueueInventoryRefresh();
                inventoryWatchers.Add(watcher);
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                System.Diagnostics.Debug.WriteLine(error);
            }
        }
    }

    // Calendar data updates belong to the active widget, even before its WebView has been created.
    private static void SetSystemUpdatesEnabled(TimeSpan? interval)
    {
        if (interval is null)
        {
            systemUpdateTimer?.Stop();
            systemUpdateTimer = null;
            return;
        }
        if (systemUpdateTimer is not null && systemUpdateInterval == interval) return;
        systemUpdateInterval = interval.Value;
        if (systemUpdateTimer is null)
        {
            var timer = new DispatcherTimer();
            timer.Tick += (_, _) => _ = RefreshSystemCalendarAsync(timer);
            systemUpdateTimer = timer;
        }
        ScheduleSystemUpdate();
    }

    private static void ScheduleSystemUpdate()
    {
        if (systemUpdateTimer is not { } timer || systemUpdateInProgress) return;
        timer.Stop();
        var remaining = SystemUpdates.TimeUntilNextCheck(systemUpdateInterval);
        if (remaining <= TimeSpan.Zero)
        {
            _ = RefreshSystemCalendarAsync(timer);
            return;
        }
        timer.Interval = remaining < systemUpdateInterval ? remaining : systemUpdateInterval;
        timer.Start();
    }

    private static async Task RefreshSystemCalendarAsync(DispatcherTimer timer)
    {
        timer.Stop();
        if (systemUpdateTimer != timer || systemUpdateInProgress) return;
        systemUpdateInProgress = true;
        var interval = systemUpdateInterval;
        var updated = await Task.Run(() => SystemUpdates.CheckAsync(interval, InventoryRequestScope));
        systemUpdateInProgress = false;
        ScheduleSystemUpdate();
        if (!updated || systemUpdateTimer is null) return;
        if (current is { } panel)
        {
            panel.inventory = null;
            if (panel.surfaceReady) _ = panel.ReadCalendarsAsync();
        }
        if (administration is { surfaceReady: true } editor)
        {
            editor.inventory = null;
            _ = editor.ReadCalendarsAsync();
        }
    }

    private void QueueInventoryRefresh() => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
    {
        if (inventoryRefresh is not { } timer) return;
        timer.Stop();
        timer.Start();
    }));

    private void StopInventoryWatch()
    {
        preloadDeadline?.Stop();
        inventoryRefresh?.Stop();
        inventoryRefresh = null;
        foreach (var watcher in inventoryWatchers) watcher.Dispose();
        inventoryWatchers.Clear();
    }
}
