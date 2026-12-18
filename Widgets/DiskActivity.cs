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

    /// <inheritdoc/>
    public string Id => "disk-activity";
    /// <inheritdoc/>
    public string Name => "Disk Activity";
    /// <inheritdoc/>
    public string Category => "System";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Shows the active time of the busiest physical disk.";
    /// <inheritdoc/>
    public string Tooltip => "Current physical disk activity.";
    /// <inheritdoc/>
    public string Accent => "#FFC086";
    /// <inheritdoc/>
    public bool ShowMeter => true;

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        sampler ??= new PerformanceCounterSampler(@"\PhysicalDisk(*)\% Idle Time");
        if (ReadActivity(sampler.Read()) is not { } disk)
            return ValueTask.FromResult(new WidgetReading("—", Detail: "Waiting for a Windows disk activity sample."));

        var name = disk.Name.Equals("_Total", StringComparison.OrdinalIgnoreCase) ? "All disks" : $"Busiest disk: {disk.Name}";
        var detail = $"{name}\nActive time: {disk.Active:0.#}%\nIdle time: {100 - disk.Active:0.#}%";
        return ValueTask.FromResult(new WidgetReading($"{disk.Active:0}%", disk.Active, detail));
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
    public void Dispose() => sampler?.Dispose();
}
