namespace DesktopBars;

/// <summary>Stores the presentation and selected time zone of one clock on a bar.</summary>
public sealed record BarClock(Guid Id, string WidgetId, string Zone, int Scale, string? Color, bool ShowSeconds = false);
