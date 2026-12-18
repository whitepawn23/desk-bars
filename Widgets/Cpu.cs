using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Measures processor utilization across the logical processors reported by Windows.</summary>
/// <remarks>The first reading establishes a baseline for the cumulative system times.</remarks>
public sealed class CpuWidget : IDeskBarsWidget
{
    private (ulong Idle, ulong Total, long Timestamp)? previousCpu;

    /// <inheritdoc/>
    public string Id => "cpu";
    /// <inheritdoc/>
    public string Name => "CPU";
    /// <inheritdoc/>
    public string Category => "System";
    /// <inheritdoc/>
    public string Description => "Shows the current processor usage.";
    /// <inheritdoc/>
    public string Tooltip => "Current CPU usage across all logical processors.";
    /// <inheritdoc/>
    public string Accent => "#95B8FB";
    /// <inheritdoc/>
    public bool ShowMeter => true;
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(DefaultSeconds: 1, MaximumSeconds: 60);

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ReadUsage() is not { } sample)
            return ValueTask.FromResult(new WidgetReading("—", Detail: "Waiting for a CPU usage sample."));

        var detail = $"CPU usage: {sample.Percent:0.#}%\nIdle: {100 - sample.Percent:0.#}%" +
            $"\nLogical processors available: {Environment.ProcessorCount}\nSample interval: {sample.Seconds:0.##} s";
        return ValueTask.FromResult(new WidgetReading($"{sample.Percent:0}%", sample.Percent, detail));
    }

    /// <summary>Calculates busy CPU time from two consecutive Windows snapshots.</summary>
    private (double Percent, double Seconds)? ReadUsage()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var total = kernel + user;
        var now = Stopwatch.GetTimestamp();
        var previous = previousCpu;
        previousCpu = (idle, total, now);
        if (previous is not { } value || total <= value.Total || idle < value.Idle) return null;
        // Windows includes idle time in kernel time. Subtract its share of the sampled interval.
        var usage = Math.Clamp(100 * (1 - (double)(idle - value.Idle) / (total - value.Total)), 0, 100);
        return (usage, Stopwatch.GetElapsedTime(value.Timestamp, now).TotalSeconds);
    }

    /// <summary>Reads the accumulated idle, kernel, and user processor times from Windows.</summary>
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}
