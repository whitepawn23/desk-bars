using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Composes optional widget tooltip sections and shared core indicators.</summary>
internal static class WidgetTooltipComposer
{
    /// <summary>Builds the body/footer surface while keeping indicators outside content measurement.</summary>
    internal static WidgetTooltipVisual Build(WidgetTooltipLayout layout, IWidgetRenderContext context)
    {
        layout.Validate();
        var root = new Grid { Width = layout.Width, MaxWidth = layout.Width };
        var hosts = new Dictionary<WidgetRegion, Grid>();
        AddSection(WidgetRegion.Body, layout.Body);
        if (layout.Footer is { } footer) AddSection(WidgetRegion.Footer, footer);

        var indicators = new List<WidgetTooltipIndicatorVisual>();
        foreach (var placement in layout.Indicators)
        {
            var host = hosts[placement.Region];
            FrameworkElement control = placement.Kind switch
            {
                WidgetIndicatorKind.Activity => new WidgetActivityIndicator(),
                WidgetIndicatorKind.Status => new WidgetTooltipStatusIndicator(),
                _ => throw new ArgumentOutOfRangeException(nameof(placement.Kind))
            };
            control.HorizontalAlignment = Horizontal(placement.Anchor);
            control.VerticalAlignment = Vertical(placement.Anchor);
            host.Children.Add(control);
            indicators.Add(new(placement.Kind, control));
        }

        return new(root, indicators);

        void AddSection(WidgetRegion region, WidgetSectionLayout section)
        {
            var host = new Grid { Width = layout.Width, ClipToBounds = true };
            var presenter = new ContentPresenter
            {
                Content = section.Content(context),
                Width = section.Width,
                MaxWidth = section.Width,
                HorizontalAlignment = Horizontal(section.Anchor),
                VerticalAlignment = Vertical(section.Anchor)
            };
            var row = root.RowDefinitions.Count;
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(host, row);
            root.Children.Add(host);
            host.Children.Add(presenter);
            hosts.Add(region, host);
        }
    }

    /// <summary>Maps a nine-point widget anchor to horizontal alignment.</summary>
    private static HorizontalAlignment Horizontal(WidgetAnchor anchor) => anchor switch
    {
        WidgetAnchor.TopCenter or WidgetAnchor.Center or WidgetAnchor.BottomCenter => HorizontalAlignment.Center,
        WidgetAnchor.TopRight or WidgetAnchor.MiddleRight or WidgetAnchor.BottomRight => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Left
    };

    /// <summary>Maps a nine-point widget anchor to vertical alignment.</summary>
    private static VerticalAlignment Vertical(WidgetAnchor anchor) => anchor switch
    {
        WidgetAnchor.MiddleLeft or WidgetAnchor.Center or WidgetAnchor.MiddleRight => VerticalAlignment.Center,
        WidgetAnchor.BottomLeft or WidgetAnchor.BottomCenter or WidgetAnchor.BottomRight => VerticalAlignment.Bottom,
        _ => VerticalAlignment.Top
    };
}

/// <summary>Owns the host-rendered tooltip indicator instances for one tile.</summary>
internal sealed class WidgetTooltipVisual(Grid root, IReadOnlyList<WidgetTooltipIndicatorVisual> indicators)
{
    /// <summary>The body/footer content shown inside the shared tooltip template.</summary>
    internal Grid Root { get; } = root;

    /// <summary>Updates core indicator visuals from the latest reading and unread activity state.</summary>
    internal void Update(WidgetReading reading, bool unread)
    {
        foreach (var indicator in indicators)
        {
            if (indicator.Kind == WidgetIndicatorKind.Activity)
                ((WidgetActivityIndicator)indicator.Control).SetUnread(unread);
            else
                ((WidgetTooltipStatusIndicator)indicator.Control).SetLive(reading.Status == WidgetReadingStatus.Live);
        }
    }
}

/// <summary>Pairs a tooltip indicator declaration with its host-owned visual.</summary>
internal sealed record WidgetTooltipIndicatorVisual(WidgetIndicatorKind Kind, FrameworkElement Control);

/// <summary>Displays the centered Live label and moving accent line inside a tooltip region.</summary>
internal sealed class WidgetTooltipStatusIndicator : StackPanel
{
    private readonly Border movingSegment;
    private readonly TranslateTransform translation = new();
    private bool isLive;

    /// <summary>Creates a compact status badge whose animation follows the Windows motion preference.</summary>
    internal WidgetTooltipStatusIndicator()
    {
        Width = 44;
        HorizontalAlignment = HorizontalAlignment.Right;
        Margin = new Thickness(4);
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Children.Add(new TextBlock
        {
            Text = "En vivo", Width = 44, TextAlignment = TextAlignment.Center,
            Foreground = BarPalette.CreateBrush("#61E6A5", 100), FontWeight = FontWeights.SemiBold
        });
        var track = new Grid
        {
            Width = 32, Height = 2, ClipToBounds = true,
            Background = BarPalette.CreateBrush("#46546A", 100)
        };
        movingSegment = new Border
        {
            Width = 8, Height = 2, HorizontalAlignment = HorizontalAlignment.Left,
            Background = BarPalette.CreateBrush("#61E6A5", 100),
            CornerRadius = new CornerRadius(1), RenderTransform = translation
        };
        track.Children.Add(movingSegment);
        Children.Add(track);
    }

    /// <summary>Shows the badge only for live readings and animates its short underline.</summary>
    internal void SetLive(bool value)
    {
        if (isLive == value) return;
        isLive = value;
        Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        translation.BeginAnimation(TranslateTransform.XProperty, null);
        translation.X = 0;
        if (value && SystemParameters.ClientAreaAnimation)
            translation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 24,
                TimeSpan.FromSeconds(1.35))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            });
    }
}
