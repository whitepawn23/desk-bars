using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopBars.WidgetSdk;
using ScreenRect = DesktopBars.ScreenPlacement.Rect;

namespace DesktopBars;

/// <summary>Interactive, non-activating notification card positioned beside a widget tile.</summary>
public partial class WidgetNotificationWindow : Window
{
    private enum Side { Above, Below, Left, Right }
    private readonly record struct Placement(ScreenRect Bounds, Side Side);
    private (Placement Placement, double TipOffset, DpiScale Dpi)? lastPosition;

    internal WidgetNotificationWindow(string name, WidgetNotification notice, IReadOnlyList<WidgetNotificationAction> actions, Action<string> invoke)
    {
        InitializeComponent();
        Title = name;
        WidgetName.Text = name;
        AutomationProperties.SetName(this, name);
        UpdateText(notice);
        ShowSeverity(notice.Severity);
        foreach (var action in actions)
        {
            var button = new Button
            {
                Style = (Style)FindResource("NotificationButton"),
                Content = action.Label,
                Margin = new Thickness(0, 0, 6, 4)
            };
            if (action.Id == notice.PrimaryActionId)
            {
                button.Background = BarPalette.CreateBrush("#B7B8FA", 100);
                button.Foreground = BarPalette.CreateBrush("#181D30", 100);
            }
            button.Click += (_, _) => invoke(action.Id);
            ActionRow.Children.Add(button);
        }
        if (ActionRow.Children.Count == 0) ActionRow.Visibility = Visibility.Collapsed;
    }

    internal void UpdateText(WidgetNotification notice)
    {
        Heading.Text = notice.Title;
        Heading.Visibility = string.IsNullOrWhiteSpace(Heading.Text) ? Visibility.Collapsed : Visibility.Visible;
        Details.Text = notice.Message;
    }

    private void ShowSeverity(WidgetNotificationSeverity? severity)
    {
        if (severity is not { } tone || !Enum.IsDefined(tone)) return;
        var (color, mark) = tone switch
        {
            WidgetNotificationSeverity.Warning => ("#FFC75D", "M12,8 L12,14 M12,18 L12.1,18"),
            WidgetNotificationSeverity.Success => ("#A7EA68", "M7,12 L10.5,15.5 17,8.5"),
            WidgetNotificationSeverity.Error => ("#FD8889", "M8,8 L16,16 M16,8 L8,16"),
            _ => ("#9FC6FF", "M12,11 L12,17 M12,7 L12.1,7")
        };
        SeverityShape.Fill = BarPalette.CreateBrush(color, 100);
        SeverityShape.Data = tone == WidgetNotificationSeverity.Warning
            ? Geometry.Parse("M10,3 Q12,0 14,3 L23,19 Q24,22 21,22 H3 Q0,22 1,19 Z")
            : new EllipseGeometry(new Point(12, 12), 11, 11);
        SeverityMark.Data = Geometry.Parse(mark);
        AutomationProperties.SetHelpText(Details, tone switch
        {
            WidgetNotificationSeverity.Warning => "Advertencia",
            WidgetNotificationSeverity.Success => "Éxito",
            WidgetNotificationSeverity.Error => "Error",
            _ => "Información"
        });
        SeverityIcon.Visibility = Visibility.Visible;
    }

    internal bool ShowAt(BarWindow bar, FrameworkElement tile)
    {
        var center = tile.PointToScreen(new Point(tile.ActualWidth / 2, tile.ActualHeight / 2));
        var work = ScreenPlacement.GetBounds((int)center.X, (int)center.Y).Work;
        var dpi = VisualTreeHelper.GetDpi(tile);
        Width = Math.Min(416, work.Width / dpi.DpiScaleX);
        DetailsViewport.MaxHeight = Math.Clamp(work.Height / dpi.DpiScaleY - 160, 26, 150);
        Show();
        if (!Reposition(bar, tile, raise: true)) return false;
        Opacity = 1;
        return true;
    }

    internal bool Reposition(BarWindow bar, FrameworkElement tile, bool raise = false)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !IsVisible) return false;
        var center = tile.PointToScreen(new Point(tile.ActualWidth / 2, tile.ActualHeight / 2));
        var frame = bar.NotificationFrame;
        var frameOrigin = frame.PointToScreen(new Point());
        var frameEnd = frame.PointToScreen(new Point(frame.ActualWidth, frame.ActualHeight));
        var barBounds = new ScreenRect((int)frameOrigin.X, (int)frameOrigin.Y, (int)frameEnd.X, (int)frameEnd.Y);
        var work = ScreenPlacement.GetBounds((int)center.X, (int)center.Y).Work;
        var dpi = VisualTreeHelper.GetDpi(tile);
        var alignment = Place(work, barBounds, center, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY), (int)Math.Ceiling(5 * dpi.DpiScaleY), bar.NotificationPlacement);
        if (alignment is not { } placement) return false;

        var horizontal = placement.Side is Side.Above or Side.Below;
        var offset = horizontal ? (center.X - placement.Bounds.Left) / dpi.DpiScaleX
            : (center.Y - placement.Bounds.Top) / dpi.DpiScaleY;
        var position = (placement, offset, dpi);
        if (!raise && lastPosition is { } last && last.Equals(position)) return true;
        lastPosition = position;
        ScreenPlacement.Move(handle, placement.Bounds, raise);
        DrawTip(placement, offset, dpi);
        return true;
    }

    private static Placement? Place(ScreenRect work, ScreenRect bar, Point center, int width, int height, int gap, BarPlacement orientation)
    {
        if (width <= 0 || height <= 0 || width > work.Width || height > work.Height) return null;
        var x = Math.Clamp((int)Math.Round(center.X - width / 2d), work.Left, work.Right - width);
        var y = Math.Clamp((int)Math.Round(center.Y - height / 2d), work.Top, work.Bottom - height);
        var sides = orientation switch
        {
            BarPlacement.RightEdge => new[] { Side.Left, Side.Above, Side.Below, Side.Right },
            BarPlacement.LeftEdge => new[] { Side.Right, Side.Above, Side.Below, Side.Left },
            _ => new[] { Side.Above, Side.Below, Side.Right, Side.Left }
        };
        foreach (var side in sides)
        {
            var (left, top) = side switch
            {
                Side.Above => (x, bar.Top - height - gap),
                Side.Below => (x, bar.Bottom + gap),
                Side.Left => (bar.Left - width - gap, y),
                _ => (bar.Right + gap, y)
            };
            var bounds = new ScreenRect(left, top, left + width, top + height);
            if (work.Contains(bounds)) return new Placement(bounds, side);
        }
        return null;
    }

    private void DrawTip(Placement placement, double offset, DpiScale dpi)
    {
        var w = placement.Bounds.Width / dpi.DpiScaleX;
        var h = placement.Bounds.Height / dpi.DpiScaleY;
        var horizontal = placement.Side is Side.Above or Side.Below;
        offset = Math.Clamp(offset, 21, Math.Max(21, (horizontal ? w : h) - 21));
        Tip.Points = placement.Side switch
        {
            Side.Above => new([new(offset - 7, h - 9), new(offset, h - 1), new(offset + 7, h - 9)]),
            Side.Below => new([new(offset - 7, 9), new(offset, 1), new(offset + 7, 9)]),
            Side.Left => new([new(w - 9, offset - 7), new(w - 1, offset), new(w - 9, offset + 7)]),
            _ => new([new(9, offset - 7), new(1, offset), new(9, offset + 7)])
        };
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Close();

    private void HandleKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
}

/// <summary>Wraps notification actions while keeping each row aligned to the right.</summary>
public sealed class NotificationActionPanel : WrapPanel
{
    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var rowStart = 0;
        var rowWidth = 0d;
        var rowHeight = 0d;
        var y = 0d;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var desired = InternalChildren[i].DesiredSize;
            if (i > rowStart && rowWidth + desired.Width > finalSize.Width)
            {
                ArrangeRow(i);
                rowStart = i;
                rowWidth = rowHeight = 0;
            }
            rowWidth += desired.Width;
            rowHeight = Math.Max(rowHeight, desired.Height);
        }
        ArrangeRow(InternalChildren.Count);
        return finalSize;

        void ArrangeRow(int end)
        {
            var x = Math.Max(0, finalSize.Width - rowWidth);
            for (var i = rowStart; i < end; i++)
            {
                var child = InternalChildren[i];
                var width = Math.Min(finalSize.Width, child.DesiredSize.Width);
                child.Arrange(new Rect(x, y, width, rowHeight));
                x += width;
            }
            y += rowHeight;
        }
    }
}
