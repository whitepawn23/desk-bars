namespace DesktopBars.WidgetSdk;

/// <summary>Defines a widget's metadata, configuration, readings, and native presentation.</summary>
/// <remarks>The widget owns its data source and WPF region content. The host schedules reads, composes declared regions, and supplies shared loading and indicator visuals. Implementations may implement <see cref="IDisposable"/> to release resources on unload.</remarks>
public interface IDeskBarsWidget
{
    /// <summary>A stable identifier used for saved settings and bar assignments.</summary>
    string Id { get; }
    /// <summary>The default display name in the widget library and on the bar.</summary>
    string Name { get; }
    /// <summary>The category shown in the widget library and bar editor.</summary>
    string Category => "Other";
    /// <summary>The optional PNG filename in assets/img/&lt;widget file stem&gt; relative to the widget folder.</summary>
    string? IconFile => null;
    /// <summary>Optional PNG filenames in the same image folder that readings can select as alternative icons.</summary>
    IReadOnlyList<string> IconFiles => [];

    /// <summary>The description presented in the library and bar editor.</summary>
    string Description => $"Muestra {Name}.";
    /// <summary>The default plain-text tooltip. A reading may override it, and action widgets can supply updated text when hovered.</summary>
    string Tooltip => Description;
    /// <summary>Whether the host should present configuration for this widget.</summary>
    bool IsConfigurable => false;
    /// <summary>Allows multiple configured instances of this automatic widget on each bar.</summary>
    bool SettingsPerBar => false;
    /// <summary>Fields that the host should render and validate.</summary>
    IReadOnlyList<WidgetSetting> Settings => [];
    /// <summary>The default and allowed intervals for automatic refresh.</summary>
    WidgetRefresh Refresh => new();
    /// <summary>Defines an action to run on click. When this is null, the host refreshes the widget automatically.</summary>
    WidgetAction? ClickAction => null;
    /// <summary>The widget accent in <c>#RRGGBB</c> notation.</summary>
    string Accent => "#A7BCFA";
    /// <summary>Defines the detailed and compact content regions, widths, anchors, and indicators.</summary>
    WidgetPresentation Presentation { get; }
    /// <summary>Optional clock readout that can display several time zones on each bar.</summary>
    WidgetClock? Clock => null;

    /// <summary>Updates saved keys from earlier versions of this widget before the host validates them.</summary>
    /// <param name="settings">The saved configuration. Migrations should be safe to apply more than once.</param>
    void MigrateSettings(IDictionary<string, string> settings) { }

    /// <summary>Obtains the next reading from the widget's own data source.</summary>
    /// <param name="context">The invocation timestamp and validated settings for this read.</param>
    /// <param name="cancellationToken">Signals that the host is unloading the widget.</param>
    /// <returns>The value and optional data for the host to render.</returns>
    /// <remarks>The host runs one automatic read at a time per widget instance, on a background thread. Action widgets run through <see cref="ClickAction"/> instead.</remarks>
    ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken);

    /// <summary>True when the widget marks retrieval explicitly so cached rendering does not show a loader.</summary>
    /// <remarks>Call <see cref="WidgetContext.BeginDataRequest"/> before each real retrieval, including background and periodic work. The host uses timed read detection for widgets that do not opt in.</remarks>
    bool ReportsDataRequests => false;
}

/// <summary>Declares a configuration field rendered and validated by the host.</summary>
/// <param name="Key">A stable field identifier used to read the value from the context.</param>
/// <param name="Label">The label shown in the form.</param>
/// <param name="DefaultValue">The initial value in its canonical string representation.</param>
/// <param name="Placeholder">Optional guidance displayed inside an empty field.</param>
/// <param name="Required">Whether the user must provide a value.</param>
public sealed record WidgetSetting(string Key, string Label, string DefaultValue = "",
    string Placeholder = "", bool Required = false)
{
    /// <summary>Available values for dropdowns and discrete ranges.</summary>
    public IReadOnlyList<WidgetSettingOption> Options { get; init; } = [];
    /// <summary>Stores the setting separately for each configured bar instance.</summary>
    public bool PerInstance { get; init; }
    /// <summary>Loads searchable dropdown choices on demand, optionally for another field's current value.</summary>
    public WidgetSettingLookup? Lookup { get; init; }
    /// <summary>The editor and value type for this setting.</summary>
    public WidgetSettingKind Kind { get; init; }
    /// <summary>The inclusive lower bound for numeric settings.</summary>
    public decimal? Minimum { get; init; }
    /// <summary>The inclusive upper bound for numeric settings.</summary>
    public decimal? Maximum { get; init; }
    /// <summary>The numeric increment, measured from the minimum or zero.</summary>
    public decimal? Step { get; init; }
    /// <summary>The maximum length of the canonical input.</summary>
    public int MaxLength { get; init; } = 160;
    /// <summary>A regular expression that must match the entire text value.</summary>
    public string? Pattern { get; init; }
    /// <summary>The message displayed when the pattern does not match.</summary>
    public string? ValidationMessage { get; init; }
    /// <summary>The optional unit shown alongside numeric values.</summary>
    public string? Unit { get; init; }
}

/// <summary>Available editors and corresponding validated value types.</summary>
public enum WidgetSettingKind
{
    /// <summary>A text field that returns a string.</summary>
    Text,
    /// <summary>A numeric input that returns a decimal.</summary>
    Number,
    /// <summary>A slider that returns a decimal.</summary>
    Range,
    /// <summary>A switch that returns a Boolean.</summary>
    Boolean,
    /// <summary>A date and time control that returns a local date and time.</summary>
    DateTime,
    /// <summary>A list that returns the selected option's string value.</summary>
    Dropdown,
    /// <summary>A URL field that returns an absolute HTTP or HTTPS URI.</summary>
    Url,
    /// <summary>A local time of day with minute precision.</summary>
    Time
}

/// <summary>A choice displayed in a dropdown or discrete slider.</summary>
/// <param name="Value">The stored value.</param>
/// <param name="Label">The text shown to the user.</param>
public sealed record WidgetSettingOption(string Value, string Label);

/// <summary>Loads a dropdown's choices for the currently selected value of its optional dependency.</summary>
public sealed record WidgetSettingLookup(string? DependsOn,
    Func<string?, CancellationToken, Task<IReadOnlyList<WidgetSettingOption>>> LoadAsync)
{
    /// <summary>Loads choices with the optional data-request scope of their assigned tile.</summary>
    /// <remarks>The host prefers this delegate when present. A draft has no existing tile, so its loading feedback stays in the editor.</remarks>
    public Func<WidgetContext, string?, CancellationToken, Task<IReadOnlyList<WidgetSettingOption>>>? LoadWithContextAsync { get; init; }
}

/// <summary>Supplies selectable zones and a synchronous, local clock reading for each selection.</summary>
public sealed record WidgetClock(IReadOnlyList<WidgetSettingOption> Zones, Func<DateTimeOffset, string, WidgetReading> Read)
{
    /// <summary>Optional clock reader that receives the widget's validated library settings.</summary>
    public Func<WidgetContext, string, WidgetReading>? ReadConfigured { get; init; }
    /// <summary>An optional reading that includes seconds when the user enables them.</summary>
    public Func<DateTimeOffset, string, WidgetReading>? ReadWithSeconds { get; init; }
}

/// <summary>Declares the cadence at which DeskBars refreshes an automatic widget.</summary>
/// <param name="DefaultSeconds">The default interval.</param>
/// <param name="MinimumSeconds">The shortest interval.</param>
/// <param name="MaximumSeconds">The longest interval.</param>
public sealed record WidgetRefresh(int DefaultSeconds = 1, int MinimumSeconds = 1, int MaximumSeconds = 3600)
{
    /// <summary>The reserved settings key for the host-managed interval, in seconds.</summary>
    public const string SettingKey = "$refreshSeconds";
    /// <summary>Optional interval choices. Each value is expressed in seconds.</summary>
    public IReadOnlyList<WidgetSettingOption> Options { get; init; } = [];
}

/// <summary>Host-provided metadata for a reading or click action.</summary>
/// <param name="LocalTime">The local timestamp captured when the host schedules the invocation.</param>
public readonly record struct WidgetContext(DateTimeOffset LocalTime)
{
    /// <summary>The validated settings in their canonical string form.</summary>
    public IReadOnlyDictionary<string, string>? Settings { get; init; }
    /// <summary>The validated custom settings as strings, decimals, Booleans, local dates and times, or web URIs.</summary>
    public IReadOnlyDictionary<string, object?>? Parameters { get; init; }

    /// <summary>The host-provided scope factory for this reading, action, or lookup.</summary>
    public Func<IDisposable?>? DataRequestScope { get; init; }

    /// <summary>Signals the start of real data retrieval. Dispose when it settles, including on cancellation or error.</summary>
    /// <remarks>Use a <c>using</c> scope around the complete operation, including awaited response reads. A context outside the host or an editor draft without an assigned tile can return null.</remarks>
    public IDisposable? BeginDataRequest() => DataRequestScope?.Invoke();

    /// <summary>Reads a validated value of the requested type or returns the specified fallback.</summary>
    /// <typeparam name="T">The field's validated value type.</typeparam>
    /// <param name="key">The stable key declared by the widget.</param>
    /// <param name="fallback">The value to use when the setting is absent or of another type.</param>
    /// <returns>The typed value or the fallback.</returns>
    public T Parameter<T>(string key, T fallback) =>
        Parameters?.TryGetValue(key, out var value) == true && value is T typed ? typed : fallback;
}
