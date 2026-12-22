using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Shows the modeled air quality for a selectable city.</summary>
public sealed class AirQualityWidget : IDeskBarsWidget
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly City[] Cities =
    [
        new("bogota", "Bogotá, Colombia", 4.7110, -74.0721, "America/Bogota"),
        new("medellin", "Medellín, Colombia", 6.2476, -75.5658, "America/Bogota"),
        new("cali", "Cali, Colombia", 3.4516, -76.5320, "America/Bogota"),
        new("bucaramanga", "Bucaramanga, Colombia", 7.1193, -73.1227, "America/Bogota"),
        new("london", "London, United Kingdom", 51.5072, -0.1276, "Europe/London"),
        new("los-angeles", "Los Angeles, United States", 34.0522, -118.2437, "America/Los_Angeles"),
        new("mexico-city", "Mexico City, Mexico", 19.4326, -99.1332, "America/Mexico_City"),
        new("new-york", "New York, United States", 40.7128, -74.0060, "America/New_York"),
        new("paris", "Paris, France", 48.8566, 2.3522, "Europe/Paris"),
        new("sao-paulo", "São Paulo, Brazil", -23.5505, -46.6333, "America/Sao_Paulo"),
        new("santiago", "Santiago, Chile", -33.4489, -70.6693, "America/Santiago"),
        new("tokyo", "Tokyo, Japan", 35.6762, 139.6503, "Asia/Tokyo")
    ];
    private static readonly IReadOnlyDictionary<string, City> CityById = Cities.ToDictionary(city => city.Id, StringComparer.OrdinalIgnoreCase);
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
    private string? lastCity;
    private WidgetReading? lastReading;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "air-quality";
    /// <inheritdoc/>
    public string Name => "Calidad del aire";
    /// <inheritdoc/>
    public string Category => "Environment";
    /// <inheritdoc/>
    public string Description => "Muestra el índice estimado de calidad del aire y los niveles de partículas de la ciudad seleccionada.";
    /// <inheritdoc/>
    public string Tooltip => "Estimación de calidad del aire de Open-Meteo y CAMS basada en modelos.";
    /// <inheritdoc/>
    public string Accent => "#8FC7B1";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 232,
        CompactHeaderWidth: 112, CompactBodyWidth: 190)
    {
        DetailHeaderWidth = 118,
        DetailFooterWidth = 104,
        DetailReadout = new(20),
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
    public WidgetRefresh Refresh => new(1800, 900, 3600)
    {
        Options = [new("900", "15 minutos"), new("1800", "30 minutos"), new("3600", "1 hora")]
    };
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("city", "Ciudad", "bogota", Required: true)
        {
            Kind = WidgetSettingKind.Dropdown,
            Options = Cities.Select(city => new WidgetSettingOption(city.Id, city.Name)).ToArray()
        }
    ];

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var cityId = context.Parameter("city", "bogota");
        if (!CityById.TryGetValue(cityId, out var city))
            return new("—", Detail: "Selecciona una ciudad disponible en la configuración del widget.") { Title = Name };
        if (!string.Equals(lastCity, city.Id, StringComparison.OrdinalIgnoreCase))
        {
            lastCity = city.Id;
            lastReading = null;
        }

        try
        {
            var url = "https://air-quality-api.open-meteo.com/v1/air-quality?latitude=" +
                city.Latitude.ToString("0.####", Format) + "&longitude=" + city.Longitude.ToString("0.####", Format) +
                "&current=us_aqi,pm2_5,pm10&timezone=" + Uri.EscapeDataString(city.TimeZone);
            cancellationToken.ThrowIfCancellationRequested();
            using var request = context.BeginDataRequest();
            using var response = await Client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            lastReading = CreateReading(json.RootElement, city);
            return lastReading;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            return lastReading is { } saved
                ? saved with { Detail = saved.Detail + "\nSe muestra la última medición disponible. No se pudo actualizar." }
                : new WidgetReading("—", Detail: $"No hay datos de calidad del aire para {city.Name}.")
                { Title = city.Name, TooltipFooter = "Fuente: Open-Meteo · CAMS" };
        }
    }

    /// <summary>Converts the provider's current AQI and particulate measurements into a reading.</summary>
    private static WidgetReading CreateReading(JsonElement data, City city)
    {
        var current = data.GetProperty("current");
        var aqi = current.GetProperty("us_aqi").GetInt32();
        var pm25 = current.GetProperty("pm2_5").GetDouble();
        var pm10 = current.GetProperty("pm10").GetDouble();
        var time = current.GetProperty("time").GetString() ?? "Hora desconocida";
        var category = CategoryFor(aqi);
        var detail = $"{city.Name}\nÍndice de calidad del aire (EE. UU.): {aqi} · {category}\n" +
            $"PM2.5: {pm25.ToString("0.0", Format)} μg/m³ · PM10: {pm10.ToString("0.0", Format)} μg/m³\n" +
            $"Estimación del modelo para{time} ({city.TimeZone})";
        var label = aqi is > 100 and <= 150 ? "Grupos sensibles" : category;
        return new($"{aqi} · {label}", Detail: detail)
        {
            Title = city.Name,
            Summary = $"PM2.5 {pm25.ToString("0.0", Format)}",
            TooltipFooter = "Fuente: Open-Meteo · CAMS"
        };
    }

    /// <summary>Maps the U.S. AQI scale to its standard public health category.</summary>
    private static string CategoryFor(int aqi) => aqi switch
    {
        <= 50 => "Buena",
        <= 100 => "Moderada",
        <= 150 => "Dañina para grupos sensibles",
        <= 200 => "Dañina",
        <= 300 => "Muy dañina",
        _ => "Peligrosa"
    };

    /// <summary>One selectable city and its forecast coordinates and time zone.</summary>
    private sealed record City(string Id, string Name, double Latitude, double Longitude, string TimeZone);
}
