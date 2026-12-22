using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using DesktopBars.WidgetSdk;
using FileStamp = (System.DateTime Modified, long Size);

namespace DesktopBars;

/// <summary>Validated widget metadata used by the library and bar renderer.</summary>
internal sealed record WidgetInfo(string Id, string Name, string Category, string Description, string Tooltip, string Accent,
    string SourcePath, IReadOnlyList<WidgetSetting> Settings, int RefreshSeconds, ImageSource? Icon,
    IReadOnlyDictionary<string, ImageSource> ReadingIcons, WidgetClock? Clock, bool SettingsPerBar,
    WidgetPresentation Presentation);

/// <summary>The most recent activity within a widget's current resource scope.</summary>
internal sealed record WidgetActivityState(string Scope, string Id, DateTimeOffset Time, bool Unread);

/// <summary>Discovers widget files, retains working versions during edits, and publishes readings for visible widgets.</summary>
internal sealed class WidgetCatalog : IDisposable
{
    private readonly Dictionary<string, LoadedFile> files = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, WidgetPlugin> plugins = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(BarDefinition Bar, string Id), WidgetPlugin> barPlugins = new();

    // A null bar denotes work shared by all tiles for the widget ID. A bar key uses the rendered tile ID.
    private readonly Dictionary<(BarDefinition? Bar, string TileId), (Task Task, long Started)> trackedWork = new();

    private readonly Dictionary<(BarDefinition? Bar, string TileId), WidgetRequestState> tileRequests = new();

    internal event Action<string, BarDefinition, string, WidgetReading>? BarNotification;
    internal event Action? LoadingWorkStarted;
    private bool activityDelivered;

    /// <summary>The local library directory beside the application executable.</summary>
    internal string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "Widgets");
    /// <summary>The validated widgets currently in the library.</summary>
    internal IReadOnlyList<WidgetInfo> Items { get; private set; } = [];
    /// <summary>Widgets excluded from assignment and polling.</summary>
    internal HashSet<string> DisabledIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Persisted widget settings keyed by widget ID.</summary>
    internal Dictionary<string, Dictionary<string, string>> Settings { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Persisted unread activity keyed by widget ID.</summary>
    internal Dictionary<string, WidgetActivityState> ActivityStates { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Enabled widgets available for a bar.</summary>
    internal IEnumerable<WidgetInfo> Available => Items.Where(widget => !DisabledIds.Contains(widget.Id));
    /// <summary>The current discovery or loading error shown by the editor.</summary>
    internal string? Error { get; private set; }

    /// <summary>Reconciles files with the library and reports whether the visible catalog changed.</summary>
    internal bool Refresh()
    {
        FileInfo[] found;
        try
        {
            Directory.CreateDirectory(Folder);
            found = new DirectoryInfo(Folder).EnumerateFiles()
                .Where(file => WidgetFactory.FormatOf(file.Name) is not null)
                .ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            var changedError = Error != "La carpeta Widgets no está disponible.";
            Error = "La carpeta Widgets no está disponible.";
            return changedError;
        }

        var changed = Error == "La carpeta Widgets no está disponible.";
        var paths = found.Select(file => file.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in files.Keys.Where(path => !paths.Contains(path)).ToArray())
        {
            files[path].Plugin?.Dispose();
            files.Remove(path);
            changed = true;
        }

        foreach (var file in found)
        {
            FileStamp signature;
            try { signature = (file.LastWriteTimeUtc, file.Length); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            if (files.TryGetValue(file.FullName, out var previous) && previous.Signature == signature &&
                previous.IncludeStamp == WidgetFactory.GetStamp(previous.IncludePath))
                continue;

            var loaded = WidgetFactory.Load(file.FullName, signature, WidgetFactory.FormatOf(file.Name)!.Value);
            if (loaded.Plugin is null && previous?.Plugin is { } working)
                loaded = loaded with { Plugin = working };
            else
                previous?.Plugin?.Dispose();
            files[file.FullName] = loaded;
            changed = true;
        }

        if (!changed) return false;

        DisposeBarPlugins();
        plugins = new Dictionary<string, WidgetPlugin>(StringComparer.OrdinalIgnoreCase);
        var errorMessage = files.Values.Select(file => file.Error).FirstOrDefault(error => error is not null);
        foreach (var file in files.OrderBy(file => WidgetFactory.FormatOf(file.Key))
                     .ThenBy(file => file.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (file.Value.Plugin is not { } plugin) continue;
            if (!plugins.TryAdd(plugin.Info.Id, plugin))
                errorMessage ??= $"{Path.GetFileName(file.Key)} usa un identificador de widget que ya está cargado.";
            else
            {
                plugin.DataRequestStarted = NotifyLoadingWorkStarted;
                plugin.Configure(Settings.GetValueOrDefault(plugin.Info.Id));
            }
        }

        Items = plugins.Values.Select(plugin => plugin.Info).ToArray();
        Error = errorMessage;
        return true;
    }

    /// <summary>Schedules eligible readings and forwards any newly published activity or notifications.</summary>
    internal bool Poll(IEnumerable<string> visibleIds, Action<string, WidgetReading> notify,
        Action<string, WidgetActivity, Action> notifyActivity)
    {
        var context = new WidgetContext(DateTimeOffset.Now);
        var activityChanged = activityDelivered;
        activityDelivered = false;
        foreach (var id in visibleIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (DisabledIds.Contains(id) || !plugins.TryGetValue(id, out var plugin) || plugin.Action is not null ||
                plugin.Info.Clock is not null || plugin.Info.SettingsPerBar ||
                !plugin.Update(context))
                continue;

            if (plugin.Reading.Notification is not null || plugin.Reading.NotificationItems is not null)
                notify(id, plugin.Reading);
            if (plugin.Reading.Activity is { } activity)
                activityChanged |= ObserveActivity(id, activity, delivered => notifyActivity(id, activity, delivered));
        }
        return activityChanged;
    }

    /// <summary>Returns the latest published reading for a widget.</summary>
    internal WidgetReading Read(string id) =>
        plugins.TryGetValue(id, out var plugin) ? plugin.Reading : new("—", Detail: "Widget no disponible");

    /// <summary>Invalidates work for one configured, automatic library widget.</summary>
    internal bool RequestReading(string id)
    {
        if (!plugins.TryGetValue(id, out var plugin) || DisabledIds.Contains(id) || !plugin.Configuration.Ready ||
            plugin.Action is not null || plugin.Info.Clock is not null || plugin.Info.SettingsPerBar) return false;
        plugin.RequestReading();
        return true;
    }

    internal bool HasRequestedRead(string id) =>
        !DisabledIds.Contains(id) && plugins.GetValueOrDefault(id)?.HasRequestedRead == true;

    /// <summary>Expires readings for widgets that no loaded bar currently uses.</summary>
    internal void ResetForNextActivation(IEnumerable<string> ids)
    {
        foreach (var id in ids.Distinct(StringComparer.OrdinalIgnoreCase))
            if (plugins.TryGetValue(id, out var plugin)) plugin.ResetForNextActivation();
    }

    /// <summary>Polls one independent instance per configured bar assignment, removing inactive instances.</summary>
    internal void PollBarWidgets(IReadOnlyList<BarDefinition> bars)
    {
        var context = new WidgetContext(DateTimeOffset.Now);
        var active = new HashSet<(BarDefinition Bar, string Id)>();
        foreach (var bar in bars)
        foreach (var instance in bar.WidgetInstances)
        {
            var id = instance.WidgetId;
            if (!bar.WidgetIds.Contains(id, StringComparer.OrdinalIgnoreCase) || DisabledIds.Contains(id) ||
                !plugins.TryGetValue(id, out var prototype) || !prototype.Info.SettingsPerBar) continue;
            var key = (bar, instance.Id);
            active.Add(key);
            if (!barPlugins.TryGetValue(key, out var plugin))
            {
                plugin = prototype.CreateBarInstance();
                plugin.DataRequestStarted = NotifyLoadingWorkStarted;
                barPlugins.Add(key, plugin);
            }
            plugin.Configure(instance.Settings, prototype.Configuration.Values);
            if (plugin.Update(context) && (plugin.Reading.Notification is not null || plugin.Reading.NotificationItems is not null))
                BarNotification?.Invoke(prototype.Info.Id, bar, instance.Id, plugin.Reading);
        }
        foreach (var key in barPlugins.Keys.Where(key => !active.Contains(key)).ToArray())
        {
            barPlugins.Remove(key, out var plugin);
            plugin?.Dispose();
        }
    }

    /// <summary>Looks up a per-bar reading without borrowing data from another bar.</summary>
    internal WidgetReading ReadBarWidget(BarDefinition bar, string id) =>
        barPlugins.TryGetValue((bar, id), out var plugin) ? plugin.Reading :
            new("—", Detail: "Configura este widget en la pestaña Widgets de la barra.") { Status = WidgetReadingStatus.NotLive };

    /// <summary>Tracks asynchronous work outside polling, shared or scoped to a tile.</summary>
    internal void TrackLoading(string tileId, Task? work, BarDefinition? bar = null)
    {
        var key = (bar, tileId);
        if (work is null || work.IsCompleted)
        {
            trackedWork.Remove(key);
            return;
        }
        if (trackedWork.TryGetValue(key, out var previous) && ReferenceEquals(previous.Task, work)) return;
        trackedWork[key] = (work, Stopwatch.GetTimestamp());
        NotifyLoadingWorkStarted();
    }

    /// <summary>Whether the loader timer needs to keep checking for work.</summary>
    internal bool HasPendingLoads
    {
        get
        {
            foreach (var key in trackedWork.Where(item => item.Value.Task.IsCompleted).Select(item => item.Key).ToArray())
                trackedWork.Remove(key);
            return trackedWork.Count != 0 || tileRequests.Values.Any(request => request.IsLoading) || plugins.Values.Any(plugin => plugin.HasPendingRead) ||
                barPlugins.Values.Any(plugin => plugin.HasPendingRead);
        }
    }

    /// <summary>Resolves the loading state for the assignment that provides the value.</summary>
    internal bool IsLoading(BarDefinition bar, string tileId, string widgetId, string? instanceId) =>
        tileRequests.GetValueOrDefault((bar, tileId))?.IsLoading == true ||
        tileRequests.GetValueOrDefault((null, widgetId))?.IsLoading == true ||
        HasVisibleWork((bar, tileId)) || HasVisibleWork((null, widgetId)) ||
        (instanceId is null
            ? plugins.GetValueOrDefault(widgetId)?.IsLoading == true
            : barPlugins.GetValueOrDefault((bar, instanceId))?.IsLoading == true);

    internal bool HasCompletedRead(BarDefinition bar, string widgetId, string? instanceId) =>
        instanceId is null
            ? plugins.GetValueOrDefault(widgetId)?.HasCompletedRead == true
            : barPlugins.GetValueOrDefault((bar, instanceId))?.HasCompletedRead == true;

    private bool HasVisibleWork((BarDefinition? Bar, string TileId) key) =>
        trackedWork.TryGetValue(key, out var work) && !work.Task.IsCompleted &&
        Stopwatch.GetElapsedTime(work.Started) >= TimeSpan.FromMilliseconds(160);

    /// <summary>Reads a widget's current tooltip text without starting a read or action.</summary>
    internal string? ReadTooltip(string id) =>
        plugins.TryGetValue(id, out var plugin) ? plugin.ReadTooltip() : null;

    /// <summary>Checks whether the current reading matches an unread item.</summary>
    internal bool HasUnreadActivity(string id) =>
        Read(id).Activity is { } activity && ActivityStates.GetValueOrDefault(id) is { Unread: true } saved &&
        SameScope(saved, activity) && saved.Id == activity.Id;

    /// <summary>Acknowledges the current activity item when it is displayed to the user.</summary>
    internal bool MarkActivitySeen(string id)
    {
        if (!HasUnreadActivity(id)) return false;
        ActivityStates[id] = ActivityStates[id] with { Unread = false };
        return true;
    }

    /// <summary>Persists a new item and notifies once when the same resource reports newer activity.</summary>
    private bool ObserveActivity(string id, WidgetActivity activity, Action<Action> notify)
    {
        if (ActivityStates.GetValueOrDefault(id) is not { } previous || !SameScope(previous, activity))
        {
            ActivityStates[id] = new(activity.Scope, activity.Id, activity.Time, Unread: false);
            return true;
        }
        if (previous.Id == activity.Id || activity.Time < previous.Time) return false;

        notify(() =>
        {
            if (!ActivityStates.TryGetValue(id, out var current) || !SameScope(current, activity) ||
                current.Id == activity.Id || current.Time > activity.Time) return;
            ActivityStates[id] = new(activity.Scope, activity.Id, activity.Time, Unread: true);
            activityDelivered = true;
        });
        return false;
    }

    /// <summary>Checks whether a saved item and a reading refer to the same configured resource.</summary>
    private static bool SameScope(WidgetActivityState state, WidgetActivity activity) =>
        string.Equals(state.Scope, activity.Scope, StringComparison.OrdinalIgnoreCase);

    /// <summary>Binds the current validated configuration to a widget's click action.</summary>
    internal WidgetAction? GetAction(string id, BarDefinition? bar = null, string? tileId = null)
    {
        if (!plugins.TryGetValue(id, out var plugin) || plugin.Action is not { } action)
            return null;
        if (action.RunWithContextAsync is not { } run)
            return action;

        var configuration = plugin.Configuration;
        var context = new WidgetContext(DateTimeOffset.Now)
        {
            Settings = configuration.Values,
            Parameters = configuration.Parameters,
            DataRequestScope = bar is not null && tileId is not null ? TileRequestScope(bar, tileId) : null
        };
        return action with
        {
            RunAsync = (progress, token) => configuration.Ready
                ? run(context, progress, token)
                : Task.FromException<WidgetActionResult>(new InvalidOperationException("Configura este widget en la biblioteca."))
        };
    }

    /// <summary>Gets a factory for provider requests that outlive or bypass ordinary polling.</summary>
    internal Func<IDisposable?> TileRequestScope(BarDefinition? bar, string tileId)
    {
        var key = (bar, tileId);
        if (!tileRequests.TryGetValue(key, out var state))
            tileRequests.Add(key, state = new());
        return () => state.Begin(NotifyLoadingWorkStarted);
    }

    internal void ForgetTileRequests(BarDefinition bar, string? tileId = null)
    {
        foreach (var key in tileRequests.Keys.Where(key => key.Bar == bar && (tileId is null || key.TileId == tileId)).ToArray())
            tileRequests.Remove(key);
    }

    private void NotifyLoadingWorkStarted() => LoadingWorkStarted?.Invoke();

    /// <summary>Creates the configured context used to render the selected clock zone.</summary>
    internal WidgetContext ClockContext(string id, DateTimeOffset now)
    {
        var configuration = plugins[id].Configuration;
        return new(now) { Settings = configuration.Values, Parameters = configuration.Parameters };
    }

    /// <summary>Stores validated values and applies them to the loaded widget.</summary>
    internal void SetSettings(string id, Dictionary<string, string>? values)
    {
        if (values is null) Settings.Remove(id);
        else Settings[id] = values;
        if (plugins.TryGetValue(id, out var plugin))
            plugin.Configure(values);
    }

    /// <summary>Returns the effective normalized settings for a library entry.</summary>
    internal IReadOnlyDictionary<string, string> GetSettings(string id) => plugins[id].Configuration.Values;

    /// <inheritdoc/>
    public void Dispose()
    {
        trackedWork.Clear();
        tileRequests.Clear();
        DisposeBarPlugins();
        foreach (var file in files.Values) file.Plugin?.Dispose();
    }

    /// <summary>Releases bar instances before refreshing or unloading their widget assemblies.</summary>
    private void DisposeBarPlugins()
    {
        foreach (var plugin in barPlugins.Values) plugin.Dispose();
        barPlugins.Clear();
    }
}
