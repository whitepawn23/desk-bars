using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Displays current weather and summarizes the next six hourly precipitation periods.</summary>
public sealed class WeatherWidget : IDeskBarsWidget
{
    private const string DefaultCity = "Bogotá, Colombia";
    private const string SeriesColor = "#79CFFF";
    private const string Attribution = "Fuente: Open-Meteo · CC BY 4.0";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly string[] Cities =
    [
        DefaultCity,
        "Barranquilla, Colombia", "Bucaramanga, Colombia", "Cali, Colombia", "Cartagena, Colombia",
        "Cúcuta, Colombia", "Ibagué, Colombia", "Manizales, Colombia", "Medellín, Colombia",
        "Pereira, Colombia", "Santa Marta, Colombia", "Villavicencio, Colombia",
        "Barcelona, Spain", "Berlin, Germany", "Buenos Aires, Argentina",
        "Caracas, Venezuela", "Lima, Peru", "Lisbon, Portugal", "London, United Kingdom",
        "Los Angeles, United States", "Madrid, Spain", "Mexico City, Mexico", "Miami, United States",
        "New York, United States", "Panama City, Panama", "Paris, France", "Quito, Ecuador",
        "Rome, Italy", "San José, Costa Rica", "Santiago, Chile", "São Paulo, Brazil",
        "Sydney, Australia", "Tokyo, Japan", "Toronto, Canada", "Vienna, Austria"
    ];
    private string? search;
    private ForecastLocation? location;
    private Forecast? lastForecast;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "rain-forecast";
    /// <inheritdoc/>
    public string Name => "Clima";
    /// <inheritdoc/>
    public string Category => "Weather";
    /// <inheritdoc/>
    public string Description => "Muestra las condiciones actuales, la temperatura y la probabilidad de precipitación en la ciudad seleccionada.";
    /// <inheritdoc/>
    public string Tooltip => "Condiciones actuales en la ciudad seleccionada.";
    /// <inheritdoc/>
    public string Accent => SeriesColor;
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 198,
        CompactHeaderWidth: 70, CompactBodyWidth: 112)
    {
        DetailHeaderWidth = 118,
        DetailFooterWidth = 198,
        DetailFooterFollowsBodyWidth = true,
        DetailFooterContent = context => WidgetVisuals.CardFooter(context),
        DetailReadout = new(21),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight
    }) with
    {
        TooltipLayout = new WidgetTooltipLayout(320,
            new(320, WidgetAnchor.TopLeft, context => WidgetVisuals.TooltipBody(context)),
            new(320, WidgetAnchor.BottomLeft, WidgetVisuals.TooltipFooter), [])
    };
    /// <inheritdoc/>
    public string IconFile => "weather-cloud.png";
    /// <inheritdoc/>
    public IReadOnlyList<string> IconFiles { get; } =
    [
        "weather-sun.png", "weather-moon.png", "weather-partly-cloudy.png", "weather-night-cloud.png",
        "weather-cloud.png", "weather-fog.png", "weather-rain.png", "weather-snow.png", "weather-storm.png"
    ];
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(900, 300, 3600)
    {
        Options = [new("300", "5 minutos"), new("900", "15 minutos"), new("1800", "30 minutos"), new("3600", "1 hora")]
    };

    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("city", "Ciudad", DefaultCity, Required: true)
        {
            Kind = WidgetSettingKind.Dropdown,
            Options = Cities.Select(city => new WidgetSettingOption(city, city)).ToArray()
        }
    ];

    /// <inheritdoc/>
    public void MigrateSettings(IDictionary<string, string> settings)
    {
        if (!settings.TryGetValue("city", out var savedCity) || string.IsNullOrWhiteSpace(savedCity)) return;

        // Preserve unqualified or differently accented city names from the previous text field.
        var saved = string.Join(", ", savedCity.Split(',', StringSplitOptions.TrimEntries));
        const CompareOptions spelling = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var match = Cities.FirstOrDefault(city => CultureInfo.InvariantCulture.CompareInfo.Compare(
            saved, saved.Contains(',') ? city : city[..city.IndexOf(',')], spelling) == 0);
        if (match is not null) settings["city"] = match;
    }

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var city = context.Parameter("city", DefaultCity);
        if (!string.Equals(search, city, StringComparison.Ordinal))
        {
            search = city;
            location = null;
            lastForecast = null;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Geocoding can precede the forecast on a city change. Both belong to the same visible refresh.
            using var request = context.BeginDataRequest();
            location ??= await FindCityAsync(city, cancellationToken).ConfigureAwait(false);
            if (location is null) return Unavailable($"No se encontró la ciudad: {city}");

            var forecast = await ReadForecastAsync(location, cancellationToken).ConfigureAwait(false);
            var reading = CreateReading(location, forecast, context.LocalTime, stale: false);
            if (reading is not null)
            {
                lastForecast = forecast;
                return reading;
            }
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or FormatException or
                InvalidOperationException or ArgumentException or KeyNotFoundException or TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Keep serving still-relevant forecast periods if a refresh fails.
        }

        return location is not null && lastForecast is { } cached
            ? CreateReading(location, cached, context.LocalTime, stale: true) ?? Unavailable($"El pronóstico para {city} no está disponible.")
            : Unavailable($"El pronóstico para {city} no está disponible.");
    }

    /// <summary>Resolves the city once per configuration and reads its time zone for forecast labels.</summary>
    private static async Task<ForecastLocation?> FindCityAsync(string city, CancellationToken token)
    {
        var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&language=en";
        using var json = JsonDocument.Parse(await Client.GetStringAsync(url, token).ConfigureAwait(false));
        if (!json.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            return null;

        var result = results[0];
        var cityName = result.GetProperty("name").GetString()!;
        var displayName = result.TryGetProperty("country", out var country) ? $"{cityName}, {country.GetString()}" : cityName;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(result.GetProperty("timezone").GetString()!);
        return new(cityName, displayName, result.GetProperty("latitude").GetDouble(), result.GetProperty("longitude").GetDouble(), zone);
    }

    /// <summary>Fetches current conditions and hourly precipitation in UTC for the city's local-time labels.</summary>
    private static async Task<Forecast> ReadForecastAsync(ForecastLocation city, CancellationToken token)
    {
        var url = FormattableString.Invariant(
            $"https://api.open-meteo.com/v1/forecast?latitude={city.Latitude}&longitude={city.Longitude}") +
            "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,precipitation,wind_speed_10m" +
            "&hourly=precipitation_probability&forecast_days=2&timezone=GMT&timeformat=unixtime";
        using var json = JsonDocument.Parse(await Client.GetStringAsync(url, token).ConfigureAwait(false));
        var current = json.RootElement.GetProperty("current");
        var conditions = new CurrentConditions(current.GetProperty("time").GetInt64(),
            ReadNumber(current, "temperature_2m"), ReadNumber(current, "apparent_temperature"),
            ReadNumber(current, "relative_humidity_2m"), ReadNumber(current, "weather_code"),
            ReadNumber(current, "is_day") != 0, ReadNumber(current, "precipitation"), ReadNumber(current, "wind_speed_10m"));
        ForecastHour[] samples = [];
        if (json.RootElement.TryGetProperty("hourly", out var hourly) &&
            hourly.TryGetProperty("time", out var times) &&
            hourly.TryGetProperty("precipitation_probability", out var probabilities))
        {
            samples = times.EnumerateArray().Zip(probabilities.EnumerateArray(), (end, chance) =>
                new ForecastHour(end.GetInt64(), chance.ValueKind == JsonValueKind.Number &&
                    chance.TryGetInt32(out var probability) && probability is >= 0 and <= 100 ? probability : null))
                .ToArray();
        }
        return new(conditions, samples, DateTimeOffset.UtcNow);
    }

    /// <summary>Reads a current measurement without treating missing values as zero.</summary>
    private static double? ReadNumber(JsonElement current, string key) =>
        current.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;

    /// <summary>Displays current conditions independently of whether upcoming precipitation data is available.</summary>
    private static WidgetReading? CreateReading(ForecastLocation city, Forecast forecast, DateTimeOffset now, bool stale)
    {
        if (stale && now - forecast.FetchedAt > TimeSpan.FromHours(2)) return null;

        var current = forecast.Current;
        if (current.Temperature is not double temperature) return null;

        var (condition, icon) = DescribeConditions(current.WeatherCode, current.IsDay);
        var temperatureLabel = FormattableString.Invariant($"{temperature:0} °C");
        var value = temperatureLabel;
        var detail = new List<string> { city.DisplayName, $"{temperatureLabel} · {condition}" };
        var footer = new List<string>();
        if (current.FeelsLike is double feelsLike)
        {
            detail.Add($"Sensación térmica: {feelsLike.ToString("0", CultureInfo.InvariantCulture)} °C");
            footer.Add($"Sens. térm. {feelsLike.ToString("0", CultureInfo.InvariantCulture)}°C");
        }
        if (current.Humidity is double humidity)
        {
            detail.Add($"Humedad {humidity.ToString("0", CultureInfo.InvariantCulture)}%");
            footer.Add($"Hum. {humidity.ToString("0", CultureInfo.InvariantCulture)}%");
        }
        if (current.WindSpeed is double windSpeed)
        {
            detail.Add(FormattableString.Invariant($"Viento {windSpeed:0} km/h"));
            footer.Add(FormattableString.Invariant($"Viento {windSpeed:0} km/h"));
        }
        if (current.Precipitation is double precipitation)
            detail.Add(FormattableString.Invariant($"Precipitación en los últimos 15 min: {precipitation:0.0} mm"));

        var currentTime = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(current.Time), city.TimeZone);
        detail.Add($"Condiciones del {currentTime.ToString("ddd HH:mm", CultureInfo.GetCultureInfo("es-CO"))} (hora local)");
        var nowUnix = now.ToUnixTimeSeconds();
        var upcoming = forecast.Hours.Where(hour => hour.End > nowUnix).Take(6).ToArray();
        if (upcoming.Length > 0 && upcoming.Select(hour => hour.Probability).Max() is int peak)
        {
            if (upcoming[0].Probability is int chance)
            {
                value = $"{temperatureLabel} · {chance}%";
                // Each probability covers the hour ending at the timestamp, rather than the hour after it.
                var end = DateTimeOffset.FromUnixTimeSeconds(upcoming[0].End);
                var localStart = TimeZoneInfo.ConvertTime(end.AddHours(-1), city.TimeZone);
                var localEnd = TimeZoneInfo.ConvertTime(end, city.TimeZone);
                detail.Add($"Probabilidad de precipitación {localStart:HH:mm}–{localEnd:HH:mm}: {chance}%");
            }
            detail.Add($"Probabilidad máxima en las próximas horas: {peak}%");
        }
        if (stale) detail.Add("Se muestra la última actualización disponible.");
        return new WidgetReading(value, Detail: string.Join('\n', detail))
        {
            Title = city.Name,
            IconFile = icon,
            CardFooter = footer.Count > 0 ? string.Join(" · ", footer) : null,
            TooltipFooter = Attribution
        };
    }

    /// <summary>Maps each supported WMO condition to a label and an icon, including clear and cloudy nights.</summary>
    private static (string Label, string? IconFile) DescribeConditions(double? code, bool isDay) => code switch
    {
        0 => (isDay ? "Soleado" : "Noche despejada", isDay ? "weather-sun.png" : "weather-moon.png"),
        1 => ("Mayormente despejado", isDay ? "weather-partly-cloudy.png" : "weather-night-cloud.png"),
        2 => ("Parcialmente nublado", isDay ? "weather-partly-cloudy.png" : "weather-night-cloud.png"),
        3 => ("Nublado", "weather-cloud.png"),
        45 or 48 => ("Niebla", "weather-fog.png"),
        51 or 53 or 55 => ("Llovizna", "weather-rain.png"),
        56 or 57 => ("Llovizna helada", "weather-rain.png"),
        61 or 63 or 65 => ("Lluvia", "weather-rain.png"),
        66 or 67 => ("Lluvia helada", "weather-rain.png"),
        71 or 73 or 75 or 77 => ("Nieve", "weather-snow.png"),
        80 or 81 or 82 => ("Chubascos", "weather-rain.png"),
        85 or 86 => ("Chubascos de nieve", "weather-snow.png"),
        95 => ("Tormenta eléctrica", "weather-storm.png"),
        96 or 99 => ("Tormenta eléctrica con granizo", "weather-storm.png"),
        _ => ("Condiciones del clima no disponibles", null)
    };

    /// <summary>Reports missing data without displaying a zero percent forecast.</summary>
    private static WidgetReading Unavailable(string message) => new WidgetReading("—", Detail: message)
    { TooltipFooter = Attribution };

    /// <summary>The resolved location and the time zone used for its labels.</summary>
    private sealed record ForecastLocation(string Name, string DisplayName, double Latitude, double Longitude, TimeZoneInfo TimeZone);
    /// <summary>The current weather, hourly forecast, and fetch time returned by the provider.</summary>
    private sealed record Forecast(CurrentConditions Current, ForecastHour[] Hours, DateTimeOffset FetchedAt);
    /// <summary>The provider's current conditions and their Unix timestamp.</summary>
    private sealed record CurrentConditions(long Time, double? Temperature, double? FeelsLike, double? Humidity,
        double? WeatherCode, bool IsDay, double? Precipitation, double? WindSpeed);
    /// <summary>An hour ending at a Unix timestamp and its precipitation probability, when available.</summary>
    private readonly record struct ForecastHour(long End, int? Probability);
}
