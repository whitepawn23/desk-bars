using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopBars;

public partial class BarWindow
{
    /// <summary>Fits tile widths to their monitor before the strip needs to scale to the window.</summary>
    private void FitWidgetWidths(ScreenPlacement.DisplayMonitor? dockDisplay = null)
    {
        if (widgetCards.Count == 0) return;
        var widthInPixels = GetWidthLimit(dockDisplay);
        var pixelsPerLayoutUnit = VisualTreeHelper.GetDpi(this).DpiScaleX * BarScaleTransform.ScaleX;
        var available = widthInPixels / pixelsPerLayoutUnit - Frame.Padding.Left - Frame.Padding.Right -
            Frame.BorderThickness.Left - Frame.BorderThickness.Right;

        var widths = widgetCards.Select(item =>
        {
            var (id, card) = item;
            var scale = tiles.GetValueOrDefault(id)?.Clock?.Scale ?? 100;
            var bodyWidth = bar.GetWidgetWidth(id);
            var naturalContentWidth = tiles.GetValueOrDefault(id)?.Surface?.Width(bodyWidth) ?? (double)card.Tag;
            var preferred = naturalContentWidth * bar.GetWidgetScale(id, scale) / 100 +
                card.Padding.Left + card.Padding.Right;
            return new TileWidth(id, card, scale, preferred, bar.WidgetWidths.ContainsKey(id));
        }).ToArray();
        if (vertical)
        {
            foreach (var item in widths)
                ApplyCardDimensions(item.Card, item.Id, item.DefaultScale, Math.Min(item.Preferred, available));
            return;
        }

        Grip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var separators = Tiles.Children.OfType<Border>().Where(child => child.Child is null)
            .Sum(child => child.Width + child.Margin.Left + child.Margin.Right);
        available -= Grip.DesiredSize.Width + separators;
        var excess = widths.Sum(item => item.Preferred) - available;
        if (excess <= 0)
        {
            foreach (var item in widths) ApplyCardDimensions(item.Card, item.Id, item.DefaultScale);
            return;
        }

        // Use automatic widths first, then compress explicit widths only if the strip still will not fit.
        var automaticSpace = widths.Where(item => !item.IsExplicit).Sum(item => item.ShrinkSpace);
        var explicitSpace = widths.Where(item => item.IsExplicit).Sum(item => item.ShrinkSpace);
        var autoShare = automaticSpace > 0 ? Math.Min(1, excess / automaticSpace) : 0;
        var explicitShare = explicitSpace > 0 ? Math.Clamp((excess - automaticSpace) / explicitSpace, 0, 1) : 0;
        foreach (var item in widths)
        {
            var adjusted = item.Preferred - item.ShrinkSpace * (item.IsExplicit ? explicitShare : autoShare);
            ApplyCardDimensions(item.Card, item.Id, item.DefaultScale, Math.Floor(adjusted * pixelsPerLayoutUnit) / pixelsPerLayoutUnit);
        }
    }

    /// <summary>Returns the usable width of the target monitor in physical pixels.</summary>
    private int GetWidthLimit(ScreenPlacement.DisplayMonitor? dockDisplay)
    {
        if (vertical)
        {
            var display = dockDisplay ?? ScreenPlacement.ResolveDockDisplay(bar.DockMonitorId);
            var width = display?.Screen.Width ?? ScreenPlacement.GetBounds().Screen.Width;
            return Math.Max(1, width / 3);
        }
        var monitor = ScreenPlacement.GetBounds(bar.X, bar.Y);
        return bar.AllowTaskbarOverlay ? monitor.Screen.Width : monitor.Work.Width;
    }

    private sealed record TileWidth(string Id, Border Card, int DefaultScale, double Preferred, bool IsExplicit)
    {
        /// <summary>The width that can be given up while keeping controls and readouts usable.</summary>
        internal double ShrinkSpace => Math.Max(0, Preferred - BarDefinition.MinimumWidgetWidth);
    }
}
