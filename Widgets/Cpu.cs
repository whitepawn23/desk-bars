using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Measures processor utilization across the logical processors reported by Windows.</summary>
/// <remarks>The first reading establishes a baseline for the cumulative system times.</remarks>
public sealed class CpuWidget : IDeskBarsWidget
{
    private (ulong Idle, ulong Total)? previousCpu;

    /// <inheritdoc/>
    public string Id => "cpu";
    /// <inheritdoc/>
    public string Name => "CPU";
    /// <inheritdoc/>
    public string Category => "System";
    /// <inheritdoc/>
    public string Description => "Muestra el uso actual del procesador.";
    /// <inheritdoc/>
    public string Tooltip => "Uso actual de la CPU en todos los procesadores lógicos.";
    /// <inheritdoc/>
    public string Accent => "#95B8FB";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 132,
        CompactHeaderWidth: 38, CompactBodyWidth: 48)
    {
        DetailHeaderWidth = 82,
        DetailFooterWidth = 132,
        FooterColor = "#9AA6B8",
        DetailReadout = new(22, ShowMeter: true),
        CompactReadout = new(16)
    });
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(DefaultSeconds: 1, MaximumSeconds: 60);

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hadBaseline = previousCpu is not null;
        var usage = ReadUsage();
        if (!hadBaseline && previousCpu is not null)
        {
            await Task.Delay(300, cancellationToken).ConfigureAwait(false);
            usage = ReadUsage();
        }
        if (usage is not { } percent)
            return new WidgetReading("—", Detail: "No hay una medición disponible del uso de la CPU.");

        var processorCount = Environment.ProcessorCount;
        var detail = $"Uso de CPU: {percent:0.#}%\nInactividad: {100 - percent:0.#}%" +
            $"\nProcesadores lógicos: {processorCount}";
        return new WidgetReading($"{percent:0}%", percent, detail)
        {
            Summary = $"{processorCount} {(processorCount == 1 ? "procesador lógico" : "procesadores lógicos")}"
        };
    }

    /// <summary>Calculates busy CPU time from two consecutive Windows snapshots.</summary>
    private double? ReadUsage()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var total = kernel + user;
        var previous = previousCpu;
        previousCpu = (idle, total);
        if (previous is not { } value || total <= value.Total || idle < value.Idle) return null;
        // Windows includes idle time in kernel time. Subtract its share of the sampled interval.
        return Math.Clamp(100 * (1 - (double)(idle - value.Idle) / (total - value.Total)), 0, 100);
    }

    /// <summary>Reads the accumulated idle, kernel, and user processor times from Windows.</summary>
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}
