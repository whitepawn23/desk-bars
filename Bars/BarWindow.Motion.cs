using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DesktopBars;

public partial class BarWindow
{
    private readonly Dictionary<string, Border> widgetCards = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Duration ExitDuration = TimeSpan.FromMilliseconds(235);
    private static readonly TimeSpan DepartureLead = TimeSpan.FromMilliseconds(125);
    private static readonly TimeSpan DepartureEnd = TimeSpan.FromMilliseconds(395);
    private static readonly TimeSpan PanelResizeDuration = TimeSpan.FromMilliseconds(280);
    private PanelResize? panelResize;
    private DispatcherTimer? panelResizeTimer;

    private sealed record PanelResize(long StartedAt, ScreenPlacement.Rect From, int Width, int Height);

    /// <summary>Identifies each visible widget, including the individual clocks in a Time assignment.</summary>
    private static string TileId(WidgetInfo widget, BarClock? clock, BarWidgetInstance? instance) =>
        instance is not null ? $"{widget.Id}:{instance.Id}" : clock is null ? widget.Id : ClockTileId(clock);

    /// <summary>Fades in a newly created bar. Existing bars open normally at application startup.</summary>
    internal void AnimateEntrance()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        BarSurface.Opacity = 0;
        ContentRendered += RevealBar;
    }

    /// <summary>Starts the fade once the transparent window has submitted its first layout.</summary>
    private void RevealBar(object? sender, EventArgs args)
    {
        ContentRendered -= RevealBar;
        BarSurface.Opacity = 1;
        FadeIn(BarSurface);
    }

    /// <summary>Fades a removed bar out, then closes its window and releases any desktop reservation.</summary>
    internal void AnimateExit()
    {
        if (!SystemParameters.ClientAreaAnimation || !IsVisible)
        {
            Close();
            return;
        }
        CloseWidgetAction();
        IsHitTestVisible = false;
        var fade = new DoubleAnimation(BarSurface.Opacity, 0, ExitDuration)
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) =>
        {
            if (IsLoaded) Close();
        };
        BarSurface.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Captures the current window and outgoing content when the strip crosses the empty state.</summary>
    private ScreenPlacement.Rect? PrepareEmptyPanelResize()
    {
        if (!SystemParameters.ClientAreaAnimation || handle == IntPtr.Zero || !IsVisible || dragging || vertical != bar.IsVertical)
            return null;

        var bounds = ScreenPlacement.GetWindowBounds(handle);
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;
        var outgoingOpacity = WidgetView.Opacity;
        ClearWidgetMotion();
        foreach (var child in Tiles.Children.OfType<FrameworkElement>().ToArray())
            FadeRemovedWidget(child, panelResize: true, outgoingOpacity);
        return bounds;
    }

    /// <summary>Animates the native bounds so the frame and grip are arranged together on every frame.</summary>
    private void StartEmptyPanelResize(ScreenPlacement.Rect start)
    {
        var desired = MeasureBar();
        var width = ScreenPlacement.Pixels(handle, desired.Width);
        var height = ScreenPlacement.Pixels(handle, desired.Height);
        if (vertical) WidgetView.VerticalAlignment = VerticalAlignment.Top;
        else WidgetView.HorizontalAlignment = HorizontalAlignment.Left;
        if (vertical && reservation is { } reserved)
        {
            var monitor = ScreenPlacement.ResolveDockDisplay(bar.DockMonitorId)?.Screen ?? ScreenPlacement.GetBounds().Screen;
            width = Math.Min(width, Math.Max(1, monitor.Width / 3));
            height = Math.Min(height, reserved.Height);
        }
        panelResize = new(Stopwatch.GetTimestamp(), start, width, height);
        if (panelResizeTimer is null)
        {
            panelResizeTimer = new(DispatcherPriority.Render, Dispatcher) { Interval = TimeSpan.FromMilliseconds(16) };
            panelResizeTimer.Tick += UpdatePanelResize;
        }
        panelResizeTimer.Start();
        WidgetView.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            FillBehavior = FillBehavior.Stop,
            KeyFrames = new DoubleKeyFrameCollection
            {
                new DiscreteDoubleKeyFrame(0, TimeSpan.Zero),
                new DiscreteDoubleKeyFrame(0, TimeSpan.FromMilliseconds(120)),
                new EasingDoubleKeyFrame(1, PanelResizeDuration, new CubicEase { EasingMode = EasingMode.EaseOut })
            }
        });
    }

    /// <summary>Interpolates physical window dimensions while preserving the bar's selected anchor.</summary>
    private void UpdatePanelResize(object? sender, EventArgs args)
    {
        if (panelResize is not { } resize || handle == IntPtr.Zero) return;
        var progress = Math.Min(1, Stopwatch.GetElapsedTime(resize.StartedAt) / PanelResizeDuration);
        if (progress >= 1)
        {
            CompleteEmptyPanelResize();
            return;
        }

        var eased = progress * progress * (3 - 2 * progress);
        var width = (int)Math.Round(resize.From.Width + (resize.Width - resize.From.Width) * eased);
        var height = (int)Math.Round(resize.From.Height + (resize.Height - resize.From.Height) * eased);
        var right = bar.Placement == BarPlacement.RightEdge;
        if (vertical && reservation is { } reserved)
        {
            // Update Explorer's reservation once, after the visual transition.
            var left = right ? reserved.Right - width : reserved.Left;
            ScreenPlacement.Move(handle, new(left, reserved.Top, left + width, reserved.Top + height));
        }
        else PositionFloating(width, height);
    }

    /// <summary>Finishes the transition at the normal window size and commits its placement.</summary>
    private void CompleteEmptyPanelResize()
    {
        ClearWidgetMotion();
        PositionBar();
        ApplyAppearance();
    }

    /// <summary>Records the old positions and captures a visual for each widget being removed.</summary>
    private Dictionary<string, Point>? PrepareWidgetMotion(IEnumerable<string> desiredIds)
    {
        var desired = desiredIds.ToArray();
        if (!SystemParameters.ClientAreaAnimation || handle == IntPtr.Zero || dragging || vertical != bar.IsVertical)
        {
            ClearWidgetMotion();
            return null;
        }
        if (widgetCards.Keys.SequenceEqual(desired, StringComparer.OrdinalIgnoreCase)) return null;

        var remaining = desired.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var positions = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, element) in widgetCards)
        {
            if (element.ActualWidth <= 0 || element.ActualHeight <= 0) continue;
            if (remaining.Contains(id)) positions.Add(id, element.PointToScreen(new Point()));
            else FadeRemovedWidget(element);
        }
        return positions;
    }

    /// <summary>Animates the new layout from each widget's prior on-screen position.</summary>
    private void FinishWidgetLayout(Dictionary<string, Point>? previous)
    {
        var closingGap = WidgetMotionLayer.Children.Count > 0;
        if (closingGap)
        {
            WidgetView.HorizontalAlignment = MotionHorizontalAlignment();
            WidgetView.VerticalAlignment = vertical ? MotionVerticalAlignment() : VerticalAlignment.Stretch;
            AnimateChromeResize();
        }
        if (previous is null)
        {
            RequestPosition();
            return;
        }

        // Keep the current bounds through the exit. Growing or reordering can size immediately.
        if (!closingGap) PositionBar();
        UpdateLayout();
        foreach (var (id, element) in widgetCards)
        {
            if (previous.TryGetValue(id, out var origin))
            {
                var offset = element.PointFromScreen(origin);
                if (Math.Abs(offset.X) > 0.75 || Math.Abs(offset.Y) > 0.75)
                    MoveWidget(element, offset, closingGap: closingGap);
                continue;
            }

            MoveWidget(element, vertical ? new Point(0, 5) : new Point(5, 0), bounce: false);
            FadeIn(element);
        }
    }

    /// <summary>Fades the exiting tile in place while its neighbors close the gap.</summary>
    private void FadeRemovedWidget(FrameworkElement element, bool panelResize = false, double opacity = 1)
    {
        var bounds = element.TransformToVisual(WidgetMotionLayer).TransformBounds(new Rect(element.RenderSize));
        if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.IntersectsWith(new Rect(WidgetMotionLayer.RenderSize)) == false)
            return;

        // Reparent the existing visual into the overlay instead of forcing a bitmap render on the UI thread.
        var ghost = new Viewbox
        {
            Width = bounds.Width, Height = bounds.Height, IsHitTestVisible = false, Stretch = Stretch.Fill
        };
        var elementSize = element.RenderSize;
        Tiles.Children.Remove(element);
        element.RenderTransform = Transform.Identity;
        element.Margin = new Thickness(0);
        element.Width = elementSize.Width;
        element.Height = elementSize.Height;
        ghost.Child = element;
        Canvas.SetLeft(ghost, bounds.Left);
        Canvas.SetTop(ghost, bounds.Top);
        WidgetMotionLayer.Children.Add(ghost);
        // Clear the outgoing text before neighboring readouts enter the same space.
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(opacity, TimeSpan.Zero));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, TimeSpan.FromMilliseconds(panelResize ? 110 : 145),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        if (!panelResize) fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, DepartureEnd));
        fade.Completed += (_, _) =>
        {
            if (!WidgetMotionLayer.Children.Contains(ghost)) return;
            WidgetMotionLayer.Children.Remove(ghost);
            if (panelResize || WidgetMotionLayer.Children.Count > 0) return;
            if (Tiles.Children.Count == 1 && Tiles.Children[0] is TextBlock placeholder)
            {
                placeholder.Opacity = 1;
                FadeIn(placeholder);
            }
            PositionBar();
            ApplyAppearance();
            BarChrome.Clip = null;
        };
        ghost.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Releases exiting visuals and resets the chrome before an unrelated layout change.</summary>
    private void ClearWidgetMotion()
    {
        if (panelResize is not null)
        {
            panelResizeTimer?.Stop();
            panelResize = null;
            WidgetView.BeginAnimation(OpacityProperty, null);
        }
        WidgetMotionLayer.Children.Clear();
        BarChrome.Clip = null;
    }

    /// <summary>Aligns content with the fixed edge of the bar while its native bounds are held.</summary>
    private HorizontalAlignment MotionHorizontalAlignment() =>
        bar.Placement == BarPlacement.RightEdge ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    /// <summary>Keeps anchored and explicitly positioned bars at their top edge during motion.</summary>
    private VerticalAlignment MotionVerticalAlignment() =>
        vertical || bar.Placement == BarPlacement.Floating && bar.Y is not null
            ? VerticalAlignment.Top : VerticalAlignment.Bottom;

    /// <summary>Shrinks the painted frame as widgets leave, before committing the native window size.</summary>
    private void AnimateChromeResize()
    {
        var finalSize = MeasureBar();
        var width = Math.Min(BarChrome.ActualWidth, finalSize.Width);
        var height = Math.Min(BarChrome.ActualHeight, finalSize.Height);
        var left = MotionHorizontalAlignment() == HorizontalAlignment.Right ? BarChrome.ActualWidth - width : 0;
        var top = MotionVerticalAlignment() == VerticalAlignment.Bottom ? BarChrome.ActualHeight - height : 0;
        var from = (BarChrome.Clip as RectangleGeometry)?.Rect ?? new Rect(BarChrome.RenderSize);
        var clip = new RectangleGeometry(from, bar.CornerRadius, bar.CornerRadius);
        BarChrome.Clip = clip;
        clip.BeginAnimation(RectangleGeometry.RectProperty,
            new RectAnimation(from, new Rect(left, top, width, height), DepartureEnd - DepartureLead)
            { BeginTime = DepartureLead, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>Moves a widget across the gap with a small, single overshoot.</summary>
    private static void MoveWidget(FrameworkElement element, Point offset, bool bounce = true, bool closingGap = false)
    {
        var transform = new TranslateTransform();
        element.RenderTransform = transform;
        if (Math.Abs(offset.X) > 0.01)
            transform.BeginAnimation(TranslateTransform.XProperty, Slide(offset.X, bounce, closingGap));
        if (Math.Abs(offset.Y) > 0.01)
            transform.BeginAnimation(TranslateTransform.YProperty, Slide(offset.Y, bounce, closingGap));
    }

    /// <summary>Builds a short ease-out with a restrained overshoot when repositioning an existing tile.</summary>
    private static DoubleAnimationUsingKeyFrames Slide(double offset, bool bounce, bool closingGap)
    {
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(offset, TimeSpan.Zero));
        var delay = closingGap ? DepartureLead : TimeSpan.Zero;
        if (closingGap) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(offset, delay));
        if (bounce)
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(-Math.Sign(offset) * Math.Min(2, Math.Abs(offset) * 0.05),
                delay + TimeSpan.FromMilliseconds(195), new CubicEase { EasingMode = EasingMode.EaseOut }));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0, delay + TimeSpan.FromMilliseconds(bounce ? 270 : 200),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        return animation;
    }

    /// <summary>Reveals new content while preserving its final opacity.</summary>
    private static void FadeIn(UIElement element) =>
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
}
