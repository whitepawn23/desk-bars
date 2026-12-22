using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Reads exchange rates using Colombia's official TRM for USD/COP and Frankfurter for other currency pairs.</summary>
/// <remarks>Recent published rates provide the comparison and seven-day series.</remarks>
public sealed class ExchangeRateWidget : IDeskBarsWidget
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
    private static readonly CultureInfo DisplayCulture = CultureInfo.GetCultureInfo("es-CO");
    private string? lastPair;
    private WidgetReading? lastReading;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "usd-cop";
    /// <inheritdoc/>
    public string Name => "Tasa de cambio";
    /// <inheritdoc/>
    public string Category => "Finance";
    /// <inheritdoc/>
    public string Description => "Muestra la tasa de cambio, su variación diaria y el historial de siete días. USD/COP usa la TRM oficial de Colombia.";
    /// <inheritdoc/>
    public string Tooltip => "Última tasa de cambio publicada para el par de monedas seleccionado.";
    /// <inheritdoc/>
    public string Accent => "#EBC683";
    /// <inheritdoc/>
    public WidgetPresentation Presentation
    {
        get
        {
            var standard = WidgetPresentation.Standard(new(DetailBodyWidth: 194,
                CompactHeaderWidth: 82, CompactBodyWidth: 128)
            {
                DetailHeaderWidth = 194,
                DetailHeaderFollowsBodyWidth = true,
                DetailBodyAnchor = WidgetAnchor.MiddleLeft,
                ShowSummaryInHeader = true,
                HeaderSummaryColor = "#9AA6B8",
                DetailReadout = new(20, ShowTrend: true) { StableValuePosition = true },
                CompactReadout = new(16)
            });
            return standard with
            {
                TooltipLayout = new WidgetTooltipLayout(300,
                    new(300, WidgetAnchor.TopLeft, context => WidgetVisuals.TooltipBody(context)),
                    new(300, WidgetAnchor.BottomLeft, WidgetVisuals.TooltipFooter), []),
                Compact = standard.Compact with
                {
                    Header = new(82, WidgetAnchor.MiddleLeft, context => WidgetVisuals.Heading(context, compact: true)),
                    Body = new(128, WidgetAnchor.MiddleLeft, context =>
                        WidgetVisuals.CompactValueWithChange(context, defaultChangeColor: "#9AA6B8"))
                }
            };
        }
    }
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public bool SettingsPerBar => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(3600, 300, 86400)
    {
        Options = [new("300", "5 minutos"), new("900", "15 minutos"), new("3600", "1 hora"), new("14400", "4 horas"), new("86400", "24 horas")]
    };
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        Currency("baseCurrency", "Moneda base", "USD"),
        Currency("quoteCurrency", "Moneda de cotización", "COP")
    ];

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var from = context.Parameter("baseCurrency", "USD").ToUpperInvariant();
        var to = context.Parameter("quoteCurrency", "COP").ToUpperInvariant();
        var pair = $"{from}/{to}";
        if (lastPair != pair)
        {
            lastPair = pair;
            lastReading = null;
        }
        if (from == to)
            return new(1m.ToString("N2", DisplayCulture), Detail: $"1 {from} = 1 {to}") { Title = pair };

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var request = context.BeginDataRequest();
            lastReading = pair == "USD/COP"
                ? await ReadOfficialTrm(context.LocalTime, cancellationToken).ConfigureAwait(false)
                : await ReadReferenceRate(from, to, context.LocalTime, cancellationToken).ConfigureAwait(false);
            return lastReading;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or FormatException or
                InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            return lastReading is { } saved
                ? saved with { Detail = saved.Detail + "\nSe muestra la última tasa guardada. No se pudo actualizar." }
                : new("—", Detail: $"No hay una tasa de cambio disponible para {pair}.") { Title = pair };
        }
    }

    /// <summary>Declares a configuration field for a three-letter currency code.</summary>
    private static WidgetSetting Currency(string key, string label, string code) => new(key, label, code, "Código ISO, p. ej. USD", Required: true)
    {
        PerInstance = true, MaxLength = 3, Pattern = "[A-Za-z]{3}", ValidationMessage = "Ingresa un código de moneda de tres letras."
    };

    /// <summary>Reads the Colombian TRM in effect and reconstructs the last seven days by validity period.</summary>
    private async Task<WidgetReading> ReadOfficialTrm(DateTimeOffset now, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(-5)).Date);
        var filter = Uri.EscapeDataString($"vigenciadesde <= '{today.ToString("yyyy-MM-dd", Format)}T00:00:00'");
        var response = await Client.GetStringAsync(
            $"https://www.datos.gov.co/resource/32sa-8pi3.json?%24where={filter}&%24order=vigenciadesde%20DESC&%24limit=8", token)
            .ConfigureAwait(false);
        using var json = JsonDocument.Parse(response);
        var data = json.RootElement;
        var periods = data.EnumerateArray().Select(row => new RatePeriod(
            DateOnly.FromDateTime(row.GetProperty("vigenciadesde").GetDateTime()),
            DateOnly.FromDateTime(row.GetProperty("vigenciahasta").GetDateTime()),
            decimal.Parse(row.GetProperty("valor").GetString()!, NumberStyles.Number, Format))).ToArray();
        var current = periods.FirstOrDefault(period => period.Start <= today && period.End >= today && period.Rate > 0)
            ?? throw new FormatException("No hay una tasa vigente para hoy.");
        var history = Enumerable.Range(-6, 7)
            .Select(offset => today.AddDays(offset))
            .Select(day => periods.FirstOrDefault(period => period.Start <= day && period.End >= day && period.Rate > 0)?.Rate)
            .ToArray();
        var validity = current.Start == current.End
            ? current.Start.ToString("dd MMM yyyy", DisplayCulture)
            : current.Start.ToString("dd MMM yyyy", DisplayCulture) + " – " + current.End.ToString("dd MMM yyyy", DisplayCulture);
        return CreateReading("USD", "COP", current.Rate, history[^2], history, $"Vigencia: {validity}", "Superintendencia Financiera (TRM oficial)");
    }

    /// <summary>Reads published rates for other currency pairs and builds the comparison series.</summary>
    private async Task<WidgetReading> ReadReferenceRate(string from, string to, DateTimeOffset now, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var start = today.AddDays(-14).ToString("yyyy-MM-dd", Format);
        var response = await Client.GetStringAsync(
            $"https://api.frankfurter.dev/v2/rates?base={Uri.EscapeDataString(from)}&quotes={Uri.EscapeDataString(to)}&from={start}", token)
            .ConfigureAwait(false);
        using var json = JsonDocument.Parse(response);
        var rates = json.RootElement.EnumerateArray()
            .Select(row => (Date: DateOnly.ParseExact(row.GetProperty("date").GetString()!, "yyyy-MM-dd", Format),
                Rate: row.GetProperty("rate").GetDecimal()))
            .Where(row => row.Date <= today && row.Rate > 0).OrderByDescending(row => row.Date).ToArray();
        if (rates.Length == 0) throw new FormatException("No se publicaron tasas de referencia para este par.");
        var history = Enumerable.Range(-6, 7).Select(offset => today.AddDays(offset))
            .Select(day => (decimal?)rates.FirstOrDefault(row => row.Date <= day).Rate)
            .Select(rate => rate > 0 ? rate : null).ToArray();
        return CreateReading(from, to, rates[0].Rate, rates.Length > 1 ? rates[1].Rate : null, history,
            $"Publicada el {rates[0].Date.ToString("dd MMM yyyy", DisplayCulture)}", "Tasa de referencia de Frankfurter");
    }

    /// <summary>Formats the latest exchange rate and prepares the normalized trend.</summary>
    private WidgetReading CreateReading(string from, string to, decimal rate, decimal? previous,
        decimal?[] history, string date, string source)
    {
        var changeValue = previous is > 0 ? decimal.Round((rate - previous.Value) / previous.Value * 100, 2) : (decimal?)null;
        var change = changeValue is { } percentage ? percentage.ToString("+0.00;-0.00;0.00", DisplayCulture) + "%" : null;
        var samples = history.Where(rate => rate.HasValue).Select(rate => rate.GetValueOrDefault()).ToArray();
        var low = samples.Min();
        var range = samples.Max() - low;
        // Scale the sparkline to the week's range so small changes remain visible.
        var trend = history.Select(rate => rate is { } value
            ? range == 0 ? 0.5 : 0.18 + 0.82 * (double)((value - low) / range)
            : double.NaN).ToArray();
        var valueText = rate.ToString(rate < .01m ? "0.########" : "N2", DisplayCulture);
        return new(valueText, Detail: $"1 {from} = {valueText} {to}\n{date}" +
            (change is null ? "" : $"\nVariación: {change}"))
        {
            Summary = change, SummaryColor = changeValue is { } changePercent ? WidgetVisuals.SignedChangeColor(changePercent) : null,
            Title = $"{from}/{to}",
            TooltipFooter = $"Fuente: {source}",
            Trends = [new WidgetTrend("Tasa de cambio de los últimos 7 días", Accent, trend)]
        };
    }

    private sealed record RatePeriod(DateOnly Start, DateOnly End, decimal Rate);
}
