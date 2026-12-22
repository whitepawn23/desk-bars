using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Coordinates the dashboard, desktop bars, and notification area.</summary>
public partial class MainWindow : Window
{
    private readonly SettingsStore settingsStore = SettingsStore.ForCurrentUser();
    private readonly EditorBridge editor;
    private readonly List<BarDefinition> bars = [];
    private readonly Dictionary<BarDefinition, BarWindow> windows = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer loadingTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer taskbarTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(75) };
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly WidgetCatalog widgets = new();
    private readonly WidgetNotificationHost notifications;
    private readonly TaxReminderHistory taxReminderHistory = TaxCalendarWindow.CreateReminderHistory();
    private BarDefinition? selected;
    private int nextId;
    private string? notice;
    private PanelTrayIcon? trayIcon;
    private TaskbarEvents? taskbarEvents;
    private bool exiting;
    private bool displayRefreshPending;
    private bool catalogReady;
    private Task<bool>? catalogLoad;

    /// <summary>Initializes the dashboard and the refresh and save timers.</summary>
    public MainWindow()
    {
        InitializeComponent();
        notifications = new WidgetNotificationHost(
            id => widgets.Available.FirstOrDefault(widget => string.Equals(widget.Id, id, StringComparison.OrdinalIgnoreCase)),
            id => windows.OrderBy(pair => pair.Key.Id).Select(pair => new WidgetNotificationAnchor(pair.Value, id)));
        TaxCalendarWindow.RegisterNotificationActions(notifications);
        TaxCalendarWindow.ScheduleSaved += OnTaxScheduleSaved;
        TaxCalendarWindow.InventoryRequestScope = widgets.TileRequestScope(null, TaxCalendarWindow.WidgetId);
        widgets.BarNotification += (id, bar, instance, reading) =>
        {
            if (windows.TryGetValue(bar, out var window))
                ForwardNotification(id, reading, new WidgetNotificationAnchor(window, $"{id}:{instance}"));
        };
        editor = new EditorBridge(Editor, OnEditorCommand, ShowEditorError);
        saveTimer.Tick += (_, _) =>
        {
            saveTimer.Stop();
            SaveBars();
        };
        Loaded += Start;
        timer.Tick += (_, _) => RefreshReadings();
        loadingTimer.Tick += (_, _) => RefreshLoadingIndicators();
        widgets.LoadingWorkStarted += QueueLoadingIndicators;
        taskbarTimer.Tick += (_, _) => RestoreTaskbarOverlays();
    }

    /// <summary>Configures the Windows caption and registers the app's notification icon.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        ScreenPlacement.DisableMaximize(handle);
        HwndSource.FromHwnd(handle)?.AddHook(ObserveDisplays);
        trayIcon = new PanelTrayIcon(OpenPanel, ExitDeskBars);
        trayIcon.EnsureVisible();
    }

    /// <summary>Opens the dashboard and bars first, then loads widget files without blocking the UI thread.</summary>
    private async void Start(object sender, RoutedEventArgs e)
    {
        Loaded -= Start;
        if (Environment.GetCommandLineArgs().Contains(WindowsStartup.Argument) &&
            trayIcon?.EnsureVisible() == true)
            Hide();
        ScreenPlacement.RefreshDisplays();
        var settings = settingsStore.Load();
        var clocksImported = ImportClockAssignments(settings);
        var exchangeRatesImported = ImportExchangeRateAssignments(settings);
        nextId = settings.Bars.Select(bar => bar.Id).DefaultIfEmpty().Max() + 1;
        widgets.DisabledIds.UnionWith(settings.DisabledWidgets);
        if (settings.WidgetSettings is { } savedSettings)
            foreach (var (id, values) in savedSettings)
                widgets.Settings[id] = values;
        if (settings.WidgetActivities is { } savedActivities)
            foreach (var (id, activity) in savedActivities)
                widgets.ActivityStates[id] = activity;
        foreach (var bar in settings.Bars) OpenBar(bar);
        selected = bars.FirstOrDefault(bar => bar.IsLoaded) ?? bars.FirstOrDefault();
        ArrangeBars();
        await editor.StartAsync(settingsStore.EditorProfile);
        catalogLoad = Task.Run(widgets.Refresh);
        await catalogLoad;
        if (exiting) return;

        catalogReady = true;
        if (ImportBarWidgetSettings() || clocksImported || exchangeRatesImported) ScheduleSave();
        foreach (var window in windows.Values) window.SetCatalogLoading(false);
        PostState();
        RefreshReadings();
        timer.Start();
    }

    /// <summary>Refreshes display choices and repositioning after Windows changes the desktop topology.</summary>
    private IntPtr ObserveDisplays(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != ScreenPlacement.DisplayChanged || exiting || displayRefreshPending) return IntPtr.Zero;
        displayRefreshPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            displayRefreshPending = false;
            if (exiting || !ScreenPlacement.RefreshDisplays()) return;
            foreach (var barWindow in windows.Values) barWindow.RefreshDisplayPlacement();
            PostState();
        }));
        return IntPtr.Zero;
    }

    /// <summary>Preserves existing route and stop settings on bars that previously used them globally.</summary>
    private bool ImportBarWidgetSettings()
    {
        var imported = false;
        foreach (var widget in widgets.Items.Where(widget => widget.SettingsPerBar && widget.Id != ExchangeRateWidgetId))
        {
            if (!widgets.Settings.TryGetValue(widget.Id, out var saved)) continue;
            var fields = widget.Settings.Where(field => field.PerInstance).ToArray();
            var values = fields.Where(field => saved.ContainsKey(field.Key))
                .ToDictionary(field => field.Key, field => saved[field.Key], StringComparer.Ordinal);
            if (values.Count == 0) continue;
            widgets.SetSettings(widget.Id, saved.Where(item => !values.ContainsKey(item.Key))
                .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal));
            imported = true;
            if (fields.Any(field => field.Required && string.IsNullOrWhiteSpace(values.GetValueOrDefault(field.Key))))
                continue;
            foreach (var bar in bars.Where(bar => bar.WidgetIds.Contains(widget.Id, StringComparer.OrdinalIgnoreCase) &&
                         !bar.WidgetInstances.Any(instance => instance.WidgetId == widget.Id)))
            {
                var label = values.Values.FirstOrDefault() ?? widget.Name;
                bar.WidgetInstances = [.. bar.WidgetInstances, new(Guid.NewGuid().ToString("N"), widget.Id, label, new(values))];
            }
        }
        return imported;
    }

    /// <summary>Registers a saved bar and creates its desktop window when it is loaded.</summary>
    private void OpenBar(BarDefinition bar, bool animate = false)
    {
        bars.Add(bar);
        bar.PropertyChanged += BarChanged;
        if (!bar.IsLoaded) return;

        CreateBarWindow(bar, animate);
    }

    /// <summary>Creates and displays a loaded bar, reusing the standard asynchronous widget loading path.</summary>
    private void CreateBarWindow(BarDefinition bar, bool animate = false)
    {
        if (windows.ContainsKey(bar)) return;
        var window = new BarWindow(bar, widgets, SelectBar, FocusSettings, PositionSaved, ShowDockError, ScheduleSave, notifications);
        window.SetCatalogLoading(!catalogReady);
        windows.Add(bar, window);
        window.Closed += (_, _) => RestoreClosedBar(bar, window);
        if (animate) window.AnimateEntrance();
        window.Show();
        if (windows.Count == 1)
        {
            taskbarEvents = new TaskbarEvents(RestoreTaskbarOverlays);
            taskbarTimer.Start();
        }
        window.Display();
        bar.LastAutomaticHeight = window.GetAutomaticHeight();
    }

    /// <summary>Recreates a loaded bar if Explorer destroyed its native owner window.</summary>
    private void RestoreClosedBar(BarDefinition bar, BarWindow closed)
    {
        if (exiting || !windows.TryGetValue(bar, out var current) || current != closed) return;
        windows.Remove(bar);
        if (windows.Count == 0) StopTaskbarMonitoring();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (exiting || !bar.IsLoaded || !bars.Contains(bar)) return;
            CreateBarWindow(bar);
            ArrangeBars();
        }));
    }

    /// <summary>Creates an empty floating bar and selects it.</summary>
    private void AddBar()
    {
        var bar = new BarDefinition { Id = nextId++, Placement = BarPlacement.Floating };
        OpenBar(bar, animate: true);
        selected = bar;
        ArrangeBars();
        ScheduleSave();
    }

    /// <summary>Disposes the selected bar window and updates the remaining selection and lanes.</summary>
    private void RemoveBar(BarDefinition bar)
    {
        var index = bars.IndexOf(bar);
        if (index < 0) return;
        bar.PropertyChanged -= BarChanged;
        CloseBarWindow(bar, animate: true);
        bars.RemoveAt(index);
        if (selected == bar) selected = bars.Count == 0 ? null : bars[Math.Min(index, bars.Count - 1)];
        ArrangeBars();
        ScheduleSave();
    }

    /// <summary>Closes the desktop surface while preserving the bar's saved configuration.</summary>
    private void CloseBarWindow(BarDefinition bar, bool animate)
    {
        if (!windows.TryGetValue(bar, out var window)) return;
        bar.LastAutomaticHeight = window.GetAutomaticHeight();
        windows.Remove(bar);
        widgets.ForgetTileRequests(bar);
        notifications.RemoveBar(window);
        if (windows.Count == 0) StopTaskbarMonitoring();
        if (animate) window.AnimateExit();
        else window.Close();
    }

    /// <summary>Returns the live measured height, retaining it when the bar has no desktop window.</summary>
    private int GetAutomaticHeight(BarDefinition bar)
    {
        if (windows.TryGetValue(bar, out var window)) bar.LastAutomaticHeight = window.GetAutomaticHeight();
        return bar.LastAutomaticHeight;
    }

    /// <summary>Refreshes the library, schedules readings for visible widgets, and renders the published values.</summary>
    private void RefreshReadings(bool refreshCatalog = true)
    {
        trayIcon?.EnsureVisible();
        if (refreshCatalog && widgets.Refresh())
        {
            ReconfigureBars();
            PostState();
        }
        var loadedBars = bars.Where(bar => bar.IsLoaded).ToArray();
        widgets.PollBarWidgets(loadedBars);
        var visible = loadedBars.SelectMany(bar => bar.WidgetIds).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var taxWidgetActive = visible.Contains(TaxCalendarWindow.WidgetId, StringComparer.OrdinalIgnoreCase) &&
            widgets.Available.Any(widget => widget.Id == TaxCalendarWindow.WidgetId);
        TimeSpan? taxSyncInterval = taxWidgetActive && int.TryParse(
            widgets.GetSettings(TaxCalendarWindow.WidgetId).GetValueOrDefault(TaxSystemCalendarUpdate.SyncIntervalKey), out var minutes)
            ? TimeSpan.FromMinutes(minutes) : null;
        widgets.TrackLoading(TaxCalendarWindow.WidgetId, TaxCalendarWindow.SetPreloadEnabled(taxWidgetActive, taxSyncInterval));
        if (windows.Count == 0) return;
        if (widgets.Poll(visible, (id, reading) => ForwardNotification(id, reading),
            (id, activity, delivered) => notifications.Enqueue(id, activity.Notification,
                activity: (activity.Scope, activity.Id), delivered: delivered)))
            ScheduleSave();
        foreach (var window in windows.Values) window.Display();
        notifications.RetryPending();
        if (!loadingTimer.IsEnabled && (widgets.HasPendingLoads || windows.Values.Any(window => window.HasCompletedReads))) loadingTimer.Start();
    }

    private void QueueLoadingIndicators()
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            if (exiting || windows.Count == 0) return;
            loadingTimer.Start();
            foreach (var window in windows.Values) window.UpdateLoadingIndicators();
        }));
    }

    private void ForwardNotification(string id, WidgetReading reading, WidgetNotificationAnchor? source = null)
    {
        if (reading.NotificationItems is { } items)
        {
            if (id == TaxCalendarWindow.WidgetId)
            {
                var (notice, selected) = taxReminderHistory.Prepare(reading.Notification, items, notifications.RetainedItems(id, source));
                notifications.UpdateItems(id, notice, selected, source, taxReminderHistory.Record, taxReminderHistory.IsCurrent);
            }
            else notifications.UpdateItems(id, reading.Notification, items, source);
        }
        else if (reading.Notification is { } notice)
            notifications.Enqueue(id, notice, source);
    }

    /// <summary>Repairs taskbar z-order independently of widget polling.</summary>
    private void RestoreTaskbarOverlays()
    {
        if (exiting) return;
        foreach (var window in windows.Values) window.KeepAboveTaskbar();
    }

    /// <summary>Releases the desktop event hooks when there are no bars to maintain.</summary>
    private void StopTaskbarMonitoring()
    {
        taskbarTimer.Stop();
        taskbarEvents?.Dispose();
        taskbarEvents = null;
    }

    private bool HasVisibleTaxCalendar => windows.Keys.Any(bar =>
        bar.WidgetIds.Contains(TaxCalendarWindow.WidgetId, StringComparer.OrdinalIgnoreCase));

    private void OnTaxScheduleSaved()
    {
        if (exiting || !HasVisibleTaxCalendar || !widgets.RequestReading(TaxCalendarWindow.WidgetId)) return;
        PollTaxCalendarReading();
        loadingTimer.Start();
    }

    private void PollTaxCalendarReading()
    {
        if (widgets.Poll([TaxCalendarWindow.WidgetId], (id, reading) => ForwardNotification(id, reading),
            (id, activity, delivered) => notifications.Enqueue(id, activity.Notification,
                activity: (activity.Scope, activity.Id), delivered: delivered)))
            ScheduleSave();
        foreach (var window in windows.Values) window.Display(TaxCalendarWindow.WidgetId);
    }

    /// <summary>Updates the loading visuals without changing widget polling intervals.</summary>
    private void RefreshLoadingIndicators()
    {
        var refreshingCalendar = widgets.HasRequestedRead(TaxCalendarWindow.WidgetId) && HasVisibleTaxCalendar;
        if (refreshingCalendar && windows.Keys.Any(bar => widgets.HasCompletedRead(bar, TaxCalendarWindow.WidgetId, null)))
            PollTaxCalendarReading();
        if (windows.Values.Any(window => window.HasCompletedReads))
        {
            RefreshReadings(refreshCatalog: false);
            return;
        }
        foreach (var window in windows.Values) window.UpdateLoadingIndicators();
        if (!refreshingCalendar && !widgets.HasPendingLoads) loadingTimer.Stop();
    }

    /// <summary>Rebuilds each bar after the set of available widgets changes.</summary>
    private void ReconfigureBars()
    {
        foreach (var window in windows.Values)
        {
            window.Configure();
            window.Display();
        }
    }

    /// <summary>Enables or disables a library entry and refreshes all bars.</summary>
    private void SetAvailability(string? id, bool enabled)
    {
        if (!widgets.Items.Any(widget => widget.Id == id)) return;
        if (enabled) widgets.DisabledIds.Remove(id!);
        else widgets.DisabledIds.Add(id!);
        ReconfigureBars();
        if (id == TaxCalendarWindow.WidgetId) RefreshReadings();
        ScheduleSave();
    }

    /// <summary>Adds or removes a widget from a bar, including any removed widget scale.</summary>
    private void SetAssignment(BarDefinition bar, string? id, bool enabled)
    {
        if (!widgets.Available.Any(widget => widget.Id == id) ||
            bar.WidgetIds.Contains(id!, StringComparer.OrdinalIgnoreCase) == enabled) return;
        if (!enabled) bar.ClearWidgetDimensions(id!);
        bar.WidgetIds = enabled
            ? bar.WidgetIds.Append(id!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : bar.WidgetIds.Where(current => !string.Equals(current, id, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    /// <summary>Moves a widget before or after another assignment in the saved order.</summary>
    private static void MoveAssignment(BarDefinition bar, string? id, string? targetId, bool after)
    {
        var order = bar.WidgetIds.ToList();
        var source = order.FindIndex(current => string.Equals(current, id, StringComparison.OrdinalIgnoreCase));
        var target = order.FindIndex(current => string.Equals(current, targetId, StringComparison.OrdinalIgnoreCase));
        if (source < 0 || target < 0 || source == target) return;

        var index = target + (after ? 1 : 0);
        // Removing an earlier item shifts the destination one position toward the start.
        if (source < index) index--;
        if (source == index) return;

        var widget = order[source];
        order.RemoveAt(source);
        order.Insert(index, widget);
        bar.WidgetIds = order.ToArray();
    }

    /// <summary>Updates the affected bar after a layout or presentation property changes.</summary>
    private void BarChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not BarDefinition bar) return;
        if (args.PropertyName == nameof(BarDefinition.IsLoaded))
        {
            if (bar.IsLoaded) CreateBarWindow(bar, animate: true);
            else
            {
                CloseBarWindow(bar, animate: true);
                var stillVisible = bars.Where(item => item.IsLoaded).SelectMany(item => item.WidgetIds)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                widgets.ResetForNextActivation(bar.WidgetIds.Where(id => !stillVisible.Contains(id)));
            }
            ArrangeBars();
            widgets.PollBarWidgets(bars.Where(item => item.IsLoaded).ToArray());
            RefreshReadings();
            ScheduleSave();
            PostState();
            return;
        }
        if (!windows.TryGetValue(bar, out var window))
        {
            ScheduleSave();
            return;
        }
        if (args.PropertyName == nameof(BarDefinition.Name))
        {
            window.Title = "Desk Bars · " + bar.DisplayName;
            ScheduleSave();
            PostState();
            return;
        }
        if (args.PropertyName is nameof(BarDefinition.WidgetIds) or nameof(BarDefinition.WidgetInstances) or nameof(BarDefinition.Placement) or
            nameof(BarDefinition.Locked) or nameof(BarDefinition.CompactWidgets) or nameof(BarDefinition.ShowWidgetSeparators))
            window.Configure(retainTiles: args.PropertyName is nameof(BarDefinition.WidgetIds) or nameof(BarDefinition.WidgetInstances));
        else if (args.PropertyName is nameof(BarDefinition.DockMonitorId) or nameof(BarDefinition.BarScale))
            window.RefreshDisplayPlacement();
        else
        {
            window.ApplyAppearance();
            window.RequestPosition();
        }
        if (args.PropertyName == nameof(BarDefinition.Placement)) ArrangeBars();
        if (args.PropertyName == nameof(BarDefinition.WidgetIds)) RefreshReadings();
        else window.Display();
        ScheduleSave();
    }

    /// <summary>Assigns lanes to windows sharing a placement.</summary>
    private void ArrangeBars()
    {
        foreach (var group in bars.Where(bar => windows.ContainsKey(bar)).GroupBy(bar => bar.Placement))
        {
            var lane = 0;
            foreach (var bar in group)
            {
                var window = windows[bar];
                window.Lane = lane++;
                window.RequestPosition();
            }
        }
    }

    /// <summary>Opens the editor with the requested desktop bar selected.</summary>
    private void FocusSettings(BarDefinition bar)
    {
        selected = bar;
        OpenPanel();
    }

    /// <summary>Shows the dashboard and sends its current state to the editor.</summary>
    private void OpenPanel()
    {
        if (exiting) return;
        if (!IsVisible) Show();
        WindowState = WindowState.Normal;
        Activate();
        PostState();
    }

    /// <summary>Marks the shutdown as explicit so the window can close instead of hiding.</summary>
    private void ExitDeskBars()
    {
        if (exiting) return;
        exiting = true;
        Close();
    }

    /// <summary>Changes the dashboard selection when interaction starts on a desktop bar.</summary>
    private void SelectBar(BarDefinition bar)
    {
        if (selected == bar) return;
        selected = bar;
        PostState();
    }

    /// <summary>Schedules a settings write after a bar moves.</summary>
    private void PositionSaved()
    {
        ScheduleSave();
        PostState();
    }

    /// <summary>Displays the notice used when Windows cannot reserve a desktop edge.</summary>
    private void ShowDockError()
    {
        notice = "Windows no pudo reservar este borde. La barra quedó flotante.";
        PostState();
    }

    /// <summary>Debounces saved settings while the user edits the dashboard.</summary>
    private void ScheduleSave()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    /// <summary>Persists the bar layout, widget settings, and unread activity.</summary>
    private void SaveBars()
    {
        if (settingsStore.TrySave(new(bars, widgets.DisabledIds.ToArray(), widgets.Settings, widgets.ActivityStates))) return;
        notice = "No se pudo guardar la configuración de las barras.";
        PostState();
    }

    /// <summary>Displays the native fallback when the bundled editor cannot load.</summary>
    private void ShowEditorError(string text)
    {
        Editor.Visibility = Visibility.Collapsed;
        LoadError.Text = text;
        LoadError.Visibility = Visibility.Visible;
    }

    /// <summary>Hides the dashboard in the notification area unless the user requests Exit.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (exiting) return;

        e.Cancel = true;
        if (trayIcon?.EnsureVisible() == true) Hide();
        else
        {
            notice = "El área de notificación no está disponible. Usa Salir para cerrar Desk Bars.";
            PostState();
        }
    }

    /// <summary>Stops background work and releases the dashboard, bar windows, and widget catalog.</summary>
    protected override void OnClosed(EventArgs e)
    {
        exiting = true;
        editor.Dispose();
        trayIcon?.Dispose();
        timer.Stop();
        loadingTimer.Stop();
        StopTaskbarMonitoring();
        notifications.Dispose();
        TaxCalendarWindow.ScheduleSaved -= OnTaxScheduleSaved;
        TaxCalendarWindow.SetPreloadEnabled(false);
        TaxCalendarWindow.InventoryRequestScope = null;
        saveTimer.Stop();
        SaveBars();
        foreach (var window in windows.Values) window.Close();
        if (catalogLoad is { IsCompleted: false } pending)
            _ = pending.ContinueWith(_ => Dispatcher.BeginInvoke(widgets.Dispose), TaskScheduler.Default);
        else
            widgets.Dispose();
        base.OnClosed(e);
    }

}
