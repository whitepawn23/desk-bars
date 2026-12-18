using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DesktopBars;

/// <summary>Draws the shared widget progress indicator inside the existing value slot.</summary>
internal sealed class WidgetLoader : FrameworkElement
{
    private static readonly Geometry Arc = Geometry.Parse("M 8,2 A 6,6 0 1 1 2,8");
    private readonly RotateTransform rotation = new();
    private readonly Brush color;

    /// <summary>Creates a compact spinner which never changes the tile allocation.</summary>
    internal WidgetLoader(Brush color)
    {
        this.color = color;
        Width = Height = 16;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        Visibility = Visibility.Hidden;
        RenderTransformOrigin = new(.5, .5);
        RenderTransform = rotation;
        Unloaded += (_, _) => SetLoading(false);
    }

    /// <summary>Shows or clears the pending indicator using the system animation preference.</summary>
    internal void SetLoading(bool loading)
    {
        var visibility = loading ? Visibility.Visible : Visibility.Hidden;
        if (visibility == Visibility) return;
        Visibility = visibility;
        rotation.BeginAnimation(RotateTransform.AngleProperty, loading && SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(830)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    /// <summary>Renders the spinner arc using the widget's accent color.</summary>
    protected override void OnRender(DrawingContext context) =>
        context.DrawGeometry(null, new Pen(color, 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc);
}
