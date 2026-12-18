using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Reports used space on the volume that contains the Windows system directory.</summary>
public sealed class StorageWidget : IDeskBarsWidget
{
    private readonly DriveInfo systemDrive = new(Path.GetPathRoot(Environment.SystemDirectory)!);

    /// <inheritdoc/>
    public string Id => "storage";
    /// <inheritdoc/>
    public string Name => "System Storage";
    /// <inheritdoc/>
    public string Category => "System";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Shows the space used on the Windows system drive.";
    /// <inheritdoc/>
    public string Tooltip => "Space used on the system drive.";
    /// <inheritdoc/>
    public string Accent => "#E4EB92";
    /// <inheritdoc/>
    public bool ShowMeter => true;

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ReadDrive());
    }

    /// <summary>Calculates used space on the volume that contains the Windows system directory.</summary>
    private WidgetReading ReadDrive()
    {
        try
        {
            var total = systemDrive.TotalSize;
            if (total > 0)
            {
                var free = systemDrive.TotalFreeSpace;
                var used = Math.Max(0, total - free);
                var percent = 100d * used / total;
                const double gibibyte = 1024d * 1024 * 1024;
                var detail = $"Windows drive: {systemDrive.Name}\nUsed: {used / gibibyte:0.#} GiB ({percent:0.#}%)" +
                    $"\nFree: {free / gibibyte:0.#} GiB\nCapacity: {total / gibibyte:0.#} GiB";
                return new($"{percent:0}%", percent, detail);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        return new("—", Detail: $"Storage statistics are unavailable for {systemDrive.Name}.");
    }
}
