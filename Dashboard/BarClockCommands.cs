using System.Text.Json;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

public partial class MainWindow
{
    private const string TimeWidgetId = "example.local-time";
    private const string LegacyClockId = "world-clock";

    /// <summary>Imports the original local and world clock assignments into each bar's own clock list.</summary>
    private static bool ImportClockAssignments(DesktopSettings settings)
    {
        var changed = false;
        foreach (var bar in settings.Bars)
        {
            if (bar.Clocks is not null) continue;
            var ids = bar.WidgetIds.Where(IsClockAssignment).ToArray();
            if (ids.Length == 0) continue;

            var clocks = new List<BarClock>();
            foreach (var id in ids)
            {
                var local = id.Equals(TimeWidgetId, StringComparison.OrdinalIgnoreCase);
                var zone = settings.WidgetSettings?.GetValueOrDefault(id)?.GetValueOrDefault("timeZone");
                if (string.IsNullOrWhiteSpace(zone) && !local) continue;
                clocks.Add(new(Guid.NewGuid(), TimeWidgetId, string.IsNullOrWhiteSpace(zone) ? "local" : zone, bar.GetWidgetScale(id), null));
            }
            bar.Clocks = clocks.ToArray();
            bar.WidgetIds = bar.WidgetIds.Select(id => IsClockAssignment(id) ? TimeWidgetId : id)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            bar.WidgetScales.Remove(TimeWidgetId);
            bar.WidgetScales.Remove(LegacyClockId);
            changed = true;
        }
        return changed;
    }

    /// <summary>Identifies the current clock widget and its retired library entry.</summary>
    private static bool IsClockAssignment(string id) => id.Equals(TimeWidgetId, StringComparison.OrdinalIgnoreCase) ||
        id.Equals(LegacyClockId, StringComparison.OrdinalIgnoreCase);

    /// <summary>Edits only the chosen clock within the assigned bar, then refreshes the affected display.</summary>
    private void EditBarClock(BarDefinition bar, JsonElement command, JsonElement value)
    {
        var widgetId = String(command, "widgetId");
        if (widgetId is null ||
            widgets.Available.FirstOrDefault(widget => widget.Id == widgetId)?.Clock is not { } clockWidget)
            return;

        var assigned = bar.WidgetIds.Contains(widgetId, StringComparer.OrdinalIgnoreCase);
        var clocks = (bar.Clocks ?? []).ToList();
        var clockId = String(command, "clockId");
        var property = String(command, "property");
        if (property == "add")
        {
            if (FindClockZone(clockWidget, value) is not { } zone) return;
            clocks.Add(new(Guid.NewGuid(), widgetId, zone, 100, null));
        }
        else
        {
            if (!assigned || !Guid.TryParse(clockId, out var id)) return;
            var index = clocks.FindIndex(clock => clock.Id == id && clock.WidgetId == widgetId);
            if (index < 0) return;
            var current = clocks[index];
            switch (property)
            {
                case "remove":
                    clocks.RemoveAt(index);
                    bar.ClearWidgetDimensions($"{widgetId}:{id}");
                    break;
                case "zone" when FindClockZone(clockWidget, value) is { } zone:
                    clocks[index] = current with { Zone = zone }; break;
                case "seconds" when clockWidget.ReadWithSeconds is not null && IsBoolean(value):
                    clocks[index] = current with { ShowSeconds = value.GetBoolean() }; break;
                case "scale" when value.ValueKind == JsonValueKind.Number &&
                    value.TryGetInt32(out var scale) && scale is >= 50 and <= 150:
                    if (scale == current.Scale) return;
                    var resized = current with { Scale = scale };
                    clocks[index] = resized;
                    bar.Clocks = clocks.ToArray();
                    if (windows.TryGetValue(bar, out var clockWindow)) clockWindow.ApplyClockScale(resized);
                    ScheduleSave();
                    return;
                case "color" when value.ValueKind == JsonValueKind.String:
                    var color = value.GetString();
                    var normalized = BarPalette.Normalize(color);
                    if (normalized is null && !string.IsNullOrEmpty(color)) return;
                    clocks[index] = current with { Color = normalized }; break;
                default: return;
            }
        }

        bar.Clocks = clocks.ToArray();
        // The first clock adds Time to the bar, and removing the last clock removes its assignment.
        var hasClocks = clocks.Any(clock => string.Equals(clock.WidgetId, widgetId, StringComparison.OrdinalIgnoreCase));
        if (assigned != hasClocks)
        {
            SetAssignment(bar, widgetId, hasClocks);
            return;
        }
        if (windows.TryGetValue(bar, out var window))
        {
            window.Configure();
            window.Display();
        }
        ScheduleSave();
    }

    /// <summary>Accepts only zone IDs declared by the widget.</summary>
    private static string? FindClockZone(WidgetClock clock, JsonElement value) =>
        value.ValueKind == JsonValueKind.String
            ? clock.Zones.FirstOrDefault(zone => zone.Value.Equals(value.GetString(), StringComparison.OrdinalIgnoreCase))?.Value
            : null;
}
