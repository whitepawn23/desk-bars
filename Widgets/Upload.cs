// deskbars:include NetworkRateSampler.cs
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DeskBars.Widgets;
using DesktopBars.WidgetSdk;

/// <summary>Measures outgoing traffic on active network adapters and keeps a history of the latest 30 samples.</summary>
public sealed class UploadWidget : IDeskBarsWidget
{
    private const int HistoryLength = 30;
    private readonly NetworkRateSampler sampler = new();
    private readonly Queue<double> history = new();

    /// <inheritdoc/>
    public string Id => "upload";
    /// <inheritdoc/>
    public string Name => "Upload";
    /// <inheritdoc/>
    public string Category => "Network";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Shows current upload speed and its recent history.";
    /// <inheritdoc/>
    public string Tooltip => "Current upload rate.";
    /// <inheritdoc/>
    public string Accent => "#FA8180";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 156,
        CompactHeaderWidth: 62, CompactBodyWidth: 80)
    {
        DetailHeaderWidth = 104,
        DetailReadout = new(20, ShowTrend: true),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight
    });

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rate = sampler.Read().Upload;
        if (rate is double sample)
        {
            if (history.Count == HistoryLength) history.Dequeue();
            history.Enqueue(sample);
        }

        var samples = history.ToArray();
        var detail = NetworkRateSampler.DescribeDirection(Name, rate, samples);
        return ValueTask.FromResult(new WidgetReading(NetworkRateSampler.FormatDirectionalRate(rate), Detail: detail)
        {
            Trends = [new WidgetTrend(Name, Accent, samples)]
        });
    }
}
