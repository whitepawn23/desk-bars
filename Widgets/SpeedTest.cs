using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Runs an on-demand HTTP speed and latency test against Cloudflare.</summary>
/// <remarks>Only one test per widget instance can run at a time.</remarks>
public sealed class SpeedTestWidget : IDeskBarsWidget
{
    private const int MiB = 1024 * 1024;
    private const int MaxBytes = 10_000_000;
    private const int DefaultTimeoutSeconds = 35;
    private const string DownloadLabel = "Descarga";
    private const string UploadLabel = "Subida";
    private const string PingLabel = "Ping";
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("https://speed.cloudflare.com/") };
    private readonly SemaphoreSlim test = new(1, 1);
    private CompletedTest? lastTest;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "speed-test";
    /// <inheritdoc/>
    public string Name => "Prueba de velocidad";
    /// <inheritdoc/>
    public string Category => "Network";
    /// <inheritdoc/>
    public string Description => "Mide la velocidad de descarga, la velocidad de subida y la latencia de tu conexión a internet.";
    /// <inheritdoc/>
    public string Tooltip => Volatile.Read(ref lastTest) is { } completed
        ? $"Última prueba de Cloudflare: {completed.Time.ToString("g", System.Globalization.CultureInfo.GetCultureInfo("es-CO"))}\n" +
            string.Join("\n", completed.Metrics.Select(metric => $"{metric.Label}: {metric.Value}"))
        : "Haz clic para medir la descarga, la subida y la latencia.\nAún no se ha completado ninguna prueba en esta sesión.";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("timeoutSeconds", "Tiempo máximo de la prueba", "35", Required: true)
        {
            Kind = WidgetSettingKind.Range, Minimum = 15, Maximum = 90, Step = 5, Unit = "seconds"
        }
    ];
    /// <inheritdoc/>
    public WidgetAction ClickAction => new(RunTestAsync, new WidgetGauge("Mbps"), "Repetir prueba")
    {
        MetricLabels = [DownloadLabel, UploadLabel, PingLabel],
        RunWithContextAsync = (context, progress, token) =>
            RunTestAsync(progress, token, context.Parameter("timeoutSeconds", (decimal)DefaultTimeoutSeconds), context)
    };
    /// <inheritdoc/>
    public string Accent => "#65C9F1";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => new(
        new WidgetPanelLayout(null,
            new(118, WidgetAnchor.Center, WidgetVisuals.SpeedTestTrigger), null, []),
        new WidgetPanelLayout(null,
            new(140, WidgetAnchor.Center, WidgetVisuals.SpeedTestTrigger), null, []));

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new WidgetReading("Lista", Detail: "Medir la velocidad de la conexión a internet"));

    /// <summary>Runs the configured test stages with the default time limit.</summary>
    /// <param name="progress">Receives stage changes and throughput samples.</param>
    /// <param name="cancellationToken">Cancels the test and its HTTP requests.</param>
    /// <returns>The measured download, upload, and HTTP round-trip times.</returns>
    public Task<WidgetActionResult> RunTestAsync(IProgress<WidgetActionProgress> progress, CancellationToken cancellationToken) =>
        RunTestAsync(progress, cancellationToken, DefaultTimeoutSeconds);

    /// <summary>Runs the latency, download, and upload stages under the configured cancellation deadline.</summary>
    private async Task<WidgetActionResult> RunTestAsync(IProgress<WidgetActionProgress> progress,
        CancellationToken cancellationToken, decimal timeoutSeconds, WidgetContext context = default)
    {
        if (!await test.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("Ya hay una prueba de velocidad en curso.");

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds((double)timeoutSeconds));
            var token = timeout.Token;
            using var request = context.BeginDataRequest();
            progress.Report(new("Midiendo latencia…"));
            await MeasureLatencyAsync(token).ConfigureAwait(false);
            var latency = new double[5];
            for (var index = 0; index < latency.Length; index++)
                latency[index] = await MeasureLatencyAsync(token).ConfigureAwait(false);
            Array.Sort(latency);
            var pingMetric = new WidgetActionMetric(PingLabel,
                FormattableString.Invariant($"{latency[latency.Length / 2]:0} ms"), "Tiempo de ida y vuelta HTTP");
            progress.Report(new("Midiendo latencia…") { Metric = pingMetric });

            var download = await MeasureRateAsync(download: true, progress, token).ConfigureAwait(false);
            var downloadMetric = new WidgetActionMetric(DownloadLabel, FormattableString.Invariant($"{download:0.#} Mbps"));
            progress.Report(new("Midiendo descarga…", download) { Metric = downloadMetric });

            var upload = await MeasureRateAsync(download: false, progress, token).ConfigureAwait(false);
            var uploadMetric = new WidgetActionMetric(UploadLabel, FormattableString.Invariant($"{upload:0.#} Mbps"));
            IReadOnlyList<WidgetActionMetric> metrics = [downloadMetric, uploadMetric, pingMetric];
            token.ThrowIfCancellationRequested();
            Volatile.Write(ref lastTest, new CompletedTest(DateTimeOffset.Now, metrics));
            return new("Prueba completada", metrics, download);
        }
        finally
        {
            test.Release();
        }
    }

    /// <summary>Measures the HTTP round trip to the Cloudflare endpoint.</summary>
    private static async Task<double> MeasureLatencyAsync(CancellationToken token)
    {
        using var request = CreateRequest(HttpMethod.Get, "__down?bytes=0");
        var start = Stopwatch.GetTimestamp();
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>Runs adaptive transfers to estimate throughput in one direction.</summary>
    private static async Task<double> MeasureRateAsync(bool download, IProgress<WidgetActionProgress> progress, CancellationToken token)
    {
        var status = download ? "Midiendo descarga…" : "Midiendo subida…";
        progress.Report(new(status));
        var bytes = MiB / 4;
        var rate = 0d;
        for (var round = 0; round < 3; round++)
        {
            rate = download
                ? await DownloadAsync(bytes, status, progress, token).ConfigureAwait(false)
                : await UploadAsync(bytes, token).ConfigureAwait(false);

            progress.Report(new(status, rate));
            // Size the next request for roughly half a second at the observed rate, within the byte limits.
            bytes = (int)Math.Clamp(rate * 1_000_000 / 8 * 0.55, MiB / 4, MaxBytes);
        }
        return rate;
    }

    /// <summary>Measures received bytes and reports throughput while the download is active.</summary>
    private static async Task<double> DownloadAsync(int bytes, string status, IProgress<WidgetActionProgress> progress, CancellationToken token)
    {
        using var request = CreateRequest(HttpMethod.Get, $"__down?bytes={bytes}");
        var start = Stopwatch.GetTimestamp();
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var buffer = new byte[64 * 1024];
        var received = 0;
        var lastUpdate = start;
        int count;
        while ((count = await body.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            received += count;
            if (received > bytes) throw new IOException("El tamaño de la descarga es distinto del esperado.");
            var now = Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(lastUpdate, now).TotalMilliseconds < 180) continue;
            progress.Report(new(status, ToRate(received, start)));
            lastUpdate = now;
        }
        if (received != bytes) throw new IOException("La descarga terminó antes de lo esperado.");
        return ToRate(received, start);
    }

    /// <summary>Measures the request time for a known payload sent to the test endpoint.</summary>
    private static async Task<double> UploadAsync(int bytes, CancellationToken token)
    {
        using var request = CreateRequest(HttpMethod.Post, $"__up?bytes={bytes}");
        request.Content = new ByteArrayContent(new byte[bytes]);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        var start = Stopwatch.GetTimestamp();
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return ToRate(bytes, start);
    }

    /// <summary>Builds a speed test request that instructs caches to avoid reusing the response.</summary>
    private static HttpRequestMessage CreateRequest(HttpMethod method, string path) => new(method, path)
    {
        Headers = { CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true } }
    };

    /// <summary>Converts transferred bytes and elapsed time to megabits per second.</summary>
    private static double ToRate(int bytes, long start) =>
        bytes * 8d / 1_000_000 / Math.Max(0.001, Stopwatch.GetElapsedTime(start).TotalSeconds);

    private sealed record CompletedTest(DateTimeOffset Time, IReadOnlyList<WidgetActionMetric> Metrics);
}
