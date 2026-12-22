using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Owns the rendered sections and body-width adjustment for one widget presentation.</summary>
internal sealed class WidgetPanelVisual(WidgetPanelLayout layout, WidgetPresentationMode mode, Grid root,
    IReadOnlyDictionary<WidgetRegion, WidgetRegionVisual> regions, ContentPresenter loadingPresenter,
    WidgetLoader loader, IReadOnlyList<WidgetIndicatorVisual> indicators)
{
    private readonly WidgetPanelLayout layout = layout;
    private readonly WidgetPresentationMode mode = mode;
    private readonly Grid root = root;
    private readonly IReadOnlyDictionary<WidgetRegion, WidgetRegionVisual> regions = regions;
    private double? bodyWidthOverride;

    /// <summary>The composed region grid used as the native widget panel.</summary>
    internal Grid Root { get; } = root;
    /// <summary>The natural body width declared by the widget.</summary>
    internal double BodyWidth => layout.Body?.Width ?? 0;
    /// <summary>The shared loader placed over the body region.</summary>
    internal WidgetLoader Loader { get; } = loader;

    /// <summary>Replaces the readout visually while preserving its layout slot and the widget's own opacity.</summary>
    internal void SetLoading(bool loading)
    {
        loadingPresenter.Opacity = loading ? 0 : 1;
        Loader.Margin = loadingPresenter.Margin;
        Loader.SetLoading(loading);
    }
    /// <summary>Host-owned activity and status indicators attached to this panel.</summary>
    internal IReadOnlyList<WidgetIndicatorVisual> Indicators { get; } = indicators;
    /// <summary>The natural horizontal size after applying an optional body width.</summary>
    internal double Width(double? bodyWidth = null) => layout.Width(mode, bodyWidth);

    /// <summary>Changes only the body's width and updates the enclosing presentation's natural width.</summary>
    internal void SetBodyWidth(double width)
    {
        if (!regions.TryGetValue(WidgetRegion.Body, out var body)) return;
        bodyWidthOverride = width;
        if (body.Column is not null)
        {
            body.Column.Width = new GridLength(width);
            body.Host.Width = width;
        }
        foreach (var region in regions.Values)
            if (region.Region == WidgetRegion.Body || mode == WidgetPresentationMode.Detail &&
                (region.Region == WidgetRegion.Header && layout.HeaderFollowsBodyWidth ||
                 region.Region == WidgetRegion.Footer && layout.FooterFollowsBodyWidth))
                ApplyRegionWidth(region, width);
        root.Width = layout.Width(mode, width);
    }

    /// <summary>Changes only an indicator's reserved slot and reflows its section content.</summary>
    internal void SetIndicatorVisible(WidgetIndicatorVisual indicator, bool visible)
    {
        if (indicator.IsVisible == visible) return;
        indicator.IsVisible = visible;
        indicator.Control.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!regions.TryGetValue(indicator.Placement.Region, out var region)) return;

        var (leading, trailing) = WidgetPanelComposer.IndicatorInsets(
            Indicators.Where(item => item.IsVisible).Select(item => item.Placement), region.Region);
        ApplyRegionWidth(region, CurrentWidth(region.Region), leading, trailing);
    }

    /// <summary>Returns the current total width of a section, including a linked body-width override.</summary>
    private double CurrentWidth(WidgetRegion region) => bodyWidthOverride is { } width &&
        (region == WidgetRegion.Body || mode == WidgetPresentationMode.Detail &&
            (region == WidgetRegion.Header && layout.HeaderFollowsBodyWidth ||
             region == WidgetRegion.Footer && layout.FooterFollowsBodyWidth))
        ? width
        : layout.GetSection(region)?.Width ?? 0;

    /// <summary>Applies a section's total width and active indicator edge slots to its content presenter.</summary>
    private static void ApplyRegionWidth(WidgetRegionVisual region, double totalWidth,
        double? leadingInset = null, double? trailingInset = null)
    {
        var leading = leadingInset ?? region.LeadingInset;
        var trailing = trailingInset ?? region.TrailingInset;
        region.SetInsets(leading, trailing);
        var contentWidth = Math.Max(1, totalWidth - leading - trailing);
        region.Presenter.Width = contentWidth;
        region.Presenter.MaxWidth = contentWidth;
        region.Presenter.Margin = new Thickness(leading, 0, trailing, 0);
    }
}

/// <summary>Connects a widget's declared regions to WPF grids and host-managed indicators.</summary>
internal static class WidgetPanelComposer
{
    private const double IndicatorSlotWidth = 20;

    /// <summary>Builds the region grid and calls each widget's content factories on the UI thread.</summary>
    internal static WidgetPanelVisual Build(WidgetPanelLayout layout, WidgetPresentationMode mode,
        IWidgetRenderContext context, Func<WidgetIndicatorKind, WidgetActivityIndicator> createIndicator,
        bool unreadActivity)
    {
        if (mode == WidgetPresentationMode.Compact && layout.Footer is not null &&
            (layout.Header is not null || layout.Body is not null))
            layout = layout with
            {
                Footer = null,
                Indicators = layout.Indicators.Where(indicator => indicator.Region != WidgetRegion.Footer).ToArray()
            };

        layout.Validate();
        bool IsIndicatorVisible(WidgetIndicatorPlacement placement) => placement.Kind switch
        {
            WidgetIndicatorKind.Activity => unreadActivity,
            WidgetIndicatorKind.Status => context.Reading.Status != WidgetReadingStatus.None,
            _ => false
        };
        var visiblePlacements = layout.Indicators.Where(IsIndicatorVisible).ToArray();
        var root = new Grid
        {
            Width = layout.Width(mode),
            Height = mode == WidgetPresentationMode.Detail ? 64 : 26,
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = true
        };
        var regions = new Dictionary<WidgetRegion, WidgetRegionVisual>();

        foreach (var region in Enum.GetValues<WidgetRegion>())
        {
            var section = layout.GetSection(region);
            if (section is null) continue;
            var (leadingInset, trailingInset) = IndicatorInsets(visiblePlacements, region);
            var contentWidth = Math.Max(1, section.Width - leadingInset - trailingInset);
            FrameworkElement? content;
            try { content = section.Content(context); }
            catch (Exception error)
            {
                Debug.WriteLine(error);
                content = new TextBlock { Text = "Contenido del widget no disponible", Foreground = Brushes.OrangeRed };
            }

            if (content is not null)
            {
                content.HorizontalAlignment = ContentHorizontal(section.Anchor);
                content.VerticalAlignment = Vertical(section.Anchor);
            }

            var host = new Grid
            {
                Width = mode == WidgetPresentationMode.Detail ? double.NaN : section.Width,
                ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var presenter = new ContentPresenter
            {
                Content = content,
                HorizontalAlignment = Horizontal(section.Anchor),
                VerticalAlignment = Vertical(section.Anchor),
                Width = contentWidth,
                Margin = new Thickness(leadingInset, 0, trailingInset, 0)
            };
            host.Children.Add(presenter);
            ColumnDefinition? column = null;
            if (mode == WidgetPresentationMode.Detail)
            {
                var row = new RowDefinition { Height = region == WidgetRegion.Body ? new GridLength(1, GridUnitType.Star) : GridLength.Auto };
                Grid.SetRow(host, root.RowDefinitions.Count);
                root.RowDefinitions.Add(row);
            }
            else
            {
                column = new ColumnDefinition { Width = new GridLength(section.Width) };
                Grid.SetColumn(host, root.ColumnDefinitions.Count);
                root.ColumnDefinitions.Add(column);
            }
            root.Children.Add(host);
            regions.Add(region, new(section, host, column, presenter, region, leadingInset, trailingInset));
        }

        var loadingRegion = regions.GetValueOrDefault(WidgetRegion.Body) ?? regions.Values.First();
        var loader = new WidgetLoader(BarPalette.CreateBrush(context.Accent, 100))
        {
            HorizontalAlignment = Horizontal(loadingRegion.Layout.Anchor)
        };
        loadingRegion.Host.Children.Add(loader);

        var indicators = new List<WidgetIndicatorVisual>();
        foreach (var placement in layout.Indicators)
        {
            if (!regions.TryGetValue(placement.Region, out var region)) continue;
            var indicator = createIndicator(placement.Kind);
            indicator.HorizontalAlignment = Horizontal(placement.Anchor);
            indicator.VerticalAlignment = Vertical(placement.Anchor);
            var isVisible = IsIndicatorVisible(placement);
            indicator.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
            region.Host.Children.Add(indicator);
            indicators.Add(new(placement, indicator, isVisible));
        }

        return new WidgetPanelVisual(layout, mode, root, regions, loadingRegion.Presenter, loader, indicators);
    }

    /// <summary>Maps a horizontal anchor to WPF alignment.</summary>
    private static HorizontalAlignment Horizontal(WidgetAnchor anchor) => anchor switch
    {
        WidgetAnchor.TopCenter or WidgetAnchor.Center or WidgetAnchor.BottomCenter => HorizontalAlignment.Center,
        WidgetAnchor.TopRight or WidgetAnchor.MiddleRight or WidgetAnchor.BottomRight => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Left
    };

    /// <summary>Lets left-anchored content fill its region so meters and charts use the selected width.</summary>
    private static HorizontalAlignment ContentHorizontal(WidgetAnchor anchor) => anchor switch
    {
        WidgetAnchor.TopCenter or WidgetAnchor.Center or WidgetAnchor.BottomCenter => HorizontalAlignment.Center,
        WidgetAnchor.TopRight or WidgetAnchor.MiddleRight or WidgetAnchor.BottomRight => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Stretch
    };

    /// <summary>Maps a vertical anchor to WPF alignment.</summary>
    private static VerticalAlignment Vertical(WidgetAnchor anchor) => anchor switch
    {
        WidgetAnchor.MiddleLeft or WidgetAnchor.Center or WidgetAnchor.MiddleRight => VerticalAlignment.Center,
        WidgetAnchor.BottomLeft or WidgetAnchor.BottomCenter or WidgetAnchor.BottomRight => VerticalAlignment.Bottom,
        _ => VerticalAlignment.Top
    };

    /// <summary>Reserves fixed edge slots so content never renders beneath a host indicator.</summary>
    internal static (double Leading, double Trailing) IndicatorInsets(
        IEnumerable<WidgetIndicatorPlacement> placements, WidgetRegion region)
    {
        var leading = 0d;
        var trailing = 0d;
        foreach (var placement in placements.Where(item => item.Region == region))
        {
            if (placement.Anchor is WidgetAnchor.TopLeft or WidgetAnchor.MiddleLeft or WidgetAnchor.BottomLeft)
                leading += IndicatorSlotWidth;
            else if (placement.Anchor is WidgetAnchor.TopRight or WidgetAnchor.MiddleRight or WidgetAnchor.BottomRight)
                trailing += IndicatorSlotWidth;
        }
        return (leading, trailing);
    }
}

/// <summary>References one section and its sizing handle in the composed panel.</summary>
internal sealed record WidgetRegionVisual(WidgetSectionLayout Layout, Grid Host,
    ColumnDefinition? Column, ContentPresenter Presenter, WidgetRegion Region, double LeadingInset, double TrailingInset)
{
    /// <summary>Updates the currently active fixed-width indicator edge slots for this section.</summary>
    internal void SetInsets(double leading, double trailing)
    {
        LeadingInset = leading;
        TrailingInset = trailing;
    }

    internal double LeadingInset { get; private set; } = LeadingInset;
    internal double TrailingInset { get; private set; } = TrailingInset;
}

/// <summary>Connects an SDK indicator placement to its host-owned animated visual.</summary>
internal sealed class WidgetIndicatorVisual(WidgetIndicatorPlacement placement, WidgetActivityIndicator control, bool isVisible)
{
    internal WidgetIndicatorPlacement Placement { get; } = placement;
    internal WidgetActivityIndicator Control { get; } = control;
    internal bool IsVisible { get; set; } = isVisible;
}
