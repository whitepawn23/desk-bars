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
    public string Id => "stock-quote";
    /// <inheritdoc/>
    public string Name => "Stock Quote";
    /// <inheritdoc/>
    public string Category => "Finance";
    /// <inheritdoc/>
    public string Description => "Shows the price, daily change, and trading date of a configured ticker.";
    /// <inheritdoc/>
    public string Tooltip => "Latest available Alpha Vantage stock quote. Timing depends on the data plan.";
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
        Options = [new("3600", "1 hour"), new("7200", "2 hours"), new("14400", "4 hours"), new("86400", "24 hours")]
    };
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("ticker", "Ticker", DefaultTicker, "IBM or MSFT", Required: true)
        {
            MaxLength = 20, Pattern = @"[A-Za-z0-9][A-Za-z0-9._-]{0,19}",
            ValidationMessage = "Enter a ticker such as IBM or MSFT."
        },
        new("showDailyChange", "Show daily change on the bar", "true") { Kind = WidgetSettingKind.Boolean }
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
            return new("—", Detail: "Set the ALPHAVANTAGE_API_KEY user environment variable and restart DeskBars. The public demo supports IBM.")
                { Title = ticker };

        try
        {
            var symbol = Uri.EscapeDataString(ticker);
            var key = Uri.EscapeDataString(string.IsNullOrEmpty(apiKey) ? "demo" : apiKey);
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
                ? saved with { Detail = saved.Detail + "\nShowing the last saved quote. Refresh unavailable.", Summary = showChange ? saved.Summary : null }
                : new("—", Detail: $"Quote unavailable for {ticker}. Check the ticker and Alpha Vantage access.") { Title = ticker };
        }
    }

    /// <summary>Parses the provider's quote and formats the price, daily change, and trading date.</summary>
    private static WidgetReading CreateReading(JsonElement data, string ticker)
    {
        var quote = data.GetProperty("Global Quote");
        var symbol = quote.GetProperty("01. symbol").GetString();
        if (!string.Equals(symbol, ticker, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("The response does not match the requested ticker.");

        var changeText = quote.GetProperty("10. change percent").GetString();
        var highText = quote.GetProperty("03. high").GetString();
        var lowText = quote.GetProperty("04. low").GetString();
        if (!DateOnly.TryParseExact(quote.GetProperty("07. latest trading day").GetString(), "yyyy-MM-dd", Format,
                DateTimeStyles.None, out var date) ||
            !decimal.TryParse(quote.GetProperty("05. price").GetString(), NumberStyles.Number, Format, out var price) ||
            !decimal.TryParse(changeText?.TrimEnd('%'), NumberStyles.Number, Format, out var percent) ||
            !decimal.TryParse(highText, NumberStyles.Number, Format, out var high) ||
            !decimal.TryParse(lowText, NumberStyles.Number, Format, out var low))
            throw new FormatException("Alpha Vantage returned an incomplete quote.");
        var decimals = price is > 0 and < 0.01m ? "N4" : "N2";
        var exactPrice = price.ToString(decimals, Format);
        var value = price switch
        {
            >= 1_000_000m => (price / 1_000_000m).ToString("0.##", Format) + "M",
            >= 10_000m => (price / 1_000m).ToString("0.##", Format) + "K",
            _ => exactPrice
        };
        var change = decimal.Round(percent, 2).ToString("+0.00;-0.00;0.00", Format) + "%";
        return new(value, Detail: $"{symbol} · {exactPrice} ({change})\nTrading date: {date.ToString("dd MMM yyyy", Format)}")
        {
            Summary = change, SummaryColor = WidgetVisuals.SignedChangeColor(percent), Title = ticker,
            CardFooter = $"Day range: {low.ToString(decimals, Format)}–{high.ToString(decimals, Format)} USD",
            TooltipFooter = "Source: Alpha Vantage · Latest available quote"
        };
    }
}
