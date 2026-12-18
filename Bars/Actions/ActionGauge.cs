using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DesktopBars;

/// <summary>Draws and animates the gauge requested by a widget action.</summary>
public sealed class ActionGauge : FrameworkElement
{
    private const double StartAngle = 135;
    private const double Sweep = 270;
    private const double Radius = 64;
    private static readonly Point Center = new(83, 74);
    private static readonly Pen Track = CreatePen("#3B4D62", 8);
    private static readonly Pen Accent = CreatePen("#48B9F4", 8);
    private static readonly Pen Needle = CreatePen("#F0F1F7", 2);
    private static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        "Level", typeof(double), typeof(ActionGauge), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Animates to the supplied value on the configured gauge scale.</summary>
    internal void AnimateTo(double value, double maximum)
    {
        var scale = double.IsFinite(maximum) && maximum > 0 ? maximum : 1000;
        // A logarithmic scale gives low rates more dial space without capping the displayed value.
        var level = Math.Clamp(Math.Log10(1 + Math.Max(0, value)) / Math.Log10(1 + scale), 0, 1);
        var animation = new DoubleAnimation((double)GetValue(LevelProperty), level, TimeSpan.FromMilliseconds(260));
        BeginAnimation(LevelProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Draws the gauge track, progress arc, and needle for the current level.</summary>
    protected override void OnRender(DrawingContext drawing)
    {
        var sweep = (double)GetValue(LevelProperty) * Sweep;
        DrawArc(drawing, Track, Sweep);
        if (sweep > 0) DrawArc(drawing, Accent, sweep);
        var angle = StartAngle + sweep;
        drawing.DrawLine(Needle, At(angle, Radius - 15), At(angle, Radius + 3));
    }

    /// <summary>Draws an arc over the requested angle using the supplied pen.</summary>
    private static void DrawArc(DrawingContext drawing, Pen pen, double sweep)
    {
        var geometry = new StreamGeometry();
        using (var arc = geometry.Open())
        {
            arc.BeginFigure(At(StartAngle, Radius), false, false);
            arc.ArcTo(At(StartAngle + sweep, Radius), new Size(Radius, Radius), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        drawing.DrawGeometry(null, pen, geometry);
    }

    /// <summary>Projects an angle on the gauge onto a point at the specified radius.</summary>
    private static Point At(double angle, double radius)
    {
        var radians = angle * Math.PI / 180;
        return new Point(Center.X + radius * Math.Cos(radians), Center.Y + radius * Math.Sin(radians));
    }

    /// <summary>Creates an immutable pen with rounded stroke ends for the gauge.</summary>
    private static Pen CreatePen(string color, double width)
    {
        var pen = new Pen(BarPalette.CreateBrush(color, 100), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
}
