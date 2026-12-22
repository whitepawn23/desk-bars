using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Reports the physical memory load returned by Windows.</summary>
public sealed class MemoryWidget : IDeskBarsWidget
{
    /// <inheritdoc/>
    public string Id => "memory";
    /// <inheritdoc/>
    public string Name => "Memoria";
    /// <inheritdoc/>
    public string Category => "System";
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(MaximumSeconds: 60);
    /// <inheritdoc/>
    public string Description => "Muestra cuánta memoria del sistema se está usando.";
    /// <inheritdoc/>
    public string Tooltip => "Uso actual de la memoria.";
    /// <inheritdoc/>
    public string Accent => "#BEAFF7";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 142,
        CompactHeaderWidth: 58, CompactBodyWidth: 52)
    {
        DetailHeaderWidth = 88,
        DetailFooterWidth = 142,
        FooterColor = "#9AA6B8",
        DetailReadout = new(22, ShowMeter: true),
        CompactReadout = new(16)
    });

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status) || status.AvailablePhysical > status.TotalPhysical)
            return ValueTask.FromResult(new WidgetReading("—", Detail: "No hay estadísticas disponibles de la memoria física."));

        const double gibibyte = 1024d * 1024 * 1024;
        var used = (status.TotalPhysical - status.AvailablePhysical) / gibibyte;
        var detail = $"Memoria física en uso: {status.Load}%\nEn uso: {used:0.#} GiB" +
            $"\nDisponible: {status.AvailablePhysical / gibibyte:0.#} GiB\nTotal: {status.TotalPhysical / gibibyte:0.#} GiB";
        return ValueTask.FromResult(new WidgetReading($"{status.Load}%", status.Load, detail)
        {
            Summary = $"{status.AvailablePhysical / gibibyte:0.#} GiB disponibles"
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile,
            TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    /// <summary>Fills the native structure with physical memory and paging information.</summary>
    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
