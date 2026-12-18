using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Displays one desktop bar and translates its settings into native placement and widget visuals.</summary>
public partial class BarWindow : Window
{
    private static readonly Brush MeterTrack = BarPalette.CreateBrush("#3B4659", 100);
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
    private bool catalogLoading;
    private WidgetActionPopup? actionPopup;

    /// <summary>The bar's offset index among bars using the same placement.</summary>
    internal int Lane { get; set; }

    /// <summary>Creates a desktop bar connected to its widget catalog and dashboard callbacks.</summary>
    internal BarWindow(BarDefinition bar, WidgetCatalog widgets, Action<BarDefinition> selectBar,
        Action<BarDefinition> showSettings, Action positionSaved, Action showDockError, Action activitySeen)
    {
        this.bar = bar;
        this.widgets = widgets;
        this.selectBar = selectBar;
        this.showSettings = showSettings;
        this.positionSaved = positionSaved;
        this.showDockError = showDockError;
        this.activitySeen = activitySeen;
        InitializeComponent();
        Title = "Desktop Bars Â· " + bar.Name;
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
            else AddTile(widget, clock, instance);
        }
        foreach (var card in widgetCards.Values)
            card.HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        if (Tiles.Children.Count == 0)
        {
            Tiles.Children.Add(new TextBlock
            {
                Text = catalogLoading ? "Loading widgets…" : "No widgets available", Width = vertical ? 100 : 150,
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
        BarChrome.Background = bar.ShowBackground ? BarPalette.CreateBrush(bar.BackgroundColor, bar.BackgroundOpacity) : Brushes.Transparent;
        BarChrome.BorderBrush = bar.ShowBorder ? BarPalette.CreateBrush(bar.BorderColor, bar.BorderOpacity) : Brushes.Transparent;
        Frame.BorderThickness = BarChrome.BorderThickness = new Thickness(bar.ShowBorder && bar.BorderOpacity > 0 ? 1 : 0);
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

    /// <summary>Builds a readout or action tile from the widget metadata and current presentation.</summary>
    private void AddTile(WidgetInfo widget, BarClock? clock, BarWidgetInstance? instance)
    {
        var ink = BarPalette.CreateBrush(clock?.Color ?? widget.Accent, 100);
        if (clock is null && widgets.GetAction(widget.Id) is { } action)
        {
            AddActionTile(widget, action, ink);
            return;
        }

        var name = new TextBlock
        {
            Text = widget.Name, FontSize = 11, Foreground = ink, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var value = new TextBlock
        {
            Text = "â€”", FontSize = widget.ShowMeter || widget.ShowTrend ? 20 : 17, Foreground = (Brush)FindResource("Ink"),
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, widget.ShowTrend ? 0 : 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        var scrolling = widget.ScrollOverflowingValue ? new ScrollingValue(value) { Margin = value.Margin } : null;
        if (scrolling is not null) value.Margin = new Thickness(0);
        FrameworkElement valueVisual = scrolling is not null ? scrolling : value;
        var loader = new WidgetLoader(ink);
        var valueSlot = new Grid();
        valueSlot.Children.Add(valueVisual);
        valueSlot.Children.Add(loader);

        var tileId = TileId(widget, clock, instance);
        var scale = bar.GetWidgetScale(tileId, clock?.Scale ?? 100) / 100d;
        var compact = bar.CompactWidgets;
        if (!compact && scrolling is null && !widget.ShowTrend && !widget.ShowMeter)
        {
            value.TextWrapping = TextWrapping.Wrap;
            value.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            value.LineHeight = 17;
            value.MaxHeight = 34;
            value.Margin = new Thickness(0, 1, 0, 0);
        }
        var activityDot = clock is null && (widget.ShowActivityIndicator || widget.ShowStatusIndicator) ? new ActivityDot() : null;
        FrameworkElement status = valueSlot;
        if (!compact && activityDot is not null)
        {
            var statusRow = new DockPanel();
            DockPanel.SetDock(activityDot, Dock.Right);
            statusRow.Children.Add(activityDot);
            statusRow.Children.Add(valueSlot);
            status = statusRow;
        }
        var iconSize = widget.ReadingIcons.Count > 0 ? 19 : compact ? 15 : 13;
        const int iconGap = 5;
        var hasIcon = widget.Icon is not null || widget.ReadingIcons.Count > 0;
        var iconWidth = hasIcon ? iconSize + iconGap : 0;
        var icon = hasIcon ? new Image
        {
            Source = widget.Icon, Width = iconSize, Height = iconSize,
            Margin = new Thickness(0, 0, iconGap, 0), VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.Uniform
        } : null;
        var detailedWidth = widget.ShowTrendLegend ? 202 : widget.ShowTrend ? 108 : 94;
        var minimumValueWidth = clock is not null && (clock.ShowSeconds || widget.Clock?.ReadConfigured is not null)
            ? Math.Max(widget.MinimumValueWidth, 162) : widget.MinimumValueWidth;
        var linkButton = clock is null && widget.ShowLinkButton ? CreateWidgetLinkButton(widget.Id) : null;
        var readout = new Grid
        {
            Width = compact ? double.NaN : Math.Max(detailedWidth, minimumValueWidth) + iconWidth +
                (widget.ShowStatusIndicator && activityDot is not null ? activityDot.Width + activityDot.Margin.Left : 0),
            Height = compact ? double.NaN : 54,
            VerticalAlignment = VerticalAlignment.Center,
            LayoutTransform = new ScaleTransform(scale, scale)
        };
        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (!compact) readout.Children.Add(details);
        var chart = !compact && widget.ShowTrend ? new TrendChart(widget.ShowTrendLegend) { Height = 11 } : null;
        var sideMeter = !compact && chart is null && widget.ShowSideMeter ? new SideMeter(ink) : null;
        TextBlock? summary = null;
        var title = new DockPanel();
        if (!compact)
        {
            if (linkButton is not null)
            {
                DockPanel.SetDock(linkButton, Dock.Right);
                title.Children.Add(linkButton);
            }
            summary = new TextBlock
            {
                FontSize = 10, Foreground = ink, Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(summary, Dock.Right);
            title.Children.Add(summary);
            if (icon is not null) title.Children.Add(icon);
            title.Children.Add(name);
            if (icon is not null && widget.ReadingIcons.Count > 0)
                readout.SizeChanged += (_, args) => icon.Width = icon.Height = args.NewSize.Width < 74 ? 13 : iconSize;
        }
        if (compact)
        {
            name.FontSize = 12;
            name.VerticalAlignment = VerticalAlignment.Center;
            value.FontSize = 16;
            valueSlot.Margin = new Thickness(7, 0, 0, 0);
            valueSlot.VerticalAlignment = VerticalAlignment.Center;
            value.TextAlignment = TextAlignment.Right;
            var sample = widget.ShowMeter ? "100%" : widget.ShowTrend ? "0000.00 MiB/s" : "00:00 PM";
            var available = new Size(double.PositiveInfinity, double.PositiveInfinity);

            // Measure the reserved text once so live readings cannot change the tile's footprint.
            name.FontFamily = value.FontFamily = FontFamily;
            value.Text = sample;
            name.Measure(available);
            value.Measure(available);
            var titleWidth = Math.Max(Math.Ceiling(name.DesiredSize.Width), widget.MinimumTitleWidth);
            var valueWidth = Math.Max(Math.Ceiling(value.DesiredSize.Width - value.Margin.Left) + 1, minimumValueWidth);
            value.Text = "—";
            var fixedWidth = iconWidth +
                (activityDot is null ? 0 : activityDot.Width + activityDot.Margin.Left) +
                (linkButton is null ? 0 : linkButton.Width + linkButton.Margin.Left);
            readout.Width = fixedWidth + titleWidth + valueSlot.Margin.Left + valueWidth;
            FitCompactValue(valueSlot, readout.Width - fixedWidth, valueWidth);
            readout.SizeChanged += (_, args) => FitCompactValue(valueSlot, args.NewSize.Width - fixedWidth, valueWidth);
            var row = new Grid();
            if (icon is not null) AddCompactCell(row, icon, GridLength.Auto);
            AddCompactCell(row, name, new GridLength(1, GridUnitType.Star));
            AddCompactCell(row, valueSlot, GridLength.Auto);
            if (activityDot is not null) AddCompactCell(row, activityDot, GridLength.Auto);
            if (linkButton is not null) AddCompactCell(row, linkButton, GridLength.Auto);
            readout.Children.Add(row);
        }
        else if (chart is not null)
        {
            var header = new DockPanel { Height = 40 };
            if (chart.Legend is { } legend)
            {
                DockPanel.SetDock(legend, Dock.Right);
                header.Children.Add(legend);
                readout.SizeChanged += (_, args) => legend.Visibility =
                    args.NewSize.Width >= 150 ? Visibility.Visible : Visibility.Collapsed;
            }

            var reading = new StackPanel();
            reading.Children.Add(title);
            reading.Children.Add(status);
            header.Children.Add(reading);
            details.Children.Add(header);
        }
        else
        {
            details.Children.Add(title);
            if (sideMeter is null) details.Children.Add(status);
            else
            {
                var row = new DockPanel();
                DockPanel.SetDock(sideMeter, Dock.Right);
                row.Children.Add(sideMeter);
                row.Children.Add(status);
                details.Children.Add(row);
            }
        }

        Border? fill = null;
        if (chart is not null) details.Children.Add(chart);
        else if (!compact && widget.ShowMeter && sideMeter is null)
        {
            fill = new Border
            {
                Background = ink, RenderTransform = new ScaleTransform(0, 1),
                CornerRadius = new CornerRadius(2)
            };
            details.Children.Add(new Border
            {
                Background = MeterTrack, Height = 4,
                CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 4, 0, 0), Child = fill
            });
        }
        var container = CreateWidgetContainer(readout, tileId);
        ApplyCardDimensions(container, tileId, clock?.Scale ?? 100);
        if (scrolling is not null)
        {
            container.MouseEnter += (_, _) => scrolling.SetHoverPaused(true);
            container.MouseLeave += (_, _) => scrolling.SetHoverPaused(false);
        }
        var liveTooltipIndicator = widget.ShowStatusIndicator ? new LiveTooltipIndicator() : null;
        var tooltip = CreateWidgetToolTip(container, widget.Tooltip, widget.ShowStatusIndicator, liveTooltipIndicator);
        container.ToolTip = tooltip;
        if (widget.ShowActivityIndicator)
            container.ToolTipOpening += (_, _) => MarkActivitySeen(widget.Id);
        if (clock is null && linkButton is null)
        {
            readout.MouseLeftButtonUp += (_, _) => OpenWidgetLink(widget.Id);
            readout.KeyDown += (_, args) =>
            {
                if (args.Key is Key.Enter or Key.Space)
                    args.Handled = OpenWidgetLink(widget.Id);
            };
        }
        Tiles.Children.Add(container);
        widgetCards.Add(tileId, container);
        tiles.Add(tileId, new Tile(widget, name, readout, value, fill, chart, sideMeter, tooltip, summary, activityDot, scrolling, icon, linkButton, clock, instance, valueVisual, loader, liveTooltipIndicator));
    }

    /// <summary>Reserves space for the label while allowing the live value to use most of a narrow tile.</summary>
    private static void FitCompactValue(FrameworkElement value, double available, double preferred)
    {
        var width = Math.Max(0, available);
        value.Width = Math.Min(preferred, Math.Max(0, width - Math.Min(34, width * .3) - value.Margin.Left));
    }

    /// <summary>Adds a compact cell whose text can elide within its allocated width.</summary>
    private static void AddCompactCell(Grid row, FrameworkElement element, GridLength width)
    {
        Grid.SetColumn(element, row.ColumnDefinitions.Count);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        row.Children.Add(element);
    }

    /// <summary>Creates the separate keyboard-accessible control for opening a reading link.</summary>
    private Button CreateWidgetLinkButton(string widgetId)
    {
        var button = new Button
        {
            Style = (Style)FindResource("WidgetLinkButton"),
            Visibility = Visibility.Hidden,
            VerticalAlignment = VerticalAlignment.Center
        };
        button.Click += (_, _) => OpenWidgetLink(widgetId);
        return button;
    }

    /// <summary>Acknowledges activity and opens the link from the current reading when it is HTTPS.</summary>
    private bool OpenWidgetLink(string widgetId)
    {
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

    /// <summary>Clears unread activity and refreshes the bar when that state changes.</summary>
    private void MarkActivitySeen(string widgetId)
    {
        if (!widgets.MarkActivitySeen(widgetId)) return;
        activitySeen();
        Display();
    }

    /// <summary>Creates the button and tooltip for a widget that runs an action on click.</summary>
    private void AddActionTile(WidgetInfo widget, WidgetAction action, Brush ink)
    {
        var scale = bar.GetWidgetScale(widget.Id) / 100d;
        var compact = bar.CompactWidgets;
        var content = new DockPanel();
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(action.Gauge is null ? "M 5,3 L 15,9 L 5,15 Z" :
                "M 2,14 A 8,8 0 1 1 16,14 M 9,11 L 13,6"),
            Stroke = ink, StrokeThickness = compact ? 1.5 : 1.8, Stretch = Stretch.Uniform,
            Width = compact ? 19 : 31, Height = compact ? 16 : 24,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Margin = compact ? new Thickness(0, 0, 9, 0) : new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(icon, compact ? Dock.Left : Dock.Top);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock
        {
            Text = widget.Name, FontSize = compact ? 13 : 14, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Ink"), TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        });
        var button = new Button
        {
            Tag = widget.Id, Content = content,
            Style = (Style)FindResource("WidgetActionTrigger"),
            Padding = compact ? new Thickness(9, 3, 9, 3) : new Thickness(8, 4, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Width = compact ? double.NaN : 94, Height = compact ? double.NaN : 54,
            VerticalAlignment = VerticalAlignment.Center,
            LayoutTransform = new ScaleTransform(scale, scale)
        };
        if (compact)
        {
            content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            button.Width = content.DesiredSize.Width + button.Padding.Left + button.Padding.Right;
        }
        var container = CreateWidgetContainer(button, widget.Id);
        ApplyCardDimensions(container, widget.Id);
        var tooltip = CreateWidgetToolTip(container, widget.Tooltip);
        container.ToolTip = tooltip;
        container.ToolTipOpening += (_, _) => tooltip.Content = widgets.ReadActionTooltip(widget.Id) ?? widget.Tooltip;
        AutomationProperties.SetName(button, widget.Name);
        button.Click += (_, _) =>
        {
            if (actionPopup is { IsOpen: true } || widgets.GetAction(widget.Id) is not { } configuredAction) return;
            actionPopup = new WidgetActionPopup(widget.Name, configuredAction);
            actionPopup.OpenAndStart(button);
        };
        Tiles.Children.Add(container);
        widgetCards.Add(widget.Id, container);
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
                HorizontalAlignment = GetWidgetContentAlignment(tileId),
                VerticalAlignment = VerticalAlignment.Center,
                Child = content
            }
        }
    };

    /// <summary>Creates a tooltip relative to the whole bar and constrains its width at the screen edge.</summary>
    private ToolTip CreateWidgetToolTip(FrameworkElement anchor, string text, bool showStatus = false,
        LiveTooltipIndicator? liveIndicator = null)
    {
        // The tooltip service otherwise uses the hovered widget as the target when opening the tooltip.
        ToolTipService.SetPlacementTarget(anchor, Frame);
        var tooltip = new ToolTip
        {
            Style = (Style)FindResource(showStatus ? "StatusWidgetToolTip" : "BarWidgetToolTip"),
            Content = showStatus ? new StatusTooltip(text, null, liveIndicator) : text,
            PlacementTarget = Frame,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (popup, frame, _) => PlaceWidgetToolTip(anchor, popup, frame)
        };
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
        var start = anchor.TranslatePoint(new Point(0, 0), Frame);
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

    /// <summary>Moves a widget's content within its existing card without rebuilding the bar.</summary>
    internal void ApplyWidgetAlignment(string id)
    {
        if (!widgetCards.TryGetValue(id, out var card) || card.Child is not Border surface ||
            surface.Child is not Viewbox viewbox) return;
        viewbox.HorizontalAlignment = GetWidgetContentAlignment(id);
    }

    /// <summary>Maps a widget's saved alignment to its position within the card's padded surface.</summary>
    private HorizontalAlignment GetWidgetContentAlignment(string id) => bar.GetWidgetAlignment(id) switch
        {
            WidgetAlignment.Center => HorizontalAlignment.Center,
            WidgetAlignment.End => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left
        };

    /// <summary>Reports the unscaled content and padding used by each width slider in Auto.</summary>
    internal object GetWidgetWidthMetrics() => widgetCards.ToDictionary(item => item.Key, item => new
    {
        Content = (double)item.Value.Tag,
        Padding = item.Value.Padding.Left + item.Value.Padding.Right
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
        var element = (FrameworkElement)((Viewbox)((Border)card.Child).Child).Child;
        var transform = (ScaleTransform)element.LayoutTransform;
        var scale = bar.GetWidgetScale(id, defaultScale) / 100d;
        var padding = card.Padding.Left + card.Padding.Right;
        var width = fittedWidth ?? bar.GetWidgetWidth(id) ?? (double)card.Tag * scale + padding;
        transform.ScaleX = transform.ScaleY = scale;
        card.Width = width;
    }

    /// <summary>Applies published readings to the visuals on this bar.</summary>
    internal void Display()
    {
        var now = DateTimeOffset.Now;
        foreach (var (id, tile) in tiles)
        {
            var reading = tile.Clock is { } clock && tile.Widget.Clock is { } readout
                ? ReadClock(readout, now, clock)
                : tile.Instance is { } instance ? widgets.ReadBarWidget(bar, instance.Id) : widgets.Read(id);
            tile.Title.Text = string.IsNullOrWhiteSpace(reading.Title) ? tile.Widget.Name : reading.Title;
            if (tile.Icon is { } icon && tile.Widget.ReadingIcons.Count > 0)
            {
                var source = reading.IconFile is { } filename
                    ? tile.Widget.ReadingIcons.GetValueOrDefault(filename) ?? tile.Widget.Icon
                    : tile.Widget.Icon;
                if (!ReferenceEquals(icon.Source, source)) icon.Source = source;
            }
            var unread = tile.Widget.ShowActivityIndicator && widgets.HasUnreadActivity(id);
            var loading = UpdateTileLoading(tile);
            var value = reading.Value;
            if (tile.Scrolling is { } scrolling) scrolling.Update(value);
            else tile.Value.Text = value;
            if (tile.Widget.ShowStatusIndicator) tile.ActivityDot?.SetStatus(reading.Status);
            else tile.ActivityDot?.SetActive(unread);
            var link = reading.Link is { IsAbsoluteUri: true, Scheme: "https" } ? reading.Link : null;
            var openFromPanel = link is not null && tile.LinkButton is null;
            tile.Panel.Focusable = openFromPanel;
            tile.Panel.Cursor = openFromPanel ? Cursors.Hand : null;
            if (tile.LinkButton is { } linkButton)
            {
                linkButton.Visibility = link is null ? Visibility.Hidden : Visibility.Visible;
                var label = link is null ? null : $"Open {link.IdnHost} in browser";
                linkButton.ToolTip = label;
                AutomationProperties.SetName(linkButton, label ?? "");
            }
            if (tile.Summary is { } summary)
            {
                summary.Text = reading.Summary;
                summary.Visibility = string.IsNullOrWhiteSpace(reading.Summary) ? Visibility.Collapsed : Visibility.Visible;
            }
            var tooltip = reading.Tooltip ?? reading.Detail;
            var text = loading ? "Loading…" : string.IsNullOrWhiteSpace(tooltip) ? tile.Widget.Tooltip : tooltip;
            var isLive = reading.Status == WidgetReadingStatus.Live;
            tile.LiveTooltipIndicator?.SetLive(isLive);
            object content = tile.Widget.ShowStatusIndicator
                ? new StatusTooltip(text, isLive ? "Live" : null, tile.LiveTooltipIndicator)
                : text;
            if (!Equals(tile.ToolTip.Content, content)) tile.ToolTip.Content = content;
            tile.Chart?.Update(reading.Trends);
            AutomationProperties.SetName(tile.Value, $"{tile.Title.Text} {(loading ? "Loading" : tile.Value.Text)}");
            var level = reading.Percent is { } number && double.IsFinite(number) ? Math.Clamp(number / 100, 0, 1) : 0;
            if (tile.Fill?.RenderTransform is ScaleTransform fill) fill.ScaleX = level;
            tile.SideMeter?.Update(level);
        }
    }

    /// <summary>Refreshes initial loaders between reading ticks without scheduling additional queries.</summary>
    internal void UpdateLoadingIndicators()
    {
        foreach (var tile in tiles.Values)
        {
            if (!UpdateTileLoading(tile)) continue;
            tile.LiveTooltipIndicator?.SetLive(false);
            object content = tile.Widget.ShowStatusIndicator
                ? new StatusTooltip("Loading…", null, tile.LiveTooltipIndicator) : "Loading…";
            if (!Equals(tile.ToolTip.Content, content)) tile.ToolTip.Content = content;
        }
    }

    /// <summary>Switches the value slot between the normal readout and the shared loader.</summary>
    private bool UpdateTileLoading(Tile tile)
    {
        var loading = tile.Clock is null && widgets.IsLoading(bar, tile.Widget.Id, tile.Instance?.Id);
        tile.Loader.SetLoading(loading);
        tile.ValueVisual.Opacity = loading ? 0 : 1;
        return loading;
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
            return new("â€”", Detail: "Time zone unavailable.");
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
        var needed = MeasureBar();
        var targetWidth = ScreenPlacement.Pixels(handle, needed.Width);
        var targetHeight = ScreenPlacement.Pixels(handle, needed.Height);
        if (vertical)
        {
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

    /// <summary>Returns the height the window would use with automatic sizing.</summary>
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
        ScreenPlacement.Move(handle, panel, overlay && !bounds.Work.Contains(panel));
    }

    /// <summary>Restores the requested topmost placement when Explorer covers the bar.</summary>
    internal void KeepAboveTaskbar()
    {
        if (handle != IntPtr.Zero && IsVisible && !vertical && bar.AllowTaskbarOverlay && !dragging &&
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

    private sealed record Tile(WidgetInfo Widget, TextBlock Title, FrameworkElement Panel, TextBlock Value, Border? Fill, TrendChart? Chart,
        SideMeter? SideMeter, ToolTip ToolTip, TextBlock? Summary, ActivityDot? ActivityDot, ScrollingValue? Scrolling, Image? Icon,
        Button? LinkButton, BarClock? Clock, BarWidgetInstance? Instance, FrameworkElement ValueVisual, WidgetLoader Loader,
        LiveTooltipIndicator? LiveTooltipIndicator);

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

    private sealed class ActivityDot : Grid
    {
        private static readonly Brush Green = BarPalette.CreateBrush("#61E6A5", 100);
        private static readonly Brush Amber = BarPalette.CreateBrush("#F2BF62", 100);
        private readonly Ellipse ring;
        private readonly Ellipse center;
        private readonly ScaleTransform scale = new();
        private Brush? color;

        /// <summary>Builds the unread dot and its animated ring.</summary>
        internal ActivityDot()
        {
            Width = Height = 14;
            Margin = new Thickness(5, 0, 0, 0);
            VerticalAlignment = VerticalAlignment.Center;
            IsHitTestVisible = false;
            Opacity = 0;
            ring = new Ellipse
            {
                Width = 6, Height = 6, Stroke = Green, StrokeThickness = 1,
                Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(.5, .5), RenderTransform = scale
            };
            Children.Add(ring);
            center = new Ellipse
            {
                Width = 6, Height = 6,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            Children.Add(center);
        }

        /// <summary>Shows or hides unread activity and respects the Windows animation setting.</summary>
        internal void SetActive(bool value) => SetColor(value ? Green : null);

        /// <summary>Displays a green pulse for live data and an amber pulse for fallback or unavailable data.</summary>
        internal void SetStatus(WidgetReadingStatus status) =>
            SetColor(status == WidgetReadingStatus.Live ? Green : Amber);

        /// <summary>Updates the dot and pulse when the displayed state changes.</summary>
        private void SetColor(Brush? next)
        {
            if (ReferenceEquals(color, next)) return;
            color = next;
            center.Fill = ring.Stroke = color;
            Opacity = color is null ? 0 : 1;
            if (color is not null && SystemParameters.ClientAreaAnimation)
            {
                var duration = TimeSpan.FromSeconds(1.35);
                var expand = new DoubleAnimation(1, 2.2, duration) { RepeatBehavior = RepeatBehavior.Forever };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, expand);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, expand);
                ring.BeginAnimation(OpacityProperty, new DoubleAnimation(.7, 0, duration) { RepeatBehavior = RepeatBehavior.Forever });
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                ring.BeginAnimation(OpacityProperty, null);
            }
        }
    }

    private sealed class SideMeter : FrameworkElement
    {
        private const int RowCount = 5;
        private readonly Brush accent;
        private double level;

        /// <summary>Creates the optional five-row meter used by detailed tiles.</summary>
        internal SideMeter(Brush accent)
        {
            this.accent = accent;
            Width = 32;
            Height = 18;
            Margin = new Thickness(6, 0, 0, 0);
            VerticalAlignment = VerticalAlignment.Center;
        }

        /// <summary>Invalidates the meter when the normalized fill level changes.</summary>
        internal void Update(double next)
        {
            if (level == next) return;
            level = next;
            InvalidateVisual();
        }

        /// <summary>Draws the meter rows, including the partially filled row.</summary>
        protected override void OnRender(DrawingContext drawing)
        {
            for (var row = 0; row < RowCount; row++)
            {
                var y = (RowCount - 1 - row) * 4;
                var track = new Rect(0, y, RenderSize.Width, 2);
                drawing.DrawRoundedRectangle(MeterTrack, null, track, 1, 1);
                // Each row consumes one fifth of the normalized meter, with at most one partial row.
                var fill = Math.Clamp(level * RowCount - row, 0, 1);
                if (fill > 0)
                    drawing.DrawRoundedRectangle(accent, null, new Rect(0, y, track.Width * fill, 2), 1, 1);
            }
        }
    }
}
