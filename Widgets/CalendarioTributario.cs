using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using DesktopBars.WidgetSdk;

public sealed class CalendarioTributario : IDeskBarsWidget
{
    private const string ReminderTime = "reminderTime";
    private const int AgendaRefreshSeconds = 10;
    public bool ReportsDataRequests => true;
    public bool IsConfigurable => true;

    /// <inheritdoc/>
    public string Id => "co.calendario-tributario";
    public string Name => "Calendario Tributario";
    public string Category => "Finance";
    public string Description => "Calendarios tributarios nacionales y municipales de Colombia. Haz clic para agregar empresas.";
    public string Accent => "#D6FB62";
    public WidgetRefresh Refresh => new(AgendaRefreshSeconds, AgendaRefreshSeconds, AgendaRefreshSeconds);
    public IReadOnlyList<WidgetSetting> Settings { get; } =
    [
        new(ReminderTime, "Recordatorio", "08:00") { Kind = WidgetSettingKind.Time },
        new("calendarSyncMinutes", "Sincronizar calendarios cada", "5", Required: true)
        {
            Kind = WidgetSettingKind.Range, Minimum = 1, Maximum = 60, Step = 1,
            Options = Enumerable.Range(1, 60).Select(minutes => new WidgetSettingOption(
                minutes.ToString(CultureInfo.InvariantCulture), minutes == 1 ? "1 minuto" : $"{minutes} minutos")).ToArray()
        }
    ];
    public WidgetPresentation Presentation => new(
        Detail: new WidgetPanelLayout(
            Header: new(110, WidgetAnchor.TopLeft, context => WidgetVisuals.Heading(context)),
            Body: new(188, WidgetAnchor.MiddleLeft, context => WidgetVisuals.Text(
                context, state => state.Reading.Value, 17, weight: FontWeights.SemiBold, noWrap: true)),
            Footer: new(188, WidgetAnchor.BottomLeft, WidgetVisuals.CardFooter),
            Indicators: []) { FooterFollowsBodyWidth = true },
        Compact: new WidgetPanelLayout(
            Header: new(136, WidgetAnchor.MiddleLeft, context => WidgetVisuals.Heading(context, compact: true)),
            Body: new(190, WidgetAnchor.MiddleRight, context =>
            {
                var value = WidgetVisuals.Text(context, state => state.Reading.Value, 16,
                    weight: FontWeights.SemiBold, noWrap: true);
                value.TextAlignment = TextAlignment.Right;
                value.Margin = new Thickness(4, 0, 0, 0);
                return value;
            }),
            Footer: null,
            Indicators: []));

    // The background widget reads the derived agenda. Company selections and history belong to the calendar WebView profile.
    private static readonly string Schedule = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskBars", "calendario-tributario-agenda.json");
    private sealed record Due(string? key, Guid companyId, DateOnly date, string name, string alias, string end, int lead, bool active);
    private DateTime modified;
    private Due[] items = [];

    public ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(Schedule))
        {
            modified = default;
            items = [];
            return ValueTask.FromResult(new WidgetReading("Agregar empresa") { NotificationItems = [] });
        }
        var stamp = File.GetLastWriteTimeUtc(Schedule);
        if (stamp != modified)
        {
            using var request = context.BeginDataRequest();
            using var stream = new FileStream(Schedule, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            items = (JsonSerializer.Deserialize<Due[]>(stream) ?? [])
                .OrderBy(x => x.date).ToArray();
            modified = stamp;
        }
        var bogota = context.LocalTime.ToOffset(TimeSpan.FromHours(-5));
        var today = DateOnly.FromDateTime(bogota.DateTime);
        var upcoming = items.Where(x => x.date >= today).ToArray();
        var next = upcoming.FirstOrDefault(x => x.active);
        var local = context.LocalTime.DateTime;
        var alertDay = DateOnly.FromDateTime(local).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var notificationItems = context.Parameter<TimeOnly?>(ReminderTime, null) is { } reminderTime &&
            TimeOnly.FromDateTime(local) >= reminderTime
            ? upcoming.Where(x => x.companyId != Guid.Empty && x.key is { Length: > 0 } &&
                   x.date.DayNumber - today.DayNumber <= x.lead)
                .DistinctBy(x => (x.companyId, x.key))
                .Select(x =>
                {
                    var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{x.companyId:N}:{x.key}")));
                    var line = $"{x.date:dd/MM/yyyy} · {x.name} · {x.alias} ••{x.end}";
                    return $"{alertDay}:{digest}:{line}";
                }).ToArray()
            : [];
        WidgetNotification? notification = null;
        if (notificationItems.Length > 0)
            notification = new($"{notificationItems.Length} por vencer", string.Empty)
            {
                Severity = WidgetNotificationSeverity.Warning,
                Actions = [new("view-calendar", "Ver calendario"), new("snooze-one-hour", "Recordar en 1 hora")],
                PrimaryActionId = "view-calendar"
            };
        string value = "Ver calendario";
        if (next != null)
        {
            var days = next.date.DayNumber - today.DayNumber;
            var label = next.name.Split(' ')[0];
            value = label + " · " + (days switch { 0 => "Hoy", 1 => "Mañana", _ => days + " días" });
        }
        var tooltip = string.Join("\n", upcoming.Where(x => x.active).Take(5)
            .Select(x => $"{x.date:dd/MM/yyyy} · {x.name} · {x.alias} ••{x.end}"));
        return ValueTask.FromResult(new WidgetReading(value)
        {
            CardFooter = items.FirstOrDefault(x => x.active)?.alias,
            Tooltip = next == null ? Description : tooltip, Notification = notification,
            NotificationItems = notificationItems
        });
    }
}
