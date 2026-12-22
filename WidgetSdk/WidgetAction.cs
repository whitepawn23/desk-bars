namespace DesktopBars.WidgetSdk;

/// <summary>An optional action that DeskBars opens when the widget is clicked.</summary>
/// <param name="RunAsync">The operation to run with progress and cancellation.</param>
/// <param name="Gauge">An optional numeric progress display.</param>
/// <param name="RetryLabel">The label used to run the action again.</param>
public sealed record WidgetAction(
    Func<IProgress<WidgetActionProgress>, CancellationToken, Task<WidgetActionResult>> RunAsync,
    WidgetGauge? Gauge = null, string RetryLabel = "Volver a ejecutar")
{
    /// <summary>An optional operation that receives validated settings when the user activates the widget.</summary>
    /// <remarks>Prefer this delegate for actions that report data requests. The context refers to the assigned tile, and the progress reporter belongs to the action popup.</remarks>
    public Func<WidgetContext, IProgress<WidgetActionProgress>, CancellationToken, Task<WidgetActionResult>>? RunWithContextAsync { get; init; }

    /// <summary>Result labels to display in order while their measurements are pending.</summary>
    public IReadOnlyList<string> MetricLabels { get; init; } = [];
}

/// <summary>A numeric gauge displayed in an action panel.</summary>
/// <param name="Unit">The unit accompanying the displayed value.</param>
/// <param name="ScaleMaximum">The value at the end of the scale.</param>
public sealed record WidgetGauge(string Unit, double ScaleMaximum = 1000);

/// <summary>A progress update from a running action.</summary>
/// <param name="Status">The current stage or status text.</param>
/// <param name="Value">An optional gauge value.</param>
public readonly record struct WidgetActionProgress(string Status, double? Value = null)
{
    /// <summary>A completed measurement to show in the matching result slot before the action finishes.</summary>
    public WidgetActionMetric? Metric { get; init; }
}

/// <summary>The final status and measurements of an action.</summary>
/// <param name="Status">The completion message.</param>
/// <param name="Metrics">The measurements displayed in the action panel.</param>
/// <param name="Value">An optional final gauge value.</param>
public sealed record WidgetActionResult(string Status, IReadOnlyList<WidgetActionMetric> Metrics, double? Value = null);

/// <summary>A labeled result in an action panel.</summary>
/// <param name="Label">The name of the measurement.</param>
/// <param name="Value">The display value, including any units.</param>
/// <param name="Tooltip">Optional plain text describing the measurement.</param>
public sealed record WidgetActionMetric(string Label, string Value, string? Tooltip = null);
