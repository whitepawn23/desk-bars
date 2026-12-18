using System.IO;
using System.Text.Json;

namespace DesktopBars;

/// <summary>Stores the bar layout and per-widget state in the current user's data directory.</summary>
internal sealed class SettingsStore(string directory, string? legacySettingsPath = null)
{
    private readonly string settingsPath = Path.Combine(directory, "bars.json");

    /// <summary>Creates the store for the installed application, including import of older layouts.</summary>
    internal static SettingsStore ForCurrentUser()
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new SettingsStore(Path.Combine(localData, "DeskBars"),
            Path.Combine(localData, "Desktop Bars Prototype", "bars.json"));
    }

    /// <summary>Gets the directory for the dashboard's WebView2 profile.</summary>
    internal string EditorProfile => Path.Combine(directory, "Editor");

    /// <summary>Reads current settings or imports the saved layout from an earlier installation.</summary>
    internal DesktopSettings Load()
    {
        try
        {
            var path = File.Exists(settingsPath) ? settingsPath : legacySettingsPath;
            if (path is not null && File.Exists(path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.Deserialize<DesktopSettings>() is { Bars: not null, DisabledWidgets: not null } saved)
                {
                    var elements = document.RootElement.GetProperty(nameof(DesktopSettings.Bars)).EnumerateArray();
                    foreach (var (element, bar) in elements.Zip(saved.Bars))
                        ApplyLegacyPresentation(element, bar);
                    return saved;
                }
                if (document.RootElement.ValueKind == JsonValueKind.Array)
                {
                    var bars = document.RootElement.EnumerateArray().Where(element => element.ValueKind == JsonValueKind.Object)
                        .Select(ReadLegacyBar).ToList();
                    return new DesktopSettings(bars, []);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new DesktopSettings([new() { Id = 1 }], []);
    }

    /// <summary>Converts the original per-metric switches to ordered widget assignments.</summary>
    private static BarDefinition ReadLegacyBar(JsonElement element)
    {
        var bar = element.Deserialize<BarDefinition>()!;
        if (element.TryGetProperty(nameof(BarDefinition.WidgetIds), out _))
        {
            ApplyLegacyPresentation(element, bar);
            return bar;
        }
        var legacy = new[] { ("Cpu", "cpu", true), ("Memory", "memory", true),
            ("Storage", "storage", false), ("Network", "download", true) };
        bar.WidgetIds = legacy.Where(item => element.TryGetProperty(item.Item1, out var enabled)
            ? enabled.ValueKind == JsonValueKind.True : item.Item3).Select(item => item.Item2).ToArray();
        return bar;
    }

    /// <summary>Converts earlier per-widget compact flags to the current bar presentation.</summary>
    private static void ApplyLegacyPresentation(JsonElement element, BarDefinition bar)
    {
        if (bar.WidgetIds.Length == 0 || element.ValueKind != JsonValueKind.Object ||
            element.TryGetProperty(nameof(BarDefinition.CompactWidgets), out _) ||
            !element.TryGetProperty("CompactWidgetIds", out var compact) || compact.ValueKind != JsonValueKind.Array)
            return;

        var previous = compact.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.String)
            .Select(id => id.GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bar.CompactWidgets = previous.IsSupersetOf(bar.WidgetIds);
    }

    /// <summary>Replaces the active settings file only after the complete JSON has been written.</summary>
    internal bool TrySave(DesktopSettings settings)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var temporary = settingsPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, settingsPath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>The persisted bar layout, widget preferences, and acknowledged activity.</summary>
internal sealed record DesktopSettings(List<BarDefinition> Bars, string[] DisabledWidgets,
    Dictionary<string, Dictionary<string, string>>? WidgetSettings = null,
    Dictionary<string, WidgetActivityState>? WidgetActivities = null);
