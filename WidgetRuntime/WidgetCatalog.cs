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
            var changedError = Error != "The Widgets folder is unavailable.";
            Error = "The Widgets folder is unavailable.";
            return changedError;
        }

        var changed = Error == "The Widgets folder is unavailable.";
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
                errorMessage ??= $"{Path.GetFileName(file.Key)} uses a widget ID that is already loaded.";
            else
                plugin.Configure(Settings.GetValueOrDefault(plugin.Info.Id));
        }

        Items = plugins.Values.Select(plugin => plugin.Info).ToArray();
        Error = errorMessage;
        return true;
    }

    /// <summary>Schedules eligible readings and forwards any newly published activity or notifications.</summary>
    internal bool Poll(IEnumerable<string> visibleIds, Action<WidgetNotification> notify)
    {
        var context = new WidgetContext(DateTimeOffset.Now);
        var activityChanged = false;
        foreach (var id in visibleIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (DisabledIds.Contains(id) || !plugins.TryGetValue(id, out var plugin) || plugin.Action is not null ||
                plugin.Info.Clock is not null || plugin.Info.SettingsPerBar ||
                !plugin.Update(context))
                continue;

            if (plugin.Reading.Notification is { } notification)
                notify(notification);
            if (plugin.Reading.Activity is { } activity)
                activityChanged |= ObserveActivity(id, activity, notify);
        }
        return activityChanged;
    }

    /// <summary>Returns the latest published reading for a widget.</summary>
    internal WidgetReading Read(string id) =>
        plugins.TryGetValue(id, out var plugin) ? plugin.Reading : new("—", Detail: "Widget unavailable");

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
                barPlugins.Add(key, plugin = prototype.CreateBarInstance());
            plugin.Configure(instance.Settings, prototype.Configuration.Values);
            plugin.Update(context);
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
            new("—", Detail: "Configure this widget in the bar's Widgets tab.") { Status = WidgetReadingStatus.NotLive };

    /// <summary>Whether any tile may need to switch from its initial placeholder to a loader.</summary>
    internal bool HasPendingFirstReads => plugins.Values.Any(plugin => plugin.HasPendingFirstRead) ||
        barPlugins.Values.Any(plugin => plugin.HasPendingFirstRead);

    /// <summary>Reports whether an initial read is pending for a shared widget or a bar instance.</summary>
    internal bool IsLoading(BarDefinition bar, string widgetId, string? instanceId) =>
        instanceId is null
            ? plugins.GetValueOrDefault(widgetId)?.IsLoading == true
            : barPlugins.GetValueOrDefault((bar, instanceId))?.IsLoading == true;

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
    private bool ObserveActivity(string id, WidgetActivity activity, Action<WidgetNotification> notify)
    {
        if (ActivityStates.GetValueOrDefault(id) is not { } previous || !SameScope(previous, activity))
        {
            ActivityStates[id] = new(activity.Scope, activity.Id, activity.Time, Unread: false);
            return true;
        }
        if (previous.Id == activity.Id || activity.Time < previous.Time) return false;

        ActivityStates[id] = new(activity.Scope, activity.Id, activity.Time, Unread: true);
        notify(activity.Notification);
        return true;
    }

    /// <summary>Checks whether a saved item and a reading refer to the same configured resource.</summary>
    private static bool SameScope(WidgetActivityState state, WidgetActivity activity) =>
        string.Equals(state.Scope, activity.Scope, StringComparison.OrdinalIgnoreCase);

    /// <summary>Binds the current validated configuration to a widget's click action.</summary>
    internal WidgetAction? GetAction(string id)
    {
        if (!plugins.TryGetValue(id, out var plugin) || plugin.Action is not { } action)
            return null;
        if (action.RunWithContextAsync is not { } run)
            return action;

        var configuration = plugin.Configuration;
        var context = new WidgetContext(DateTimeOffset.Now)
        {
            Settings = configuration.Values,
            Parameters = configuration.Parameters
        };
        return action with
        {
            RunAsync = (progress, token) => configuration.Ready
                ? run(context, progress, token)
                : Task.FromException<WidgetActionResult>(new InvalidOperationException("Configure this widget in the library."))
        };
    }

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
