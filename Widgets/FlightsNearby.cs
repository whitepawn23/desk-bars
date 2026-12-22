using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Counts live ADS-B aircraft near a selected airport and summarizes the closest aircraft.</summary>
public sealed class FlightsNearbyWidget : IDeskBarsWidget
{
    private static readonly HttpClient Client = CreateClient();
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
    private static readonly Airport[] Airports =
    [
        new("SKBO", "Bogotá · El Dorado (BOG)", 4.7016, -74.1469),
        new("SKRG", "Medellín · José María Córdova (MDE)", 6.1645, -75.4231),
        new("SKCL", "Cali · Alfonso Bonilla Aragón (CLO)", 3.5432, -76.3816),
        new("SKBQ", "Barranquilla · Ernesto Cortissoz (BAQ)", 10.8896, -74.7808),
        new("SKCG", "Cartagena · Rafael Núñez (CTG)", 10.4424, -75.5130),
        new("KATL", "Atlanta · Hartsfield–Jackson (ATL)", 33.6407, -84.4277),
        new("KJFK", "New York · John F. Kennedy (JFK)", 40.6413, -73.7781),
        new("EGLL", "London · Heathrow (LHR)", 51.4700, -0.4543),
        new("LFPG", "Paris · Charles de Gaulle (CDG)", 49.0097, 2.5479),
        new("RJTT", "Tokyo · Haneda (HND)", 35.5494, 139.7798)
    ];
    private static readonly IReadOnlyDictionary<string, Airport> AirportByCode = Airports.ToDictionary(airport => airport.Code, StringComparer.OrdinalIgnoreCase);
    private static readonly int[] Radii = [10, 25, 50, 100];
    private string? lastQuery;
    private WidgetReading? lastReading;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "flights-nearby";
    /// <inheritdoc/>
    public string Name => "Vuelos cercanos";
    /// <inheritdoc/>
    public string Category => "Mobility";
    /// <inheritdoc/>
    public string Description => "Cuenta las aeronaves detectadas en tiempo real cerca del aeropuerto seleccionado e identifica las más próximas.";
    /// <inheritdoc/>
    public string Tooltip => "Posiciones en tiempo real de la red comunitaria ADS-B. La cobertura depende de los receptores cercanos.";
    /// <inheritdoc/>
    public string Accent => "#78C8E8";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 186,
        CompactHeaderWidth: 152, CompactBodyWidth: 130)
    {
        DetailHeaderWidth = 168,
        DetailHeaderFollowsBodyWidth = true,
        DetailFooterWidth = 146,
        DetailBodyAnchor = WidgetAnchor.MiddleLeft,
        DetailReadout = new(22),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight,
        DetailIndicators = [new(WidgetIndicatorKind.Status, WidgetRegion.Header, WidgetAnchor.TopRight)],
        CompactIndicators = [new(WidgetIndicatorKind.Status, WidgetRegion.Body, WidgetAnchor.MiddleRight)]
    }) with
    {
        TooltipLayout = new WidgetTooltipLayout(340,
            new(340, WidgetAnchor.TopLeft, context => WidgetVisuals.TooltipBody(context)),
            new(340, WidgetAnchor.BottomLeft, WidgetVisuals.TooltipFooter),
            [new(WidgetIndicatorKind.Status, WidgetRegion.Body, WidgetAnchor.TopRight)])
    };
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(300, 300, 900)
    {
        Options = [new("300", "5 minutos"), new("600", "10 minutos"), new("900", "15 minutos")]
    };
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("airport", "Aeropuerto", "SKBO", Required: true)
        {
            Kind = WidgetSettingKind.Dropdown,
            Options = Airports.Select(airport => new WidgetSettingOption(airport.Code, airport.Name)).ToArray()
        },
        new("radius", "Radio de búsqueda", "25", Required: true)
        {
            Kind = WidgetSettingKind.Dropdown,
            Options = Radii.Select(radius => new WidgetSettingOption(radius.ToString(Format), $"{radius} nautical miles")).ToArray()
        }
    ];

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var code = context.Parameter("airport", "SKBO");
        var radiusText = context.Parameter("radius", "25");
        if (!AirportByCode.TryGetValue(code, out var airport) ||
            !int.TryParse(radiusText, NumberStyles.None, Format, out var radius) || radius is < 10 or > 100)
            return new("—", Detail: "Selecciona un aeropuerto disponible y un radio de búsqueda en la configuración del widget.") { Title = Name };
        var query = $"{airport.Code}:{radius.ToString(Format)}";
        if (!string.Equals(lastQuery, query, StringComparison.OrdinalIgnoreCase))
        {
            lastQuery = query;
            lastReading = null;
        }

        try
        {
            var url = $"https://api.adsb.lol/v2/point/{airport.Latitude.ToString("0.####", Format)}/" +
                $"{airport.Longitude.ToString("0.####", Format)}/{radius.ToString(Format)}";
            cancellationToken.ThrowIfCancellationRequested();
            using var request = context.BeginDataRequest();
            using var response = await Client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            lastReading = CreateReading(json.RootElement, airport, radius);
            return lastReading;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            return lastReading is { } saved
                ? saved with
                {
                    Detail = saved.Detail + "\nSe muestran las últimas posiciones conocidas. No se pudieron actualizar.",
                    Status = WidgetReadingStatus.NotLive
                }
                : new("—", Detail: $"No hay datos de aeronaves en tiempo real para {airport.Name}.")
                {
                    Title = airport.Name,
                    Status = WidgetReadingStatus.NotLive,
                    TooltipFooter = "Fuente: adsb.lol · Licencia Abierta de Bases de Datos (ODbL 1.0)"
                };
        }
    }

    /// <summary>Builds the airport summary and a short list of aircraft ordered by distance.</summary>
    private static WidgetReading CreateReading(JsonElement data, Airport airport, int radius)
    {
        var aircraft = data.GetProperty("ac").EnumerateArray()
            .Select(item => ParseAircraft(item, airport))
            .Where(item => item is not null)
            .Select(item => item!)
            .OrderBy(item => item.DistanceKilometers)
            .ToArray();
        var total = data.TryGetProperty("total", out var totalElement) && totalElement.TryGetInt32(out var count)
            ? Math.Max(0, count) : aircraft.Length;
        var summary = aircraft.FirstOrDefault();
        var value = total == 1 ? "1 aeronave" : $"{total} aeronaves";
        var details = new List<string>
        {
            $"{airport.Name}\n{value} en un radio de {radius} millas náuticas",
            "Posiciones ADS-B en tiempo real · cobertura de receptores comunitarios"
        };
        details.AddRange(aircraft.Take(5).Select(FormatAircraft));
        var source = "Fuente: adsb.lol · Licencia Abierta de Bases de Datos (ODbL 1.0)";
        details.Add(source);
        var summaryText = summary is null ? null :
            $"{summary.CallSign ?? summary.Registration ?? "Aeronave"} · {summary.DistanceKilometers.ToString("0", Format)} km";
        return new(value, Detail: string.Join('\n', details))
        {
            Title = airport.Name,
            Summary = summaryText,
            Status = WidgetReadingStatus.Live,
            TooltipBody = string.Join('\n', details.Take(details.Count - 1)),
            TooltipFooter = source
        };
    }

    /// <summary>Extracts the identifying data and coordinates supplied for one aircraft.</summary>
    private static Aircraft? ParseAircraft(JsonElement item, Airport airport)
    {
        if (!TryNumber(item, "lat", out var latitude) || !TryNumber(item, "lon", out var longitude))
            return null;
        var callsign = Text(item, "flight");
        var registration = Text(item, "r");
        var type = Text(item, "t");
        var onGround = Text(item, "alt_baro")?.Equals("ground", StringComparison.OrdinalIgnoreCase) == true;
        var altitude = TryNumber(item, "alt_baro", out var altitudeFeet) ? altitudeFeet : (double?)null;
        var speed = TryNumber(item, "gs", out var groundSpeed) ? groundSpeed : (double?)null;
        return new(callsign, registration, type, onGround, altitude, speed,
            DistanceKilometers(airport.Latitude, airport.Longitude, latitude, longitude));
    }

    /// <summary>Formats an aircraft's callsign, distance, altitude, and ground speed when available.</summary>
    private static string FormatAircraft(Aircraft aircraft)
    {
        var identity = aircraft.CallSign ?? aircraft.Registration ?? aircraft.Type ?? "Aeronave desconocida";
        var position = aircraft.OnGround ? "En tierra" : aircraft.AltitudeFeet is { } altitude
            ? $"{altitude.ToString("N0", Format)} ft" : "Altitud no disponible";
        var speed = aircraft.GroundSpeedKnots is { } knots ? $" · {knots.ToString("N0", Format)} kt" : "";
        return $"{identity} · {aircraft.DistanceKilometers.ToString("0", Format)} km · {position}{speed}";
    }

    /// <summary>Reads a numeric ADS-B field whether the provider encodes it as a JSON number or string.</summary>
    private static bool TryNumber(JsonElement item, string property, out double number)
    {
        number = 0;
        if (!item.TryGetProperty(property, out var value)) return false;
        if (value.ValueKind == JsonValueKind.Number) return value.TryGetDouble(out number) && double.IsFinite(number);
        return value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), NumberStyles.Float, Format, out number) && double.IsFinite(number);
    }

    /// <summary>Reads and trims an optional string field from the ADS-B response.</summary>
    private static string? Text(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() is { Length: > 0 } text ? text : null
            : null;

    /// <summary>Calculates great-circle distance between airport and aircraft coordinates.</summary>
    private static double DistanceKilometers(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        const double earthRadius = 6371.0088;
        var latDelta = DegreesToRadians(latitude2 - latitude1);
        var lonDelta = DegreesToRadians(longitude2 - longitude1);
        var chord = Math.Pow(Math.Sin(latDelta / 2), 2) + Math.Cos(DegreesToRadians(latitude1)) *
            Math.Cos(DegreesToRadians(latitude2)) * Math.Pow(Math.Sin(lonDelta / 2), 2);
        return earthRadius * 2 * Math.Asin(Math.Min(1, Math.Sqrt(chord)));
    }

    /// <summary>Converts degrees to radians for the great-circle distance calculation.</summary>
    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180d);

    /// <summary>Creates an HTTP client that identifies the application to the community flight-data service.</summary>
    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeskBars/1.0 (live airport traffic widget)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    /// <summary>One airport with its public coordinates for aircraft proximity queries.</summary>
    private sealed record Airport(string Code, string Name, double Latitude, double Longitude);

    /// <summary>Validated fields and computed distance for an ADS-B aircraft report.</summary>
    private sealed record Aircraft(string? CallSign, string? Registration, string? Type, bool OnGround,
        double? AltitudeFeet, double? GroundSpeedKnots, double DistanceKilometers);
}
