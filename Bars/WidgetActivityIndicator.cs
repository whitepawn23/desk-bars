using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Draws the shared pulsing unread, live, or fallback indicator over a widget region.</summary>
internal sealed class WidgetActivityIndicator : Grid
{
    private static readonly Brush Green = BarPalette.CreateBrush("#61E6A5", 100);
    private static readonly Brush Amber = BarPalette.CreateBrush("#F2BF62", 100);
    private readonly Ellipse ring;
    private readonly Ellipse center;
    private readonly ScaleTransform scale = new();
    private Brush? color;

    /// <summary>Creates the host-owned pulse which does not participate in layout measurement.</summary>
    internal WidgetActivityIndicator()
    {
        Width = Height = 14;
        Margin = new Thickness(3);
        IsHitTestVisible = false;
        Opacity = 0;
        ring = new Ellipse
        {
            Width = 6, Height = 6, Stroke = Green, StrokeThickness = 1, Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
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

    /// <summary>Shows a green pulse while the widget has unacknowledged activity.</summary>
    internal void SetUnread(bool unread) => SetColor(unread ? Green : null);

    /// <summary>Shows green for live data, amber for fallback, and hides an unspecified state.</summary>
    internal void SetStatus(WidgetReadingStatus status) => SetColor(status switch
    {
        WidgetReadingStatus.Live => Green,
        WidgetReadingStatus.NotLive => Amber,
        _ => null
    });

    /// <summary>Updates the pulse animation only when its visual state changes.</summary>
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
