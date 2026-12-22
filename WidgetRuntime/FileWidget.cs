using System.Globalization;
using System.IO;
using System.Text.Json;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Adapts declarative JSON widgets to the same contract used by C# widgets.</summary>
internal sealed class FileWidget : IDeskBarsWidget
{
    private const int MaxBytes = 65536;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly WidgetDocument definition;
    private readonly string? dataPath;

    /// <summary>Validates the declared data source and resolves its local file if needed.</summary>
    private FileWidget(string path, WidgetDocument definition)
    {
        this.definition = definition;
        if (definition.Source is null)
            throw new InvalidDataException("Agrega un objeto source con el tipo text, clock o file.");

        switch (definition.Source.Type)
        {
            case "text":
                if (definition.Source.Value is null)
                    throw new InvalidDataException("Los widgets de texto necesitan un valor.");
                break;
            case "clock":
                // Validate the selected formats when the catalog discovers the widget.
                _ = ClockReading(DateTime.Now);
                break;
            case "file":
                var leaf = definition.Source.Path;
                if (string.IsNullOrWhiteSpace(leaf) || leaf != Path.GetFileName(leaf) ||
                    !leaf.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                    leaf.EndsWith(".widget.json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Los widgets de archivo necesitan el nombre de un JSON de datos en la carpeta Widgets.");
                dataPath = Path.Combine(Path.GetDirectoryName(path)!, leaf);
                break;
            default:
                throw new InvalidDataException("Usa text, clock o file como tipo de fuente.");
        }
    }

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => definition.Id ?? "";
    /// <inheritdoc/>
    public string Name => definition.Name ?? "";
    /// <inheritdoc/>
    public string Category => definition.Category ?? "Other";
    /// <inheritdoc/>
    public string Description => definition.Description ?? $"Muestra {Name}.";
    /// <inheritdoc/>
    public string Tooltip => definition.Tooltip ?? Description;
    /// <inheritdoc/>
    public string Accent => BarPalette.Normalize(definition.Color) ?? BarPalette.DefaultAccent;
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 178,
        CompactHeaderWidth: 76, CompactBodyWidth: 104)
    {
        DetailHeaderWidth = 118,
        DetailReadout = new(20, ShowMeter: definition.ShowMeter),
        CompactReadout = new(16)
    });

    /// <summary>Reads and validates a declarative widget definition.</summary>
    internal static FileWidget Load(string path)
    {
        using var stream = OpenSmallJson(path);
        var definition = JsonSerializer.Deserialize<WidgetDocument>(stream, Json) ??
            throw new InvalidDataException("El JSON del widget está vacío.");
        return new FileWidget(path, definition);
    }

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var source = definition.Source!;
        if (source.Type == "text") return new WidgetReading(source.Value!, source.Percent, source.Detail);
        if (source.Type == "clock") return ClockReading(context.LocalTime.LocalDateTime);
        if (!File.Exists(dataPath)) return new WidgetReading("—", Detail: $"Esperando el archivo {Path.GetFileName(dataPath)}.");

        using var request = context.BeginDataRequest();
        using var stream = OpenSmallJson(dataPath!);
        var reading = await JsonSerializer.DeserializeAsync<WidgetReading>(stream, Json, cancellationToken);
        return string.IsNullOrEmpty(reading?.Value)
            ? new WidgetReading("—", Detail: "El archivo de datos necesita un valor.")
            : reading;
    }

    /// <summary>Formats the supplied local time as a clock reading and tooltip detail.</summary>
    private WidgetReading ClockReading(DateTime now)
    {
        var source = definition.Source!;
        return new WidgetReading(now.ToString(source.Format ?? "t", CultureInfo.CurrentCulture),
            Detail: now.ToString(source.DetailFormat ?? "D", CultureInfo.CurrentCulture));
    }

    /// <summary>Opens a bounded JSON file while rejecting filesystem reparse points.</summary>
    private static FileStream OpenSmallJson(string path)
    {
        var file = new FileInfo(path);
        if (file.Length > MaxBytes || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Usa un archivo JSON local de menos de 64 KB.");
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    private sealed record WidgetDocument(string? Id, string? Name, string? Color, bool ShowMeter, WidgetSource? Source,
        string? Description, string? Tooltip, string? Category);
    private sealed record WidgetSource(string? Type, string? Value, double? Percent, string? Detail,
        string? Format, string? DetailFormat, string? Path);
}
