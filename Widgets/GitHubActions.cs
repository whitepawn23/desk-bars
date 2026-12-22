using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Tracks the latest commit on the default branch of a public GitHub repository.</summary>
/// <remarks>The original widget ID keeps existing bar assignments and repository settings linked to this widget.</remarks>
public sealed class GitHubCommitsWidget : IDeskBarsWidget
{
    private const string DefaultRepository = "microsoft/vscode";
    private static readonly WidgetSettingOption[] PollIntervals =
    [
        new("60", "1 minuto"), new("120", "2 minutos"), new("300", "5 minutos"),
        new("900", "15 minutos"), new("1800", "30 minutos"), new("3600", "1 hora")
    ];
    private static readonly HttpClient Client = CreateClient();
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
    private string? currentRepository;
    private Commit? latest;
    private string? notice;

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "github-actions";
    /// <inheritdoc/>
    public string Name => "Commits de GitHub";
    /// <inheritdoc/>
    public string Category => "Development";
    /// <inheritdoc/>
    public string IconFile => "githubmark.png";
    /// <inheritdoc/>
    public string Description => "Muestra el último commit de la rama predeterminada de un repositorio público y te avisa cuando hay uno nuevo.";
    /// <inheritdoc/>
    public string Tooltip => "Último commit del repositorio público seleccionado.";
    /// <inheritdoc/>
    public string Accent => "#B1C1FF";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 236,
        CompactHeaderWidth: 138, CompactBodyWidth: 216)
    {
        DetailHeaderWidth = 168,
        DetailHeaderFollowsBodyWidth = true,
        DetailFooterWidth = 72,
        DetailReadout = new(21, ScrollOverflowingText: true),
        CompactReadout = new(16, ScrollOverflowingText: true),
        DetailIndicators = [new(WidgetIndicatorKind.Activity, WidgetRegion.Header, WidgetAnchor.TopRight)],
        CompactIndicators = [new(WidgetIndicatorKind.Activity, WidgetRegion.Body, WidgetAnchor.MiddleRight)]
    }) with
    {
        TooltipLayout = new WidgetTooltipLayout(340,
            new(340, WidgetAnchor.TopLeft, context => WidgetVisuals.TooltipBody(context)),
            new(340, WidgetAnchor.BottomLeft, WidgetVisuals.TooltipFooter), [])
    };
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(120, 60, 3600) { Options = PollIntervals };
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new("repository", "Repositorio público", DefaultRepository, "owner/repo o https://github.com/owner/repo", Required: true)
        {
            Pattern = @"(?i:(?:https://github\.com/)?[a-z0-9_-][a-z0-9_.-]*/[a-z0-9_-][a-z0-9_.-]*/?)",
            ValidationMessage = "Ingresa owner/repo o la URL de un repositorio público de GitHub."
        }
    ];

    /// <inheritdoc/>
    public void MigrateSettings(IDictionary<string, string> settings)
    {
        if (!settings.Remove("refreshMinutes", out var previous) ||
            !int.TryParse(previous, NumberStyles.None, Format, out var minutes) || minutes is < 1 or > 60)
            return;

        settings.TryAdd(WidgetRefresh.SettingKey, (minutes * 60).ToString(Format));
    }

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var repository = NormalizeRepository(context.Parameter("repository", DefaultRepository));
        if (!string.Equals(currentRepository, repository, StringComparison.OrdinalIgnoreCase))
        {
            currentRepository = repository;
            latest = null;
            notice = null;
        }
        var now = context.LocalTime;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var request = context.BeginDataRequest();
            using var response = await Client.GetAsync($"repos/{repository}/commits?per_page=1", cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                var retry = ReadRetryTime(response, now);
                return CreateReading(repository, now, $"GitHub limitó temporalmente las solicitudes. Próxima consulta después de las {retry.ToLocalTime():HH:mm}.")
                    with { RetryAfter = retry };
            }
            else if (response.StatusCode == HttpStatusCode.NotFound)
                notice = "No se encontró el repositorio. Revisa el nombre y verifica que sea público.";
            else if (response.StatusCode == HttpStatusCode.Conflict)
            {
                latest = null;
                notice = "El repositorio todavía no tiene commits.";
            }
            else
            {
                response.EnsureSuccessStatusCode();
                using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
                latest = ReadCommit(json.RootElement, repository);
                notice = latest is null ? "El repositorio todavía no tiene commits." : null;
            }
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or
                KeyNotFoundException or FormatException)
        {
            notice = "GitHub no está disponible por el momento.";
        }
        return CreateReading(repository, now, notice);
    }

    /// <summary>Turns the latest commit into the display text, tooltip, link, and activity item.</summary>
    private WidgetReading CreateReading(string repository, DateTimeOffset now, string? message)
    {
        if (latest is not { } commit)
            return new("—", Detail: $"{repository}\n{message ?? "Esperando datos de GitHub."}");
        var date = commit.Time.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.GetCultureInfo("es-CO"));
        var details = $"{repository} · {commit.Sha[..7]}\n{commit.Subject}\n{commit.Author} · {date}";
        if (message is not null) details += $"\n{message} Se muestra el último commit disponible.";
        return new(commit.Subject, Detail: details)
        {
            Summary = Age(now - commit.Time),
            Link = commit.Link,
            TooltipFooter = "Haz clic para abrir el commit en GitHub.",
            Activity = new(repository, commit.Sha, commit.Time,
                new($"Nuevo commit · {repository}", $"{commit.Author}: {commit.Subject}"))
        };
    }

    /// <summary>Parses and validates the first commit in GitHub's response.</summary>
    private static Commit? ReadCommit(JsonElement data, string repository)
    {
        if (data.GetArrayLength() == 0) return null;
        var item = data[0];
        var sha = Text(item, "sha");
        var info = item.GetProperty("commit");
        var meta = info.GetProperty("committer");
        if (sha is not { Length: 40 } || !sha.All(Uri.IsHexDigit) ||
            !DateTimeOffset.TryParse(Text(meta, "date"), Format, DateTimeStyles.None, out var time))
            throw new FormatException("GitHub devolvió metadatos de commit inválidos.");

        var subject = (Text(info, "message") ?? "").Split('\n', 2)[0].Trim();
        if (subject.Length > 95)
            subject = subject[..(char.IsHighSurrogate(subject[94]) ? 94 : 95)] + "…";
        var login = item.TryGetProperty("author", out var githubAuthor) ? Text(githubAuthor, "login") : null;
        var author = login ?? Text(info.GetProperty("author"), "name") ?? "Autor desconocido";
        return new(sha, time, string.IsNullOrWhiteSpace(subject) ? "(Sin mensaje de commit)" : subject,
            author.ReplaceLineEndings(" "), new Uri($"https://github.com/{repository}/commit/{sha}"));
    }

    /// <summary>Formats elapsed time using minutes, hours, or days.</summary>
    private static string Age(TimeSpan elapsed) => elapsed.TotalMinutes switch
    {
        < 1 => "<1 min",
        < 60 => $"{(int)elapsed.TotalMinutes} min",
        < 1440 => $"{(int)elapsed.TotalHours} h",
        _ => $"{(int)elapsed.TotalDays} d"
    };

    /// <summary>Converts the configured repository URL or owner/name into a relative API path.</summary>
    private static string NormalizeRepository(string repository)
    {
        if (Uri.TryCreate(repository, UriKind.Absolute, out var link))
            repository = link.AbsolutePath;
        repository = repository.Trim('/');
        if (repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            repository = repository[..^4];
        return string.Join('/', repository.Split('/').Select(Uri.EscapeDataString));
    }

    /// <summary>Reads an optional string field from a GitHub JSON object.</summary>
    private static string? Text(JsonElement data, string field) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    /// <summary>Converts GitHub rate-limit headers to the earliest permitted retry time.</summary>
    private static DateTimeOffset ReadRetryTime(HttpResponseMessage response, DateTimeOffset now)
    {
        if (response.Headers.RetryAfter?.Date is { } date && date > now)
            return date;
        if (response.Headers.RetryAfter?.Delta is { } wait && wait > TimeSpan.Zero)
            return now + wait;
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.FirstOrDefault() == "0" &&
            response.Headers.TryGetValues("X-RateLimit-Reset", out var reset) &&
            long.TryParse(reset.FirstOrDefault(), NumberStyles.None, Format, out var seconds) && seconds is > 0 and <= 253402300799)
        {
            var resetTime = DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (resetTime > now)
                return resetTime.AddSeconds(1);
        }
        return now.AddMinutes(5);
    }

    /// <summary>Creates an HTTP client with GitHub's media type, API version, and timeout.</summary>
    private static HttpClient CreateClient()
    {
        var client = new HttpClient { BaseAddress = new Uri("https://api.github.com/"), Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeskBars/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    private sealed record Commit(string Sha, DateTimeOffset Time, string Subject, string Author, Uri Link);
}
