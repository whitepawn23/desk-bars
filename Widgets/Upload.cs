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
    public string Name => "Subida";
    /// <inheritdoc/>
    public string Category => "Network";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Muestra la velocidad actual de subida y su historial reciente.";
    /// <inheritdoc/>
    public string Tooltip => "Velocidad actual de subida.";
    /// <inheritdoc/>
    public string Accent => "#FA8180";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 156,
        CompactHeaderWidth: 62, CompactBodyWidth: 102)
    {
        DetailHeaderWidth = 104,
        DetailReadout = new(20, ShowTrend: true),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight
    });

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rate = (await sampler.ReadAsync(cancellationToken).ConfigureAwait(false)).Upload;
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
