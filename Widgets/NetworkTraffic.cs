// deskbars:include NetworkRateSampler.cs
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeskBars.Widgets;
using DesktopBars.WidgetSdk;

/// <summary>Measures combined throughput on active network adapters and retains separate download and upload series.</summary>
public sealed class NetworkTrafficWidget : IDeskBarsWidget
{
    private const int HistoryLength = 30;
    private readonly NetworkRateSampler sampler = new();
    private readonly Queue<(double Download, double Upload)> history = new();

    /// <inheritdoc/>
    public string Id => "network-traffic";
    /// <inheritdoc/>
    public string Name => "Network Traffic";
    /// <inheritdoc/>
    public string Category => "Network";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Shows combined network traffic with separate download and upload history.";
    /// <inheritdoc/>
    public string Tooltip => "Current network traffic.";
    /// <inheritdoc/>
    public string Accent => "#65C9F1";
    /// <inheritdoc/>
    public bool ShowTrend => true;

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (download, upload) = sampler.Read();
        var available = download.HasValue && upload.HasValue;
        if (available)
        {
            if (history.Count == HistoryLength) history.Dequeue();
            history.Enqueue((download.GetValueOrDefault(), upload.GetValueOrDefault()));
        }

        var downloads = history.Select(sample => sample.Download).ToArray();
        var uploads = history.Select(sample => sample.Upload).ToArray();
        var combined = Rate(download + upload);
        var detail = $"Total traffic: {combined}\nDownload: {Rate(download)}\nUpload: {Rate(upload)}";
        if (downloads.Length > 0)
            detail += $"\nPeak download (last {downloads.Length}): {Rate(downloads.Max())}" +
                $"\nPeak upload (last {uploads.Length}): {Rate(uploads.Max())}";

        return ValueTask.FromResult(new WidgetReading(combined, Detail: detail)
        {
            Trends =
            [
                new WidgetTrend("Download", Accent, downloads),
                new WidgetTrend("Upload", "#FA8180", uploads)
            ]
        });
    }

    /// <summary>Formats bytes per second using the most readable binary throughput unit.</summary>
    private static string Rate(double? bytes) => bytes switch
    {
        >= 1048576 => (bytes.Value / 1048576).ToString("0.##", CultureInfo.InvariantCulture) + " MiB/s",
        >= 1024 => (bytes.Value / 1024).ToString("0.##", CultureInfo.InvariantCulture) + " KiB/s",
        double value => value.ToString("0", CultureInfo.InvariantCulture) + " B/s",
        _ => "—"
    };
}
