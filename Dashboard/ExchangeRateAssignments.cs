namespace DesktopBars;

public partial class MainWindow
{
    internal const string ExchangeRateWidgetId = "usd-cop";

    /// <summary>Preserves an existing pair and its dimensions as the first instance on each assigned bar.</summary>
    private static bool ImportExchangeRateAssignments(DesktopSettings settings)
    {
        var imported = false;
        var saved = settings.WidgetSettings?.GetValueOrDefault(ExchangeRateWidgetId);
        var pair = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["baseCurrency"] = CurrencyOrDefault(saved, "baseCurrency", "USD"),
            ["quoteCurrency"] = CurrencyOrDefault(saved, "quoteCurrency", "COP")
        };
        foreach (var bar in settings.Bars)
        {
            if (!bar.WidgetIds.Contains(ExchangeRateWidgetId, StringComparer.OrdinalIgnoreCase) ||
                bar.WidgetInstances.Any(instance => instance.WidgetId == ExchangeRateWidgetId))
                continue;

            var id = Guid.NewGuid().ToString("N");
            var key = $"{ExchangeRateWidgetId}:{id}";
            if (bar.WidgetScales.TryGetValue(ExchangeRateWidgetId, out var scale)) bar.WidgetScales[key] = scale;
            if (bar.WidgetWidths.TryGetValue(ExchangeRateWidgetId, out var width)) bar.WidgetWidths[key] = width;
            bar.ClearWidgetDimensions(ExchangeRateWidgetId);
            bar.WidgetInstances = [.. bar.WidgetInstances, new(id, ExchangeRateWidgetId, ExchangeRateLabel(pair), new(pair))];
            imported = true;
        }
        return imported;
    }

    private static string CurrencyOrDefault(Dictionary<string, string>? settings, string key, string fallback)
    {
        var code = settings?.GetValueOrDefault(key)?.Trim().ToUpperInvariant();
        return code is { Length: 3 } && code.All(char.IsAsciiLetterUpper) ? code : fallback;
    }

    private static string ExchangeRateLabel(Dictionary<string, string> settings) =>
        $"{settings["baseCurrency"].ToUpperInvariant()}/{settings["quoteCurrency"].ToUpperInvariant()}";
}
