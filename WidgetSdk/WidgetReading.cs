namespace DesktopBars.WidgetSdk;

/// <summary>Data from a widget that the host can render in a bar or tooltip.</summary>
/// <param name="Value">The main display text.</param>
/// <param name="Percent">An optional meter value from 0 to 100.</param>
/// <param name="Detail">Additional plain text for the tooltip.</param>
public sealed record WidgetReading(string Value, double? Percent = null, string? Detail = null)
{
    /// <summary>Replacement text for the default tooltip.</summary>
    public string? Tooltip { get; init; }
    /// <summary>Optional body content for widgets that declare a structured tooltip layout.</summary>
    public string? TooltipBody { get; init; }
    /// <summary>Optional footer content for widgets that declare a tooltip footer region.</summary>
    public string? TooltipFooter { get; init; }
    /// <summary>Optional supporting text rendered in a widget card's declared footer region.</summary>
    public string? CardFooter { get; init; }
    /// <summary>Secondary text for the detailed readout.</summary>
    public string? Summary { get; init; }
    /// <summary>Optional color for a summary indicator, such as a positive or negative market change.</summary>
    public string? SummaryColor { get; init; }
    /// <summary>The link the host opens when the reading is activated.</summary>
    public Uri? Link { get; init; }
    /// <summary>A notification to publish with the reading.</summary>
    public WidgetNotification? Notification { get; init; }
    /// <summary>The latest item to track as unread activity.</summary>
    public WidgetActivity? Activity { get; init; }
    /// <summary>The earliest time when the provider permits another request.</summary>
    public DateTimeOffset? RetryAfter { get; init; }
    /// <summary>An optional heading for this reading, such as a ticker symbol.</summary>
    public string? Title { get; init; }
    /// <summary>The filename of a declared alternative icon. An empty value uses the widget's default icon.</summary>
    public string? IconFile { get; init; }
    /// <summary>Optional source status displayed by widgets that declare a status indicator.</summary>
    public WidgetReadingStatus Status { get; init; }
    /// <summary>Time series for the detailed readout.</summary>
    public IReadOnlyList<WidgetTrend> Trends { get; init; } = [];
}

/// <summary>Describes whether the reading comes from a live source or a fallback.</summary>
public enum WidgetReadingStatus
{
    /// <summary>No source indicator is needed.</summary>
    None,
    /// <summary>The reading is current and comes from the live source.</summary>
    Live,
    /// <summary>The live source could not supply the reading.</summary>
    NotLive
}

/// <summary>A trend series drawn by the host.</summary>
/// <param name="Name">The legend label.</param>
/// <param name="Accent">The series color in #RRGGBB notation.</param>
/// <param name="Samples">Values in chronological order. Use double.NaN for missing samples.</param>
public sealed record WidgetTrend(string Name, string Accent, IReadOnlyList<double> Samples);
/// <summary>Plain text for a desktop notification.</summary>
/// <param name="Title">The notification heading.</param>
/// <param name="Message">The notification body.</param>
public sealed record WidgetNotification(string Title, string Message);
/// <summary>An item identified by scope and ID so the host can detect new activity.</summary>
/// <param name="Scope">The feed or resource identifier.</param>
/// <param name="Id">The stable identifier of the latest item.</param>
/// <param name="Time">When the item occurred.</param>
/// <param name="Notification">The notification to use for a new item.</param>
public sealed record WidgetActivity(string Scope, string Id, DateTimeOffset Time, WidgetNotification Notification);
