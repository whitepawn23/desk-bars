using System.Diagnostics;
using System.Runtime.Loader;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Owns one widget instance, its validated configuration, and the lifetime of its background readings.</summary>
internal sealed class WidgetPlugin(AssemblyLoadContext? context,
    IDeskBarsWidget widget, WidgetInfo info, WidgetAction? action) : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private Task<WidgetReading>? pending;
    // Replacing this state on reconfiguration leaves outstanding leases attached to the old assignment.
    private WidgetRequestState requests = new();

    internal Action? DataRequestStarted { private get; set; }
    private bool discardPending;
    internal bool HasRequestedRead { get; private set; }
    private long? lastStarted;
    private DateTimeOffset? retryAfter;
    private IReadOnlyDictionary<string, string>? savedSettings;
    private IReadOnlyDictionary<string, string>? savedLibrarySettings;

    /// <summary>The immutable metadata obtained when this instance was loaded.</summary>
    internal WidgetInfo Info { get; } = info;
    /// <summary>The click action declared by this widget instance.</summary>
    internal WidgetAction? Action { get; } = action;
    /// <summary>The current validated configuration snapshot.</summary>
    internal WidgetConfiguration Configuration { get; private set; } = null!;
    /// <summary>The last reading accepted by the catalog thread.</summary>
    internal WidgetReading Reading { get; private set; } = new("—", Detail: "Esperando datos del widget");

    /// <summary>Whether the active configuration is reading asynchronously.</summary>
    internal bool HasPendingRead => requests.IsLoading || (!widget.ReportsDataRequests && HasRunningRead);

    private bool HasRunningRead => !discardPending && pending is { IsCompleted: false };

    /// <summary>Lets the dispatcher publish a completed reading between ordinary polling ticks.</summary>
    internal bool HasCompletedRead => (!discardPending || HasRequestedRead) && pending is { IsCompleted: true };

    /// <summary>Debounces brief reads and avoids replacing cached values during short refreshes.</summary>
    internal bool IsLoading => requests.IsLoading || !widget.ReportsDataRequests && HasRunningRead && lastStarted is { } started &&
        Stopwatch.GetElapsedTime(started) >= TimeSpan.FromMilliseconds(
            string.IsNullOrWhiteSpace(Reading.Value) || Reading.Value == "—" ? 160 : 400);

    /// <summary>Clears a stale reading so the next visible activation performs a fresh asynchronous read.</summary>
    internal void ResetForNextActivation()
    {
        discardPending = pending is not null;
        HasRequestedRead = false;
        requests = new();
        Reading = Action is null ? new("—", Detail: "Esperando datos del widget") : new("Listo");
        lastStarted = null;
        retryAfter = null;
    }

    /// <summary>Instantiates the same plugin type with independent state and the original library metadata.</summary>
    internal WidgetPlugin CreateBarInstance() =>
        new(null, (IDeskBarsWidget)Activator.CreateInstance(widget.GetType())!, Info, null);

    /// <summary>Reads live tooltip text with the catalog metadata as a fallback.</summary>
    internal string ReadTooltip()
    {
        try
        {
            var text = widget.Tooltip;
            return string.IsNullOrWhiteSpace(text) ? Info.Tooltip : text;
        }
        catch (Exception error)
        {
            Debug.WriteLine(error);
            return Info.Tooltip;
        }
    }

    /// <summary>Resolves settings and invalidates any reading from the previous configuration.</summary>
    internal void Configure(Dictionary<string, string>? values, IReadOnlyDictionary<string, string>? libraryValues = null)
    {
        if (Configuration is not null && ReferenceEquals(values, savedSettings) &&
            ReferenceEquals(libraryValues, savedLibrarySettings)) return;
        savedSettings = values;
        savedLibrarySettings = libraryValues;
        if (values is not null)
        {
            try { widget.MigrateSettings(values); }
            catch (Exception error) { Debug.WriteLine(error); }
        }
        var combined = values;
        if (libraryValues is not null)
        {
            combined = new(libraryValues);
            foreach (var (key, value) in values ?? []) combined[key] = value;
        }
        Configuration = WidgetConfiguration.Resolve(Info.Settings, Info.RefreshSeconds, combined);
        // A read already in progress owns the previous settings snapshot. Let it finish without publishing it.
        discardPending = true;
        HasRequestedRead = false;
        requests = new();
        lastStarted = null;
        retryAfter = null;
        var location = Info.SettingsPerBar ? "la pestaña Widgets de la barra" : "la biblioteca de widgets";
        Reading = Action is not null && Configuration.Ready
            ? new("Listo")
            : new("—", Detail: Configuration.Ready ? "Esperando datos del widget" : $"Configura este widget en {location}.");
    }

    /// <summary>Starts a fresh reading on the next update while preserving the last published reading.</summary>
    internal void RequestReading()
    {
        discardPending = pending is not null;
        HasRequestedRead = true;
        lastStarted = null;
        retryAfter = null;
    }

    /// <summary>Publishes a completed reading and starts another when its interval and backoff permit.</summary>
    internal bool Update(WidgetContext context)
    {
        if (pending is { IsCompleted: false }) return false;
        var published = !discardPending && pending is not null;
        if (pending is { } finished && published)
        {
            Reading = finished.IsCompletedSuccessfully ? finished.Result : new("—", Detail: "Widget no disponible");
            retryAfter = Reading.RetryAfter;
            HasRequestedRead = false;
        }
        pending = null;
        discardPending = false;

        if (!Configuration.Ready || retryAfter > context.LocalTime ||
            (lastStarted is { } last && Stopwatch.GetElapsedTime(last).TotalSeconds < Configuration.RefreshSeconds))
            return published;

        lastStarted = Stopwatch.GetTimestamp();
        var token = stop.Token;
        var requestState = requests;
        var input = context with
        {
            Settings = Configuration.Values, Parameters = Configuration.Parameters,
            DataRequestScope = () => requestState.Begin(DataRequestStarted)
        };
        pending = Task.Run(async () =>
        {
            try { return await widget.ReadAsync(input, token).ConfigureAwait(false) ?? new("—"); }
            catch (Exception) { return new WidgetReading("—", Detail: "No se pudo actualizar el widget."); }
        }, token);
        return published;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        var reading = pending;
        _ = Task.Run(async () =>
        {
            try { await stop.CancelAsync(); }
            catch (AggregateException) { }
            try { if (reading is not null) await reading.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            finally
            {
                DisposeWidget(widget);
                stop.Dispose();
                context?.Unload();
            }
        });
    }

    /// <summary>Releases optional resources owned by a plugin without interrupting other widgets.</summary>
    internal static void DisposeWidget(IDeskBarsWidget? widget)
    {
        try { (widget as IDisposable)?.Dispose(); }
        catch (Exception error) { Debug.WriteLine(error); }
    }
}
