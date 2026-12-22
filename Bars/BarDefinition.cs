using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace DesktopBars;

/// <summary>Identifies where a bar is positioned on the desktop.</summary>
public enum BarPlacement
{
    /// <summary>Reserves a vertical strip on the left edge.</summary>
    LeftEdge = 0,
    /// <summary>Positions a bar at its saved desktop coordinates.</summary>
    Floating = 3,
    /// <summary>Reserves a vertical strip on the right edge.</summary>
    RightEdge = 4
}

/// <summary>Identifies where widgets are aligned along the bar.</summary>
public enum WidgetAlignment
{
    /// <summary>Centers the widget strip.</summary>
    Center,
    /// <summary>Aligns the widget strip to the leading edge.</summary>
    Start,
    /// <summary>Aligns the widget strip to the trailing edge.</summary>
    End
}

/// <summary>Stores a bar's layout, presentation, and ordered widget assignments.</summary>
public sealed class BarDefinition : INotifyPropertyChanged
{
    private BarPlacement placement = BarPlacement.Floating;
    private string? dockMonitorId;
    private string? customName;
    private WidgetAlignment alignment;
    private bool allowTaskbarOverlay = true;
    private string[] widgetIds = [];
    private bool locked;
    private bool compactWidgets;
    private bool showWidgetSeparators;
    private bool showBackground = true;
    private bool showBorder;
    private string backgroundColor = "#1C222D";
    private string borderColor = "#4C5D74";
    private int backgroundOpacity = 95;
    private int cornerRadius = 4;
    private int? barHeight;
    private int barScale = 100;
    private bool isLoaded = true;
    /// <summary>The latest measured automatic height retained for the editor while the window is unloaded.</summary>
    internal int LastAutomaticHeight { get; set; } = 80;

    internal const int MinimumWidgetWidth = 64;
    internal const int MaximumWidgetWidth = 600;
    /// <summary>The minimum window height that keeps the bar usable.</summary>
    internal const int MinimumBarHeight = 36;
    /// <summary>The maximum explicit window height selectable by the user.</summary>
    internal const int MaximumBarHeight = 720;
    internal const int MinimumBarScale = 50;
    internal const int MaximumBarScale = 150;

    /// <summary>The largest supported custom name length.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The stable identifier of the bar.</summary>
    public int Id { get; set; }
    /// <summary>Whether the bar currently has a desktop window and participates in widget polling.</summary>
    public bool IsLoaded { get => isLoaded; set => Set(ref isLoaded, value); }
    /// <summary>The trimmed display name or the generated name for the bar.</summary>
    public string Name
    {
        get => customName ?? $"Bar {Id}";
        set
        {
            var name = value?.Trim();
            Set(ref customName, !string.IsNullOrEmpty(name) && name.Length <= MaxNameLength ? name : null);
        }
    }
    /// <summary>The name shown in the dashboard and native window titles.</summary>
    [JsonIgnore] public string DisplayName => Name == $"Bar {Id}" ? $"Barra {Id}" : Name;
    /// <summary>Whether the placement requires a vertical widget strip.</summary>
    [JsonIgnore] public bool IsVertical => Placement is BarPlacement.LeftEdge or BarPlacement.RightEdge;
    /// <summary>The configured desktop placement. Former bottom placements become floating bars.</summary>
    public BarPlacement Placement
    {
        get => placement;
        set => Set(ref placement, value is BarPlacement.LeftEdge or BarPlacement.RightEdge ? value : BarPlacement.Floating);
    }
    /// <summary>The preferred display for edge docking. Missing selections use the primary display.</summary>
    public string? DockMonitorId { get => dockMonitorId; set => Set(ref dockMonitorId, value); }
    /// <summary>The alignment used by the widget strip.</summary>
    public WidgetAlignment Alignment { get => alignment; set => Set(ref alignment, value); }
    /// <summary>Whether a floating bar may overlap the Windows taskbar.</summary>
    public bool AllowTaskbarOverlay { get => allowTaskbarOverlay; set => Set(ref allowTaskbarOverlay, value); }
    /// <summary>The assigned widget identifiers in display order.</summary>
    public string[] WidgetIds { get => widgetIds; set => Set(ref widgetIds, value ?? []); }
    /// <summary>Whether the bar's movement grip is hidden.</summary>
    public bool Locked { get => locked; set => Set(ref locked, value); }
    /// <summary>Whether the bar draws its background.</summary>
    public bool ShowBackground { get => showBackground; set => Set(ref showBackground, value); }
    /// <summary>Whether the bar draws an outline.</summary>
    public bool ShowBorder { get => showBorder; set => Set(ref showBorder, value); }
    /// <summary>The background color as a six-digit hexadecimal RGB value.</summary>
    public string BackgroundColor { get => backgroundColor; set => Set(ref backgroundColor, BarPalette.Normalize(value) ?? backgroundColor); }
    /// <summary>The outline color as a six-digit hexadecimal RGB value.</summary>
    public string BorderColor { get => borderColor; set => Set(ref borderColor, BarPalette.Normalize(value) ?? borderColor); }
    /// <summary>The background opacity as a percentage.</summary>
    public int BackgroundOpacity { get => backgroundOpacity; set => Set(ref backgroundOpacity, Math.Clamp(value, 0, 100)); }
    /// <summary>The corner radius in device-independent pixels.</summary>
    public int CornerRadius { get => cornerRadius; set => Set(ref cornerRadius, Math.Clamp(value, 0, 20)); }
    /// <summary>The total height in device-independent pixels, or null for automatic sizing.</summary>
    public int? BarHeight
    {
        get => barHeight;
        set => Set(ref barHeight, value is { } height ? Math.Clamp(height, MinimumBarHeight, MaximumBarHeight) : null);
    }
    /// <summary>The scale percentage applied to the whole bar.</summary>
    public int BarScale
    {
        get => barScale;
        set => Set(ref barScale, Math.Clamp(value, MinimumBarScale, MaximumBarScale));
    }

    /// <summary>Explicit scale percentages by widget ID. Missing entries use 100 percent.</summary>
    public Dictionary<string, int> WidgetScales { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Explicit widths in device-independent pixels. Missing entries use the widget's natural width.</summary>
    public Dictionary<string, int> WidgetWidths { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The clocks belonging to this bar. A null collection identifies older layouts.</summary>
    public BarClock[]? Clocks { get; set; }
    private BarWidgetInstance[] widgetInstances = [];
    /// <summary>The independently configured widget instances on this bar, in display order within each assignment.</summary>
    public BarWidgetInstance[] WidgetInstances { get => widgetInstances; set => Set(ref widgetInstances, value ?? []); }
    /// <summary>Whether the bar uses the compact readout layout.</summary>
    public bool CompactWidgets { get => compactWidgets; set => Set(ref compactWidgets, value); }
    /// <summary>Whether the bar draws a divider between adjacent widgets.</summary>
    public bool ShowWidgetSeparators { get => showWidgetSeparators; set => Set(ref showWidgetSeparators, value); }
    /// <summary>The saved horizontal screen coordinate in physical pixels.</summary>
    public int? X { get; set; }
    /// <summary>The saved vertical screen coordinate in physical pixels.</summary>
    public int? Y { get; set; }

    /// <summary>Returns the widget scale, clamped to the supported range.</summary>
    internal int GetWidgetScale(string id, int fallback = 100) => Math.Clamp(WidgetScales.GetValueOrDefault(id, fallback), 50, 150);

    /// <summary>Returns the width override, or null for the widget's natural width.</summary>
    internal int? GetWidgetWidth(string id) => WidgetWidths.TryGetValue(id, out var width)
        ? Math.Clamp(width, MinimumWidgetWidth, MaximumWidgetWidth) : null;

    /// <summary>Clears overrides when an individual widget is removed.</summary>
    internal void ClearWidgetDimensions(string id)
    {
        WidgetScales.Remove(id);
        WidgetWidths.Remove(id);
    }

    /// <summary>Applies the editor's presentation change and the matching separator default.</summary>
    internal void SelectPresentation(bool compact)
    {
        if (compact == CompactWidgets) return;
        // Set the separator default before notifying the window so it only rebuilds the widget strip once.
        showWidgetSeparators = compact;
        CompactWidgets = compact;
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Updates a backing value and raises the change event only when the value differs.</summary>
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Identifies a widget instance and its saved settings on a single bar.</summary>
/// <param name="Id">The stable instance identifier.</param>
/// <param name="WidgetId">The library widget that supplies the readout.</param>
/// <param name="Label">The display label for the saved selection.</param>
/// <param name="Settings">The validated widget parameters.</param>
public sealed record BarWidgetInstance(string Id, string WidgetId, string Label, Dictionary<string, string> Settings);
