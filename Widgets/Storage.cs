using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Reports used and available space for a drive selected in the widget library.</summary>
public sealed class StorageWidget : IDeskBarsWidget
{
    private const string DriveSettingKey = "drive";
    private static readonly string SystemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

    /// <inheritdoc/>
    public string Id => "storage";
    /// <inheritdoc/>
    public string Name => "Almacenamiento";
    /// <inheritdoc/>
    public string Category => "System";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Muestra el espacio usado y disponible en la unidad seleccionada.";
    /// <inheritdoc/>
    public string Tooltip => "Espacio usado y disponible en la unidad seleccionada.";
    /// <inheritdoc/>
    public string Accent => "#E4EB92";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 154,
        CompactHeaderWidth: 88, CompactBodyWidth: 54)
    {
        DetailHeaderWidth = 116,
        DetailFooterWidth = 154,
        FooterColor = "#9AA6B8",
        DetailReadout = new(22, ShowMeter: true),
        CompactReadout = new(16)
    });

    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings =>
    [
        new(DriveSettingKey, "Unidad", SystemDrive, Required: true)
        {
            Kind = WidgetSettingKind.Dropdown,
            Lookup = new(null, LoadDriveOptionsAsync)
        }
    ];

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ReadDrive(context.Parameter(DriveSettingKey, SystemDrive)));
    }

    /// <summary>Returns ready, lettered drives for the host's searchable dropdown editor.</summary>
    private static Task<IReadOnlyList<WidgetSettingOption>> LoadDriveOptionsAsync(string? dependency,
        CancellationToken cancellationToken)
    {
        var options = new List<WidgetSettingOption>();
        foreach (var candidate in DriveInfo.GetDrives().OrderBy(drive => drive.Name, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsDriveRoot(candidate.Name)) continue;
            try
            {
                if (!candidate.IsReady) continue;
                var letter = candidate.Name.TrimEnd('\\');
                var label = candidate.VolumeLabel;
                var system = candidate.Name.Equals(SystemDrive, StringComparison.OrdinalIgnoreCase);
                var description = string.IsNullOrWhiteSpace(label) ? "" : $" · {label}";
                if (system) description += " · Sistema";
                options.Add(new(candidate.Name, letter + description));
            }
            catch (IOException)
            {
                // A drive can become unavailable while the host is building the list.
            }
            catch (UnauthorizedAccessException)
            {
                // Hidden or protected volumes are not presented as selectable drives.
            }
        }
        return Task.FromResult<IReadOnlyList<WidgetSettingOption>>(options);
    }

    /// <summary>Calculates usage for the selected mounted drive, returning a useful unavailable state on failure.</summary>
    private static WidgetReading ReadDrive(string driveRoot)
    {
        if (!IsDriveRoot(driveRoot))
            return new("—", Detail: "Selecciona una unidad en la configuración de la biblioteca de widgets.") { Title = "Unidad" };

        try
        {
            var drive = DriveInfo.GetDrives().FirstOrDefault(candidate =>
                candidate.Name.Equals(driveRoot, StringComparison.OrdinalIgnoreCase));
            if (drive is null || !drive.IsReady)
                return new("—", Detail: $"La unidad {driveRoot.TrimEnd('\\')} no está disponible.")
                {
                    Title = $"Unidad {driveRoot.TrimEnd('\\')}"
                };

            var total = drive.TotalSize;
            if (total > 0)
            {
                var free = drive.TotalFreeSpace;
                var used = Math.Max(0, total - free);
                var percent = 100d * used / total;
                const double gibibyte = 1024d * 1024 * 1024;
                var detail = $"Unidad: {drive.Name}\nUsado: {used / gibibyte:0.#} GiB ({percent:0.#}%)" +
                    $"\nLibre: {free / gibibyte:0.#} GiB\nCapacidad: {total / gibibyte:0.#} GiB";
                return new($"{percent:0}%", percent, detail)
                {
                    Title = $"Unidad {drive.Name.TrimEnd('\\')}",
                    Summary = $"{free / gibibyte:0.#} GiB libres"
                };
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        return new("—", Detail: $"No hay estadísticas de almacenamiento para la unidad {driveRoot.TrimEnd('\\')}.")
        {
            Title = $"Unidad {driveRoot.TrimEnd('\\')}"
        };
    }

    /// <summary>Accepts only canonical drive-letter roots so saved settings cannot target arbitrary paths.</summary>
    private static bool IsDriveRoot(string? value) => value is { Length: 3 } && char.IsAsciiLetter(value[0]) &&
        value[1] == ':' && value[2] == '\\';
}
