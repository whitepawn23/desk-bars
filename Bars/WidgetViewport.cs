using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopBars;

/// <summary>Fits the strip to the viewport and gives horizontal tiles the full available height.</summary>
internal sealed class WidgetViewport : Decorator
{
    private readonly ScaleTransform fit = new();

    /// <summary>Measures the natural strip and reports the portion that fits within the available space.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is null) return default;
        MeasureStrip(Child, availableSize);
        var desired = Child.DesiredSize;
        var scale = GetScale(desired, availableSize);
        return new Size(desired.Width * scale, desired.Height * scale);
    }

    /// <summary>Arranges the strip with a common cross-axis height for horizontal tiles.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is null) return finalSize;
        MeasureStrip(Child, finalSize);
        var desired = Child.DesiredSize;
        var scale = GetScale(desired, finalSize);
        fit.ScaleX = fit.ScaleY = scale;
        if (!ReferenceEquals(Child.RenderTransform, fit)) Child.RenderTransform = fit;
        var height = Child is StackPanel { Orientation: Orientation.Horizontal } && scale > 0
            ? finalSize.Height / scale : desired.Height;
        Child.Arrange(new Rect(0, 0, desired.Width, height));
        return finalSize;
    }

    /// <summary>Constrains horizontal tiles to the bar's height before fitting the strip as a whole.</summary>
    private static void MeasureStrip(UIElement child, Size available) =>
        child.Measure(new Size(double.PositiveInfinity,
            child is StackPanel { Orientation: Orientation.Horizontal } ? available.Height : double.PositiveInfinity));

    /// <summary>Scales down when necessary to keep the full strip inside the window.</summary>
    private static double GetScale(Size natural, Size available) => Math.Min(1, Math.Min(
        natural.Width > 0 ? available.Width / natural.Width : 1,
        natural.Height > 0 ? available.Height / natural.Height : 1));
}
