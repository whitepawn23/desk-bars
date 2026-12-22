using System.IO;
using System.Text.Json;

namespace DesktopBars;

public partial class MainWindow
{
    /// <summary>Applies commands from the editor to the current dashboard session.</summary>
    private void OnEditorCommand(JsonElement command)
    {
        var action = String(command, "action");
        var value = command.TryGetProperty("value", out var property) ? property : default;
        var bar = command.TryGetProperty("barId", out var requested) && requested.ValueKind == JsonValueKind.Number &&
            requested.TryGetInt32(out var id) ? bars.Find(candidate => candidate.Id == id) : null;
        var widgetId = String(command, "widgetId");
        switch (action)
        {
            case "ready": break;
            case "addBar" when catalogReady: AddBar(); break;
            case "addBar": notice = "La biblioteca de widgets todavía está cargando."; break;
            case "renameBar" when bar is not null && String(command, "name")?.Trim() is { Length: > 0 and <= BarDefinition.MaxNameLength } name:
                if (bar.DisplayName != name)
                {
                    bar.Name = name;
                    return;
                }
                break;
            case "selectBar" when bar is not null:
                selected = bar;
                if (windows.TryGetValue(bar, out var selectedWindow)) selectedWindow.Locate();
                break;
            case "toggleBarLoaded" when bar is not null:
                bar.IsLoaded = !bar.IsLoaded;
                break;
            case "removeBar" when bar is not null: RemoveBar(bar); break;
            case "library": selected = null; break;
            case "openFolder": notice = WidgetFiles.OpenFolder(widgets.Folder); break;
            case "newWidget" when catalogReady: CreateWidget(String(command, "name"), String(command, "category")); return;
            case "newWidget": notice = "La biblioteca de widgets todavía está cargando."; break;
            case "editWidget":
                if (widgets.Items.FirstOrDefault(item => item.Id == widgetId) is { } source && WidgetFiles.CanEdit(source.SourcePath))
                {
                    var error = WidgetFiles.OpenSource(source.SourcePath);
                    if (error is not null) { notice = error; PostState(); }
                }
                return;
            case "configureWidget" when command.TryGetProperty("requestId", out var request) &&
                request.ValueKind == JsonValueKind.Number && request.TryGetInt32(out var requestId):
                SaveWidgetSettings(widgetId, value, requestId, bar, String(command, "instanceId"), String(command, "label"));
                break;
            case "removeWidgetInstance" when bar is not null && String(command, "instanceId") is { } instanceId:
                if (bar.WidgetInstances.FirstOrDefault(instance => instance.Id == instanceId) is { } removed)
                {
                    bar.ClearWidgetDimensions($"{removed.WidgetId}:{removed.Id}");
                    widgets.ForgetTileRequests(bar, $"{removed.WidgetId}:{removed.Id}");
                    bar.WidgetInstances = bar.WidgetInstances.Where(instance => instance.Id != instanceId).ToArray();
                    if (!bar.WidgetInstances.Any(instance => instance.WidgetId == removed.WidgetId))
                        SetAssignment(bar, removed.WidgetId, false);
                    widgets.PollBarWidgets(bars.Where(item => item.IsLoaded).ToArray());
                }
                break;
            case "loadWidgetChoices" when command.TryGetProperty("requestId", out var choiceRequest) &&
                choiceRequest.ValueKind == JsonValueKind.Number && choiceRequest.TryGetInt32(out var choiceRequestId):
                _ = LoadWidgetChoicesAsync(widgetId, String(command, "key"), String(command, "dependency"), choiceRequestId,
                    bar, String(command, "instanceId"));
                return;
            case "enableWidget": SetAvailability(widgetId, value.ValueKind == JsonValueKind.True); break;
            case "assignWidget" when bar is not null: SetAssignment(bar, widgetId, value.ValueKind == JsonValueKind.True); break;
            case "editBarClock" when bar is not null:
                EditBarClock(bar, command, value);
                if (String(command, "property") == "scale") return;
                break;
            case "moveWidget" when bar is not null:
                MoveAssignment(bar, widgetId, String(command, "targetWidgetId"),
                    command.TryGetProperty("after", out var after) && after.ValueKind == JsonValueKind.True);
                break;
            case "setWidgetScale" or "setWidgetWidth" when bar is not null && widgetId is not null:
                UpdateWidgetDimension(bar, widgetId, value, action == "setWidgetWidth");
                return;
            case "setBar" when bar is not null:
                SetBarProperty(bar, String(command, "property"), value);
                if (command.TryGetProperty("live", out var live) && live.ValueKind == JsonValueKind.True) return;
                break;
            case "setWindowsStartup" when IsBoolean(value):
                editor.Post(new { type = "windowsStartupResult", error = WindowsStartup.SetRegistered(value.GetBoolean()) });
                break;
            case "quit": ExitDeskBars(); return;
            default: return;
        }
        PostState();
    }

    /// <summary>Updates a visible tile's scale or width override without rebuilding the bar.</summary>
    private void UpdateWidgetDimension(BarDefinition bar, string tileId, JsonElement value, bool isWidth)
    {
        windows.TryGetValue(bar, out var window);
        if (window is not null && !window.HasWidgetTile(tileId)) return;

        if (isWidth && value.ValueKind == JsonValueKind.Null)
            bar.WidgetWidths.Remove(tileId);
        else if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var size))
        {
            if (isWidth && size is >= BarDefinition.MinimumWidgetWidth and <= BarDefinition.MaximumWidgetWidth)
                bar.WidgetWidths[tileId] = size;
            else if (!isWidth && size is >= 50 and <= 150)
                bar.WidgetScales[tileId] = size;
            else return;
        }
        else return;

        window?.ApplyWidgetDimensions(tileId);
        ScheduleSave();
    }

    /// <summary>Refreshes the library and opens a newly created source file for editing.</summary>
    private void CreateWidget(string? name, string? category)
    {
        var result = WidgetSourceFactory.Create(widgets.Folder, name, category);
        notice = result.Message;
        if (result.Path is { } path)
        {
            widgets.Refresh();
            ReconfigureBars();
            PostState();
            if (WidgetFiles.OpenSource(path) is { } error) { notice = error; PostState(); }
        }
        else PostState();
    }

    /// <summary>Validates all submitted values before applying settings and returning field errors.</summary>
    private void SaveWidgetSettings(string? widgetId, JsonElement value, int requestId, BarDefinition? bar, string? instanceId, string? label)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        if (value.ValueKind != JsonValueKind.Object ||
            (widgetId == ExchangeRateWidgetId && bar is null) ||
            widgets.Items.FirstOrDefault(item => item.Id == widgetId) is not { Settings.Count: > 0 } widget)
            errors[""] = "La configuración de este widget ya no está disponible.";
        else if (bar is not null && (!widget.SettingsPerBar || widgets.DisabledIds.Contains(widget.Id) ||
            (instanceId is not null && !bar.WidgetInstances.Any(instance => instance.Id == instanceId && instance.WidgetId == widget.Id))))
            errors[""] = "Esta asignación de widget ya no está disponible.";
        else
        {
            foreach (var field in widget.Settings.Where(field => field.PerInstance == (bar is not null)))
            {
                var error = WidgetConfiguration.Validate(field, String(value, field.Key), out var normalized, out _);
                if (error is not null) errors[field.Key] = error;
                else settings[field.Key] = normalized;
            }
            if (errors.Count == 0)
            {
                if (widget.SettingsPerBar && bar is not null)
                {
                    var title = widget.Id == ExchangeRateWidgetId
                        ? ExchangeRateLabel(settings)
                        : label?.Trim();
                    var instance = new BarWidgetInstance(instanceId ?? Guid.NewGuid().ToString("N"), widget.Id,
                        title is { Length: > 0 and <= 200 } ? title : widget.Name, settings);
                    bar.WidgetInstances = instanceId is null
                        ? [.. bar.WidgetInstances, instance]
                        : bar.WidgetInstances.Select(current => current.Id == instanceId ? instance : current).ToArray();
                    SetAssignment(bar, widget.Id, true);
                    widgets.PollBarWidgets(bars.Where(item => item.IsLoaded).ToArray());
                    if (windows.TryGetValue(bar, out var barWindow)) barWindow.Display();
                }
                else
                {
                    widgets.SetSettings(widget.Id, settings);
                    widgets.PollBarWidgets(bars.Where(item => item.IsLoaded).ToArray());
                    foreach (var window in windows.Values) window.Display();
                }
                ScheduleSave();
                notice = "Se guardó la configuración del widget.";
            }
        }
        editor.Post(new
        {
            type = "widgetConfiguration", requestId, errors
        });
    }

    /// <summary>Retrieves dropdown choices without blocking the dashboard thread.</summary>
    private async Task LoadWidgetChoicesAsync(string? widgetId, string? key, string? dependency, int requestId,
        BarDefinition? bar, string? instanceId)
    {
        var setting = widgets.Items.FirstOrDefault(item => item.Id == widgetId)?.Settings.FirstOrDefault(field => field.Key == key);
        if (setting?.Lookup is not { } lookup) return;

        try
        {
            // A draft has no tile to track. Only a saved assignment can put a loader on its own bar.
            var scope = bar is not null && bar.WidgetInstances.Any(instance => instance.Id == instanceId && instance.WidgetId == widgetId)
                ? widgets.TileRequestScope(bar, $"{widgetId}:{instanceId}")
                : null;
            var context = new DesktopBars.WidgetSdk.WidgetContext(DateTimeOffset.Now) { DataRequestScope = scope };
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var options = await Task.Run(() => lookup.LoadWithContextAsync is { } load
                ? load(context, dependency, deadline.Token)
                : lookup.LoadAsync(dependency, deadline.Token), deadline.Token);
            editor.Post(new { type = "widgetChoices", requestId, options });
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine(error);
            editor.Post(new { type = "widgetChoices", requestId, error = "Las opciones no están disponibles. Cierra esta lista y vuelve a intentarlo." });
        }
    }

    /// <summary>Applies a known layout property after validating the submitted JSON value.</summary>
    private static void SetBarProperty(BarDefinition bar, string? property, JsonElement value)
    {
        var integer = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : -1;
        switch (property)
        {
            case "placement" when Enum.IsDefined(typeof(BarPlacement), integer):
                bar.Placement = (BarPlacement)integer;
                break;
            case "monitorId" when value.ValueKind == JsonValueKind.String && bar.IsVertical:
                var monitorId = value.GetString();
                if (ScreenPlacement.Displays.Any(display => string.Equals(display.Id, monitorId, StringComparison.Ordinal)))
                    bar.DockMonitorId = monitorId;
                break;
            case "locked" when IsBoolean(value): bar.Locked = value.GetBoolean(); break;
            case "compactWidgets" when IsBoolean(value): bar.SelectPresentation(value.GetBoolean()); break;
            case "showWidgetSeparators" when IsBoolean(value): bar.ShowWidgetSeparators = value.GetBoolean(); break;
            case "allowTaskbarOverlay" when IsBoolean(value): bar.AllowTaskbarOverlay = value.GetBoolean(); break;
            case "showBackground" when IsBoolean(value): bar.ShowBackground = value.GetBoolean(); break;
            case "showBorder" when IsBoolean(value): bar.ShowBorder = value.GetBoolean(); break;
            case "backgroundColor" when value.ValueKind == JsonValueKind.String: bar.BackgroundColor = value.GetString()!; break;
            case "borderColor" when value.ValueKind == JsonValueKind.String: bar.BorderColor = value.GetString()!; break;
            case "backgroundOpacity" when integer is >= 0 and <= 100: bar.BackgroundOpacity = integer; break;
            case "cornerRadius" when integer is >= 0 and <= 20: bar.CornerRadius = integer; break;
            case "scale" when integer is >= BarDefinition.MinimumBarScale and <= BarDefinition.MaximumBarScale:
                bar.BarScale = integer;
                break;
            case "height" when value.ValueKind == JsonValueKind.Null: bar.BarHeight = null; break;
            case "height" when integer is >= BarDefinition.MinimumBarHeight and <= BarDefinition.MaximumBarHeight:
                bar.BarHeight = integer;
                break;
        }
    }

    /// <summary>Checks whether the wire value is a JSON Boolean.</summary>
    private static bool IsBoolean(JsonElement value) => value.ValueKind is JsonValueKind.True or JsonValueKind.False;

    /// <summary>Reads a named string property and returns null when it is absent or another type.</summary>
    private static string? String(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Sends the current bars and widget metadata in the editor's wire format.</summary>
    private void PostState()
    {
        if (!editor.CanPost) return;
        // Keep the dashboard responsive while Roslyn builds the initial catalog off-thread.
        // The catalog is mutable during that phase, so publish a lightweight loading snapshot.
        var available = catalogReady
            ? widgets.Available.ToDictionary(widget => widget.Id, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, WidgetInfo>(StringComparer.OrdinalIgnoreCase);
        editor.Post(new
        {
            version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3),
            startsWithWindows = WindowsStartup.IsRegistered(),
            selectedId = selected?.Id,
            monitors = ScreenPlacement.Displays.Select(display => new
            {
                display.Id, display.Number, display.IsPrimary,
                display.Screen.Width, display.Screen.Height
            }),
            bars = bars.Select(bar => new
            {
                bar.Id, Name = bar.DisplayName, bar.Placement, bar.IsLoaded, bar.AllowTaskbarOverlay, bar.Locked,
                monitorId = bar.DockMonitorId,
                height = bar.BarHeight,
                scale = bar.BarScale,
                autoHeight = GetAutomaticHeight(bar),
                bar.WidgetScales, bar.WidgetWidths, bar.WidgetIds, bar.Clocks, bar.WidgetInstances, bar.CompactWidgets, bar.ShowWidgetSeparators,
                widgetWidthMetrics = windows.TryGetValue(bar, out var widthWindow) ? widthWindow.GetWidgetWidthMetrics() : null,
                widgetCount = CountBarWidgets(bar, available),
                bar.ShowBackground, bar.BackgroundColor, bar.BackgroundOpacity,
                bar.ShowBorder, bar.BorderColor, bar.CornerRadius
            }),
            widgets = !catalogReady ? Array.Empty<object>() : widgets.Items.Select(widget => (object)new
            {
                widget.Id, widget.Name, widget.Category, widget.Description, widget.Tooltip, widget.Accent, widget.SettingsPerBar,
                clockZones = widget.Clock?.Zones,
                clockSupportsSeconds = widget.Clock is { ReadConfigured: null, ReadWithSeconds: not null },
                settings = widget.Settings.Select(field => new
                {
                    field.Key, field.Label, field.Placeholder, field.Required, field.Options, field.PerInstance,
                    lookup = field.Lookup is { } lookup ? new { lookup.DependsOn } : null,
                    kind = field.Kind.ToString().ToLowerInvariant(), field.Minimum, field.Maximum, field.Step,
                    maxLength = WidgetConfiguration.MaxInputLength(field), field.Unit,
                    value = widgets.GetSettings(widget.Id).GetValueOrDefault(field.Key) ?? field.DefaultValue
                }),
                file = Path.GetFileName(widget.SourcePath),
                editable = WidgetFiles.CanEdit(widget.SourcePath),
                enabled = !widgets.DisabledIds.Contains(widget.Id),
                assigned = bars.Count(bar => bar.WidgetIds.Contains(widget.Id, StringComparer.OrdinalIgnoreCase))
            }).ToArray(),
            error = catalogReady ? widgets.Error : null,
            loadingWidgets = !catalogReady,
            notice
        });
        notice = null;
    }

    /// <summary>Counts visible readouts, including each clock represented on the bar.</summary>
    private static int CountBarWidgets(BarDefinition bar, IReadOnlyDictionary<string, WidgetInfo> available)
    {
        var count = 0;
        foreach (var id in bar.WidgetIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!available.TryGetValue(id, out var widget)) continue;
            if (widget.SettingsPerBar)
            {
                count += bar.WidgetInstances.Count(instance => instance.WidgetId == widget.Id);
                continue;
            }
            count += widget.Clock is null ? 1 : (bar.Clocks ?? []).Count(clock =>
                string.Equals(clock.WidgetId, id, StringComparison.OrdinalIgnoreCase));
        }
        return count;
    }
}
