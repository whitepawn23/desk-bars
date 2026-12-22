using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;

namespace DesktopBars;

internal sealed partial class TaxCalendarWindow : Window
{
    internal const string WidgetId = "co.calendario-tributario";
    internal static event Action? ScheduleSaved;
    private static TaxCalendarWindow? current;
    private static TaxCalendarWindow? administration;
    private readonly bool admin;
    private readonly EditorBridge bridge;
    private Rect csvDropBounds = Rect.Empty;
    private Rect windowDragBounds = Rect.Empty;
    private bool movedByUser;
    private bool dragging;
    private readonly Border surface;
    private readonly TranslateTransform offset = new();
    private bool surfaceReady;
    private bool closing;
    private bool closeCommitted;
    private int motionRevision;
    private Vector entranceFrom = new(0, 8);
    private int dropSequence;
    private int calendarReadRevision;
    private static readonly string LocalData = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskBars");
    private static readonly string UserDirectory = Path.Combine(LocalData, "data", "CalendarioTributario");
    private static readonly string SystemDirectory = Path.Combine(AppContext.BaseDirectory, "Widgets", "assets", "data", "CalendarioTributario");
    private static readonly TaxCalendarFiles UserFiles = new(UserDirectory);
    private static readonly TaxCalendarFiles SystemFiles = new(SystemDirectory);
    private static readonly TaxSystemCalendarUpdate SystemUpdates = TaxSystemCalendarUpdate.Create(
        Path.Combine(LocalData, "cache", "CalendarioTributario", "system"),
        () => SystemFiles.Read().FirstOrDefault(entry => entry.Name.Equals("municipios.csv", StringComparison.OrdinalIgnoreCase))?.Csv);
    private static readonly string Schedule = Path.Combine(LocalData, "calendario-tributario-agenda.json");
    private readonly TaxScheduleTransfer schedule = new(Schedule);

    internal static TaxReminderHistory CreateReminderHistory() =>
        new(Path.Combine(LocalData, "calendario-tributario-entregas.json"), TimeProvider.System);

    private const int PanelWidth = 720;
    private const int PanelHeight = 459;
    private FrameworkElement? anchor;

    internal static void RegisterNotificationActions(WidgetNotificationHost host)
    {
        host.RegisterAction(WidgetId, "view-calendar", source => Open(source));
        host.RegisterSnooze(WidgetId, "snooze-one-hour", TimeSpan.FromHours(1));
    }

    internal static bool Open(WidgetNotificationAnchor source, bool toggle = false)
    {
        if (source.Bar.FindNotificationAnchor(WidgetId, source.TileId) is not { } target) return false;
        source.Bar.Notifications.RememberSource(WidgetId, source);
        if (administration is { } editor)
        {
            editor.FocusSurface();
            return true;
        }
        var panel = current ?? CreatePanel();
        if (toggle && panel.anchor == target && panel.openRequested && !panel.closing)
            panel.DismissPanel();
        else
        {
            if (panel.anchor != target) panel.Attach(source, target);
            panel.OpenPanel();
        }
        return true;
    }

    private void Attach(WidgetNotificationAnchor source, FrameworkElement target)
    {
        Detach();
        Owner = source.Bar;
        anchor = target;
        movedByUser = false;
        source.Bar.LocationChanged += Follow;
        source.Bar.SizeChanged += Follow;
        target.SizeChanged += Follow;
        Follow(null, EventArgs.Empty);
    }

    private void Detach()
    {
        if (Owner == null) return;
        Owner.LocationChanged -= Follow;
        Owner.SizeChanged -= Follow;
        if (anchor != null) anchor.SizeChanged -= Follow;
    }

    private void Follow(object? sender, EventArgs args)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || Owner == null || movedByUser || dragging) return;
        var parent = new WindowInteropHelper(Owner).Handle;
        var bar = ScreenPlacement.GetWindowBounds(parent);
        var center = anchor is { IsLoaded: true }
            ? anchor.PointToScreen(new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2))
            : new Point(bar.Left + bar.Width / 2, bar.Top + bar.Height / 2);
        var area = ScreenPlacement.GetBounds((int)center.X, (int)center.Y).Work;
        int Px(int value) => ScreenPlacement.Pixels(parent, value);
        var w = Math.Min(Px(PanelWidth), area.Width);
        var h = Math.Min(Px(PanelHeight), area.Height);
        var gap = Px(6);
        int x = (int)center.X - w / 2, y = (int)center.Y - h / 2;
        if (bar.Height > bar.Width)
        {
            var opensLeft = bar.Left - area.Left >= w + gap;
            x = opensLeft ? bar.Left - w - gap : bar.Right + gap;
            entranceFrom = new Vector(opensLeft ? 8 : -8, 0);
        }
        else
        {
            var opensAbove = bar.Top - area.Top >= h + gap;
            y = opensAbove ? bar.Top - h - gap : bar.Bottom + gap;
            entranceFrom = new Vector(0, opensAbove ? 8 : -8);
        }
        x = Math.Clamp(x, area.Left, area.Right - w);
        y = Math.Clamp(y, area.Top, area.Bottom - h);
        ScreenPlacement.Move(handle, new(x, y, x + w, y + h));
    }

    private void FocusSurface()
    {
        if (closing) RevealSurface();
        if (!surfaceReady) return;
        if (!IsVisible) Show();
        Activate();
    }

    private void RevealSurface()
    {
        var reversing = closing;
        closing = false;
        surface.IsHitTestVisible = true;
        if (SystemParameters.ClientAreaAnimation)
            AnimateSurface(show: true, fromEntrance: !reversing);
        else
            FinishMotion();
    }

    private void AnimateSurface(bool show, bool fromEntrance = false)
    {
        var revision = ++motionRevision;
        var fade = Step(fromEntrance ? 0 : surface.Opacity, show ? 1 : 0);
        var x = Step(fromEntrance ? entranceFrom.X : offset.X, show ? 0 : entranceFrom.X);
        var y = Step(fromEntrance ? entranceFrom.Y : offset.Y, show ? 0 : entranceFrom.Y);
        if (show && loadingShell is { Visibility: Visibility.Visible })
        {
            fade.Completed += (_, _) =>
            {
                if (revision == motionRevision) loadingShell.Visibility = Visibility.Collapsed;
            };
        }
        if (!show)
        {
            fade.Completed += (_, _) =>
            {
                if (revision != motionRevision || !closing) return;
                if (!admin && parkAfterExit) ParkPanel();
                else
                {
                    closeCommitted = true;
                    Close();
                }
            };
        }

        surface.Opacity = show ? 1 : 0;
        surface.BeginAnimation(OpacityProperty, fade);
        offset.BeginAnimation(TranslateTransform.XProperty, x);
        offset.BeginAnimation(TranslateTransform.YProperty, y);

        DoubleAnimation Step(double from, double to) => new(from, to, TimeSpan.FromMilliseconds(190))
        {
            FillBehavior = show ? FillBehavior.Stop : FillBehavior.HoldEnd,
            EasingFunction = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn }
        };
    }

    private void FinishMotion()
    {
        motionRevision++;
        surface.Opacity = 1;
        surface.BeginAnimation(OpacityProperty, null);
        offset.BeginAnimation(TranslateTransform.XProperty, null);
        offset.BeginAnimation(TranslateTransform.YProperty, null);
        if (surfaceReady && loadingShell is not null) loadingShell.Visibility = Visibility.Collapsed;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || closeCommitted) return;
        if (!surfaceReady || !IsVisible || Dispatcher.HasShutdownStarted ||
            !SystemParameters.ClientAreaAnimation || dragging)
        {
            closeCommitted = true;
            return;
        }

        e.Cancel = true;
        if (closing) return;
        closing = true;
        surface.IsHitTestVisible = false;
        AnimateSurface(show: false);
    }

    private void FitPanelAtCurrentPosition()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || dragging) return;
        var bounds = ScreenPlacement.GetWindowBounds(handle);
        var area = ScreenPlacement.GetBounds(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2).Work;
        var width = Math.Min(ScreenPlacement.Pixels(handle, PanelWidth), area.Width);
        var height = Math.Min(ScreenPlacement.Pixels(handle, PanelHeight), area.Height);
        var x = Math.Clamp(bounds.Left, area.Left, area.Right - width);
        var y = Math.Clamp(bounds.Top, area.Top, area.Bottom - height);
        ScreenPlacement.Move(handle, new(x, y, x + width, y + height));
    }

    private void OpenAdministration()
    {
        if (administration is { } editor) { editor.FocusSurface(); return; }
        var area = SystemParameters.WorkArea;
        administration = new TaxCalendarWindow(true)
        {
            Title = "Desk Bars · Administración tributaria",
            Owner = Owner, Width = Math.Min(area.Width, 1160), Height = Math.Min(area.Height, 880),
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            AllowsTransparency = true, Background = Brushes.Transparent, Topmost = Topmost, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        administration.Show();
    }

    private TaxCalendarWindow(bool admin)
    {
        this.admin = admin;
        var view = new WebView2CompositionControl
        {
            DefaultBackgroundColor = System.Drawing.Color.Transparent,
            AllowDrop = admin,
            AllowExternalDrop = false
        };
        // The transparent surface lets WebView2 prepare its first frame without flashing.
        surface = new Border { Child = view, Opacity = 0, IsHitTestVisible = false, RenderTransform = offset };
        if (admin) Content = surface;
        else InitializePanelContent();
        PreviewMouseLeftButtonDown += (_, e) => DragFromHeading(view, e);
        if (admin)
        {
            view.PreviewDragEnter += PreviewCsvDrop;
            view.PreviewDragOver += PreviewCsvDrop;
            view.PreviewDrop += ReceiveCsvDrop;
        }
        bridge = new EditorBridge(view, Receive, message =>
        {
            if (!admin) HandlePanelLoadError(message);
            else
            {
                MessageBox.Show(this, message);
                Close();
            }
        }, calendar: !admin, taxAdmin: admin);
        if (!admin)
        {
            SourceInitialized += Follow;
            Loaded += Follow;
            DpiChanged += (_, _) => Dispatcher.InvokeAsync(FitPanelAtCurrentPosition);
        }
        Loaded += StartBridge;
        Closed += (_, _) =>
        {
            motionRevision++;
            calendarReadRevision++;
            bridge.Dispose();
            if (admin)
            {
                administration = null;
                if (closeCommitted && !Dispatcher.HasShutdownStarted && Owner is { IsVisible: true } &&
                    current is { openRequested: true, IsVisible: false } panel)
                    panel.FocusSurface();
            }
            else
            {
                StopInventoryWatch();
                Detach();
                if (ReferenceEquals(current, this))
                {
                    CompletePreload();
                    current = null;
                }
            }
        };
    }

    // Wait for an opportunity to render the loading shell before WebView2 initialization starts on the dispatcher.
    private async void StartBridge(object sender, RoutedEventArgs args)
    {
        Loaded -= StartBridge;
        var revision = calendarReadRevision;
        // Let the bars and a requested loading shell render before initializing WebView2.
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (revision == calendarReadRevision)
            await bridge.StartAsync(SettingsStore.ForCurrentUser().EditorProfile);
    }

    private void Receive(JsonElement msg)
    {
        if (!msg.TryGetProperty("action", out var a)) return;
        try
        {
            switch (a.GetString())
            {
                case "close":
                    if (admin) Close();
                    else DismissPanel();
                    break;
                case "admin" when !admin && openRequested && !closing: OpenAdministration(); break;
                case "tax-surface-rendered" when !surfaceReady:
                    surfaceReady = true;
                    if (admin)
                    {
                        if (current is { closing: false } panel)
                        {
                            panel.FinishMotion();
                            panel.Hide();
                        }
                        Activate();
                    }
                    if (admin || openRequested) ShowReadySurface();
                    _ = ReadCalendarsAsync();
                    break;
                case "tax-inventory-rendered" when !admin:
                    FinishPreload();
                    break;
                case "read-tax-csv" when surfaceReady:
                    (current ?? this).inventory = null;
                    _ = ReadCalendarsAsync();
                    break;
                case "tax-window-drag-bounds":
                    windowDragBounds = ReadBounds(msg);
                    break;
                case "tax-drop-bounds" when admin:
                    csvDropBounds = ReadBounds(msg);
                    break;
                case "save-tax-csv" when admin:
                    if (!msg.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
                        !msg.TryGetProperty("csv", out var csv) || csv.ValueKind != JsonValueKind.String)
                        break;
                    using (InventoryRequestScope?.Invoke())
                    {
                        var saved = UserFiles.Save(name.GetString()!, csv.GetString()!);
                        (current ?? this).inventory = null;
                        _ = ReadCalendarsAsync(saved.Entries, saved.Name);
                    }
                    break;
                case "schedule-start":
                case "schedule-part":
                case "schedule-end":
                    ReceiveSchedule(a.GetString()!, msg);
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.EncoderFallbackException)
        {
            bridge.Post(new { type = "tax-error", message = ex.Message });
            if (!admin) MessageBox.Show(this, ex.Message, Title);
        }
    }

    private void ReceiveSchedule(string action, JsonElement message)
    {
        if (!message.TryGetProperty("id", out var value) || value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { Length: > 0 and <= 64 } id) return;
        var changed = false;
        try
        {
            switch (action)
            {
                case "schedule-start" when TryReadSize("length", out var length):
                    schedule.Start(id, length);
                    break;
                case "schedule-part" when TryReadSize("offset", out var offset) &&
                    message.TryGetProperty("part", out var part) && part.ValueKind == JsonValueKind.String:
                    schedule.Append(id, offset, part.GetString()!);
                    break;
                case "schedule-end":
                    changed = schedule.Complete(id);
                    bridge.Post(new { type = "tax-schedule-result", id });
                    break;
                default:
                    throw new IOException("La agenda recibida no es válida.");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            schedule.Reset();
            bridge.Post(new { type = "tax-schedule-result", id, error = error.Message });
            return;
        }
        if (changed) ScheduleSaved?.Invoke();

        bool TryReadSize(string property, out int number)
        {
            number = 0;
            return message.TryGetProperty(property, out var field) && field.ValueKind == JsonValueKind.Number &&
                field.TryGetInt32(out number);
        }
    }

    private static Rect ReadBounds(JsonElement message) =>
        message.TryGetProperty("bounds", out var bounds) && bounds.ValueKind == JsonValueKind.Array && bounds.GetArrayLength() == 4
            ? new Rect(new Point(bounds[0].GetDouble(), bounds[1].GetDouble()), new Point(bounds[2].GetDouble(), bounds[3].GetDouble()))
            : Rect.Empty;

    private void DragFromHeading(FrameworkElement view, MouseButtonEventArgs e)
    {
        if (dragging || closing || !surfaceReady || e.LeftButton != MouseButtonState.Pressed || !windowDragBounds.Contains(e.GetPosition(view))) return;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var before = ScreenPlacement.GetWindowBounds(handle);
        e.Handled = true;
        FinishMotion();
        dragging = true;
        try { DragMove(); }
        finally { dragging = false; }
        var after = ScreenPlacement.GetWindowBounds(handle);
        if (before.Left != after.Left || before.Top != after.Top) movedByUser = true;
        if (!admin)
        {
            FitPanelAtCurrentPosition();
            return;
        }
        if (before.Left == after.Left && before.Top == after.Top) return;
        var area = ScreenPlacement.GetBounds(after.Left + after.Width / 2, after.Top + after.Height / 2).Work;
        var width = Math.Min(after.Width, area.Width);
        var height = Math.Min(after.Height, area.Height);
        var x = Math.Clamp(after.Left, area.Left, area.Right - width);
        var y = Math.Clamp(after.Top, area.Top, area.Bottom - height);
        ScreenPlacement.Move(handle, new(x, y, x + width, y + height));
    }

    private void PreviewCsvDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = csvDropBounds.Contains(e.GetPosition((IInputElement)sender))
            ? DragDropEffects.Copy & e.AllowedEffects : DragDropEffects.None;
        e.Handled = true;
    }

    private async void ReceiveCsvDrop(object sender, DragEventArgs e)
    {
        PreviewCsvDrop(sender, e);
        if (e.Effects != DragDropEffects.Copy) return;
        var sequence = ++dropSequence;
        bridge.Post(new { type = "tax-drop-start", sequence });
        try
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files)
                throw new IOException("Suelta un solo archivo CSV.");
            var path = files[0];
            if (!Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Elige un archivo con extensión .csv.");
            var csv = await TaxCalendarFiles.ReadDroppedCsvAsync(path);
            bridge.Post(new { type = "tax-drop-file", sequence, name = Path.GetFileName(path), csv });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            var message = ex is System.Text.DecoderFallbackException ? "El archivo debe estar codificado en UTF-8."
                : ex is FileNotFoundException or UnauthorizedAccessException ? "No se pudo leer el archivo."
                : ex.Message;
            bridge.Post(new { type = "tax-drop-file", sequence, error = message });
        }
    }

    private async Task ReadCalendarsAsync(IReadOnlyList<TaxCalendarFiles.Entry>? savedFiles = null, string? savedName = null)
    {
        // A later reload, import, or window close invalidates earlier inventory responses.
        var revision = ++calendarReadRevision;
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (revision != calendarReadRevision) return;
        try
        {
            var (files, systemFiles, remoteRevisions) = await (current ?? this).GetInventory(savedFiles);
            if (revision != calendarReadRevision || !bridge.CanPost) return;

            var refreshSchedule = !admin && administration is not { surfaceReady: true } && remoteRevisions != remoteScheduleRevisions;
            bridge.Post(new { type = "tax-csv", files, systemFiles, savedName, refreshSchedule });
            if (refreshSchedule || admin) remoteScheduleRevisions = remoteRevisions;
            if (admin && savedName is not null && current is { } panel && panel.surfaceReady)
            {
                // The editor's newer snapshot supersedes an in-flight read in the hidden panel.
                panel.calendarReadRevision++;
                panel.bridge.Post(new { type = "tax-csv", files, systemFiles });
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (revision != calendarReadRevision) return;
            if (!admin) FinishPreload();
            bridge.Post(new { type = savedName is null ? "tax-csv-error" : "tax-error", message = error.Message });
        }
    }
}
