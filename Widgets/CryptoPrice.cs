using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Shows a selected cryptocurrency's latest Binance spot price and rolling 24-hour change.</summary>
public sealed class CryptoPriceWidget : IDeskBarsWidget
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
    private static readonly Asset[] Assets =
    [
        new("BTCUSDT", "Bitcoin (BTC)"), new("ETHUSDT", "Ethereum (ETH)"),
        new("SOLUSDT", "Solana (SOL)"), new("BNBUSDT", "BNB (BNB)"),
        new("XRPUSDT", "XRP (XRP)"), new("ADAUSDT", "Cardano (ADA)"),
        new("DOGEUSDT", "Dogecoin (DOGE)"), new("TRXUSDT", "TRON (TRX)"),
        new("LTCUSDT", "Litecoin (LTC)"), new("LINKUSDT", "Chainlink (LINK)")
    ];
    private static readonly IReadOnlyDictionary<string, Asset> AssetBySymbol = Assets.ToDictionary(asset => asset.Symbol, StringComparer.OrdinalIgnoreCase);
    private string? lastSymbol;
    private WidgetReading? lastReading;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "crypto-price";
    /// <inheritdoc/>
    public string Name => "Precio de criptomonedas";
    /// <inheritdoc/>
    public string Category => "Finance";
    /// <inheritdoc/>
    public string Description => "Muestra el precio al contado de una criptomoneda y su variación en las últimas 24 horas.";
    /// <inheritdoc/>
    public string Tooltip => "Datos de Binance Spot. Los precios se cotizan en USDT y pueden variar entre plataformas.";
    /// <inheritdoc/>
    public string Accent => "#E5B95C";
    /// <inheritdoc/>
    public WidgetPresentation Presentation
    {
        get
        {
            var standard = WidgetPresentation.Standard(new(DetailBodyWidth: 162,
                CompactHeaderWidth: 82, CompactBodyWidth: 128)
            {
                DetailHeaderWidth = 162,
                DetailHeaderFollowsBodyWidth = true,
                DetailFooterFollowsBodyWidth = true,
                DetailBodyAnchor = WidgetAnchor.MiddleLeft,
                ShowSummaryInHeader = true,
                HeaderSummaryColor = "#9AA6B8",
                DetailFooterWidth = 162,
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
    public WidgetRefresh Refresh => new(300, 60, 900)
    {
        Options = [new("60", "1 minuto"), new("300", "5 minutos"), new("900", "15 minutos")]
    };
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("asset", "Criptomoneda", "BTCUSDT", Required: true)
        {
            Kind = WidgetSettingKind.Dropdown,
            Options = Assets.Select(asset => new WidgetSettingOption(asset.Symbol, asset.Name)).ToArray()
        }
    ];

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var symbol = context.Parameter("asset", "BTCUSDT");
        if (!AssetBySymbol.TryGetValue(symbol, out var asset))
            return new("—", Detail: "Selecciona una criptomoneda disponible en la configuración del widget.") { Title = Name };
        if (!string.Equals(lastSymbol, symbol, StringComparison.OrdinalIgnoreCase))
        {
            lastSymbol = symbol;
            lastReading = null;
        }

        try
        {
            var url = "https://data-api.binance.vision/api/v3/ticker/24hr?symbol=" + Uri.EscapeDataString(asset.Symbol);
            cancellationToken.ThrowIfCancellationRequested();
            using var request = context.BeginDataRequest();
            using var response = await Client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            lastReading = CreateReading(json.RootElement, asset);
            return lastReading;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            return lastReading is { } saved
                ? saved with { Detail = saved.Detail + "\nSe muestra la última cotización disponible. No se pudo actualizar." }
                : new("—", Detail: $"No hay una cotización actual de Binance para {asset.Symbol}.") { Title = AssetName(asset) };
        }
    }

    /// <summary>Formats the price, 24-hour change, range, and volume from a ticker response.</summary>
    private static WidgetReading CreateReading(JsonElement data, Asset asset)
    {
        var price = Decimal(data, "lastPrice");
        var change = Decimal(data, "priceChangePercent");
        var high = Decimal(data, "highPrice");
        var low = Decimal(data, "lowPrice");
        var volume = Decimal(data, "quoteVolume");
        var pair = PairName(asset.Symbol);
        var changeText = change.ToString("+0.00;-0.00;0.00", Format) + "%";
        var detail = $"{asset.Name}\n{pair}: {FormatPrice(price)} USDT\n" +
            $"Variación en 24 h: {changeText}\nMáx. en 24 h: {FormatPrice(high)} USDT · mín.: {FormatPrice(low)} USDT\n" +
            $"Volumen en 24 h: {FormatPrice(volume)} USDT";
        return new(FormatPrice(price), Detail: detail)
        {
            Title = AssetName(asset),
            Summary = changeText,
            SummaryColor = WidgetVisuals.SignedChangeColor(change),
            CardFooter = $"Rango 24 h: {FormatPrice(low)}–{FormatPrice(high)} USDT",
            TooltipFooter = "Fuente: Binance Spot"
        };
    }

    /// <summary>Reads a decimal returned by Binance as a JSON string or number.</summary>
    private static decimal Decimal(JsonElement data, string property)
    {
        if (!data.TryGetProperty(property, out var value))
            throw new FormatException($"Binance omitió el campo {property}.");
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        if (!decimal.TryParse(text, NumberStyles.Number, Format, out var number))
            throw new FormatException($"Binance devolvió un valor inválido para {property}.");
        return number;
    }

    /// <summary>Formats large coin prices and small fractional prices without losing useful precision.</summary>
    private static string FormatPrice(decimal value) => value switch
    {
        >= 1000m => value.ToString("N0", Format),
        >= 1m => value.ToString("N2", Format),
        >= 0.01m => value.ToString("N4", Format),
        _ => value.ToString("0.########", Format)
    };

    /// <summary>Returns the library label for a supported ticker.</summary>
    private static string AssetName(Asset asset) => asset.Name[..asset.Name.LastIndexOf(" (", StringComparison.Ordinal)];

    /// <summary>Converts an exchange pair such as BTCUSDT into the familiar BTC/USDT notation.</summary>
    private static string PairName(string symbol) => symbol.EndsWith("USDT", StringComparison.Ordinal)
        ? symbol[..^4] + "/USDT" : symbol;

    /// <summary>A Binance spot symbol and the human-readable dropdown label.</summary>
    private sealed record Asset(string Symbol, string Name);
}
