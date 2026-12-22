using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DesktopBars.WidgetSdk;

/// <summary>Provides the available zones and formats time in the selected zone.</summary>
internal static class ClockWidget
{
    /// <summary>Represents the Windows time zone, which can change with the device settings.</summary>
    private const string LocalZone = "local";
    private static readonly CultureInfo DisplayCulture = CultureInfo.GetCultureInfo("es-CO");
    private static readonly WidgetSettingOption[] CityZones =
    [
        new(LocalZone, "Hora del equipo"),
        new("America/Bogota", "Bogotá"),
        new("Europe/London", "London"),
        new("UTC", "UTC"),
        new("Europe/Amsterdam", "Amsterdam"),
        new("Europe/Berlin", "Berlin"),
        new("America/Argentina/Buenos_Aires", "Buenos Aires"),
        new("Africa/Cairo", "Cairo"),
        new("America/Chicago", "Chicago"),
        new("America/Denver", "Denver"),
        new("Asia/Dubai", "Dubai"),
        new("Asia/Hong_Kong", "Hong Kong"),
        new("Asia/Kolkata", "Kolkata"),
        new("America/Lima", "Lima"),
        new("Europe/Lisbon", "Lisbon"),
        new("America/Los_Angeles", "Los Angeles"),
        new("Europe/Madrid", "Madrid"),
        new("America/Mexico_City", "Mexico City"),
        new("America/New_York", "New York"),
        new("Pacific/Auckland", "Auckland"),
        new("Europe/Paris", "Paris"),
        new("Europe/Rome", "Rome"),
        new("America/Santiago", "Santiago"),
        new("America/Sao_Paulo", "São Paulo"),
        new("Asia/Seoul", "Seoul"),
        new("Asia/Singapore", "Singapore"),
        new("Australia/Sydney", "Sydney"),
        new("Asia/Tokyo", "Tokyo"),
        new("America/Toronto", "Toronto")
    ];

    private static readonly IReadOnlyDictionary<string, WidgetSettingOption> Zones = BuildZones();

    /// <summary>The searchable zone choices and the local reading function supplied to bars.</summary>
    internal static WidgetClock Settings { get; } = new(Zones.Values.ToArray(), (timestamp, zone) => Read(timestamp, zone))
    {
        ReadConfigured = (context, zone) => Read(context.LocalTime, zone, context.Parameter("showSeconds", false),
            context.Parameter("timeFormat", "24") == "12")
    };

    /// <summary>Combines familiar cities with the time zones available on this device.</summary>
    private static IReadOnlyDictionary<string, WidgetSettingOption> BuildZones()
    {
        var zones = CityZones.ToDictionary(option => option.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
        {
            var key = TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;
            var label = key.Contains('/') ? key[(key.LastIndexOf('/') + 1)..].Replace('_', ' ') : zone.StandardName;
            zones.TryAdd(key, new(key, label));
        }
        return zones;
    }

    /// <summary>Converts the host's timestamp to the selected city and includes that city's date.</summary>
    internal static WidgetReading Read(DateTimeOffset timestamp, string requestedZone, bool includeSeconds = false, bool twelveHour = false)
    {
        if (!Zones.TryGetValue(requestedZone, out var choice))
            return new("—", Detail: "Selecciona una zona horaria en la pestaña Widgets de la barra.");

        var zone = TimeZoneInfo.Local;
        if (choice.Value != LocalZone && !TimeZoneInfo.TryFindSystemTimeZoneById(choice.Value, out zone))
            return new("—", Detail: "Esta zona horaria no está disponible.") { Title = choice.Label };
        var now = TimeZoneInfo.ConvertTime(timestamp, zone);
        var name = zone.IsDaylightSavingTime(now) ? zone.DaylightName : zone.StandardName;
        var format = (twelveHour ? "h:mm" : "HH:mm") + (includeSeconds ? ":ss" : "") +
            (twelveHour ? " tt" : "");
        var value = now.ToString(format, DisplayCulture);
        var detail = $"{choice.Label}\n{now.ToString("dddd, d 'de' MMMM 'de' yyyy", DisplayCulture)}\n{name} (UTC{now:zzz})";
        return new(value, Detail: detail)
        {
            Title = choice.Label,
            Summary = now.ToString("dddd, d 'de' MMMM", DisplayCulture),
            TooltipFooter = "Fuente: reloj del sistema · zonas horarias de Windows"
        };
    }
}
