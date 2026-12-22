using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualBasic.FileIO;
using DesktopBars.WidgetSdk;

/// <summary>Owns the official GTFS timetable cache and the interpretation of live trip updates.</summary>
internal sealed class TransMilenioFeed
{
    public static readonly TimeSpan BogotaOffset = TimeSpan.FromHours(-5);
    private const string PublishedArchive = "https://storage.googleapis.com/gtfs-estaticos/GTFS_20261027.zip";
    private const string ArchiveSearch = "https://www.arcgis.com/sharing/rest/search?f=json&q=tags%3Agtfs%20AND%20transmilenio&num=30&sortField=modified&sortOrder=desc";
    private const string LiveUpdates = "https://gis.transmilenio.gov.co/gtfs/tripupdate.pb";
    private const string StorageHost = "storage.googleapis.com";
    private const string StorageFolder = "/gtfs-estaticos/";
    private const int MaxArchiveBytes = 260 * 1024 * 1024;
    private const int MaxLiveBytes = 16 * 1024 * 1024;
    private const int MaxCachedRoutes = 16;
    private static readonly object LiveGate = new();
    private static Task<byte[]?>? liveSnapshot;
    private static DateTimeOffset liveRequestedAt;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly string CacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskBars", "TransMilenio");
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, RouteSchedule> routes = new(StringComparer.Ordinal);
    private Catalog? catalog;
    private DateTimeOffset nextCheck;

    /// <summary>Loads route metadata from the current official archive, reusing it across lookups.</summary>
    internal async Task<Catalog> GetCatalogAsync(CancellationToken token, WidgetContext context = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { return await LoadCatalogAsync(token, context).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    /// <summary>Indexes stop times for the selected route only and keeps a small cache of recent routes.</summary>
    internal async Task<RouteSchedule?> GetRouteAsync(string routeId, CancellationToken token, WidgetContext context = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var data = await LoadCatalogAsync(token, context).ConfigureAwait(false);
            if (!data.Routes.TryGetValue(routeId, out var route)) return null;
            if (routes.TryGetValue(routeId, out var cached)) return cached;

            using var request = context.BeginDataRequest();
            var schedule = await Task.Run(() => IndexRoute(data, route, token), token).ConfigureAwait(false);
            if (routes.Count == MaxCachedRoutes) routes.Remove(routes.Keys.First());
            routes.Add(routeId, schedule);
            return schedule;
        }
        finally { gate.Release(); }
    }

    /// <summary>Checks for an updated schedule without discarding a working archive on network failure.</summary>
    private async Task<Catalog> LoadCatalogAsync(CancellationToken token, WidgetContext context)
    {
        if (catalog is not null && DateTimeOffset.UtcNow < nextCheck) return catalog;
        using var request = context.BeginDataRequest();
        var archivePath = Path.Combine(CacheFolder, "schedule.zip");
        var sourcePath = Path.Combine(CacheFolder, "source.txt");
        if (catalog is null && File.Exists(archivePath))
        {
            try { catalog = ReadCatalog(archivePath, token); }
            catch (Exception error) when (IsSourceError(error)) { }
        }
        nextCheck = DateTimeOffset.UtcNow.AddMinutes(15);
        try
        {
            var known = File.Exists(sourcePath) ? await File.ReadAllTextAsync(sourcePath, token).ConfigureAwait(false) : "";
            var source = await DiscoverArchiveAsync(token).ConfigureAwait(false);
            if (catalog is null || (source is not null && source != known))
            {
                var discovered = source ?? PublishedArchive;
                catalog = await ReplaceArchiveAsync(archivePath, discovered, token).ConfigureAwait(false);
                routes.Clear();
                await File.WriteAllTextAsync(sourcePath, discovered, token).ConfigureAwait(false);
            }
            if (source is not null) nextCheck = DateTimeOffset.UtcNow.AddHours(8);
        }
        catch (Exception error) when (!token.IsCancellationRequested && IsSourceError(error) && catalog is not null) { }
        return catalog ?? throw new InvalidDataException("El horario oficial de TransMilenio no está disponible.");
    }

    /// <summary>Finds the newest named archive on the official TransMilenio storage path.</summary>
    private static async Task<string?> DiscoverArchiveAsync(CancellationToken token)
    {
        try
        {
            using var json = JsonDocument.Parse(await Client.GetStringAsync(ArchiveSearch, token).ConfigureAwait(false));
            return json.RootElement.GetProperty("results").EnumerateArray()
                .Where(item => item.TryGetProperty("url", out _))
                .Select(item => item.GetProperty("url").GetString())
                .Where(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
                    uri.Host == StorageHost && uri.AbsolutePath.StartsWith(StorageFolder + "GTFS_", StringComparison.Ordinal) &&
                    uri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(url => url, StringComparer.Ordinal).FirstOrDefault();
        }
        catch (Exception error) when (!token.IsCancellationRequested && IsSourceError(error))
        {
            return null;
        }
    }

    /// <summary>Downloads and validates the archive before atomically replacing the previous timetable.</summary>
    private static async Task<Catalog> ReplaceArchiveAsync(string archivePath, string source, CancellationToken token)
    {
        Directory.CreateDirectory(CacheFolder);
        var temporary = Path.Combine(CacheFolder, $"{Guid.NewGuid():N}.tmp");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            using var response = await Client.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxArchiveBytes)
                throw new InvalidDataException("El archivo del horario publicado supera el tamaño permitido.");

            await using (var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var file = File.Create(temporary))
                await CopyBoundedAsync(stream, file, MaxArchiveBytes, timeout.Token).ConfigureAwait(false);

            var data = ReadCatalog(temporary, token);
            File.Move(temporary, archivePath, overwrite: true);
            return data with { ArchivePath = archivePath, FeedVersion = Path.GetFileNameWithoutExtension(source) };
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>Streams a provider response with a byte limit even when it omits content length.</summary>
    private static async Task CopyBoundedAsync(Stream source, Stream target, int maximum, CancellationToken token)
    {
        var buffer = new byte[81920];
        long total = 0;
        int count;
        while ((count = await source.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            total += count;
            if (total > maximum) throw new InvalidDataException("La respuesta del proveedor supera el tamaño permitido.");
            await target.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
        }
    }

    /// <summary>Reads routes, boarding points, and service rules from the small GTFS tables.</summary>
    private static Catalog ReadCatalog(string archivePath, CancellationToken token)
    {
        using var archive = OpenArchive(archivePath);
        // The publisher can give identical public route/destination pairs several internal IDs.
        var routes = Rows(archive, "routes.txt").Where(row => row["route_type"] == "3" && row["route_short_name"].Length > 0)
            .GroupBy(row => string.IsNullOrWhiteSpace(row["route_long_name"]) ? row["route_short_name"] :
                $"{row["route_short_name"]} · {row["route_long_name"]}", StringComparer.OrdinalIgnoreCase)
            .Select(group => new Route(group.Key, group.First()["route_short_name"], group.First()["route_long_name"],
                group.Select(row => row["route_id"]).ToHashSet(StringComparer.Ordinal)))
            .ToDictionary(route => route.Id, StringComparer.OrdinalIgnoreCase);
        var stops = Rows(archive, "stops.txt").ToDictionary(row => row["stop_id"],
            row => new Stop(row["stop_id"], row["stop_name"], row.GetValueOrDefault("stop_code") ?? ""));
        var rules = Rows(archive, "calendar.txt", optional: true).ToDictionary(row => row["service_id"], row =>
            new Calendar(Day(row["start_date"]), Day(row["end_date"]), Week.Select(key => row[key] == "1").ToArray()));
        var exceptions = Rows(archive, "calendar_dates.txt", optional: true).GroupBy(row => (row["service_id"], Day(row["date"])))
            .ToDictionary(group => group.Key, group => group.Last()["exception_type"] == "1");
        var version = Rows(archive, "feed_info.txt", optional: true).FirstOrDefault()?.GetValueOrDefault("feed_end_date");
        token.ThrowIfCancellationRequested();
        if (routes.Count == 0 || stops.Count == 0 || (rules.Count == 0 && exceptions.Count == 0) || archive.GetEntry("stop_times.txt") is null)
            throw new InvalidDataException("El archivo no contiene las tablas esperadas del horario.");
        return new(archivePath, version is { Length: 8 } ? $"vigente hasta {Day(version):dd/MM/yyyy}" : "GTFS", routes, stops, rules, exceptions);
    }

    private static readonly string[] Week =
        ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];

    /// <summary>Parses an official GTFS date in yyyyMMdd format.</summary>
    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture);

    /// <summary>Opens a zip snapshot that another DeskBars instance can replace without interrupting reads.</summary>
    private static ZipArchive OpenArchive(string path) => new(
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete), ZipArchiveMode.Read);

    /// <summary>Reads a standard quoted CSV table using its column names.</summary>
    private static IEnumerable<Dictionary<string, string>> Rows(ZipArchive archive, string name, bool optional = false)
    {
        var entry = archive.GetEntry(name);
        if (entry is null && optional) yield break;
        using var parser = new TextFieldParser((entry ?? throw new InvalidDataException($"Falta {name}")).Open());
        parser.SetDelimiters(",");
        var columns = parser.ReadFields() ?? throw new InvalidDataException($"Faltan columnas en {name}.");
        while (!parser.EndOfData)
        {
            var fields = parser.ReadFields();
            if (fields is not null && fields.Length == columns.Length)
                yield return columns.Select((column, index) => (column, fields[index])).ToDictionary(pair => pair.column, pair => pair.Item2);
        }
    }

    /// <summary>Scans the large stop times table once for the selected route rather than on each refresh.</summary>
    private static RouteSchedule IndexRoute(Catalog data, Route route, CancellationToken token)
    {
        using var archive = OpenArchive(data.ArchivePath);
        var trips = Rows(archive, "trips.txt").Where(row => route.SourceIds.Contains(row["route_id"]))
            .Select(row => new Trip(row["trip_id"], row["service_id"])).ToDictionary(trip => trip.Id, StringComparer.Ordinal);
        var frequencies = Rows(archive, "frequencies.txt", optional: true).Where(row => trips.ContainsKey(row["trip_id"]))
            .Select(row => (Trip: row["trip_id"], Frequency: new Frequency(Seconds(row["start_time"]), Seconds(row["end_time"]),
                int.Parse(row["headway_secs"], CultureInfo.InvariantCulture))))
            .Where(pair => pair.Frequency.Headway > 0 && pair.Frequency.End > pair.Frequency.Start)
            .ToLookup(pair => pair.Trip, pair => pair.Frequency);
        var stops = new Dictionary<string, Stop>(StringComparer.Ordinal);
        var calls = new Dictionary<string, List<StopCall>>(StringComparer.Ordinal);
        var firstByTrip = new Dictionary<string, StopCall>(StringComparer.Ordinal);
        using var table = new StreamReader(archive.GetEntry("stop_times.txt")!.Open());
        var columns = (table.ReadLine() ?? throw new InvalidDataException("Faltan columnas de horarios de paradero.")).Split(',');
        var tripColumn = Array.IndexOf(columns, "trip_id");
        var stopColumn = Array.IndexOf(columns, "stop_id");
        var seqColumn = Array.IndexOf(columns, "stop_sequence");
        var arrivalColumn = Array.IndexOf(columns, "arrival_time");
        var departureColumn = Array.IndexOf(columns, "departure_time");
        var pickupColumn = Array.IndexOf(columns, "pickup_type");
        if (new[] { tripColumn, stopColumn, seqColumn, arrivalColumn, departureColumn }.Any(index => index < 0))
            throw new InvalidDataException("Faltan columnas obligatorias de horarios de paradero.");
        var tripLookup = trips.GetAlternateLookup<ReadOnlySpan<char>>();
        var stopLookup = data.Stops.GetAlternateLookup<ReadOnlySpan<char>>();
        while (table.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            if (!tripLookup.TryGetValue(Column(line, tripColumn), out var trip) ||
                !stopLookup.TryGetValue(Column(line, stopColumn), out var stop) ||
                !int.TryParse(Column(line, seqColumn), NumberStyles.None, CultureInfo.InvariantCulture, out var sequence))
                continue;

            var arrival = Seconds(Column(line, arrivalColumn));
            var departure = Seconds(Column(line, departureColumn));
            var call = new StopCall(trip, sequence, arrival < 0 ? departure : arrival, departure < 0 ? arrival : departure);
            if (call.Departure >= 0 && (!firstByTrip.TryGetValue(trip.Id, out var first) || sequence < first.Sequence))
                firstByTrip[trip.Id] = call;
            if (pickupColumn >= 0 && Column(line, pickupColumn).SequenceEqual("1")) continue;
            if (!calls.TryGetValue(stop.Id, out var stopCalls)) calls.Add(stop.Id, stopCalls = []);
            stopCalls.Add(call);
            stops.TryAdd(stop.Id, stop);
        }
        return new(route, data.FeedVersion, stops, calls, trips, firstByTrip, frequencies, data.Rules, data.Exceptions);
    }

    /// <summary>Reads an early scalar column without allocating fields for all other routes.</summary>
    private static ReadOnlySpan<char> Column(ReadOnlySpan<char> line, int index)
    {
        while (index-- > 0)
        {
            var separator = line.IndexOf(',');
            if (separator < 0) return [];
            line = line[(separator + 1)..];
        }
        var end = line.IndexOf(',');
        return (end < 0 ? line : line[..end]).Trim('"');
    }

    /// <summary>Converts GTFS times to seconds, allowing the timetable's hours beyond midnight.</summary>
    private static int Seconds(ReadOnlySpan<char> value)
    {
        var hourEnd = value.IndexOf(':');
        if (hourEnd < 1 || value.Length != hourEnd + 6 || value[hourEnd + 3] != ':' ||
            !int.TryParse(value[..hourEnd], NumberStyles.None, CultureInfo.InvariantCulture, out var h) ||
            !int.TryParse(value.Slice(hourEnd + 1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ||
            !int.TryParse(value[(hourEnd + 4)..], NumberStyles.None, CultureInfo.InvariantCulture, out var s) ||
            h > 47 || m > 59 || s > 59)
            return -1;
        return h * 3600 + m * 60 + s;
    }

    /// <summary>Identifies recoverable errors from an unavailable or invalid provider response.</summary>
    internal static bool IsSourceError(Exception error) => error is HttpRequestException or IOException or
        OperationCanceledException or JsonException or FormatException or InvalidOperationException or InvalidDataException or OverflowException or
        ArgumentException or KeyNotFoundException or MalformedLineException or UnauthorizedAccessException;

    internal sealed record Route(string Id, string Code, string Destination, HashSet<string> SourceIds);
    internal sealed record Stop(string Id, string Name, string Code)
    {
        public string Label => $"{Name} · {(Code.Length > 0 ? Code : Id)}";
    }
    internal sealed record Catalog(string ArchivePath, string FeedVersion, Dictionary<string, Route> Routes,
        Dictionary<string, Stop> Stops, Dictionary<string, Calendar> Rules, Dictionary<(string, DateOnly), bool> Exceptions);
    internal sealed record Calendar(DateOnly Start, DateOnly End, bool[] Days);
    internal sealed record Trip(string Id, string ServiceId);
    internal readonly record struct Frequency(int Start, int End, int Headway);
    internal readonly record struct StopCall(Trip Trip, int Sequence, int Arrival, int Departure);
    internal readonly record struct TripDay(string Trip, DateOnly? Day);

    /// <summary>Stores the selected route's boarding points and provides calendar-aware scheduled arrivals.</summary>
    internal sealed record RouteSchedule(Route Route, string FeedVersion, Dictionary<string, Stop> Stops,
        Dictionary<string, List<StopCall>> Calls, Dictionary<string, Trip> Trips,
        Dictionary<string, StopCall> FirstByTrip, ILookup<string, Frequency> Frequencies,
        Dictionary<string, Calendar> Rules, Dictionary<(string, DateOnly), bool> Exceptions)
    {
        /// <summary>Distinguishes separate boarding points with identical public stop labels.</summary>
        internal string StopLabel(Stop stop) =>
            Stops.Values.Count(candidate => candidate.Label == stop.Label) > 1 ? $"{stop.Label} · {stop.Id}" : stop.Label;

        /// <summary>Finds the next published arrival, including post-midnight trips from the previous service day.</summary>
        internal DateTimeOffset? NextScheduled(string stop, DateTimeOffset now, HashSet<TripDay> excluded)
        {
            if (!Calls.TryGetValue(stop, out var calls)) return null;
            var today = DateOnly.FromDateTime(now.ToOffset(BogotaOffset).Date);
            DateTimeOffset? best = null;
            for (var offset = -1; offset <= 1; offset++)
            {
                var day = today.AddDays(offset);
                var midnight = Midnight(day);
                foreach (var call in calls)
                {
                    if (!Operates(call.Trip.ServiceId, day) || excluded.Contains(new(call.Trip.Id, day)) ||
                        excluded.Contains(new(call.Trip.Id, null))) continue;
                    var arrival = PublishedArrival(call, midnight, now);
                    if (arrival >= now && arrival <= now.AddDays(1) && (best is null || arrival < best))
                        best = arrival;
                }
            }
            return best;
        }

        /// <summary>Applies service exceptions before the regular weekday calendar.</summary>
        private bool Operates(string service, DateOnly day) =>
            Exceptions.TryGetValue((service, day), out var active) ? active :
            Rules.TryGetValue(service, out var rule) && day >= rule.Start && day <= rule.End && rule.Days[(int)day.DayOfWeek];

        /// <summary>Returns the fixed scheduled arrival or derives the next frequency-based departure.</summary>
        private DateTimeOffset? PublishedArrival(StopCall call, DateTimeOffset midnight, DateTimeOffset now)
        {
            if (call.Arrival < 0) return null;
            if (!Frequencies.Contains(call.Trip.Id)) return midnight.AddSeconds(call.Arrival);
            if (!FirstByTrip.TryGetValue(call.Trip.Id, out var first)) return null;
            DateTimeOffset? best = null;
            var elapsed = (now - midnight).TotalSeconds;
            var offset = call.Arrival - first.Departure;
            foreach (var frequency in Frequencies[call.Trip.Id])
            {
                var step = Math.Max(0, Math.Ceiling((elapsed - offset - frequency.Start) / frequency.Headway));
                var start = frequency.Start + step * frequency.Headway;
                if (start >= frequency.End) continue;
                var arrival = midnight.AddSeconds(start + offset);
                if (best is null || arrival < best) best = arrival;
            }
            return best;
        }
    }

    /// <summary>Converts a Bogotá service date into its local midnight.</summary>
    private static DateTimeOffset Midnight(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), BogotaOffset);

    internal sealed record LiveResult(DateTimeOffset? Arrival, DateTimeOffset? UpdatedAt, HashSet<TripDay> Excluded);

    /// <summary>Reads a bounded official GTFS Realtime response. An outage leaves the timetable available.</summary>
    internal static async Task<LiveResult> ReadLiveAsync(RouteSchedule route, string stop, DateTimeOffset now,
        CancellationToken token, WidgetContext context = default)
    {
        token.ThrowIfCancellationRequested();
        Task<byte[]?> snapshot;
        IDisposable? request = null;
        try
        {
            lock (LiveGate)
            {
                var requestedAt = DateTimeOffset.UtcNow;
                if (liveSnapshot is null || requestedAt - liveRequestedAt >= TimeSpan.FromSeconds(10))
                {
                    request = context.BeginDataRequest();
                    liveRequestedAt = requestedAt;
                    liveSnapshot = DownloadLiveAsync();
                }
                else if (!liveSnapshot.IsCompleted)
                    // Show the shared request on each waiting tile. A completed snapshot is a cache hit.
                    request = context.BeginDataRequest();
                snapshot = liveSnapshot;
            }

            // Canceling this waiter leaves the bounded shared download available to other route tiles.
            var payload = await snapshot.WaitAsync(token).ConfigureAwait(false);
            return payload is null ? new(null, null, []) : ReadLive(payload, route, stop, now);
        }
        catch (Exception error) when (!token.IsCancellationRequested && IsSourceError(error))
        {
            return new(null, null, []);
        }
        finally { request?.Dispose(); }
    }

    /// <summary>Shares a short-lived response across routes while bounding download time and size.</summary>
    private static async Task<byte[]?> DownloadLiveAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            using var response = await Client.GetAsync(LiveUpdates, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var data = new MemoryStream();
            await CopyBoundedAsync(stream, data, MaxLiveBytes, timeout.Token).ConfigureAwait(false);
            return data.ToArray();
        }
        catch (Exception error) when (IsSourceError(error))
        {
            return null;
        }
    }

    /// <summary>Applies only fresh trip updates for the selected route and boarding point.</summary>
    internal static LiveResult ReadLive(ReadOnlySpan<byte> payload, RouteSchedule route, string stop, DateTimeOffset now)
    {
        var feed = new ProtoReader(payload);
        var headerTime = 0L;
        while (feed.Read(out var field, out _, out var header))
        {
            if (field != 1) continue;
            var fields = new ProtoReader(header);
            while (fields.Read(out var key, out var scalar, out _))
            {
                if (key == 2 && scalar != 0) return new(null, null, []); // Differential snapshots need prior state.
                if (key == 3) headerTime = (long)scalar;
            }
            break;
        }
        if (!IsFresh(headerTime, now)) return new(null, null, []);

        DateTimeOffset? best = null;
        DateTimeOffset? updatedAt = null;
        var excluded = new HashSet<TripDay>();
        var calls = route.Calls[stop];
        feed = new ProtoReader(payload);
        while (feed.Read(out var field, out _, out var entity))
        {
            if (field != 2) continue;
            var entityFields = new ProtoReader(entity);
            while (entityFields.Read(out var key, out _, out var update))
            {
                if (key != 3) continue;
                var trip = ReadTrip(update, headerTime);
                if (!IsFresh(trip.Timestamp, now) ||
                    (trip.RouteId.Length > 0 ? !route.Route.SourceIds.Contains(trip.RouteId) : !route.Trips.ContainsKey(trip.Id)))
                    continue;

                if (trip.Relationship is 3 or 7) // Canceled or deleted.
                {
                    excluded.Add(new(trip.Id, trip.Day));
                    continue;
                }

                var stops = new ProtoReader(update);
                while (stops.Read(out var number, out _, out var rawStop))
                {
                    if (number != 2) continue;
                    var prediction = ReadStop(rawStop);
                    var scheduled = calls.Find(call => call.Trip.Id == trip.Id &&
                        (prediction.Sequence is null || prediction.Sequence == call.Sequence));
                    if (prediction.StopId.Length > 0 ? prediction.StopId != stop :
                        scheduled.Trip is null || prediction.Sequence is null)
                        continue;

                    if (prediction.Relationship == 1) // Skipped stop.
                    {
                        excluded.Add(new(trip.Id, trip.Day));
                        continue;
                    }
                    if (prediction.Relationship == 2) continue; // No data for this stop.

                    DateTimeOffset? arrival = null;
                    if (prediction.Time is long unix)
                        arrival = DateTimeOffset.FromUnixTimeSeconds(unix);
                    else if (prediction.Delay is int delay && trip.Day is { } day && scheduled.Trip is not null && scheduled.Arrival >= 0 &&
                        !route.Frequencies.Contains(trip.Id))
                        arrival = Midnight(day).AddSeconds(scheduled.Arrival + (long)delay);
                    if (arrival >= now && arrival <= now.AddDays(1) && (best is null || arrival < best))
                    {
                        best = arrival;
                        updatedAt = DateTimeOffset.FromUnixTimeSeconds(trip.Timestamp);
                    }
                }
            }
        }
        return new(best, updatedAt, excluded);
    }

    /// <summary>Accepts the GTFS recommended freshness window for trip updates, with slight clock-skew tolerance.</summary>
    private static bool IsFresh(long timestamp, DateTimeOffset now) =>
        timestamp >= now.ToUnixTimeSeconds() - 90 && timestamp <= now.ToUnixTimeSeconds() + 30;

    private sealed record LiveTrip(string Id, string RouteId, DateOnly? Day, int Relationship, long Timestamp);

    /// <summary>Extracts the GTFS TripDescriptor and update timestamp.</summary>
    private static LiveTrip ReadTrip(ReadOnlySpan<byte> update, long headerTime)
    {
        var fields = new ProtoReader(update);
        var id = "";
        var route = "";
        DateOnly? day = null;
        var relationship = 0;
        var timestamp = headerTime;
        while (fields.Read(out var key, out var scalar, out var descriptor))
        {
            if (key == 4) timestamp = (long)scalar;
            if (key != 1) continue;
            var trip = new ProtoReader(descriptor);
            while (trip.Read(out var descriptorKey, out var value, out var text))
            {
                switch (descriptorKey)
                {
                    case 1: id = Encoding.UTF8.GetString(text); break;
                    case 3 when DateOnly.TryParseExact(Encoding.UTF8.GetString(text), "yyyyMMdd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed): day = parsed; break;
                    case 4: relationship = (int)value; break;
                    case 5: route = Encoding.UTF8.GetString(text); break;
                }
            }
        }
        return new(id, route, day, relationship, timestamp);
    }

    private sealed record LiveStop(string StopId, int? Sequence, int Relationship, long? Time, int? Delay);

    /// <summary>Reads a stop evaluation, preferring an arrival event to a departure event.</summary>
    private static LiveStop ReadStop(ReadOnlySpan<byte> payload)
    {
        var fields = new ProtoReader(payload);
        var stopId = "";
        int? sequence = null;
        var relationship = 0;
        long? arrival = null;
        int? delay = null;
        long? departure = null;
        int? departureDelay = null;
        while (fields.Read(out var key, out var scalar, out var nested))
        {
            switch (key)
            {
                case 1: sequence = (int)scalar; break;
                case 2: (arrival, delay) = ReadEvent(nested); break;
                case 3: (departure, departureDelay) = ReadEvent(nested); break;
                case 4: stopId = Encoding.UTF8.GetString(nested); break;
                case 5: relationship = (int)scalar; break;
            }
        }
        return new(stopId, sequence, relationship, arrival ?? departure, delay ?? departureDelay);
    }

    /// <summary>Extracts the optional Unix time and signed delay from a GTFS StopTimeEvent.</summary>
    private static (long? Time, int? Delay) ReadEvent(ReadOnlySpan<byte> payload)
    {
        var fields = new ProtoReader(payload);
        long? time = null;
        int? delay = null;
        while (fields.Read(out var key, out var scalar, out _))
        {
            if (key == 1) delay = unchecked((int)scalar);
            if (key == 2) time = unchecked((long)scalar);
        }
        return (time, delay);
    }

    /// <summary>Reads the bounded protobuf wire fields needed by GTFS Realtime and skips unneeded types.</summary>
    private ref struct ProtoReader(ReadOnlySpan<byte> payload)
    {
        private ReadOnlySpan<byte> remaining = payload;

        /// <summary>Returns the next field number and its scalar or length-delimited value.</summary>
        internal bool Read(out int field, out ulong scalar, out ReadOnlySpan<byte> bytes)
        {
            field = 0;
            scalar = 0;
            bytes = [];
            if (remaining.IsEmpty) return false;
            var tag = Varint();
            field = checked((int)(tag >> 3));
            if (field == 0) throw new InvalidDataException("Etiqueta GTFS Realtime inválida.");
            switch (tag & 7)
            {
                case 0: scalar = Varint(); break;
                case 1: Take(8); break;
                case 2:
                    var length = Varint();
                    if (length > (ulong)remaining.Length) throw new InvalidDataException("Mensaje GTFS Realtime incompleto.");
                    bytes = Take((int)length);
                    break;
                case 5: Take(4); break;
                default: throw new InvalidDataException("Campo GTFS Realtime no compatible.");
            }
            return true;
        }

        /// <summary>Consumes a length-limited slice of the remaining payload.</summary>
        private ReadOnlySpan<byte> Take(int length)
        {
            if (length > remaining.Length) throw new InvalidDataException("Mensaje GTFS Realtime incompleto.");
            var result = remaining[..length];
            remaining = remaining[length..];
            return result;
        }

        /// <summary>Reads one unsigned protobuf varint using at most ten bytes.</summary>
        private ulong Varint()
        {
            ulong value = 0;
            for (var bit = 0; bit < 64 && !remaining.IsEmpty; bit += 7)
            {
                var next = remaining[0];
                remaining = remaining[1..];
                if (bit == 63 && next > 1) break;
                value |= (ulong)(next & 127) << bit;
                if (next < 128) return value;
            }
            throw new InvalidDataException("Campo numérico GTFS Realtime inválido.");
        }
    }
}
