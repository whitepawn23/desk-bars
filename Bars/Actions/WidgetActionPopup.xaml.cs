using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Runs a widget's click action and displays its progress and results near the trigger.</summary>
public partial class WidgetActionPopup : Popup
{
    private readonly WidgetAction action;
    private CancellationTokenSource? active;

    /// <summary>Creates the action panel using the presentation declared by the widget.</summary>
    internal WidgetActionPopup(string name, WidgetAction action)
    {
        this.action = action;
        InitializeComponent();
        Heading.Text = name;
        Gauge.Visibility = action.Gauge is null ? Visibility.Collapsed : Visibility.Visible;
        Units.Text = action.Gauge?.Unit;
        CustomPopupPlacementCallback = PlaceAboveOrBelow;
        Opened += (_, _) => Dispatcher.BeginInvoke(UpdatePointer, DispatcherPriority.Loaded);
        Closed += (_, _) => active?.Cancel();
    }

    /// <summary>Anchors the action panel and starts its first run.</summary>
    internal void OpenAndStart(UIElement target)
    {
        PlacementTarget = target;
        Start();
    }

    /// <summary>Centers the panel over its trigger and offers a below-trigger fallback.</summary>
    private static CustomPopupPlacement[] PlaceAboveOrBelow(Size popup, Size target, Point offset)
    {
        const double gap = 4;
        var x = (target.Width - popup.Width) / 2 + offset.X;
        return
        [
            new(new Point(x, offset.Y - popup.Height - gap), PopupPrimaryAxis.Horizontal),
            new(new Point(x, offset.Y + target.Height + gap), PopupPrimaryAxis.Horizontal)
        ];
    }

    /// <summary>Queues pointer alignment after the panel finishes measuring.</summary>
    private void OnPopoverSizeChanged(object sender, SizeChangedEventArgs e) =>
        Dispatcher.BeginInvoke(UpdatePointer, DispatcherPriority.Loaded);

    /// <summary>Aligns the visible pointer with the trigger, including when the panel shifts at a screen edge.</summary>
    private void UpdatePointer()
    {
        if (!IsOpen || Popover.ActualWidth < 26 || PlacementTarget is not UIElement target ||
            PresentationSource.FromVisual(Popover) is null || PresentationSource.FromVisual(target) is null)
            return;

        var targetCenter = target.PointToScreen(new Point(target.RenderSize.Width / 2, target.RenderSize.Height / 2));
        var relative = Popover.PointFromScreen(targetCenter);
        var pointsDown = relative.Y > Popover.ActualHeight / 2;
        TopPointer.Visibility = pointsDown ? Visibility.Hidden : Visibility.Visible;
        BottomPointer.Visibility = pointsDown ? Visibility.Visible : Visibility.Hidden;
        Canvas.SetLeft(pointsDown ? BottomPointer : TopPointer, Math.Clamp(relative.X - 8, 10, Popover.ActualWidth - 26));
    }

    /// <summary>Cancels the running action or starts another run when idle.</summary>
    private void OnAction(object sender, RoutedEventArgs e)
    {
        if (active is { } test)
        {
            test.Cancel();
            return;
        }
        Start();
    }

    /// <summary>Runs a single action, publishing progress until completion, cancellation, or dismissal.</summary>
    private async void Start()
    {
        if (active is not null) return;
        using var test = new CancellationTokenSource();
        active = test;
        var pending = action.MetricLabels.Select(label => new WidgetActionMetric(label, "—")).ToArray();
        ShowMetrics(pending);
        Action.Content = "Cancelar";
        Update(new("En curso…"));
        IsOpen = true;

        var progress = new Progress<WidgetActionProgress>(reading =>
        {
            if (active != test || !IsOpen || test.IsCancellationRequested) return;
            Update(reading);
            if (reading.Metric is not { } metric) return;

            var index = Array.FindIndex(pending, slot => string.Equals(slot.Label, metric.Label, StringComparison.Ordinal));
            if (index < 0) return;
            pending[index] = metric;
            Results.Items.Refresh();
        });

        try
        {
            var result = await action.RunAsync(progress, test.Token);
            if (!IsOpen || test.IsCancellationRequested) return;
            Update(new(result.Status, result.Value));
            ShowMetrics(result.Metrics);
        }
        catch (OperationCanceledException)
        {
            Status.Text = test.IsCancellationRequested ? "Acción cancelada" : "Se agotó el tiempo de espera de la acción.";
        }
        catch (InvalidOperationException error)
        {
            Status.Text = error.Message;
        }
        catch (Exception)
        {
            Status.Text = "El widget no pudo completar la acción.";
        }
        finally
        {
            active = null;
            Action.Content = action.RetryLabel;
        }
    }

    /// <summary>Displays the action's metric slots and hides the row when no metrics are declared.</summary>
    private void ShowMetrics(IReadOnlyList<WidgetActionMetric> metrics)
    {
        Results.ItemsSource = metrics;
        Results.Visibility = metrics.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Updates the action status and, when present, the numeric gauge.</summary>
    private void Update(WidgetActionProgress reading)
    {
        Status.Text = reading.Status;
        if (action.Gauge is not { } gauge) return;
        var hasValue = reading.Value is double number && double.IsFinite(number);
        var value = hasValue ? reading.Value!.Value : 0;
        Rate.Text = hasValue ? Format(value) : "—";
        Dial.AnimateTo(value, gauge.ScaleMaximum);
    }

    /// <summary>Formats a gauge value with at most one decimal place.</summary>
    private static string Format(double rate) => rate.ToString("0.#", CultureInfo.InvariantCulture);
}
