// deskbars:include PerformanceCounterSampler.cs
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DeskBars.Widgets;
using DesktopBars.WidgetSdk;

/// <summary>Reports the active time of the busiest physical disk through Windows performance counters.</summary>
public sealed class DiskActivityWidget : IDeskBarsWidget, IDisposable
{
    private PerformanceCounterSampler? sampler;
    private PerformanceCounterSampler? readSampler;
    private PerformanceCounterSampler? writeSampler;

    /// <inheritdoc/>
    public string Id => "disk-activity";
    /// <inheritdoc/>
    public string Name => "Actividad del disco";
    /// <inheritdoc/>
    public string Category => "System";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(2, 1, 60);
    /// <inheritdoc/>
    public string Description => "Muestra el tiempo de actividad del disco físico con mayor uso.";
    /// <inheritdoc/>
    public string Tooltip => "Actividad actual del disco físico.";
    /// <inheritdoc/>
    public string Accent => "#FFC086";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 142,
        CompactHeaderWidth: 112, CompactBodyWidth: 48)
    {
        DetailHeaderWidth = 108,
        DetailFooterWidth = 164,
        FooterColor = "#9AA6B8",
        DetailReadout = new(22, ShowMeter: true),
        CompactReadout = new(16)
    });

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        sampler ??= new PerformanceCounterSampler(@"\PhysicalDisk(*)\% Idle Time");
        readSampler ??= new PerformanceCounterSampler(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
        writeSampler ??= new PerformanceCounterSampler(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        var activity = sampler.ReadAsync(cancellationToken).AsTask();
        var reads = readSampler.ReadAsync(cancellationToken).AsTask();
        var writes = writeSampler.ReadAsync(cancellationToken).AsTask();
        await Task.WhenAll(activity, reads, writes).ConfigureAwait(false);
        if (ReadActivity(activity.Result) is not { } disk)
            return new WidgetReading("—", Detail: "Windows no tiene una medición disponible de la actividad del disco.");

        var readRate = ReadAggregateRate(reads.Result);
        var writeRate = ReadAggregateRate(writes.Result);
        var name = disk.Name.Equals("_Total", StringComparison.OrdinalIgnoreCase) ? "Todos los discos" : $"Disco con más actividad: {disk.Name}";
        var detail = $"{name}\nTiempo activo: {disk.Active:0.#}%\nTiempo inactivo: {100 - disk.Active:0.#}%" +
            $"\nLectura: {FormatRate(readRate)}\nEscritura: {FormatRate(writeRate)}";
        var summary = readRate is { } read && writeRate is { } write
            ? $"L {FormatRate(read)} · E {FormatRate(write)}"
            : name;
        return new WidgetReading($"{disk.Active:0}%", disk.Active, detail)
        {
            Summary = summary
        };
    }

    /// <summary>Uses Windows' aggregate instance when available, otherwise adds the physical-disk rates.</summary>
    private static double? ReadAggregateRate(IEnumerable<(string Name, double Value)> samples)
    {
        double total = 0;
        double? aggregate = null;
        var foundPhysicalDisk = false;
        foreach (var (name, value) in samples)
        {
            if (!double.IsFinite(value) || value < 0) continue;
            if (name.Equals("_Total", StringComparison.OrdinalIgnoreCase)) aggregate = value;
            else
            {
                total += value;
                foundPhysicalDisk = true;
            }
        }
        return aggregate ?? (foundPhysicalDisk ? total : null);
    }

    /// <summary>Formats a bytes-per-second counter in a compact unit suitable for a bar footer.</summary>
    private static string FormatRate(double? bytesPerSecond)
    {
        if (bytesPerSecond is not { } rate) return "—";

        const double kibibyte = 1024;
        const double mebibyte = kibibyte * 1024;
        return rate switch
        {
            >= mebibyte => $"{rate / mebibyte:0.#} MiB/s",
            >= kibibyte => $"{rate / kibibyte:0.#} KiB/s",
            _ => $"{rate:0} B/s"
        };
    }

    /// <summary>Returns the busiest physical disk, using the aggregate when Windows exposes no per-disk values.</summary>
    private static (string Name, double Active)? ReadActivity(IEnumerable<(string Name, double Value)> samples)
    {
        (string Name, double Active)? busiest = null;
        (string Name, double Active)? aggregate = null;
        foreach (var (name, value) in samples)
        {
            var active = Math.Clamp(100 - value, 0, 100);
            if (name.Equals("_Total", StringComparison.OrdinalIgnoreCase)) aggregate = (name, active);
            else if (busiest is null || active > busiest.Value.Active) busiest = (name, active);
        }
        return busiest ?? aggregate;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        sampler?.Dispose();
        readSampler?.Dispose();
        writeSampler?.Dispose();
    }
}
