// deskbars:include ClockWidget.cs
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Displays one clock for each time zone selected on a bar.</summary>
public sealed class LocalTimeWidget : IDeskBarsWidget
{
    /// <inheritdoc/>
    public string Id => "example.local-time";
    /// <inheritdoc/>
    public string Name => "Time";
    /// <inheritdoc/>
    public string Category => "Time";
    /// <inheritdoc/>
    public string Description => "Add clocks for local time or cities in other time zones.";
    /// <inheritdoc/>
    public string Accent => "#D9CCFF";
    /// <inheritdoc/>
    public int MinimumTitleWidth => 96;
    /// <inheritdoc/>
    public int MinimumValueWidth => 116;
    /// <inheritdoc/>
    public WidgetClock Clock => ClockWidget.Settings;
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings =>
    [
        new("timeFormat", "Time format", "24", Required: true)
        {
            Kind = WidgetSettingKind.Dropdown,
            Options = [new("24", "24-hour"), new("12", "12-hour (AM/PM)")]
        },
        new("showSeconds", "Show seconds", "false") { Kind = WidgetSettingKind.Boolean }
    ];

    /// <inheritdoc/>
    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Clock.ReadConfigured!(context, "local"));
    }
}
