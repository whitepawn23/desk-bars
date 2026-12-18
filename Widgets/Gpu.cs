// deskbars:include PerformanceCounterSampler.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeskBars.Widgets;
using DesktopBars.WidgetSdk;

/// <summary>Reports the utilization of the busiest graphics engine through Windows performance counters.</summary>
public sealed class GpuWidget : IDeskBarsWidget, IDisposable
{
    private PerformanceCounterSampler? sampler;

    /// <inheritdoc/>
    public string Id => "gpu";
    /// <inheritdoc/>
    public string Name => "GPU";
    /// <inheritdoc/>
    public string Category => "System";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Shows the utilization of the busiest graphics engine.";
    /// <inheritdoc/>
    public string Tooltip => "Current GPU usage, based on the busiest engine.";
    /// <inheritdoc/>
    public string Accent => "#DFACFF";
    /// <inheritdoc/>
    public bool ShowMeter => true;

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        sampler ??= new PerformanceCounterSampler(@"\GPU Engine(*)\Utilization Percentage");
        if (ReadActivity(sampler.Read()) is not { } engine)
            return ValueTask.FromResult(new WidgetReading("—", Detail: "Waiting for a Windows GPU engine sample."));

        var detail = $"Busiest GPU engine: {engine.Type}\nUtilization: {engine.Percent:0.#}%" +
            $"\nEngines reporting: {engine.Count}";
        return ValueTask.FromResult(new WidgetReading($"{engine.Percent:0}%", engine.Percent, detail));
    }

    /// <summary>Totals process counters by physical engine and reports the busiest engine.</summary>
    private static (string Type, double Percent, int Count)? ReadActivity(IEnumerable<(string Name, double Value)> samples)
    {
        // Windows reports each process separately. Combine processes on the same physical engine.
        var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in samples)
        {
            var start = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            var suffix = name.LastIndexOf('#');
            var engine = suffix > start ? name[start..suffix] : name[start..];
            engines[engine] = engines.GetValueOrDefault(engine) + Math.Max(0, value);
        }
        if (engines.Count == 0) return null;
        var busiest = engines.MaxBy(engine => engine.Value);
        const string typeMarker = "_engtype_";
        var typeStart = busiest.Key.IndexOf(typeMarker, StringComparison.OrdinalIgnoreCase);
        var type = typeStart >= 0 ? busiest.Key[(typeStart + typeMarker.Length)..] : "Unspecified";
        return (type, Math.Min(100, busiest.Value), engines.Count);
    }

    /// <inheritdoc/>
    public void Dispose() => sampler?.Dispose();
}
