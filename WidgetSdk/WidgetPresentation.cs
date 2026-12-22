using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace DesktopBars.WidgetSdk;

/// <summary>Defines a widget's independently composed detailed and compact presentations.</summary>
/// <param name="Detail">The vertically arranged detailed presentation.</param>
/// <param name="Compact">The horizontally arranged compact presentation.</param>
public sealed record WidgetPresentation(WidgetPanelLayout Detail, WidgetPanelLayout Compact)
{
    /// <summary>Optional body/footer layout for the shared native tooltip.</summary>
    public WidgetTooltipLayout? TooltipLayout { get; init; }

    /// <summary>Creates a useful standard readout while allowing widgets to override every section factory.</summary>
    public static WidgetPresentation Standard(WidgetStandardPresentation options) =>
        WidgetPresentationFactory.Create(options);
}

/// <summary>Declares a tooltip's content regions and host-rendered indicators.</summary>
/// <param name="Width">The maximum content width in device-independent pixels.</param>
/// <param name="Body">The required primary tooltip content.</param>
/// <param name="Footer">Optional supporting content. When absent, no footer row is created.</param>
/// <param name="Indicators">Host-provided indicators layered over a declared tooltip region.</param>
public sealed record WidgetTooltipLayout(double Width, WidgetSectionLayout Body, WidgetSectionLayout? Footer,
    IReadOnlyList<WidgetTooltipIndicatorPlacement> Indicators)
{
    /// <summary>Validates dimensions and ensures each indicator is attached to an existing region.</summary>
    public void Validate()
    {
        if (!double.IsFinite(Width) || Width <= 0 || Width > 2000 || Body is null ||
            !double.IsFinite(Body.Width) || Body.Width <= 0 || Body.Width > Width || Body.Content is null)
            throw new ArgumentException("La información emergente necesita contenido y un ancho de 1 a 2000 píxeles.");
        if (Footer is { } footer && (!double.IsFinite(footer.Width) || footer.Width <= 0 || footer.Width > Width || footer.Content is null))
            throw new ArgumentException("El pie de la información emergente necesita una función de contenido y un ancho que quepa en el cuadro.");
        foreach (var indicator in Indicators)
            if (indicator.Region == WidgetRegion.Header || indicator.Region == WidgetRegion.Footer && Footer is null)
                throw new ArgumentException($"La información emergente no declara la región {indicator.Region}.");
    }
}

/// <summary>Places a core-rendered activity or source-status indicator over tooltip content.</summary>
/// <param name="Kind">The status represented by the indicator.</param>
/// <param name="Region">The tooltip region hosting the indicator.</param>
/// <param name="Anchor">The indicator's position within that region.</param>
public sealed record WidgetTooltipIndicatorPlacement(WidgetIndicatorKind Kind, WidgetRegion Region, WidgetAnchor Anchor);

/// <summary>Describes the optional content regions and indicators in one presentation mode.</summary>
/// <param name="Header">Optional header region.</param>
/// <param name="Body">Optional body region.</param>
/// <param name="Footer">Optional footer region.</param>
/// <param name="Indicators">Indicators layered over a declared region.</param>
public sealed record WidgetPanelLayout(WidgetSectionLayout? Header, WidgetSectionLayout? Body,
    WidgetSectionLayout? Footer, IReadOnlyList<WidgetIndicatorPlacement> Indicators)
{
    /// <summary>Whether a detailed header should expand with the body's adjustable width.</summary>
    public bool HeaderFollowsBodyWidth { get; init; }
    /// <summary>Whether a detailed footer should expand with the body's adjustable width.</summary>
    public bool FooterFollowsBodyWidth { get; init; }

    /// <summary>Returns the natural panel width, substituting a custom body width when supplied.</summary>
    public double Width(WidgetPresentationMode mode, double? bodyWidth = null)
    {
        var sections = new[] { Header, Body, Footer }.Where(section => section is not null).Cast<WidgetSectionLayout>().ToArray();
        if (sections.Length == 0) return 0;
        var widths = sections.Select(section =>
        {
            if (bodyWidth is not { } custom) return section.Width;
            if (ReferenceEquals(section, Body) || mode == WidgetPresentationMode.Detail &&
                (ReferenceEquals(section, Header) && HeaderFollowsBodyWidth ||
                 ReferenceEquals(section, Footer) && FooterFollowsBodyWidth))
                return custom;
            return section.Width;
        }).ToArray();
        return mode == WidgetPresentationMode.Compact ? widths.Sum() : widths.Max();
    }

    /// <summary>Ensures indicators target a region that exists in this layout.</summary>
    public void Validate()
    {
        if (Header is null && Body is null && Footer is null)
            throw new ArgumentException("La vista de un widget debe declarar al menos una región de contenido.");
        foreach (var section in new[] { Header, Body, Footer }.Where(section => section is not null))
            if (!double.IsFinite(section!.Width) || section.Width <= 0 || section.Width > 2000 || section.Content is null)
                throw new ArgumentException("Cada región del widget necesita una función de contenido y un ancho de 1 a 2000 píxeles.");
        foreach (var indicator in Indicators)
            if (GetSection(indicator.Region) is null)
                throw new ArgumentException($"Un indicador del widget requiere la región {indicator.Region}.");
    }

    /// <summary>Returns the section addressed by a region identifier.</summary>
    public WidgetSectionLayout? GetSection(WidgetRegion region) => region switch
    {
        WidgetRegion.Header => Header,
        WidgetRegion.Body => Body,
        WidgetRegion.Footer => Footer,
        _ => null
    };
}

/// <summary>Declares a region's fixed width, content anchor, and UI-thread content factory.</summary>
/// <param name="Width">The region's width in device-independent pixels.</param>
/// <param name="Anchor">Where the widget places its content inside the region.</param>
/// <param name="Content">Creates the region's WPF content on the UI thread.</param>
public sealed record WidgetSectionLayout(double Width, WidgetAnchor Anchor,
    Func<IWidgetRenderContext, FrameworkElement?> Content);

/// <summary>Places a host-provided status or activity indicator over a widget region.</summary>
/// <param name="Kind">The state represented by the indicator.</param>
/// <param name="Region">The region that contains the indicator.</param>
/// <param name="Anchor">The indicator's location inside that region.</param>
public sealed record WidgetIndicatorPlacement(WidgetIndicatorKind Kind, WidgetRegion Region, WidgetAnchor Anchor);

/// <summary>Presentation mode selected for the current bar.</summary>
public enum WidgetPresentationMode
{
    /// <summary>Header, body, and footer are arranged vertically.</summary>
    Detail,
    /// <summary>Header, body, and footer are arranged horizontally.</summary>
    Compact
}

/// <summary>Named widget content regions arranged by the host.</summary>
public enum WidgetRegion
{
    /// <summary>The leading title or summary region.</summary>
    Header,
    /// <summary>The primary readout region, whose width is controlled by the widget width slider.</summary>
    Body,
    /// <summary>Optional supporting information; its absence reserves no panel space.</summary>
    Footer
}

/// <summary>Supported status indicators supplied and rendered by DeskBars.</summary>
public enum WidgetIndicatorKind
{
    /// <summary>An unread activity indicator that pulses green.</summary>
    Activity,
    /// <summary>A live or fallback status indicator that pulses green or amber.</summary>
    Status
}

/// <summary>Nine-point anchor used for both content and indicators inside a region.</summary>
public enum WidgetAnchor
{
    /// <summary>Top-left corner.</summary>
    TopLeft,
    /// <summary>Top edge, centered horizontally.</summary>
    TopCenter,
    /// <summary>Top-right corner.</summary>
    TopRight,
    /// <summary>Left edge, centered vertically.</summary>
    MiddleLeft,
    /// <summary>Center of the region.</summary>
    Center,
    /// <summary>Right edge, centered vertically.</summary>
    MiddleRight,
    /// <summary>Bottom-left corner.</summary>
    BottomLeft,
    /// <summary>Bottom edge, centered horizontally.</summary>
    BottomCenter,
    /// <summary>Bottom-right corner.</summary>
    BottomRight
}

/// <summary>Read-only live values available while a widget constructs its WPF regions.</summary>
/// <remarks>Region factories run on the UI thread. Build presentation there and use change notifications to refresh it. Leave source retrieval to the widget's reading or action.</remarks>
public interface IWidgetRenderContext : INotifyPropertyChanged
{
    /// <summary>The widget's configured display name.</summary>
    string WidgetName { get; }
    /// <summary>The current heading, preferring the reading's dynamic title.</summary>
    string Heading { get; }
    /// <summary>The accent color declared by the widget.</summary>
    string Accent { get; }
    /// <summary>The current presentation mode.</summary>
    WidgetPresentationMode Mode { get; }
    /// <summary>The current immutable data reading.</summary>
    WidgetReading Reading { get; }
    /// <summary>The declared default icon or icon selected by the current reading.</summary>
    ImageSource? Icon { get; }
    /// <summary>Whether the host is waiting for the widget's first useful reading.</summary>
    bool IsLoading { get; }
}

/// <summary>Reusable WPF content factories for common widget regions.</summary>
public static class WidgetVisuals
{
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(235, 239, 246));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(153, 165, 184));
    private static readonly Brush Track = new SolidColorBrush(Color.FromRgb(59, 70, 89));

    /// <summary>Creates a title row that follows dynamic titles and reading-specific icons.</summary>
    public static FrameworkElement Heading(IWidgetRenderContext context, bool compact = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = new Image
        {
            Width = compact ? 15 : 13, Height = compact ? 15 : 13, Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center
        };
        UpdateIcon(context, icon);
        icon.Visibility = context.Icon is null ? Visibility.Collapsed : Visibility.Visible;
        context.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(IWidgetRenderContext.Icon) or null)
            {
                UpdateIcon(context, icon);
                icon.Visibility = context.Icon is null ? Visibility.Collapsed : Visibility.Visible;
            }
        };
        row.Children.Add(icon);
        row.Children.Add(Text(context, state => state.Heading, compact ? 12 : 11, Accent(context), FontWeights.SemiBold));
        return row;
    }

    /// <summary>Creates a title on the left and its optional reading summary at the header's upper right.</summary>
    public static FrameworkElement HeadingWithSummary(IWidgetRenderContext context, bool compact = false,
        string? summaryColor = null)
    {
        var header = new Grid { VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var heading = Heading(context, compact);
        heading.Margin = new Thickness(0, 0, 5, 0);
        Grid.SetColumn(heading, 0);
        header.Children.Add(heading);

        var summary = Text(context, state => state.Reading.Summary, compact ? 9 : 10,
            ParseColor(summaryColor), FontWeights.Medium, noWrap: true);
        summary.TextAlignment = TextAlignment.Right;
        void UpdateSummaryState()
        {
            summary.Foreground = ParseColor(context.Reading.SummaryColor ?? summaryColor);
            summary.Visibility = string.IsNullOrWhiteSpace(context.Reading.Summary) ? Visibility.Collapsed : Visibility.Visible;
        }
        UpdateSummaryState();
        context.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null)
                UpdateSummaryState();
        };
        Grid.SetColumn(summary, 1);
        header.Children.Add(summary);
        return header;
    }

    /// <summary>Returns the shared green or red tone for a signed financial change.</summary>
    public static string? SignedChangeColor(decimal change) => change switch
    {
        > 0 => "#61E6A5",
        < 0 => "#FF858D",
        _ => null
    };

    /// <summary>Shows a compact value followed by its optional signed change at the right edge.</summary>
    public static FrameworkElement CompactValueWithChange(IWidgetRenderContext context,
        double valueFontSize = 16, double changeFontSize = 9, string? defaultChangeColor = null)
    {
        var row = new Grid { Height = 26, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var value = Text(context, state => state.Reading.Value, valueFontSize, Ink, FontWeights.SemiBold, noWrap: true);
        value.TextAlignment = TextAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(value, 0);
        row.Children.Add(value);

        var change = Text(context, state => state.Reading.Summary, changeFontSize,
            ParseColor(defaultChangeColor), FontWeights.Medium, noWrap: true);
        change.TextAlignment = TextAlignment.Right;
        change.Margin = new Thickness(9, 0, 0, 0);
        change.VerticalAlignment = VerticalAlignment.Center;
        void UpdateChangeState()
        {
            change.Foreground = ParseColor(context.Reading.SummaryColor ?? defaultChangeColor);
            change.Visibility = string.IsNullOrWhiteSpace(context.Reading.Summary)
                ? Visibility.Collapsed : Visibility.Visible;
        }
        UpdateChangeState();
        context.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null)
                UpdateChangeState();
        };
        Grid.SetColumn(change, 1);
        row.Children.Add(change);
        return row;
    }

    /// <summary>Creates a value with the optional meter, sparkline, and overflow motion used by system widgets.</summary>
    public static FrameworkElement Readout(IWidgetRenderContext context, WidgetReadoutStyle? style = null)
    {
        var options = style ?? new();
        FrameworkElement value = options.ScrollOverflowingText
            ? MarqueeText(context, state => state.Reading.Value, options.FontSize, Ink, FontWeights.SemiBold)
            : Text(context, state => state.Reading.Value, options.FontSize, Ink, FontWeights.SemiBold);

        if (options.StableValuePosition)
        {
            var layout = new Grid { Height = 48, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
            value.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(value, 0);
            layout.Children.Add(value);

            var secondary = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            if (options.ShowMeter) secondary.Children.Add(Meter(context));
            if (options.ShowTrend) secondary.Children.Add(new TrendView(context, options.ShowTrendLegend));
            Grid.SetRow(secondary, 1);
            layout.Children.Add(secondary);
            return layout;
        }

        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(value);

        if (options.ShowMeter) panel.Children.Add(Meter(context));
        if (options.ShowTrend) panel.Children.Add(new TrendView(context, options.ShowTrendLegend));
        return panel;
    }

    /// <summary>Creates a core-drawn trend chart for custom widget layouts.</summary>
    public static FrameworkElement Trend(IWidgetRenderContext context) => new TrendView(context, showLegend: false);

    /// <summary>Creates a core-managed tooltip body using the current reading's rich detail text.</summary>
    public static FrameworkElement TooltipBody(IWidgetRenderContext context, bool leaveStatusCorner = false)
    {
        var text = Text(context, state => state.Reading.TooltipBody ?? state.Reading.Tooltip ?? state.Reading.Detail,
            11, Ink, FontWeights.Normal);
        text.TextWrapping = TextWrapping.Wrap;
        text.Margin = leaveStatusCorner ? new Thickness(0, 18, 0, 0) : new Thickness(0);
        return text;
    }

    /// <summary>Creates optional tooltip footer text that collapses when the reading supplies none.</summary>
    public static FrameworkElement TooltipFooter(IWidgetRenderContext context)
    {
        var text = Text(context, state => state.Reading.TooltipFooter, 10, Muted, FontWeights.Normal);
        text.Margin = new Thickness(0, 5, 0, 0);
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Visibility = string.IsNullOrWhiteSpace(context.Reading.TooltipFooter) ? Visibility.Collapsed : Visibility.Visible;
        context.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null)
                text.Visibility = string.IsNullOrWhiteSpace(context.Reading.TooltipFooter) ? Visibility.Collapsed : Visibility.Visible;
        };
        return text;
    }

    /// <summary>Creates subdued supporting text for a widget card footer.</summary>
    public static FrameworkElement CardFooter(IWidgetRenderContext context)
    {
        var text = Text(context, state => state.Reading.CardFooter, 10, Muted, FontWeights.Normal, noWrap: true);
        text.Margin = new Thickness(0, 2, 0, 0);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Visibility = string.IsNullOrWhiteSpace(context.Reading.CardFooter) ? Visibility.Collapsed : Visibility.Visible;
        context.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null)
                text.Visibility = string.IsNullOrWhiteSpace(context.Reading.CardFooter) ? Visibility.Collapsed : Visibility.Visible;
        };
        return text;
    }

    /// <summary>Creates a clipped, pausing marquee animation for any widget-owned text value.</summary>
    public static FrameworkElement MarqueeText(IWidgetRenderContext context,
        Func<IWidgetRenderContext, string?> select, double fontSize = 16, Brush? foreground = null,
        FontWeight? weight = null)
    {
        var text = Text(context, select, fontSize, foreground, weight, noWrap: true);
        var marquee = new WidgetMarqueeText(text);
        context.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null) marquee.Restart();
        };
        return marquee;
    }

    /// <summary>Creates a subdued optional summary that collapses when the widget has no footer content.</summary>
    public static FrameworkElement Summary(IWidgetRenderContext context, string? color = null)
    {
        var text = Text(context, state => state.Reading.Summary, 10, ParseColor(color), FontWeights.Normal);
        text.Margin = new Thickness(0, 2, 0, 0);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Visibility = string.IsNullOrWhiteSpace(context.Reading.Summary) ? Visibility.Collapsed : Visibility.Visible;
        context.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null)
                text.Visibility = string.IsNullOrWhiteSpace(context.Reading.Summary) ? Visibility.Collapsed : Visibility.Visible;
        };
        return text;
    }

    /// <summary>Parses an optional widget footer color and falls back to the shared muted tone.</summary>
    private static Brush ParseColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Muted;
        try { return (Brush)new BrushConverter().ConvertFromString(value)!; }
        catch (FormatException) { return Muted; }
    }

    /// <summary>Builds a horizontal row from arbitrary WPF content supplied by a widget.</summary>
    public static FrameworkElement Row(params FrameworkElement?[] children) => Stack(Orientation.Horizontal, children);

    /// <summary>Builds a vertical stack from arbitrary WPF content supplied by a widget.</summary>
    public static FrameworkElement Column(params FrameworkElement?[] children) => Stack(Orientation.Vertical, children);

    /// <summary>Creates the common centered gauge and label used by on-demand speed-test widgets.</summary>
    public static FrameworkElement SpeedTestTrigger(IWidgetRenderContext context)
    {
        var compact = context.Mode == WidgetPresentationMode.Compact;
        var icon = new Path
        {
            Data = Geometry.Parse("M 2,17 A 10,10 0 0 1 22,17 M 12,16 L 18,8"),
            Stroke = Accent(context), StrokeThickness = 1.8, Stretch = Stretch.Uniform,
            Width = compact ? 19 : 25, Height = compact ? 16 : 21,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Margin = compact ? new Thickness(0, 0, 6, 0) : new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var label = Text(context, state => state.WidgetName, compact ? 11 : 12, Ink,
            FontWeights.SemiBold, noWrap: true);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextAlignment = TextAlignment.Center;
        var trigger = compact ? Row(icon, label) : Column(icon, label);
        trigger.HorizontalAlignment = HorizontalAlignment.Center;
        trigger.VerticalAlignment = VerticalAlignment.Center;
        return trigger;
    }

    /// <summary>Creates a live text block that updates when the host publishes a reading.</summary>
    public static TextBlock Text(IWidgetRenderContext context, Func<IWidgetRenderContext, string?> select,
        double fontSize = 14, Brush? foreground = null, FontWeight? weight = null, bool noWrap = false)
    {
        var text = new TextBlock
        {
            FontSize = fontSize, Foreground = foreground ?? Ink, FontWeight = weight ?? FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = noWrap ? TextWrapping.NoWrap : TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        void Update() => text.Text = select(context) ?? string.Empty;
        Update();
        context.PropertyChanged += (_, args) => { if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null) Update(); };
        return text;
    }

    /// <summary>Arranges non-null widget controls in one horizontal or vertical sequence.</summary>
    private static FrameworkElement Stack(Orientation orientation, IEnumerable<FrameworkElement?> children)
    {
        var panel = new StackPanel { Orientation = orientation, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children)
            if (child is not null) panel.Children.Add(child);
        return panel;
    }

    /// <summary>Creates a meter whose fill follows the current percentage reading.</summary>
    private static FrameworkElement Meter(IWidgetRenderContext context)
    {
        var fill = new Border
        {
            Background = Accent(context), CornerRadius = new CornerRadius(2),
            RenderTransformOrigin = new Point(0, .5), RenderTransform = new ScaleTransform()
        };
        var track = new Border
        {
            Background = Track, CornerRadius = new CornerRadius(2), Height = 4,
            Margin = new Thickness(0, 4, 0, 0), Child = fill
        };
        void Update()
        {
            var level = context.Reading.Percent is { } value && double.IsFinite(value)
                ? Math.Clamp(value / 100, 0, 1) : 0;
            ((ScaleTransform)fill.RenderTransform).ScaleX = level;
        }
        Update();
        context.PropertyChanged += (_, args) => { if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null) Update(); };
        return track;
    }

    /// <summary>Parses the widget accent and falls back to a readable blue for invalid colors.</summary>
    private static Brush Accent(IWidgetRenderContext context)
    {
        try { return (Brush)new BrushConverter().ConvertFromString(context.Accent)!; }
        catch (FormatException) { return Brushes.LightSkyBlue; }
    }

    /// <summary>Applies the current host-resolved icon to a WPF image.</summary>
    private static void UpdateIcon(IWidgetRenderContext context, Image image) => image.Source = context.Icon;

    private sealed class TrendView : FrameworkElement
    {
        private readonly IWidgetRenderContext context;
        private readonly bool showLegend;
        private IReadOnlyList<WidgetTrend> trends = [];

        /// <summary>Creates a trend surface subscribed to the current reading.</summary>
        internal TrendView(IWidgetRenderContext context, bool showLegend)
        {
            this.context = context;
            this.showLegend = showLegend;
            Height = 15;
            Margin = new Thickness(0, 3, 0, 0);
            context.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(IWidgetRenderContext.Reading) or null)
                {
                    trends = context.Reading.Trends;
                    InvalidateVisual();
                }
            };
            trends = context.Reading.Trends;
        }

        /// <summary>Draws bounded trend series and optional labels into the available region.</summary>
        protected override void OnRender(DrawingContext drawing)
        {
            var width = RenderSize.Width;
            var height = RenderSize.Height;
            if (width <= 0 || height <= 0 || trends.Count == 0) return;
            var colors = trends.Select(item =>
            {
                try { return (Brush)new BrushConverter().ConvertFromString(item.Accent)!; }
                catch (FormatException) { return Brushes.LightSkyBlue; }
            }).ToArray();
            var max = trends.SelectMany(item => item.Samples).Where(double.IsFinite).DefaultIfEmpty(1).Max();
            max = Math.Max(max, 1);
            var count = trends.Max(item => item.Samples.Count);
            foreach (var (series, seriesIndex) in trends.Select((series, index) => (series, index)))
            {
                var points = series.Samples.Select((value, index) => new Point(
                    count <= 1 ? width : index * (width / (count - 1)),
                    height * (1 - (double.IsFinite(value) ? Math.Clamp(value / max, 0, 1) : 0)))).ToArray();
                if (points.Length == 0) continue;
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(points[0], false, false);
                    if (points.Length > 1) path.PolyLineTo(points[1..], true, true);
                }
                drawing.DrawGeometry(null, new Pen(colors[seriesIndex], 1.2), geometry);
            }

            if (!showLegend) return;
            var label = string.Join("   ", trends.Select(item => item.Name));
            var formatted = new FormattedText(label, System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, Muted,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            drawing.DrawText(formatted, new Point(0, 0));
        }
    }

    private sealed class WidgetMarqueeText : Decorator
    {
        private static readonly TimeSpan ReadingPause = TimeSpan.FromSeconds(1.5);
        private readonly TextBlock text;
        private readonly TranslateTransform offset = new();
        private AnimationClock? clock;
        private double overflow;
        private bool hoverPaused;

        /// <summary>Creates a clipped scrolling text surface that pauses while hovered.</summary>
        internal WidgetMarqueeText(TextBlock text)
        {
            this.text = text;
            text.RenderTransform = offset;
            Child = text;
            ClipToBounds = true;
            Loaded += (_, _) => InvalidateArrange();
            Unloaded += (_, _) => Stop();
            MouseEnter += (_, _) => Pause(true);
            MouseLeave += (_, _) => Pause(false);
        }

        /// <summary>Measures the source text without constraining its natural width.</summary>
        protected override Size MeasureOverride(Size available)
        {
            text.Measure(new Size(double.PositiveInfinity, available.Height));
            return new Size(Math.Min(text.DesiredSize.Width, available.Width), text.DesiredSize.Height);
        }

        /// <summary>Clips text to the region and starts a pass when overflow is present.</summary>
        protected override Size ArrangeOverride(Size finalSize)
        {
            var next = IsLoaded && SystemParameters.ClientAreaAnimation
                ? Math.Max(0, text.DesiredSize.Width - finalSize.Width) : 0;
            text.Arrange(new Rect(0, 0, finalSize.Width + next, finalSize.Height));
            if (Math.Abs(overflow - next) > .5)
            {
                overflow = next;
                Start(ReadingPause);
            }
            return finalSize;
        }

        /// <summary>Pauses or resumes the active animation when the pointer enters the text.</summary>
        private void Pause(bool value)
        {
            hoverPaused = value;
            if (clock is null) return;
            if (value) clock.Controller?.Pause();
            else clock.Controller?.Resume();
        }

        /// <summary>Restarts a readout pass after new reading content arrives.</summary>
        internal void Restart() => Start(ReadingPause);

        /// <summary>Runs one delayed leftward pass followed by a reading pause.</summary>
        private void Start(TimeSpan delay)
        {
            Stop();
            if (overflow <= 1 || !SystemParameters.ClientAreaAnimation) return;
            var end = delay + TimeSpan.FromSeconds(overflow / 34);
            var animation = new DoubleAnimationUsingKeyFrames { Duration = end + ReadingPause };
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, delay));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, end));
            clock = (AnimationClock)animation.CreateClock(true);
            clock.Completed += OnPassCompleted;
            offset.ApplyAnimationClock(TranslateTransform.XProperty, clock);
            if (hoverPaused) clock.Controller?.Pause();
        }

        /// <summary>Starts the next pass after the current animation clock completes.</summary>
        private void OnPassCompleted(object? sender, EventArgs e)
        {
            if (ReferenceEquals(sender, clock) && IsLoaded && !hoverPaused && SystemParameters.ClientAreaAnimation)
                Start(TimeSpan.Zero);
        }

        /// <summary>Detaches and removes the active clock before replacing or unloading the visual.</summary>
        private void Stop()
        {
            if (clock is null) return;
            clock.Completed -= OnPassCompleted;
            clock.Controller?.Remove();
            offset.ApplyAnimationClock(TranslateTransform.XProperty, null);
            clock = null;
        }
    }
}

/// <summary>Common styling choices for the SDK's standard text and metric readout.</summary>
/// <param name="FontSize">The value font size for the detailed presentation.</param>
/// <param name="ShowMeter">Adds the core progress meter under the value.</param>
/// <param name="ShowTrend">Adds the core trend chart under the value.</param>
/// <param name="ShowTrendLegend">Adds trend labels inside the trend panel.</param>
/// <param name="ScrollOverflowingText">Scrolls the value after a pause when it does not fit.</param>
public sealed record WidgetReadoutStyle(double FontSize = 18, bool ShowMeter = false,
    bool ShowTrend = false, bool ShowTrendLegend = false, bool ScrollOverflowingText = false)
{
    /// <summary>The compact value size; defaults to the existing compact-bar scale.</summary>
    public double CompactFontSize { get; init; } = 16;
    /// <summary>Places the value in a stable upper slot so optional charts do not shift its vertical position.</summary>
    public bool StableValuePosition { get; init; }
}

/// <summary>Arguments used by the standard reading layout helper.</summary>
public sealed record WidgetStandardPresentation(double DetailBodyWidth, double CompactHeaderWidth,
    double CompactBodyWidth)
{
    /// <summary>The fixed width allocated to the detailed header.</summary>
    public double DetailHeaderWidth { get; init; } = 76;
    /// <summary>Keeps a detailed header, including right-anchored indicators, aligned to the adjustable body edge.</summary>
    public bool DetailHeaderFollowsBodyWidth { get; init; }
    /// <summary>Keeps a detailed footer aligned to the body's adjustable width.</summary>
    public bool DetailFooterFollowsBodyWidth { get; init; }
    /// <summary>The optional detailed footer width.</summary>
    public double? DetailFooterWidth { get; init; }
    /// <summary>Legacy compatibility value; compact presentations do not render a footer.</summary>
    public double? CompactFooterWidth { get; init; }
    /// <summary>The optional text color for detailed footer content.</summary>
    public string? FooterColor { get; init; }
    /// <summary>Optional custom detailed footer factory; defaults to the current reading summary.</summary>
    public Func<IWidgetRenderContext, FrameworkElement?>? DetailFooterContent { get; init; }
    /// <summary>Places the reading summary in the upper-right of the header in both presentation modes.</summary>
    public bool ShowSummaryInHeader { get; init; }
    /// <summary>The optional color for a header summary indicator.</summary>
    public string? HeaderSummaryColor { get; init; }
    /// <summary>The visual treatment for detailed content.</summary>
    public WidgetReadoutStyle DetailReadout { get; init; } = new();
    /// <summary>The visual treatment for compact content.</summary>
    public WidgetReadoutStyle CompactReadout { get; init; } = new() { CompactFontSize = 16 };
    /// <summary>Detailed indicator placements.</summary>
    public IReadOnlyList<WidgetIndicatorPlacement> DetailIndicators { get; init; } = [];
    /// <summary>Compact indicator placements.</summary>
    public IReadOnlyList<WidgetIndicatorPlacement> CompactIndicators { get; init; } = [];
    /// <summary>Detailed header anchor.</summary>
    public WidgetAnchor DetailHeaderAnchor { get; init; } = WidgetAnchor.TopLeft;
    /// <summary>Detailed body anchor.</summary>
    public WidgetAnchor DetailBodyAnchor { get; init; } = WidgetAnchor.MiddleLeft;
    /// <summary>Detailed footer anchor.</summary>
    public WidgetAnchor DetailFooterAnchor { get; init; } = WidgetAnchor.BottomLeft;
    /// <summary>Compact header anchor.</summary>
    public WidgetAnchor CompactHeaderAnchor { get; init; } = WidgetAnchor.MiddleLeft;
    /// <summary>Compact body anchor.</summary>
    public WidgetAnchor CompactBodyAnchor { get; init; } = WidgetAnchor.MiddleLeft;
    /// <summary>Legacy compatibility setting; compact presentations do not render a footer.</summary>
    public WidgetAnchor CompactFooterAnchor { get; init; } = WidgetAnchor.MiddleLeft;
}

/// <summary>Creates the standard title, metric, and optional footer regions used by built-in widgets.</summary>
public static class WidgetPresentationFactory
{
    /// <summary>Creates per-mode regions while preserving the option for custom content factories.</summary>
    public static WidgetPresentation Create(WidgetStandardPresentation options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var detailHeaderWidth = Math.Clamp(options.DetailHeaderWidth, 1, 2000);
        var detailBodyWidth = Math.Clamp(options.DetailBodyWidth, 1, 2000);
        var compactHeaderWidth = Math.Clamp(options.CompactHeaderWidth, 1, 2000);
        var compactBodyWidth = Math.Clamp(options.CompactBodyWidth, 1, 2000);
        var detailFooterWidth = options.DetailFooterWidth is { } detailFooter ? Math.Clamp(detailFooter, 1, 2000) : (double?)null;
        var detail = new WidgetPanelLayout(
            new(detailHeaderWidth, options.DetailHeaderAnchor, context => options.ShowSummaryInHeader
                ? WidgetVisuals.HeadingWithSummary(context, summaryColor: options.HeaderSummaryColor)
                : WidgetVisuals.Heading(context)),
            new(detailBodyWidth, options.DetailBodyAnchor, context => WidgetVisuals.Readout(context, options.DetailReadout)),
            detailFooterWidth is { } df ? new(df, options.DetailFooterAnchor,
                options.DetailFooterContent ?? (context => WidgetVisuals.Summary(context, options.FooterColor))) : null,
            options.DetailIndicators)
        {
            HeaderFollowsBodyWidth = options.DetailHeaderFollowsBodyWidth,
            FooterFollowsBodyWidth = options.DetailFooterFollowsBodyWidth
        };
        var compact = new WidgetPanelLayout(
            new(compactHeaderWidth, options.CompactHeaderAnchor, context => options.ShowSummaryInHeader
                ? WidgetVisuals.HeadingWithSummary(context, compact: true, summaryColor: options.HeaderSummaryColor)
                : WidgetVisuals.Heading(context, compact: true)),
            new(compactBodyWidth, options.CompactBodyAnchor,
                context => WidgetVisuals.Readout(context, options.CompactReadout with { FontSize = options.CompactReadout.CompactFontSize })),
            null,
            options.CompactIndicators);
        detail.Validate();
        compact.Validate();
        return new WidgetPresentation(detail, compact);
    }
}
