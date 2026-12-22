using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DesktopBars;

/// <summary>Checks the independent GitHub data channel for revised copies of the bundled calendars.</summary>
internal sealed class TaxSystemCalendarUpdate(string cacheDirectory, HttpClient client, TimeProvider clock, Func<string?> readCatalogue)
{
    internal const string SyncIntervalKey = "calendarSyncMinutes";

    private const string GitApi = "https://api.github.com/repos/whitepawn23/desk-bars/git/";
    private const string DataBranch = "tax-calendar-data";
    private const string MunicipalFolder = "ica/";
    private const string Header = "codigo,calendario,obligacion,periodo,fecha,ultimo_digito,seccion";
    private const int MaxTreeBytes = 65_536;
    private const int MaxCalendars = 64;
    private const string SnapshotSuffix = ".snapshot.json";
    private const int MaxSnapshot = 2 * TaxCalendarFiles.MaxCsvBytes;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex Field = new("""\G(?:"((?:[^"]|"")*)"|([^",\r\n]*))(,|\r?\n|$)""",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
    private static readonly Regex SafeName = new("""\A[a-z0-9]+(?:-[a-z0-9]+)*[.]csv\z""", RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object retryLock = new();

    private DateTimeOffset? lastCheck;
    private DateTimeOffset retryNotBefore;
    private string? appliedCommit;

    internal static TaxSystemCalendarUpdate Create(string directory, Func<string?> readCatalogue) => new(directory,
        new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }), TimeProvider.System, readCatalogue);

    internal IReadOnlyList<TaxCalendarFiles.Entry> Overlay(IReadOnlyList<TaxCalendarFiles.Entry> bundled, out string? revisions)
    {
        revisions = null;
        var codes = CatalogueCodes(bundled.FirstOrDefault(entry => entry.Name.Equals("municipios.csv", StringComparison.OrdinalIgnoreCase))?.Csv);
        var replacements = new Dictionary<string, TaxCalendarFiles.Entry>(StringComparer.OrdinalIgnoreCase);
        var versions = new List<string>();
        try
        {
            if (!Directory.Exists(cacheDirectory)) return bundled;
            foreach (var path in Directory.EnumerateFiles(cacheDirectory, "*" + SnapshotSuffix).Order(StringComparer.Ordinal).Take(MaxCalendars))
            {
                var filename = Path.GetFileName(path);
                if (!filename.EndsWith(SnapshotSuffix, StringComparison.Ordinal)) continue;
                var name = filename[..^SnapshotSuffix.Length] + ".csv";
                if (!IsCalendarName(name) || ReadCache(name, codes) is not { } cached) continue;
                replacements.Add(name, new(name, Decode(cached.Data)));
                versions.Add($"{name}:{cached.Sha256}");
            }
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            System.Diagnostics.Debug.WriteLine($"Tax system cache: {error.GetType().Name}");
        }
        if (replacements.Count == 0) return bundled;
        revisions = string.Join(",", versions);
        return [.. bundled.Where(entry => !replacements.ContainsKey(entry.Name)), .. replacements.Values];
    }

    /// <summary>Uses the configured interval from the last request, constrained by GitHub's backoff.</summary>
    internal TimeSpan TimeUntilNextCheck(TimeSpan interval)
    {
        lock (retryLock)
        {
            var next = lastCheck is { } previous ? previous + interval : DateTimeOffset.MinValue;
            return (next > retryNotBefore ? next : retryNotBefore) - clock.GetUtcNow();
        }
    }

    /// <summary>Checks the branch head and applies its pinned tree only when the commit changes.</summary>
    internal async Task<bool> CheckAsync(TimeSpan interval, Func<IDisposable?>? requestScope = null)
    {
        if (!await gate.WaitAsync(0).ConfigureAwait(false)) return false;
        try
        {
            if (TimeUntilNextCheck(interval) > TimeSpan.Zero) return false;
            var now = clock.GetUtcNow();
            lock (retryLock) lastCheck = now;
            using var loading = requestScope?.Invoke();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var query = FormattableString.Invariant($"?check={now.ToUnixTimeSeconds() / 60}");
            using var reference = JsonDocument.Parse(await DownloadAsync("ref/heads/" + DataBranch + query, MaxTreeBytes, deadline.Token)
                .ConfigureAwait(false));
            if (reference.RootElement.ValueKind != JsonValueKind.Object ||
                StringField(reference.RootElement, "ref") != "refs/heads/" + DataBranch ||
                !reference.RootElement.TryGetProperty("object", out var target) || target.ValueKind != JsonValueKind.Object ||
                StringField(target, "type") != "commit" || StringField(target, "sha") is not { } commitId || !IsGitObjectId(commitId) ||
                string.Equals(commitId, appliedCommit, StringComparison.OrdinalIgnoreCase)) return false;

            using var commit = JsonDocument.Parse(await DownloadAsync("commits/" + commitId, MaxTreeBytes, deadline.Token)
                .ConfigureAwait(false));
            if (commit.RootElement.ValueKind != JsonValueKind.Object ||
                !string.Equals(StringField(commit.RootElement, "sha"), commitId, StringComparison.OrdinalIgnoreCase) ||
                !commit.RootElement.TryGetProperty("tree", out var tree) || tree.ValueKind != JsonValueKind.Object ||
                StringField(tree, "sha") is not { } treeId || !IsGitObjectId(treeId)) return false;

            using var document = JsonDocument.Parse(await DownloadAsync("trees/" + treeId + "?recursive=1", MaxTreeBytes, deadline.Token)
                .ConfigureAwait(false));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !string.Equals(StringField(root, "sha"), treeId, StringComparison.OrdinalIgnoreCase) ||
                !root.TryGetProperty("truncated", out var truncated) || truncated.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("tree", out var entries) || entries.ValueKind != JsonValueKind.Array) return false;

            var catalogue = CatalogueCodes(readCatalogue());
            var candidates = entries.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.Object)
                .Select(entry => (Entry: entry, Name: RemoteCalendarName(StringField(entry, "path"))))
                .Where(candidate => candidate.Name is not null).ToArray();
            var files = candidates.GroupBy(candidate => candidate.Name!, StringComparer.Ordinal)
                .Where(group => group.Count() == 1).Select(group => ReadTreeEntry(group.Single().Entry, group.Key))
                .OfType<TreeFile>().OrderBy(file => file.Name, StringComparer.Ordinal).Take(MaxCalendars).ToArray();
            var updated = false;
            var failed = files.Length != candidates.Length;
            foreach (var batch in files.Chunk(4))
            {
                var results = await Task.WhenAll(batch.Select(file => RefreshAsync(file, catalogue))).ConfigureAwait(false);
                updated |= results.Contains(RefreshResult.Updated);
                failed |= results.Contains(RefreshResult.Failed);
            }
            if (!failed && files.Length != 0) appliedCommit = commitId;
            return updated;
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            System.Diagnostics.Debug.WriteLine($"Tax system Git tree: {error.GetType().Name}");
            return false;
        }
        finally { gate.Release(); }
    }

    private static TreeFile? ReadTreeEntry(JsonElement entry, string name)
    {
        if (StringField(entry, "type") != "blob" || StringField(entry, "mode") != "100644" ||
            StringField(entry, "sha") is not { } blob || !IsGitObjectId(blob) ||
            !entry.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
            !size.TryGetInt32(out var bytes) || bytes is <= 0 or > TaxCalendarFiles.MaxCsvBytes) return null;
        return new(name, blob, bytes);
    }

    private static string? RemoteCalendarName(string? path)
    {
        if (path is null) return null;
        var municipal = path.StartsWith(MunicipalFolder, StringComparison.Ordinal);
        var name = municipal ? path[MunicipalFolder.Length..] : path;
        // The repository folder is transport-only. Keep the filename as the inventory and cache identity.
        return IsCalendarName(name) && municipal == (CalendarType(name) == "ICA") ? name : null;
    }

    private async Task<RefreshResult> RefreshAsync(TreeFile file, HashSet<string> codes)
    {
        try
        {
            var previous = ReadCache(file.Name, codes);
            if (previous is not null && previous.BlobId.Equals(file.BlobId, StringComparison.OrdinalIgnoreCase))
                return RefreshResult.Unchanged;

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var document = JsonDocument.Parse(await DownloadAsync("blobs/" + file.BlobId, file.Bytes * 2 + 1024, deadline.Token)
                .ConfigureAwait(false));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !string.Equals(StringField(root, "sha"), file.BlobId, StringComparison.OrdinalIgnoreCase) ||
                StringField(root, "encoding") != "base64" || StringField(root, "content") is not { } encoded ||
                !root.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
                !size.TryGetInt32(out var bytes) || bytes != file.Bytes)
                return RefreshResult.Failed;
            var data = new byte[file.Bytes];
            if (!Convert.TryFromBase64String(encoded, data, out var length) || length != data.Length ||
                !IsCalendarCsv(CalendarType(file.Name), codes, Decode(data)))
                return RefreshResult.Failed;

            var candidate = new Snapshot(file.BlobId, Convert.ToHexString(SHA256.HashData(data)), data);
            Save(file.Name, candidate);
            return previous?.Sha256 == candidate.Sha256 ? RefreshResult.Unchanged : RefreshResult.Updated;
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            System.Diagnostics.Debug.WriteLine($"Tax system data {file.Name}: {error.GetType().Name}");
            return RefreshResult.Failed;
        }
    }

    private static string? StringField(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<byte[]> DownloadAsync(string resource, int limit, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, GitApi + resource);
        request.Headers.UserAgent.ParseAdd("DeskBars-calendar");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            RespectRateLimit(response);
            throw new InvalidDataException("Unexpected GitHub data response.");
        }
        if (response.Content.Headers.ContentLength > limit)
            throw new InvalidDataException("GitHub data response exceeded its size limit.");
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int length;
        while ((length = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (output.Length + length > limit) throw new InvalidDataException("GitHub data response exceeded its size limit.");
            output.Write(buffer, 0, length);
        }
        return output.ToArray();
    }

    private void RespectRateLimit(HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)) return;
        var retry = response.Headers.RetryAfter;
        var until = retry?.Date ?? (retry?.Delta is { } delay ? clock.GetUtcNow() + delay : DateTimeOffset.MinValue);
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.Contains("0") &&
            response.Headers.TryGetValues("X-RateLimit-Reset", out var reset) &&
            long.TryParse(reset.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) &&
            seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            var resetsAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (resetsAt > until) until = resetsAt;
        }
        lock (retryLock)
        {
            if (until > retryNotBefore) retryNotBefore = until;
        }
    }

    private string CachePath(string name) => Path.Combine(cacheDirectory, name[..^4] + SnapshotSuffix);

    private Snapshot? ReadCache(string name, HashSet<string> codes)
    {
        try
        {
            var path = CachePath(name);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > MaxSnapshot) return null;
            var snapshot = JsonSerializer.Deserialize<Snapshot>(input, Wire);
            return snapshot is not null && IsSnapshotValid(name, snapshot, codes) ? snapshot : null;
        }
        catch (Exception error) when (IsRecoverable(error)) { return null; }
    }

    private void Save(string name, Snapshot candidate)
    {
        for (DirectoryInfo? dir = new(cacheDirectory); dir is not null; dir = dir.Parent)
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Redirected cache directory.");
        Directory.CreateDirectory(cacheDirectory);
        var temporary = Path.Combine(cacheDirectory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, candidate, Wire);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, CachePath(name), overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static bool IsCalendarName(string name) =>
        name.Length is > 4 and <= 80 && name != "municipios.csv" && SafeName.IsMatch(name);

    private static string CalendarType(string name) => name switch
    {
        "iva.csv" => "IVA",
        "renta.csv" => "Renta",
        "retefuente.csv" => "Retefuente",
        _ => "ICA"
    };

    private static HashSet<string> CatalogueCodes(string? catalogue)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        if (catalogue is null) return codes;
        foreach (var line in catalogue.Split('\n'))
        {
            var first = Field.Match(line);
            if (first.Success && first.Groups[3].Value == ",")
            {
                var code = first.Groups[first.Groups[1].Success ? 1 : 2].Value;
                if (code.Length == 5 && code.All(char.IsAsciiDigit)) codes.Add(code);
            }
        }
        return codes;
    }

    private static bool IsGitObjectId(string? id) => id is { Length: 40 } && id.All(Uri.IsHexDigit);

    private static bool IsSnapshotValid(string name, Snapshot snapshot, HashSet<string> codes) =>
        IsGitObjectId(snapshot.BlobId) && snapshot.Sha256 is { Length: 64 } &&
        snapshot.Data is { Length: > 0 and <= TaxCalendarFiles.MaxCsvBytes } &&
        Convert.ToHexString(SHA256.HashData(snapshot.Data)).Equals(snapshot.Sha256, StringComparison.OrdinalIgnoreCase) &&
        IsCalendarCsv(CalendarType(name), codes, Decode(snapshot.Data));

    private static string Decode(ReadOnlySpan<byte> data) =>
        Utf8.GetString(data.StartsWith(Encoding.UTF8.Preamble) ? data[Encoding.UTF8.Preamble.Length..] : data);

    // Match the administration CSV grammar, including strict quoting and the seven-column header.
    private static bool IsCalendarCsv(string type, HashSet<string> codes, string csv)
    {
        var end = csv.IndexOf('\n');
        if (end < 0 || csv[..end].TrimEnd('\r') != Header) return false;
        var body = csv[(end + 1)..].TrimEnd('\r', '\n');
        if (body.Length == 0) return false;
        var seen = new HashSet<(string Name, string Period, string Date, string Digit)>();
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);
        var row = new string[7];
        string? code = type == "ICA" ? null : "";
        var index = 0;
        for (var position = 0; ;)
        {
            var match = Field.Match(body, position);
            if (!match.Success || index >= row.Length) return false;
            position += match.Length;
            row[index++] = match.Groups[1].Success
                ? match.Groups[1].Value.Replace("\"\"", "\"") : match.Groups[2].Value;
            if (match.Groups[3].Value == ",") continue;
            if (index != row.Length) return false;
            if (code is null)
            {
                if (!codes.Contains(row[0])) return false;
                code = row[0];
            }
            if (row[0] != code || row[1] != type ||
                !Required(row[2], 100) || !Required(row[3], 60) || !Required(row[6], 60) ||
                (row[5] != "*" && (row[5].Length == 0 || row[5].Length > (type == "ICA" ? 1 : 2) || !row[5].All(char.IsAsciiDigit))) ||
                !DateOnly.TryParseExact(row[4], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
                !seen.Add((row[2], row[3], row[4], row[5]))) return false;
            var section = row[6].Trim().Normalize();
            if (sections.TryGetValue(row[2], out var existing) && existing != section) return false;
            sections[row[2]] = section;
            if (match.Groups[3].Length == 0) return true;
            index = 0;
        }
    }

    private static bool Required(string field, int length) =>
        field.Length <= length && !string.IsNullOrWhiteSpace(field) && !field.Any(char.IsControl);

    private static bool IsRecoverable(Exception error) => error is HttpRequestException or OperationCanceledException or
        IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or RegexMatchTimeoutException;

    private enum RefreshResult { Unchanged, Updated, Failed }
    private sealed record TreeFile(string Name, string BlobId, int Bytes);
    private sealed record Snapshot(string BlobId, string Sha256, byte[] Data);
}
