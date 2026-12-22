// deskbars:include PerformanceCounterSampler.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DeskBars.Widgets;
using DesktopBars.WidgetSdk;

/// <summary>Reports the utilization of the busiest graphics engine through Windows performance counters.</summary>
public sealed class GpuWidget : IDeskBarsWidget, IDisposable
{
    private PerformanceCounterSampler? sampler;
    private static readonly string AdapterName = ReadDisplayAdapterName();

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
    public string Description => "Muestra el uso del motor de gráficos con mayor actividad.";
    /// <inheritdoc/>
    public string Tooltip => "Uso actual de la GPU según el motor con mayor actividad.";
    /// <inheritdoc/>
    public string Accent => "#DFACFF";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 136,
        CompactHeaderWidth: 42, CompactBodyWidth: 48)
    {
        DetailHeaderWidth = 86,
        DetailFooterWidth = 192,
        FooterColor = "#9AA6B8",
        DetailReadout = new(22, ShowMeter: true),
        CompactReadout = new(16)
    });

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        sampler ??= new PerformanceCounterSampler(@"\GPU Engine(*)\Utilization Percentage");
        if (ReadActivity(await sampler.ReadAsync(cancellationToken).ConfigureAwait(false)) is not { } engine)
            return new WidgetReading("—", Detail: "Windows no tiene una medición disponible de la actividad de la GPU.");

        var detail = $"Adaptador de pantalla: {AdapterName}\nMotor de GPU con mayor actividad: {engine.Type}" +
            $"\nUso: {engine.Percent:0.#}%\nMotores con datos: {engine.Count}";
        return new WidgetReading($"{engine.Percent:0}%", engine.Percent, detail)
        {
            Summary = AdapterName
        };
    }

    /// <summary>Finds the installed graphics adapter name, preferring an NVIDIA adapter when present.</summary>
    private static string ReadDisplayAdapterName()
    {
        var adapters = new List<string>();
        for (uint index = 0; index < 32; index++)
        {
            var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, index, ref device, 0)) break;
            if ((device.StateFlags & 0x00000008) == 0 && !string.IsNullOrWhiteSpace(device.DeviceString))
                adapters.Add(device.DeviceString.Trim());
        }

        return adapters.FirstOrDefault(name => name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
            ?? adapters.FirstOrDefault()
            ?? "Adaptador gráfico no disponible";
    }

    /// <summary>Receives a display adapter description from the Windows display-device API.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    /// <summary>Enumerates installed display adapters through Windows.</summary>
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? device, uint deviceIndex, ref DisplayDevice displayDevice,
        uint flags);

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
