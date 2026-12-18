using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Reads reported delays and closures from SIMUR and planned works from Bogotá's PMT map.</summary>
/// <remarks>The requests run independently so the reading can distinguish an unavailable source from an empty result.</remarks>
public sealed class BogotaTrafficWidget : IDeskBarsWidget
{
    // WGS84 envelope for the Bogotá urban area: west, south, east, north.
    private const string Bounds = "-74.24,4.44,-73.99,4.84";
    private const string Area = "&geometry=" + Bounds +
        "&geometryType=esriGeometryEnvelope&inSR=4326&spatialRel=esriSpatialRelIntersects";
    private const string Services = "https://sig.simur.gov.co/arcgis/rest/services/";
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
    private static readonly TimeSpan BogotaOffset = TimeSpan.FromHours(-5);
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };

    /// <inheritdoc/>
    public string Id => "bogota-traffic";
    /// <inheritdoc/>
    public string Name => "Bogotá Traffic";
    /// <inheritdoc/>
    public string Category => "Mobility";
    /// <inheritdoc/>
    public string Description => "Shows recent traffic delays and closure reports plus scheduled work closures and detours in Bogotá.";
    /// <inheritdoc/>
    public string Tooltip => "Reported delays, closures, and work detours from Bogotá's SIMUR.";
    /// <inheritdoc/>
    public string Accent => "#F2B87A";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 174,
        CompactHeaderWidth: 78, CompactBodyWidth: 72)
    {
        DetailHeaderWidth = 112,
        DetailFooterWidth = 174,
        FooterColor = "#9AA6B8",
        DetailFooterContent = context => WidgetVisuals.CardFooter(context),
        DetailBodyAnchor = WidgetAnchor.MiddleLeft,
        DetailReadout = new(22),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight
    }) with
    {
        TooltipLayout = new WidgetTooltipLayout(320,
            new(320, WidgetAnchor.TopLeft, context => WidgetVisuals.TooltipBody(context)),
            new(320, WidgetAnchor.BottomLeft, WidgetVisuals.TooltipFooter), [])
    };
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(300, 60, 3600)
    {
        Options =
        [
            new("60", "1 minute"), new("120", "2 minutes"), new("300", "5 minutes"),
            new("600", "10 minutes"), new("900", "15 minutes"), new("1800", "30 minutes"), new("3600", "1 hour")
        ]
    };

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var now = context.LocalTime;
        var bogotaNow = now.ToOffset(BogotaOffset);
        var year = bogotaNow.Year.ToString(Format);
        var collectedRecently = $"ReceptionTime >= {Timestamp(now.AddMinutes(-20))} AND ReceptionTime <= {Timestamp(now.AddMinutes(2))}";
        var dayStart = new DateTimeOffset(bogotaNow.Date, BogotaOffset);
        var jams = QueryAsync($"Hosted/V3_Waze_Jams_{year}/FeatureServer/0",
            $"{collectedRecently} AND PubTime >= {Timestamp(now.AddMinutes(-30))} AND Level BETWEEN 2 AND 4 AND Delay > 0",
            "Street,Delay,PubTime", "Delay DESC,ReceptionTime DESC", 30, cancellationToken);
        var alerts = QueryAsync($"Hosted/V3_Waze_Alerts_{year}/FeatureServer/0",
            $"{collectedRecently} AND PubTime >= {Timestamp(now.AddMinutes(-90))} AND Type = 'ROAD_CLOSED'",
            "Street,PubTime", "PubTime DESC", 20, cancellationToken);
        var closures = QueryAsync("PMT/Publicacion_Vigentes_Provisional/MapServer/2",
            $"{OverlapsDay("FINI", "FFIN", dayStart)} AND ESTADO_VIA = 'Cerrado'",
            "DINI,DFIN,LOCA,TAFE,HCIE", "LAST_EDITED_DATE DESC,OBJECTID DESC", 6, cancellationToken);
        var detours = QueryAsync("PMT/Desvios_Por_Obra/MapServer/0",
            OverlapsDay("FECHA_INICIO", "FECHA_FIN", dayStart),
            "ID,DESVIO,FECHA_FIN", "FECHA_INICIO DESC,OBJECTID DESC", 3, cancellationToken);

        await Task.WhenAll(jams, alerts, closures, detours).ConfigureAwait(false);

        var jamRows = await jams.ConfigureAwait(false);
        var alertRows = await alerts.ConfigureAwait(false);
        var closureRows = await closures.ConfigureAwait(false);
        var detourRows = await detours.ConfigureAwait(false);

        var slowRoads = jamRows?
            .Select(row => (Street: Text(row, "Street"), Delay: Number(row, "Delay"), Reported: Time(row, "PubTime")))
            .Where(row => row.Street.Length > 0 && row.Delay > 0)
            .DistinctBy(row => row.Street, StringComparer.OrdinalIgnoreCase)
            .Take(3).ToArray() ?? [];
        var closedRoads = alertRows?
            .Select(row => (Street: Text(row, "Street"), Reported: Time(row, "PubTime")))
            .Where(row => row.Street.Length > 0)
            .DistinctBy(row => row.Street, StringComparer.OrdinalIgnoreCase)
            .Take(3).Select(row => $"{row.Street} · {row.Reported}") ?? [];
        var workClosures = closureRows?
            .Select(row => (From: Text(row, "DINI"), To: Text(row, "DFIN"), District: Text(row, "LOCA"),
                Type: Text(row, "TAFE"), Hours: Text(row, "HCIE")))
            .Where(row => row.From.Length > 0)
            .Distinct().Take(2).Select(row => row.From + (row.To.Length > 0 ? $" → {row.To}" : "") +
                "\n" + string.Join(" · ", new[] { row.District, row.Type, row.Hours }.Where(part => part.Length > 0))) ?? [];
        var workDetours = detourRows?
            .Select(row => $"Map ID {Text(row, "ID")} · {Text(row, "DESVIO")} · through {Time(row, "FECHA_FIN", "dd MMM yyyy")}") ?? [];

        var details = new List<string> { $"Checked {bogotaNow.ToString("HH:mm", Format)} Bogotá time" };
        AddSection(details, "Reported delays", jamRows, slowRoads.Select(row => $"{row.Street} · {Delay(row.Delay)} · {row.Reported}"));
        AddSection(details, "Reported closures", alertRows, closedRoads);
        AddSection(details, "Planned work closures today", closureRows, workClosures);
        AddSection(details, "Planned work detours today", detourRows, workDetours);
        return new(slowRoads.Length > 0 ? Delay(slowRoads[0].Delay) : "—", Detail: string.Join("\n", details))
        {
            TooltipFooter = "Source: Waze reports via SIMUR · Bogotá's official PMT map",
            CardFooter = $"Updated {bogotaNow.ToString("HH:mm", Format)} · Bogotá time"
        };
    }

    /// <summary>Returns the layer's records or null when the source is unavailable.</summary>
    private static async Task<JsonElement[]?> QueryAsync(string layer, string where, string fields, string order, int limit,
        CancellationToken token)
    {
        var url = $"{Services}{layer}/query?f=json&where={Uri.EscapeDataString(where)}&outFields={fields}" +
            $"&orderByFields={Uri.EscapeDataString(order)}&resultRecordCount={limit}&returnGeometry=false{Area}";
        try
        {
            var response = await Client.GetStringAsync(url, token).ConfigureAwait(false);
            using var json = JsonDocument.Parse(response);
            if (!json.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
                return null;
            return features.EnumerateArray()
                .Select(feature => feature.GetProperty("attributes").Clone()).ToArray();
        }
        catch (Exception error) when (!token.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Adds a report section and distinguishes an empty response from an unavailable source.</summary>
    private static void AddSection(List<string> details, string heading, JsonElement[]? response, IEnumerable<string> lines)
    {
        details.Add("\n" + heading);
        var items = lines.ToArray();
        if (items.Length == 0)
            details.Add(response is null ? "Source unavailable" : "No matching records");
        else
            details.AddRange(items);
    }

    /// <summary>Formats an ArcGIS query timestamp in UTC.</summary>
    private static string Timestamp(DateTimeOffset time) =>
        $"TIMESTAMP '{time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", Format)}'";

    /// <summary>Builds the query predicate for a planned event that overlaps the selected Bogotá day.</summary>
    private static string OverlapsDay(string start, string end, DateTimeOffset day) =>
        $"{start} < {Timestamp(day.AddDays(1))} AND {end} >= {Timestamp(day)}";

    /// <summary>Returns one trimmed line of text from a provider field.</summary>
    private static string Text(JsonElement row, string field) =>
        row.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim().ReplaceLineEndings(" ") ?? "" : "";

    /// <summary>Reads an integer field, using zero for missing or malformed values.</summary>
    private static long Number(JsonElement row, string field) =>
        row.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number : 0;

    /// <summary>Formats a valid provider timestamp using Bogotá time.</summary>
    private static string Time(JsonElement row, string field, string pattern = "HH:mm")
    {
        var millis = Number(row, field);
        return millis is > 0 and <= 253402300799999
            ? DateTimeOffset.FromUnixTimeMilliseconds(millis).ToOffset(BogotaOffset).ToString(pattern, Format)
            : "—";
    }

    /// <summary>Formats reported delay seconds as rounded-up minutes.</summary>
    private static string Delay(long seconds) => "+" + Math.Ceiling(seconds / 60d).ToString("0", Format) + " min";
}
