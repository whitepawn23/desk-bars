using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using DesktopBars.WidgetSdk;

/// <summary>Shows the latest entry from a configurable RSS or Atom feed.</summary>
public sealed class RssWidget : IDeskBarsWidget
{
    private const string DefaultFeedUrl = "https://www.eltiempo.com/rss/colombia.xml";
    private const string DefaultTitle = "Noticias de Colombia";
    private const int MaxFeedSize = 512 * 1024;
    private static readonly Uri DefaultFeed = new(DefaultFeedUrl);
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = MaxFeedSize
    };
    private string? currentUrl;
    private FeedSnapshot? lastSnapshot;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "colombia-news";
    /// <inheritdoc/>
    public string Name => "RSS";
    /// <inheritdoc/>
    public string Category => "Feeds";
    /// <inheritdoc/>
    public string Description => "Muestra la última publicación de una fuente RSS o Atom y marca las nuevas.";
    /// <inheritdoc/>
    public string Tooltip => "Última publicación de la fuente seleccionada.";
    /// <inheritdoc/>
    public string Accent => "#AEC8FF";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 250,
        CompactHeaderWidth: 126, CompactBodyWidth: 250)
    {
        DetailHeaderWidth = 158,
        DetailHeaderFollowsBodyWidth = true,
        DetailFooterWidth = 68,
        DetailReadout = new(19, ScrollOverflowingText: true),
        CompactReadout = new(16, ScrollOverflowingText: true),
        DetailIndicators = [new(WidgetIndicatorKind.Activity, WidgetRegion.Header, WidgetAnchor.TopRight)],
        CompactIndicators = [new(WidgetIndicatorKind.Activity, WidgetRegion.Body, WidgetAnchor.MiddleRight)]
    }) with
    {
        TooltipLayout = new WidgetTooltipLayout(320,
            new(320, WidgetAnchor.TopLeft, context => WidgetVisuals.TooltipBody(context)),
            new(320, WidgetAnchor.BottomLeft, WidgetVisuals.TooltipFooter), [])
    };
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(DefaultSeconds: 300, MinimumSeconds: 300, MaximumSeconds: 3600)
    {
        Options = [new("300", "5 minutos"), new("900", "15 minutos"), new("1800", "30 minutos"), new("3600", "1 hora")]
    };

    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("feedUrl", "URL de la fuente", DefaultFeedUrl, "https://example.com/feed.xml", Required: true)
        {
            Kind = WidgetSettingKind.Url, MaxLength = 2048
        },
        new("title", "Título en la barra", DefaultTitle, Required: true) { MaxLength = 80 }
    ];

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var feed = context.Parameter("feedUrl", DefaultFeed);
        var url = feed.AbsoluteUri;
        if (!string.Equals(currentUrl, url, StringComparison.Ordinal))
        {
            currentUrl = url;
            lastSnapshot = null;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var request = context.BeginDataRequest();
            using var response = await Client.GetAsync(feed, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var snapshot = await ReadFeedAsync(stream, response.RequestMessage?.RequestUri ?? feed, cancellationToken)
                .ConfigureAwait(false);
            if (snapshot?.Latest is null)
                return CreateReading(feed, context, lastSnapshot ?? snapshot, "No se encontraron publicaciones que se puedan leer en la fuente.");

            lastSnapshot = snapshot;
            return CreateReading(feed, context, snapshot);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or IOException or XmlException or OperationCanceledException)
        {
            return CreateReading(feed, context, lastSnapshot, "No se pudo actualizar la fuente.");
        }
    }

    /// <summary>Builds the reading and gives the host a stable feed scope and entry ID for unread activity.</summary>
    private static WidgetReading CreateReading(Uri feed, WidgetContext context, FeedSnapshot? snapshot, string? message = null)
    {
        var title = context.Parameter("title", DefaultTitle);

        var source = snapshot?.Title ?? feed.Host;
        var details = new List<string>();
        if (snapshot?.Latest is { } entry) details.Add(entry.Title);
        if (snapshot?.Latest?.Published is { } published)
            details.Add(published.ToLocalTime().ToString("dd MMM yyyy, HH:mm", CultureInfo.GetCultureInfo("es-CO")));
        if (message is not null) details.Add(message);
        if (snapshot?.Latest is not { } latest)
            return new WidgetReading("—", Detail: string.Join('\n', details))
            { Title = title, TooltipFooter = $"Fuente: {source}" };

        if (message is not null) details.Add("Se muestra la última publicación disponible.");
        return new WidgetReading(latest.Title, Detail: string.Join('\n', details))
        {
            Title = title,
            Summary = latest.Published is { } publishedAt ? Age(context.LocalTime - publishedAt) : null,
            TooltipFooter = $"Fuente: {source}",
            Link = latest.Link,
            // Hash the full URL so different feeds have separate baselines without storing their URL in activity history.
            Activity = new WidgetActivity(Hash(feed.AbsoluteUri), Hash(latest.Id), latest.Published ?? context.LocalTime,
                new WidgetNotification($"Nueva publicación · {title}", latest.Title))
        };
    }

    /// <summary>Parses a bounded RSS or Atom response and selects its most recently published entry.</summary>
    private static async Task<FeedSnapshot?> ReadFeedAsync(Stream stream, Uri feed, CancellationToken cancellationToken)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = MaxFeedSize
        });
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken).ConfigureAwait(false);
        if (document.Root is not { } root) return null;

        var format = root.Name.LocalName;
        var header = format == "feed" ? root : Child(root, "channel");
        if (header is null || format is not ("rss" or "RDF" or "feed")) return null;

        var items = format == "RDF" ? root : header;
        var itemName = format == "feed" ? "entry" : "item";
        // Feed order breaks ties when dates are absent or identical.
        var latest = items.Elements().Where(item => item.Name.LocalName == itemName)
            .Select(item => ParseEntry(item, feed)).OfType<Entry>().MaxBy(item => item.Published);
        return new FeedSnapshot(Text(header, "title"), latest);
    }

    /// <summary>Extracts the entry title, publisher ID, article link, and publication time.</summary>
    private static Entry? ParseEntry(XElement item, Uri feed)
    {
        if (Text(item, "title") is not { } title) return null;
        var reference = item.Elements().Where(element => element.Name.LocalName == "link" &&
            (string?)element.Attribute("rel") is null or "alternate")
            .Select(element => (string?)element.Attribute("href") ?? element.Value).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        var link = reference is not null && Uri.TryCreate(feed, reference.Trim(), out var resolved) &&
            resolved.Scheme is "http" or "https" ? resolved : null;
        var id = Text(item, "guid") ?? Text(item, "id") ?? link?.AbsoluteUri ?? title;
        var date = Text(item, "pubDate") ?? Text(item, "published") ?? Text(item, "updated") ?? Text(item, "date");
        var hasDate = DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var published);
        return new Entry(id, title, link, hasDate ? published : null);
    }

    /// <summary>Finds a child by local name across the supported feed namespaces.</summary>
    private static XElement? Child(XElement element, string name) =>
        element.Elements().FirstOrDefault(child => child.Name.LocalName == name);

    /// <summary>Reads a field as a single plain-text line, ignoring empty values.</summary>
    private static string? Text(XElement element, string name) => Child(element, name)?.Value is { } text &&
        !string.IsNullOrWhiteSpace(text) ? string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : null;

    /// <summary>Creates a stable identifier from a feed URL or publisher-provided entry ID.</summary>
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>Formats the age of a published entry for the compact summary shown in the bar.</summary>
    private static string Age(TimeSpan elapsed) => elapsed.TotalMinutes switch
    {
        <= 0 => "ahora",
        < 1 => "<1 min",
        < 60 => $"{(int)elapsed.TotalMinutes} min",
        < 1440 => $"{(int)elapsed.TotalHours} h",
        _ => $"{(int)elapsed.TotalDays} d"
    };

    private sealed record FeedSnapshot(string? Title, Entry? Latest);
    private sealed record Entry(string Id, string Title, Uri? Link, DateTimeOffset? Published);
}
