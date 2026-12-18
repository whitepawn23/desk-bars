using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DesktopBars;

/// <summary>Scrolls a single line within its assigned width without changing the surrounding layout.</summary>
internal sealed class ScrollingValue : Decorator
{
    private static readonly TimeSpan ReadingPause = TimeSpan.FromSeconds(1.5);
    private readonly TextBlock text;
    private readonly TranslateTransform offset = new();
    private double animatedOverflow;
    private AnimationClock? clock;
    private bool hoverPaused;

    /// <summary>Wraps the readout in a clipped viewport and stops animation when it leaves the window.</summary>
    internal ScrollingValue(TextBlock text)
    {
        this.text = text;
        text.RenderTransform = offset;
        Child = text;
        ClipToBounds = true;
        Loaded += (_, _) => InvalidateArrange();
        Unloaded += (_, _) => SetOverflow(0);
    }

    /// <summary>Restarts positioning for a new value while leaving a repeated reading undisturbed.</summary>
    internal void Update(string value)
    {
        if (text.Text == value) return;
        SetOverflow(0);
        text.Text = value;
        InvalidateMeasure();
    }

    /// <summary>Freezes the current headline position while the pointer is over the widget.</summary>
    internal void SetHoverPaused(bool paused)
    {
        if (hoverPaused == paused) return;
        hoverPaused = paused;
        if (clock is not { } current) return;

        if (paused) current.Controller!.Pause();
        else if (current.CurrentState == ClockState.Filling) StartPass(TimeSpan.Zero);
        else current.Controller!.Resume();
    }

    /// <summary>Measures the untrimmed line but reserves no more than the assigned viewport width.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        text.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        return new Size(Math.Min(text.DesiredSize.Width, availableSize.Width), text.DesiredSize.Height);
    }

    /// <summary>Arranges the full line for scrolling or fits it into the viewport when animations are disabled.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var overflow = IsLoaded && SystemParameters.ClientAreaAnimation && finalSize.Width > 0
            ? Math.Max(0, text.DesiredSize.Width - finalSize.Width) : 0;
        if (overflow < 1) overflow = 0;
        text.Arrange(new Rect(0, 0, finalSize.Width + overflow, finalSize.Height));
        SetOverflow(overflow);
        return finalSize;
    }

    /// <summary>Scrolls at a steady reading pace with a pause before moving and before repeating.</summary>
    private void SetOverflow(double overflow)
    {
        if (animatedOverflow == overflow) return;
        animatedOverflow = overflow;
        if (overflow > 0) StartPass(ReadingPause);
        else ClearClock();
    }

    /// <summary>Runs a finite pass and holds the final words in place before the next pass.</summary>
    private void StartPass(TimeSpan initialPause)
    {
        ClearClock();
        // Moving by just the overflow keeps the last letters in view before the next pass.
        var end = initialPause + TimeSpan.FromSeconds(animatedOverflow / 34);
        var animation = new DoubleAnimationUsingKeyFrames { Duration = end + ReadingPause };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, initialPause));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(-animatedOverflow, end));
        clock = (AnimationClock)animation.CreateClock(true);
        clock.Completed += OnPassCompleted;
        offset.ApplyAnimationClock(TranslateTransform.XProperty, clock);
        if (hoverPaused) clock.Controller!.Pause();
    }

    /// <summary>Begins the next pass if the current line is still visible and the pointer is away.</summary>
    private void OnPassCompleted(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, clock) && IsLoaded && !hoverPaused && SystemParameters.ClientAreaAnimation)
            StartPass(TimeSpan.Zero);
    }

    /// <summary>Discards the active pass and restores the beginning of the line.</summary>
    private void ClearClock()
    {
        if (clock is null) return;
        clock.Completed -= OnPassCompleted;
        clock.Controller!.Remove();
        offset.ApplyAnimationClock(TranslateTransform.XProperty, null);
        clock = null;
    }
}
