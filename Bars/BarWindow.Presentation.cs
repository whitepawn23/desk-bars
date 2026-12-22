using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

public partial class BarWindow
{
    /// <summary>Creates a widget tile by composing its selected mode's declared sections.</summary>
    private void AddComposedTile(WidgetInfo widget, BarClock? clock, BarWidgetInstance? instance)
    {
        var tileId = TileId(widget, clock, instance);
        var mode = bar.CompactWidgets ? WidgetPresentationMode.Compact : WidgetPresentationMode.Detail;
        var accent = BarPalette.Normalize(clock?.Color ?? widget.Accent) ?? BarPalette.DefaultAccent;
        var reading = GetCurrentReading(widget, clock, instance);
        var context = new WidgetRenderState(widget.Name, accent, mode,
            reading, ResolveIcon(widget, reading));
        var layout = mode == WidgetPresentationMode.Compact ? widget.Presentation.Compact : widget.Presentation.Detail;
        var surface = WidgetPanelComposer.Build(layout, mode, context,
            _ => new WidgetActivityIndicator(), widgets.HasUnreadActivity(widget.Id));
        var action = clock is null ? widgets.GetAction(widget.Id) : null;
        FrameworkElement panel = surface.Root;
        Button? actionButton = null;
        if (action is not null)
        {
            actionButton = new Button
            {
                Tag = widget.Id, Content = surface.Root, Style = (Style)FindResource("WidgetActionTrigger"),
                Padding = new Thickness(0), Width = surface.Width(), Height = surface.Root.Height,
                VerticalAlignment = VerticalAlignment.Center,
                LayoutTransform = new ScaleTransform()
            };
            panel = actionButton;
        }
        else
        {
            panel.LayoutTransform = new ScaleTransform();
        }

        var container = CreateWidgetContainer(panel, tileId);
        container.Tag = surface.BodyWidth;
        var hasStatusIndicator = HasIndicator(widget, WidgetIndicatorKind.Status);
        var tooltipVisual = widget.Presentation.TooltipLayout is { } tooltipLayout
            ? WidgetTooltipComposer.Build(tooltipLayout, context) : null;
        var liveTooltipIndicator = hasStatusIndicator && tooltipVisual is null ? new LiveTooltipIndicator() : null;
        var tooltip = CreateWidgetToolTip(container, widget.Tooltip, hasStatusIndicator, liveTooltipIndicator,
            tooltipVisual?.Root, widget.Presentation.TooltipLayout?.Width);
        container.ToolTip = tooltip;
        if (HasIndicator(widget, WidgetIndicatorKind.Activity) || HasTooltipIndicator(widget, WidgetIndicatorKind.Activity))
            container.ToolTipOpening += (_, _) => MarkActivitySeen(widget.Id);

        if (actionButton is not null)
        {
            AutomationProperties.SetName(actionButton, widget.Name);
            actionButton.Click += (_, _) =>
            {
                if (actionPopup is { IsOpen: true } || widgets.GetAction(widget.Id, bar, tileId) is not { } configuredAction) return;
                actionPopup = new WidgetActionPopup(widget.Name, configuredAction with
                {
                    RunAsync = (progress, token) =>
                    {
                        var work = configuredAction.RunAsync(progress, token);
                        widgets.TrackLoading(tileId, work, bar);
                        return work;
                    }
                });
                actionPopup.OpenAndStart(actionButton);
            };
        }
        else
        {
            panel.MouseLeftButtonUp += (_, _) => OpenWidgetLink(widget.Id, tileId);
            panel.KeyDown += (_, args) =>
            {
                if (args.Key is Key.Enter or Key.Space)
                    args.Handled = OpenWidgetLink(widget.Id, tileId);
            };
        }

        var tile = new Tile(widget, panel, tooltip, actionButton, clock, instance,
            liveTooltipIndicator, tooltipVisual, surface, context);
        Tiles.Children.Add(container);
        widgetCards.Add(tileId, container);
        tiles.Add(tileId, tile);
        ApplyComposedCardDimensions(container, tileId, clock?.Scale ?? 100);
    }

    /// <summary>Reads a tile's current data from its clock, bar instance, or shared widget.</summary>
    private WidgetReading GetCurrentReading(WidgetInfo widget, BarClock? clock, BarWidgetInstance? instance) =>
        clock is { } assignment && widget.Clock is { } clockReader
            ? ReadClock(clockReader, DateTimeOffset.Now, assignment)
            : instance is { } configured ? ReadConfiguredTile(widget, configured) : widgets.Read(widget.Id);

    private WidgetReading ReadConfiguredTile(WidgetInfo widget, BarWidgetInstance instance)
    {
        var reading = widgets.ReadBarWidget(bar, instance.Id);
        return widget.Id == MainWindow.ExchangeRateWidgetId && reading.Title is null
            ? reading with { Title = instance.Label }
            : reading;
    }

    /// <summary>Resolves a reading-selected icon without loading any image during display updates.</summary>
    private static ImageSource? ResolveIcon(WidgetInfo widget, WidgetReading reading) =>
        reading.IconFile is { } filename
            ? widget.ReadingIcons.GetValueOrDefault(filename) ?? widget.Icon
            : widget.Icon;

    /// <summary>Checks whether either presentation mode declares the requested host indicator.</summary>
    private static bool HasIndicator(WidgetInfo widget, WidgetIndicatorKind kind) =>
        widget.Presentation.Detail.Indicators.Any(indicator => indicator.Kind == kind) ||
        widget.Presentation.Compact.Indicators.Any(indicator => indicator.Kind == kind);

    /// <summary>Checks whether the declared custom tooltip uses a host-provided indicator.</summary>
    private static bool HasTooltipIndicator(WidgetInfo widget, WidgetIndicatorKind kind) =>
        widget.Presentation.TooltipLayout?.Indicators.Any(indicator => indicator.Kind == kind) == true;

    /// <summary>Recomputes only the body region and natural outer size for a saved width or scale.</summary>
    private void ApplyComposedCardDimensions(Border card, string id, int defaultScale = 100, double? fittedWidth = null)
    {
        if (!tiles.TryGetValue(id, out var tile) || tile.Surface is not { } surface) return;
        var scale = bar.GetWidgetScale(id, defaultScale) / 100d;
        var bodyWidth = bar.GetWidgetWidth(id) ?? surface.BodyWidth;
        surface.SetBodyWidth(bodyWidth);
        if (tile.LinkButton is { } button) button.Width = surface.Width(bodyWidth);
        if (tile.Panel.LayoutTransform is ScaleTransform transform)
            transform.ScaleX = transform.ScaleY = scale;
        var naturalWidth = surface.Width(bodyWidth) * scale + card.Padding.Left + card.Padding.Right;
        card.Width = fittedWidth ?? naturalWidth;
    }

    /// <summary>Updates an existing bar after a widget's asynchronous reading has changed.</summary>
    private void DisplayComposedTile(string id, Tile tile, WidgetReading reading)
    {
        if (tile.Surface is not { } surface || tile.RenderContext is not { } context) return;
        var loading = widgets.IsLoading(bar, id, tile.Widget.Id, tile.Instance?.Id);
        context.Update(reading, loading, ResolveIcon(tile.Widget, reading));

        foreach (var indicator in surface.Indicators)
        {
            if (indicator.Placement.Kind == WidgetIndicatorKind.Activity)
            {
                var unread = widgets.HasUnreadActivity(tile.Widget.Id);
                indicator.Control.SetUnread(unread);
                surface.SetIndicatorVisible(indicator, unread);
            }
            else
            {
                var visible = reading.Status != WidgetReadingStatus.None;
                indicator.Control.SetStatus(reading.Status);
                surface.SetIndicatorVisible(indicator, visible);
            }
        }

        surface.SetLoading(loading);

        var link = tile.Widget.Id == TaxCalendarWindow.WidgetId || reading.Link is { IsAbsoluteUri: true, Scheme: "https" };
        tile.Panel.Focusable = link;
        tile.Panel.Cursor = link ? Cursors.Hand : null;
        AutomationProperties.SetName(tile.Panel,
            $"{context.Heading} {(loading ? "Cargando" : reading.Value)}");
        var tooltipText = loading ? "Cargando…" : reading.Tooltip ?? reading.Detail;
        if (string.IsNullOrWhiteSpace(tooltipText))
            tooltipText = widgets.ReadTooltip(tile.Widget.Id) ?? tile.Widget.Tooltip;
        var isLive = reading.Status == WidgetReadingStatus.Live;
        tile.LiveTooltipIndicator?.SetLive(isLive);
        tile.TooltipVisual?.Update(reading, widgets.HasUnreadActivity(tile.Widget.Id));
        if (tile.TooltipVisual is null)
        {
            object tooltipContent = HasIndicator(tile.Widget, WidgetIndicatorKind.Status)
                ? new StatusTooltip(string.IsNullOrWhiteSpace(tooltipText) ? tile.Widget.Tooltip : tooltipText!,
                    isLive ? "En vivo" : null, tile.LiveTooltipIndicator)
                : string.IsNullOrWhiteSpace(tooltipText) ? tile.Widget.Tooltip : tooltipText!;
            if (!Equals(tile.ToolTip.Content, tooltipContent)) tile.ToolTip.Content = tooltipContent;
        }
    }
}
