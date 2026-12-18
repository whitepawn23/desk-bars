using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Renders normalized widget time series and their optional legend.</summary>
internal sealed class TrendChart(bool showLegend) : FrameworkElement
{
    private IReadOnlyList<WidgetTrend> series = [];
    private (string Name, string Accent)[] key = [];
    private Brush[] colors = [];
    /// <summary>The optional legend that the bar places beside the widget heading.</summary>
    internal StackPanel? Legend { get; } = showLegend ? new() { VerticalAlignment = VerticalAlignment.Center } : null;

    /// <summary>Replaces the displayed series and updates the legend when its labels change.</summary>
    internal void Update(IReadOnlyList<WidgetTrend> reading)
    {
        if (ReferenceEquals(series, reading)) return;
        series = reading;
        var nextKey = series.Select(item => (item.Name, item.Accent)).ToArray();
        if (!key.SequenceEqual(nextKey))
        {
            key = nextKey;
            colors = key.Select(item => BarPalette.CreateBrush(item.Accent, 100)).ToArray();
            Legend?.Children.Clear();
            for (var index = 0; Legend is not null && index < key.Length; index++)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                row.Children.Add(new Border
                {
                    Background = colors[index], Width = 7, Height = 2, CornerRadius = new CornerRadius(1),
                    Margin = new Thickness(6, 0, 3, 0)
                });
                row.Children.Add(new TextBlock
                {
                    Text = key[index].Name, FontSize = 10, FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Ink")
                });
                Legend.Children.Add(row);
            }
        }
        InvalidateVisual();
    }

    /// <summary>Draws the time series on a shared scale and leaves missing samples blank.</summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = RenderSize.Width - 2;
        var height = RenderSize.Height - 2;
        if (width <= 0 || height <= 0 || series.Count == 0) return;
        var peak = 1d;
        foreach (var item in series)
            foreach (var sample in item.Samples)
                if (double.IsFinite(sample)) peak = Math.Max(peak, sample);

        var sampleCount = series.Max(item => item.Samples.Count);
        var step = width / Math.Max(1, sampleCount - 1);
        for (var index = 0; index < series.Count; index++)
        {
            var samples = series[index].Samples;
            if (samples.Count == 0) continue;
            var offset = sampleCount - samples.Count;
            var points = samples.Select((sample, position) => new Point(
                1 + (sampleCount == 1 ? width : (position + offset) * step),
                1 + height * (1 - (double.IsFinite(sample) ? Math.Clamp(sample / peak, 0, 1) : 0))
            )).ToArray();

            if (points.Length == 1)
            {
                drawingContext.DrawEllipse(colors[index], null, points[0], 1, 1);
                continue;
            }

            if (index == 0)
            {
                var area = new StreamGeometry();
                using (var figure = area.Open())
                {
                    figure.BeginFigure(new Point(points[0].X, height + 1), true, true);
                    figure.PolyLineTo(points, true, false);
                    figure.LineTo(new Point(points[^1].X, height + 1), true, false);
                }
                drawingContext.DrawGeometry(BarPalette.CreateBrush(key[index].Accent, 20), null, area);
            }

            var line = new StreamGeometry();
            using (var figure = line.Open())
            {
                figure.BeginFigure(points[0], false, false);
                figure.PolyLineTo(points[1..], true, true);
            }
            drawingContext.DrawGeometry(null, new Pen(colors[index], 1.2), line);
        }
    }
}
