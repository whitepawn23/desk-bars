// deskbars:include NetworkRateSampler.cs
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DeskBars.Widgets;
using DesktopBars.WidgetSdk;

/// <summary>Measures incoming traffic on active network adapters and keeps a history of the latest 30 samples.</summary>
public sealed class DownloadWidget : IDeskBarsWidget
{
    private const int HistoryLength = 30;
    private readonly NetworkRateSampler sampler = new();
    private readonly Queue<double> history = new();

    /// <inheritdoc/>
    public string Id => "download";
    /// <inheritdoc/>
    public string Name => "Download";
    /// <inheritdoc/>
    public string Category => "Network";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Shows current download speed and its recent history.";
    /// <inheritdoc/>
    public string Tooltip => "Current download rate.";
    /// <inheritdoc/>
    public string Accent => "#8ECDE8";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 156,
        CompactHeaderWidth: 68, CompactBodyWidth: 82)
    {
        DetailHeaderWidth = 112,
        DetailReadout = new(20, ShowTrend: true),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight
    });

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rate = sampler.Read().Download;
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
