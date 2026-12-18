// deskbars:include ClockWidget.cs
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Displays one clock for each time zone selected on a bar.</summary>
/// <remarks>The stable ID retains saved assignments created by earlier DeskBars versions.</remarks>
public sealed class WorldClockWidget : IDeskBarsWidget
{
    /// <inheritdoc/>
    public string Id => "example.local-time";
    /// <inheritdoc/>
    public string Name => "World Clock";
    /// <inheritdoc/>
    public string Category => "Time";
    /// <inheritdoc/>
    public string Description => "Add clocks for local time or cities in other time zones.";
    /// <inheritdoc/>
    public string Accent => "#D9CCFF";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 154,
        CompactHeaderWidth: 76, CompactBodyWidth: 104)
    {
        DetailHeaderWidth = 110,
        DetailFooterWidth = 122,
        DetailReadout = new(24),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight
    }) with
    {
        TooltipLayout = new WidgetTooltipLayout(320,
            new(320, WidgetAnchor.TopLeft, context => WidgetVisuals.TooltipBody(context)),
            new(320, WidgetAnchor.BottomLeft, WidgetVisuals.TooltipFooter), [])
    };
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
