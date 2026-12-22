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
    public string Name => "Descarga";
    /// <inheritdoc/>
    public string Category => "Network";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Muestra la velocidad actual de descarga y su historial reciente.";
    /// <inheritdoc/>
    public string Tooltip => "Velocidad actual de descarga.";
    /// <inheritdoc/>
    public string Accent => "#8ECDE8";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 156,
        CompactHeaderWidth: 68, CompactBodyWidth: 102)
    {
        DetailHeaderWidth = 112,
        DetailReadout = new(20, ShowTrend: true),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight
    });

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rate = (await sampler.ReadAsync(cancellationToken).ConfigureAwait(false)).Download;
        if (rate is double sample)
        {
            if (history.Count == HistoryLength) history.Dequeue();
            history.Enqueue(sample);
        }

        var samples = history.ToArray();
        var detail = NetworkRateSampler.DescribeDirection(Name, rate, samples);
        return new WidgetReading(NetworkRateSampler.FormatDirectionalRate(rate), Detail: detail)
        {
            Trends = [new WidgetTrend(Name, Accent, samples)]
        };
    }
}
