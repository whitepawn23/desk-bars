using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Reads the latest published stock quote from Alpha Vantage for the configured ticker.</summary>
/// <remarks>IBM works with the public demo. Other tickers use the ALPHAVANTAGE_API_KEY user environment variable.</remarks>
public sealed class StockQuoteWidget : IDeskBarsWidget
{
    private const string DefaultTicker = "IBM";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
    private readonly string? apiKey = Environment.GetEnvironmentVariable("ALPHAVANTAGE_API_KEY")?.Trim();
    private string? lastTicker;
    private WidgetReading? lastReading;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "stock-quote";
    /// <inheritdoc/>
    public string Name => "Cotización bursátil";
    /// <inheritdoc/>
    public string Category => "Finance";
    /// <inheritdoc/>
    public string Description => "Muestra el precio, la variación diaria y la fecha de negociación del símbolo bursátil seleccionado.";
    /// <inheritdoc/>
    public string Tooltip => "Última cotización disponible en Alpha Vantage. La frecuencia depende del plan de datos.";
    /// <inheritdoc/>
    public string Accent => "#91C9FF";
    /// <inheritdoc/>
    public WidgetPresentation Presentation
    {
        get
        {
            var standard = WidgetPresentation.Standard(new(DetailBodyWidth: 166,
                CompactHeaderWidth: 82, CompactBodyWidth: 128)
            {
                DetailHeaderWidth = 166,
                DetailHeaderFollowsBodyWidth = true,
                DetailFooterFollowsBodyWidth = true,
                DetailBodyAnchor = WidgetAnchor.MiddleLeft,
                ShowSummaryInHeader = true,
                HeaderSummaryColor = "#9AA6B8",
                DetailFooterWidth = 166,
                FooterColor = "#9AA6B8",
                DetailFooterContent = context => WidgetVisuals.CardFooter(context),
                DetailReadout = new(22),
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
    public WidgetRefresh Refresh => new(3600, 3600, 86400)
    {
        Options = [new("3600", "1 hora"), new("7200", "2 horas"), new("14400", "4 horas"), new("86400", "24 horas")]
    };
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("ticker", "Símbolo bursátil", DefaultTicker, "IBM o MSFT", Required: true)
        {
            MaxLength = 20, Pattern = @"[A-Za-z0-9][A-Za-z0-9._-]{0,19}",
            ValidationMessage = "Ingresa un símbolo bursátil como IBM o MSFT."
        },
        new("showDailyChange", "Mostrar la variación diaria en la barra", "true") { Kind = WidgetSettingKind.Boolean }
    ];

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var ticker = context.Parameter("ticker", DefaultTicker).ToUpperInvariant();
        var showChange = context.Parameter("showDailyChange", true);
        if (lastTicker != ticker)
        {
            lastTicker = ticker;
            lastReading = null;
        }
        if (string.IsNullOrEmpty(apiKey) && ticker != DefaultTicker)
            return new("—", Detail: "Configura la variable de entorno de usuario ALPHAVANTAGE_API_KEY y reinicia Desk Bars. La demostración pública admite IBM.")
                { Title = ticker };

        try
        {
            var symbol = Uri.EscapeDataString(ticker);
            var key = Uri.EscapeDataString(string.IsNullOrEmpty(apiKey) ? "demo" : apiKey);
            cancellationToken.ThrowIfCancellationRequested();
            using var request = context.BeginDataRequest();
            var response = await Client.GetStringAsync(
                $"https://www.alphavantage.co/query?function=GLOBAL_QUOTE&symbol={symbol}&apikey={key}", cancellationToken)
                .ConfigureAwait(false);
            using var json = JsonDocument.Parse(response);
            lastReading = CreateReading(json.RootElement, ticker);
            return showChange ? lastReading : lastReading with { Summary = null };
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or FormatException or
                InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            return lastReading is { } saved
                ? saved with { Detail = saved.Detail + "\nSe muestra la última cotización guardada. No se pudo actualizar.", Summary = showChange ? saved.Summary : null }
                : new("—", Detail: $"No hay una cotización disponible para {ticker}. Revisa el símbolo bursátil y el acceso a Alpha Vantage.") { Title = ticker };
        }
    }

    /// <summary>Parses the provider's quote and formats the price, daily change, and trading date.</summary>
    private static WidgetReading CreateReading(JsonElement data, string ticker)
    {
        var quote = data.GetProperty("Global Quote");
        var symbol = quote.GetProperty("01. symbol").GetString();
        if (!string.Equals(symbol, ticker, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("La respuesta no corresponde al símbolo bursátil solicitado.");

        var changeText = quote.GetProperty("10. change percent").GetString();
        var highText = quote.GetProperty("03. high").GetString();
        var lowText = quote.GetProperty("04. low").GetString();
        if (!DateOnly.TryParseExact(quote.GetProperty("07. latest trading day").GetString(), "yyyy-MM-dd", Format,
                DateTimeStyles.None, out var date) ||
            !decimal.TryParse(quote.GetProperty("05. price").GetString(), NumberStyles.Number, Format, out var price) ||
            !decimal.TryParse(changeText?.TrimEnd('%'), NumberStyles.Number, Format, out var percent) ||
            !decimal.TryParse(highText, NumberStyles.Number, Format, out var high) ||
            !decimal.TryParse(lowText, NumberStyles.Number, Format, out var low))
            throw new FormatException("Alpha Vantage devolvió una cotización incompleta.");
        var decimals = price is > 0 and < 0.01m ? "N4" : "N2";
        var exactPrice = price.ToString(decimals, Format);
        var value = price switch
        {
            >= 1_000_000m => (price / 1_000_000m).ToString("0.##", Format) + "M",
            >= 10_000m => (price / 1_000m).ToString("0.##", Format) + "K",
            _ => exactPrice
        };
        var change = decimal.Round(percent, 2).ToString("+0.00;-0.00;0.00", Format) + "%";
        return new(value, Detail: $"{symbol} · {exactPrice} ({change})\nFecha de negociación: {date.ToString("dd MMM yyyy", CultureInfo.GetCultureInfo("es-CO"))}")
        {
            Summary = change, SummaryColor = WidgetVisuals.SignedChangeColor(percent), Title = ticker,
            CardFooter = $"Rango del día: {low.ToString(decimals, Format)}–{high.ToString(decimals, Format)} USD",
            TooltipFooter = "Fuente: Alpha Vantage · última cotización disponible"
        };
    }
}
