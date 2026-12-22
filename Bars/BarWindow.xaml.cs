using System.Diagnostics;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Displays one desktop bar and translates its settings into native placement and widget visuals.</summary>
public partial class BarWindow : Window
{
    private static readonly Brush WidgetSeparator = BarPalette.CreateBrush("#7F8BA1", 42);

    private readonly BarDefinition bar;
    private readonly WidgetCatalog widgets;
    private readonly Action<BarDefinition> selectBar;
    private readonly Action<BarDefinition> showSettings;
    private readonly Action positionSaved;
    private readonly Action showDockError;
    private readonly Action activitySeen;
    private readonly Dictionary<string, Tile> tiles = new();
    private IntPtr handle;
    private bool registered;
    private ScreenPlacement.Rect? reservation;
    private string? reservedDisplayId;
    private bool reservedOnRight;
    private bool positionPending;
    private bool dragging;
    private bool vertical;
    private bool overlapsTaskbarArea;
    private IntPtr taskbarOwner;
    private IntPtr originalOwner;
    private bool catalogLoading;
    private WidgetActionPopup? actionPopup;

    /// <summary>The bar's offset index among bars using the same placement.</summary>
    internal int Lane { get; set; }
    internal WidgetNotificationHost Notifications { get; }
    internal FrameworkElement NotificationFrame => Frame;
    internal BarPlacement NotificationPlacement => bar.Placement;

    /// <summary>Creates a desktop bar connected to its widget catalog and dashboard callbacks.</summary>
    internal BarWindow(BarDefinition bar, WidgetCatalog widgets, Action<BarDefinition> selectBar,
        Action<BarDefinition> showSettings, Action positionSaved, Action showDockError, Action activitySeen,
        WidgetNotificationHost notifications)
    {
        this.bar = bar;
        this.widgets = widgets;
        this.selectBar = selectBar;
        this.showSettings = showSettings;
        this.positionSaved = positionSaved;
        this.showDockError = showDockError;
        this.activitySeen = activitySeen;
        Notifications = notifications;
        InitializeComponent();
        LocationChanged += (_, _) => Notifications.Refresh(this);
        LayoutUpdated += (_, _) => Notifications.Refresh(this);
        IsVisibleChanged += (_, _) => Notifications.Refresh(this);
        Closed += (_, _) => Notifications.RemoveBar(this);
        Title = "Desk Bars · " + bar.DisplayName;
        Configure();
    }

    /// <summary>Rebuilds the widget strip after assignments, presentation, or orientation change.</summary>
    internal void Configure(bool retainTiles = false)
    {
        var desired = GetVisibleTiles().ToArray();
        var keys = desired.Select(item => TileId(item.Widget, item.Clock, item.Instance)).ToArray();
        if (retainTiles && widgetCards.Keys.SequenceEqual(keys, StringComparer.OrdinalIgnoreCase)) return;
        var crossesEmpty = (widgetCards.Count == 0) != (keys.Length == 0);
        var panelStart = retainTiles && crossesEmpty ? PrepareEmptyPanelResize() : null;
        if (panelStart is null && panelResize is not null) ClearWidgetMotion();
        var motion = retainTiles && panelStart is null ? PrepareWidgetMotion(keys) : null;
        if (!retainTiles) ClearWidgetMotion();
        var previousCards = retainTiles ? new Dictionary<string, Border>(widgetCards, StringComparer.OrdinalIgnoreCase) : null;
        var previousTiles = retainTiles ? new Dictionary<string, Tile>(tiles, StringComparer.OrdinalIgnoreCase) : null;
        vertical = bar.IsVertical;
        ApplyAppearance();
        Grip.Visibility = vertical || bar.Locked ? Visibility.Collapsed : Visibility.Visible;
        Tiles.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        if (!retainTiles) CloseWidgetAction();
        Tiles.Children.Clear();
        tiles.Clear();
        widgetCards.Clear();
        foreach (var (widget, clock, instance) in desired)
        {
            if (bar.ShowWidgetSeparators && Tiles.Children.Count > 0)
            {
                Tiles.Children.Add(new Border
                {
                    Background = WidgetSeparator,
                    Width = vertical ? double.NaN : 1,
                    Height = vertical ? 1 : double.NaN,
                    Margin = vertical ? new Thickness(7, 0, 7, 0) : new Thickness(0, 5, 0, 5),
                    IsHitTestVisible = false
                });
            }
            var key = TileId(widget, clock, instance);
            if (previousCards?.TryGetValue(key, out var existing) == true)
            {
                existing.RenderTransform = Transform.Identity;
                Tiles.Children.Add(existing);
                widgetCards.Add(key, existing);
                if (previousTiles?.TryGetValue(key, out var tile) == true) tiles.Add(key, tile);
            }
            else AddComposedTile(widget, clock, instance);
        }
        foreach (var card in widgetCards.Values)
            card.HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        if (Tiles.Children.Count == 0)
        {
            Tiles.Children.Add(new TextBlock
            {
                Text = catalogLoading ? "Cargando widgets…" : "No hay widgets disponibles", Width = vertical ? 100 : 150,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(7),
                Opacity = panelStart is null && WidgetMotionLayer.Children.Count > 0 ? 0 : 1
            });
        }

        if (handle != IntPtr.Zero) FitWidgetWidths();
        if (panelStart is { } start) StartEmptyPanelResize(start);
        else FinishWidgetLayout(motion);
    }

    /// <summary>Replaces the empty state when the widget catalog finishes loading.</summary>
    internal void SetCatalogLoading(bool loading)
    {
        if (catalogLoading == loading) return;
        catalogLoading = loading;
        Configure();
        Display();
    }

    /// <summary>Updates frame and strip appearance without rebuilding widget content.</summary>
    internal void ApplyAppearance()
    {
        BarScaleTransform.ScaleX = BarScaleTransform.ScaleY = bar.BarScale / 100d;
        BarChrome.Background = bar.ShowBackground ? BarPalette.CreateBrush(bar.BackgroundColor, bar.BackgroundOpacity) : Brushes.Transparent;
        BarChrome.BorderBrush = bar.ShowBorder ? BarPalette.CreateBrush(bar.BorderColor, 100) : Brushes.Transparent;
        Frame.BorderThickness = BarChrome.BorderThickness = new Thickness(bar.ShowBorder ? 1 : 0);
        LocateOutline.CornerRadius = BarChrome.CornerRadius = new CornerRadius(bar.CornerRadius);
        WidgetView.HorizontalAlignment = vertical ? HorizontalAlignment.Center : bar.Alignment switch
        {
            WidgetAlignment.Start => HorizontalAlignment.Left,
            WidgetAlignment.End => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };
        WidgetView.VerticalAlignment = !vertical ? VerticalAlignment.Stretch : bar.Alignment switch
        {
            WidgetAlignment.Start => VerticalAlignment.Top,
            WidgetAlignment.End => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Center
        };
    }

    /// <summary>Expands a clock assignment into its saved clocks while preserving the bar's order.</summary>
    private IEnumerable<(WidgetInfo Widget, BarClock? Clock, BarWidgetInstance? Instance)> GetVisibleTiles()
    {
        foreach (var id in bar.WidgetIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var widget = widgets.Available.FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
            if (widget is null) continue;
            if (widget.SettingsPerBar)
            {
                foreach (var instance in bar.WidgetInstances.Where(item => item.WidgetId == widget.Id))
                    yield return (widget, null, instance);
                continue;
            }
            if (widget.Clock is null)
            {
                yield return (widget, null, null);
                continue;
            }
            foreach (var clock in bar.Clocks ?? [])
            {
                if (string.Equals(clock.WidgetId, widget.Id, StringComparison.OrdinalIgnoreCase))
                    yield return (widget, clock, null);
            }
        }
    }

    /// <summary>Acknowledges activity and opens the link from the current reading when it is HTTPS.</summary>
    private bool OpenWidgetLink(string widgetId, string tileId)
    {
        if (widgetId == TaxCalendarWindow.WidgetId)
            return TaxCalendarWindow.Open(new WidgetNotificationAnchor(this, tileId), toggle: true);
        MarkActivitySeen(widgetId);
        if (widgets.Read(widgetId).Link is not { IsAbsoluteUri: true, Scheme: "https" } link)
            return false;
        try
        {
            Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    internal FrameworkElement? FindNotificationAnchor(string widgetId, string tileId) =>
        IsVisible && tiles.TryGetValue(tileId, out var tile) &&
        string.Equals(tile.Widget.Id, widgetId, StringComparison.OrdinalIgnoreCase) &&
        widgetCards.TryGetValue(tileId, out var card) && card.IsVisible && card.IsLoaded ? card : null;

    /// <summary>Clears unread activity and refreshes the bar when that state changes.</summary>
    private void MarkActivitySeen(string widgetId)
    {
        if (!widgets.MarkActivitySeen(widgetId)) return;
        activitySeen();
        Display();
    }

    /// <summary>Gives every tile the same unscaled padding and a full-size content surface.</summary>
    private Border CreateWidgetContainer(FrameworkElement content, string tileId) => new()
    {
        Background = Brushes.Transparent,
        Padding = new Thickness(7, 3, 7, 3),
        Tag = content.Width,
        ClipToBounds = true,
        Child = new Border
        {
            Child = new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Child = content
            }
        }
    };

    /// <summary>Creates a tooltip relative to the whole bar and constrains its width at the screen edge.</summary>
    private ToolTip CreateWidgetToolTip(FrameworkElement anchor, string text, bool showStatus = false,
        LiveTooltipIndicator? liveIndicator = null, FrameworkElement? content = null, double? contentWidth = null)
    {
        // The tooltip service otherwise uses the hovered widget as the target when opening the tooltip.
        ToolTipService.SetPlacementTarget(anchor, this);
        var tooltip = new ToolTip
        {
            Style = (Style)FindResource(content is not null ? "WidgetToolTip" : showStatus ? "StatusWidgetToolTip" : "BarWidgetToolTip"),
            Content = content is not null ? content : showStatus ? new StatusTooltip(text, null, liveIndicator) : text,
            PlacementTarget = this,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (popup, frame, _) => PlaceWidgetToolTip(anchor, popup, frame)
        };
        if (contentWidth is { } width) tooltip.MaxWidth = width + tooltip.Padding.Left + tooltip.Padding.Right;
        if (!vertical)
        {
            anchor.ToolTipOpening += (_, _) =>
            {
                // Wrap near the screen edge so WPF does not shift the tooltip left of its widget.
                var origin = anchor.PointToScreen(new Point(0, 0));
                var bounds = ScreenPlacement.GetBounds((int)origin.X, (int)origin.Y);
                var right = origin.X < bounds.Work.Right ? bounds.Work.Right : bounds.Screen.Right;
                tooltip.MaxWidth = Math.Max(1, Math.Floor((right - origin.X) / VisualTreeHelper.GetDpi(anchor).DpiScaleX));
            };
        }
        return tooltip;
    }

    /// <summary>Keeps a tooltip outside the frame and aligned with the hovered widget.</summary>
    private CustomPopupPlacement[] PlaceWidgetToolTip(FrameworkElement anchor, Size popup, Size frame)
    {
        const double gap = 4;
        var start = anchor.TranslatePoint(new Point(0, 0), this);
        if (vertical)
        {
            var left = new CustomPopupPlacement(new Point(-popup.Width - gap, start.Y), PopupPrimaryAxis.Vertical);
            var right = new CustomPopupPlacement(new Point(frame.Width + gap, start.Y), PopupPrimaryAxis.Vertical);
            return bar.Placement == BarPlacement.RightEdge ? [left, right] : [right, left];
        }

        return
        [
            new(new Point(start.X, -popup.Height - gap), PopupPrimaryAxis.Horizontal),
            new(new Point(start.X, frame.Height + gap), PopupPrimaryAxis.Horizontal)
        ];
    }

    /// <summary>Closes the active widget panel so its running action can cancel.</summary>
    private void CloseWidgetAction()
    {
        if (actionPopup is not null) actionPopup.IsOpen = false;
        actionPopup = null;
    }

    /// <summary>Checks whether the tile exists on this bar, including clock and route instances.</summary>
    internal bool HasWidgetTile(string id) => widgetCards.ContainsKey(id);

    /// <summary>Reports the unscaled content and padding used by each width slider in Auto.</summary>
    internal object GetWidgetWidthMetrics() => widgetCards.ToDictionary(item => item.Key, item => new
    {
        Content = (double)item.Value.Tag,
        Padding = 0
    });

    /// <summary>Applies the saved width and scale without replacing the tile.</summary>
    internal void ApplyWidgetDimensions(string id)
    {
        if (!widgetCards.TryGetValue(id, out var card)) return;
        if (handle == IntPtr.Zero) ApplyCardDimensions(card, id, tiles.GetValueOrDefault(id)?.Clock?.Scale ?? 100);
        else FitWidgetWidths();
        RequestPosition();
    }

    /// <summary>Updates the existing clock without rebuilding the bar.</summary>
    internal void ApplyClockScale(BarClock clock)
    {
        var id = ClockTileId(clock);
        if (!tiles.TryGetValue(id, out var tile)) return;
        tiles[id] = tile with { Clock = clock };
        bar.WidgetScales.Remove(id);
        ApplyWidgetDimensions(id);
    }

    /// <summary>Identifies a rendered clock independently from the other clocks in its widget assignment.</summary>
    private static string ClockTileId(BarClock clock) => $"{clock.WidgetId}:{clock.Id}";

    /// <summary>Separates space reserved on the bar from the scale applied to the content.</summary>
    private void ApplyCardDimensions(Border card, string id, int defaultScale = 100, double? fittedWidth = null)
    {
        ApplyComposedCardDimensions(card, id, defaultScale, fittedWidth);
    }

    /// <summary>Applies published readings to the visuals on this bar.</summary>
    internal void Display(string? widgetId = null)
    {
        var now = DateTimeOffset.Now;
        foreach (var (id, tile) in tiles)
        {
            if (widgetId is not null && !string.Equals(tile.Widget.Id, widgetId, StringComparison.OrdinalIgnoreCase)) continue;
            var reading = tile.Clock is { } clock && tile.Widget.Clock is { } readout
                ? ReadClock(readout, now, clock)
                : tile.Instance is { } instance ? ReadConfiguredTile(tile.Widget, instance) : widgets.Read(id);
            DisplayComposedTile(id, tile, reading);
        }
    }

    internal bool HasCompletedReads => tiles.Values.Any(tile =>
        widgets.HasCompletedRead(bar, tile.Widget.Id, tile.Instance?.Id));

    /// <summary>Refreshes loaders between reading ticks without scheduling additional queries.</summary>
    internal void UpdateLoadingIndicators()
    {
        foreach (var tile in tiles.Values)
        {
            var id = TileId(tile.Widget, tile.Clock, tile.Instance);
            if (tile.RenderContext is { } context &&
                context.IsLoading != widgets.IsLoading(bar, id, tile.Widget.Id, tile.Instance?.Id))
                DisplayComposedTile(id, tile, context.Reading);
        }
    }

    /// <summary>Reads a local clock and isolates a faulty reader from the rest of the bar.</summary>
    private WidgetReading ReadClock(WidgetClock readout, DateTimeOffset now, BarClock clock)
    {
        try
        {
            if (readout.ReadConfigured is { } configured)
                return configured(widgets.ClockContext(clock.WidgetId, now), clock.Zone);
            var read = clock.ShowSeconds ? readout.ReadWithSeconds ?? readout.Read : readout.Read;
            return read(now, clock.Zone);
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            return new("â€”", Detail: "Zona horaria no disponible.");
        }
    }

    /// <summary>Installs the native window hook and positions the bar once its handle exists.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowMessage);
        PositionBar();
    }

    /// <summary>Closes the widget panel and releases any desktop reservation held by the bar.</summary>
    protected override void OnClosed(EventArgs e)
    {
        CloseWidgetAction();
        ClearWidgetMotion();
        ReleaseEdgeReservation();
        handle = IntPtr.Zero;
        base.OnClosed(e);
    }

    /// <summary>Detaches the shell taskbar before this window closes.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel) UpdateTaskbarOwner(IntPtr.Zero);
    }

    /// <summary>Coalesces placement requests until the strip has measured its current content.</summary>
    internal void RequestPosition()
    {
        if (handle == IntPtr.Zero || positionPending || dragging || panelResize is not null || WidgetMotionLayer.Children.Count > 0) return;
        positionPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            positionPending = false;
            if (handle != IntPtr.Zero && !dragging && panelResize is null && WidgetMotionLayer.Children.Count == 0) PositionBar();
        }));
    }

    /// <summary>Repositions a bar after its monitor preference or desktop topology changes.</summary>
    internal void RefreshDisplayPlacement()
    {
        ClearWidgetMotion();
        ApplyAppearance();
        RequestPosition();
    }

    /// <summary>Measures the widget strip and applies its docked or floating window bounds.</summary>
    private void PositionBar()
    {
        var dockDisplay = vertical ? ScreenPlacement.ResolveDockDisplay(bar.DockMonitorId) : null;
        FitWidgetWidths(dockDisplay);
        var (targetWidth, targetHeight) = MeasureWindowInPixels();
        if (vertical)
        {
            UpdateTaskbarOwner(IntPtr.Zero);
            var display = dockDisplay;
            var right = bar.Placement == BarPlacement.RightEdge;
            if (registered && (reservedDisplayId != display?.Id || reservedOnRight != right))
                ReleaseEdgeReservation();
            if (!registered) registered = ScreenPlacement.RegisterBar(handle);
            if (registered)
            {
                reservedDisplayId = display?.Id;
                reservedOnRight = right;
                reservation = ScreenPlacement.PlaceOnEdge(handle, display?.Screen ?? ScreenPlacement.GetBounds().Screen,
                    right, targetWidth, targetHeight, reservation);
                return;
            }
            showDockError();
        }
        else ReleaseEdgeReservation();

        PositionFloating(targetWidth, targetHeight);
    }

    /// <summary>Releases the prior monitor edge before docking elsewhere or closing.</summary>
    private void ReleaseEdgeReservation()
    {
        if (registered) ScreenPlacement.UnregisterBar(handle);
        registered = false;
        reservation = null;
        reservedDisplayId = null;
    }

    /// <summary>Converts the scaled layout to physical dimensions for Windows placement.</summary>
    private (int Width, int Height) MeasureWindowInPixels()
    {
        var size = MeasureBar();
        return (ScreenPlacement.Pixels(handle, size.Width * BarScaleTransform.ScaleX),
            ScreenPlacement.Pixels(handle, size.Height * BarScaleTransform.ScaleY));
    }

    /// <summary>Returns the unscaled height used by the editor's automatic sizing control.</summary>
    internal int GetAutomaticHeight() => (int)Math.Ceiling(MeasureBar(automaticHeight: true).Height);

    /// <summary>Measures the panel independently of the current window bounds.</summary>
    private Size MeasureBar(bool automaticHeight = false)
    {
        var available = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Tiles.Measure(available);
        Grip.Measure(available);
        var widgetsSize = Tiles.DesiredSize;
        var gripSize = Grip.DesiredSize;
        // The grip consumes space along the strip, so the cross-axis only needs the larger element.
        var widthNeeded = vertical ? Math.Max(widgetsSize.Width, gripSize.Width) : widgetsSize.Width + gripSize.Width;
        var heightNeeded = vertical ? widgetsSize.Height + gripSize.Height : Math.Max(widgetsSize.Height, gripSize.Height);
        var padding = Frame.Padding;
        var border = Frame.BorderThickness;
        var naturalHeight = Math.Max(BarDefinition.MinimumBarHeight, heightNeeded + padding.Top + padding.Bottom + border.Top + border.Bottom);
        return new Size(Math.Max(50, widthNeeded + padding.Left + padding.Right + border.Left + border.Right),
            !automaticHeight && bar.BarHeight is { } height ? height : naturalHeight);
    }

    /// <summary>Positions a bar which has no active desktop edge reservation.</summary>
    private void PositionFloating(int targetWidth, int targetHeight)
    {
        var floating = bar.Placement == BarPlacement.Floating;
        var bounds = floating ? ScreenPlacement.GetBounds(bar.X, bar.Y) : ScreenPlacement.GetBounds();
        var margin = ScreenPlacement.Pixels(handle, 12);
        var overlay = floating && bar.AllowTaskbarOverlay;
        var limits = overlay ? bounds.Screen : bounds.Work;
        var width = Math.Min(limits.Width, targetWidth);
        var height = Math.Min(limits.Height, targetHeight);
        var bottom = bounds.Work.Bottom - height - margin - Lane * (height + margin);
        var left = bounds.Work.Left + margin;
        // Stagger newly created floating bars until the user gives each one its own coordinates.
        var offset = ScreenPlacement.Pixels(handle, (bar.Id - 1) % 6 * 30);
        var x = Math.Clamp(floating ? bar.X ?? left + offset : left, limits.Left, limits.Right - width);
        var y = Math.Clamp(vertical ? bounds.Work.Top + margin : floating ? bar.Y ?? bottom - offset : bottom,
            limits.Top, limits.Bottom - height);
        var panel = new ScreenPlacement.Rect(x, y, x + width, y + height);
        overlapsTaskbarArea = overlay && IsInTaskbarArea(bounds, panel);
        UpdateTaskbarOwner(overlapsTaskbarArea && bar.Locked
            ? ScreenPlacement.FindOverlappingTaskbar(panel) : IntPtr.Zero);
        ScreenPlacement.Move(handle, panel, overlapsTaskbarArea);
    }

    /// <summary>Keeps a locked overlay above its taskbar through the native owner relationship.</summary>
    private void UpdateTaskbarOwner(IntPtr owner)
    {
        if (handle == IntPtr.Zero || owner == taskbarOwner) return;
        if (taskbarOwner == IntPtr.Zero) originalOwner = ScreenPlacement.WindowOwner(handle);
        if (ScreenPlacement.SetWindowOwner(handle, owner == IntPtr.Zero ? originalOwner : owner))
            taskbarOwner = owner;
    }

    /// <summary>Identifies panels Explorer can cover, including at an auto-hidden taskbar edge.</summary>
    private static bool IsInTaskbarArea(ScreenPlacement.MonitorBounds bounds, ScreenPlacement.Rect panel)
    {
        if (!bounds.Work.Contains(panel)) return true;
        if (!bounds.Work.Equals(bounds.Screen)) return false;

        // An auto-hidden taskbar can leave the full monitor available until the pointer reaches its edge.
        return panel.Left == bounds.Screen.Left || panel.Right == bounds.Screen.Right ||
            panel.Top == bounds.Screen.Top || panel.Bottom == bounds.Screen.Bottom;
    }

    /// <summary>Restores the requested topmost placement when Explorer covers the bar.</summary>
    internal void KeepAboveTaskbar()
    {
        if (overlapsTaskbarArea && handle != IntPtr.Zero && IsVisible && Topmost &&
            bar.Placement == BarPlacement.Floating && bar.AllowTaskbarOverlay && !dragging &&
            ScreenPlacement.IsCoveredByTaskbar(handle))
            ScreenPlacement.Raise(handle, topmost: true);
    }

    /// <summary>Briefly highlights the bar so it can be identified on the desktop.</summary>
    internal void Locate()
    {
        if (handle == IntPtr.Zero || !IsVisible) return;
        ScreenPlacement.Raise(handle, Topmost);

        var highlight = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        highlight.KeyFrames.Add(new LinearDoubleKeyFrame(LocateOutline.Opacity, TimeSpan.Zero));
        highlight.KeyFrames.Add(new EasingDoubleKeyFrame(.55, TimeSpan.FromMilliseconds(150), new CubicEase { EasingMode = EasingMode.EaseOut }));
        highlight.KeyFrames.Add(new LinearDoubleKeyFrame(.55, TimeSpan.FromMilliseconds(900)));
        highlight.KeyFrames.Add(new EasingDoubleKeyFrame(0, TimeSpan.FromMilliseconds(1400), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        LocateOutline.BeginAnimation(OpacityProperty, highlight, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Selects this bar in the dashboard when mouse interaction begins.</summary>
    private void BarPressed(object sender, MouseButtonEventArgs e) => selectBar(bar);

    /// <summary>Opens settings on double-click or saves the resulting coordinates after dragging.</summary>
    private void GripPressed(object sender, MouseButtonEventArgs e)
    {
        if (vertical || bar.Locked) return;
        if (e.ClickCount == 2) { showSettings(bar); return; }
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (panelResize is not null) CompleteEmptyPanelResize();
        var before = ScreenPlacement.GetWindowBounds(handle);
        dragging = true;
        try { DragMove(); }
        finally { dragging = false; }
        var after = ScreenPlacement.GetWindowBounds(handle);
        if (before.Left == after.Left && before.Top == after.Top) return;
        bar.X = after.Left;
        bar.Y = after.Top;
        bar.Placement = BarPlacement.Floating;
        positionSaved();
        RequestPosition();
    }

    /// <summary>Responds to Explorer restarts, AppBar notifications, and changes to the desktop geometry.</summary>
    private IntPtr WindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == ScreenPlacement.ExplorerRestarted)
        {
            UpdateTaskbarOwner(IntPtr.Zero);
            registered = false;
            reservation = null;
            RequestPosition();
        }
        else if (message == ScreenPlacement.AppBarNotify)
        {
            if (wParam.ToInt32() == 1) RequestPosition(); // ABN_POSCHANGED
            else if (wParam.ToInt32() == 2) Topmost = lParam == IntPtr.Zero; // ABN_FULLSCREENAPP
        }
        else if (message is 0x02E0 or 0x001A) RequestPosition();
        return IntPtr.Zero;
    }

    private sealed record Tile(WidgetInfo Widget, FrameworkElement Panel, ToolTip ToolTip, Button? LinkButton,
        BarClock? Clock, BarWidgetInstance? Instance,
        LiveTooltipIndicator? LiveTooltipIndicator, WidgetTooltipVisual? TooltipVisual,
        WidgetPanelVisual Surface, WidgetRenderState RenderContext);

    private sealed record StatusTooltip(string Text, string? Badge, LiveTooltipIndicator? LiveIndicator);

    /// <summary>Shows a slim left-to-right motion cue while a status tooltip reports live data.</summary>
    private sealed class LiveTooltipIndicator : Grid
    {
        private readonly Border segment;
        private readonly TranslateTransform translation = new();
        private bool isLive;

        /// <summary>Creates the clipped track and the animated segment beneath the Live badge.</summary>
        internal LiveTooltipIndicator()
        {
            Width = 28;
            Height = 2;
            HorizontalAlignment = HorizontalAlignment.Right;
            Margin = new Thickness(0, 1, 0, 5);
            ClipToBounds = true;
            Background = BarPalette.CreateBrush("#46546A", 100);
            Visibility = Visibility.Collapsed;
            segment = new Border
            {
                Width = 8,
                Height = 2,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = BarPalette.CreateBrush("#61E6A5", 100),
                CornerRadius = new CornerRadius(1),
                RenderTransform = translation
            };
            Children.Add(segment);
        }

        /// <summary>Starts or stops the status motion, respecting the Windows animation preference.</summary>
        internal void SetLive(bool value)
        {
            if (isLive == value) return;
            isLive = value;
            Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            translation.BeginAnimation(TranslateTransform.XProperty, null);
            translation.X = 0;
            if (value && SystemParameters.ClientAreaAnimation)
            {
                translation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Width - segment.Width,
                    TimeSpan.FromSeconds(1.35))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                });
            }
        }
    }

}
