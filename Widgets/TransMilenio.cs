// deskbars:include TransMilenioFeed.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DesktopBars.WidgetSdk;

/// <summary>Shows the next bus for one TransMilenio route and boarding point.</summary>
public sealed class TransMilenioWidget : IDeskBarsWidget
{
    private const string RouteKey = "route";
    private const string StopKey = "stop";
    private static readonly CultureInfo DisplayCulture = CultureInfo.GetCultureInfo("es-CO");
    private static readonly TransMilenioFeed Feed = new();

    /// <inheritdoc/>
    public bool ReportsDataRequests => true;

    /// <inheritdoc/>
    public string Id => "transmilenio";
    /// <inheritdoc/>
    public string Name => "TransMilenio";
    /// <inheritdoc/>
    public string Category => "Mobility";
    /// <inheritdoc/>
    public string Description => "Muestra el próximo bus en el paradero seleccionado según la predicción en tiempo real o el horario oficial.";
    /// <inheritdoc/>
    public string Tooltip => "Selecciona una ruta y un paradero para ver la próxima llegada.";
    /// <inheritdoc/>
    public string Accent => "#FFA98F";
    /// <inheritdoc/>
    public WidgetPresentation Presentation => WidgetPresentation.Standard(new(DetailBodyWidth: 210,
        CompactHeaderWidth: 118, CompactBodyWidth: 178)
    {
        DetailHeaderWidth = 154,
        DetailHeaderFollowsBodyWidth = true,
        DetailFooterWidth = 210,
        FooterColor = "#9AA6B8",
        DetailFooterContent = context => WidgetVisuals.CardFooter(context),
        DetailBodyAnchor = WidgetAnchor.MiddleLeft,
        DetailReadout = new(22),
        CompactReadout = new(16),
        CompactBodyAnchor = WidgetAnchor.MiddleRight,
        DetailIndicators = [new(WidgetIndicatorKind.Status, WidgetRegion.Header, WidgetAnchor.TopRight)],
        CompactIndicators = [new(WidgetIndicatorKind.Status, WidgetRegion.Body, WidgetAnchor.MiddleRight)]
    }) with
    {
        TooltipLayout = new WidgetTooltipLayout(320,
            new(320, WidgetAnchor.TopLeft, context => WidgetVisuals.TooltipBody(context)),
            new(320, WidgetAnchor.BottomLeft, WidgetVisuals.TooltipFooter),
            [new(WidgetIndicatorKind.Status, WidgetRegion.Body, WidgetAnchor.TopRight)])
    };
    /// <inheritdoc/>
    public bool IsConfigurable => true;
    /// <inheritdoc/>
    public bool SettingsPerBar => true;
    /// <inheritdoc/>
    public WidgetRefresh Refresh => new(30, 30, 300)
    {
        Options = [new("30", "30 segundos"), new("60", "1 minuto"), new("120", "2 minutos"), new("300", "5 minutos")]
    };

    /// <inheritdoc/>
    public IReadOnlyList<WidgetSetting> Settings =>
    [
        new("timeFormat", "Formato de hora", "24", Required: true)
        {
            Kind = WidgetSettingKind.Dropdown,
            Options = [new("24", "24 horas"), new("12", "12 horas (a. m./p. m.)")]
        },
        new(RouteKey, "Ruta", Required: true)
        {
            Kind = WidgetSettingKind.Dropdown, PerInstance = true,
            Lookup = new(null, (_, token) => LoadRoutesAsync(token))
            { LoadWithContextAsync = (context, _, token) => LoadRoutesAsync(token, context) }
        },
        new(StopKey, "Paradero", Required: true)
        {
            Kind = WidgetSettingKind.Dropdown, PerInstance = true, MaxLength = 64,
            Lookup = new(RouteKey, (route, token) => LoadStopsAsync(route, token))
            { LoadWithContextAsync = (context, route, token) => LoadStopsAsync(route, token, context) }
        }
    ];

    /// <inheritdoc/>
    public async ValueTask<WidgetReading> ReadAsync(WidgetContext context, CancellationToken cancellationToken)
    {
        var routeId = context.Parameter(RouteKey, "");
        var stopId = context.Parameter(StopKey, "");
        TransMilenioFeed.RouteSchedule? route;
        try { route = await Feed.GetRouteAsync(routeId, cancellationToken, context).ConfigureAwait(false); }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && TransMilenioFeed.IsSourceError(error))
        {
            return new("Sin datos", Detail: "Sin datos en tiempo real ni en el horario publicado.")
            {
                Status = WidgetReadingStatus.NotLive,
                CardFooter = "Sin datos de llegadas",
                TooltipFooter = "Fuente: TransMilenio GTFS Realtime · horario oficial GTFS"
            };
        }
        if (route is null || !route.Stops.TryGetValue(stopId, out var stop))
            return new("Sin datos", Detail: "Sin datos para la ruta y el paradero seleccionados.")
            {
                Status = WidgetReadingStatus.NotLive,
                CardFooter = "Sin datos de llegadas",
                TooltipFooter = "Fuente: TransMilenio GTFS Realtime · horario oficial GTFS"
            };

        var realtime = await TransMilenioFeed.ReadLiveAsync(route, stopId, context.LocalTime, cancellationToken, context).ConfigureAwait(false);
        return CreateReading(route, stop, realtime, context.LocalTime, context.Parameter("timeFormat", "24") == "12");
    }

    /// <summary>Labels the displayed arrival with its actual data source and the selected boarding point.</summary>
    private static WidgetReading CreateReading(TransMilenioFeed.RouteSchedule route,
        TransMilenioFeed.Stop stop, TransMilenioFeed.LiveResult realtime, DateTimeOffset now, bool twelveHour)
    {
        var arrival = realtime.Arrival ?? route.NextScheduled(stop.Id, now, realtime.Excluded);
        var title = $"{route.Route.Code} · {stop.Name}";
        var destination = route.Route.Id;
        var point = $"Paradero: {route.StopLabel(stop)}";
        if (arrival is null)
            return new("Sin datos", Detail: $"{destination}\n{point}\nSin datos en tiempo real ni llegadas programadas en las próximas 24 horas.")
            {
                Title = title,
                Status = WidgetReadingStatus.NotLive,
                CardFooter = "Sin datos de llegadas",
                TooltipFooter = "Fuente: TransMilenio GTFS Realtime · horario oficial GTFS"
            };

        var minutes = Math.Max(0, (int)Math.Ceiling((arrival.Value - now).TotalMinutes));
        var local = arrival.Value.ToOffset(TransMilenioFeed.BogotaOffset);
        var datePrefix = local.Date == now.ToOffset(TransMilenioFeed.BogotaOffset).Date
            ? "" : local.ToString("ddd ", DisplayCulture);
        var clockFormat = twelveHour ? "h:mm tt" : "HH:mm";
        var clock = datePrefix + local.ToString(clockFormat, DisplayCulture);
        var live = realtime.Arrival is not null;
        var status = live ? "En tiempo real" : "Programado";
        var updatedAt = (live ? realtime.UpdatedAt ?? now : now).ToOffset(TransMilenioFeed.BogotaOffset);
        var source = !live
            ? $"Horario oficial · {route.FeedVersion}"
            : $"Predicción oficial · {realtime.UpdatedAt?.ToOffset(TransMilenioFeed.BogotaOffset):HH:mm:ss}";
        var detail = $"{destination}\n{point}\n{status} · {clock} (Bogotá) · {minutes} min";
        return new($"{clock} · {minutes} min", Detail: detail)
        {
            Title = title,
            Status = live ? WidgetReadingStatus.Live : WidgetReadingStatus.NotLive,
            CardFooter = $"{(live ? "En tiempo real" : "Programado")}  · Actualizado {updatedAt:HH:mm}",
            TooltipFooter = $"Fuente: {source}"
        };
    }

    /// <summary>Lists bus routes by their public line code and destination.</summary>
    private async Task<IReadOnlyList<WidgetSettingOption>> LoadRoutesAsync(CancellationToken token, WidgetContext context = default) =>
        (await Feed.GetCatalogAsync(token, context).ConfigureAwait(false)).Routes.Values
            .OrderBy(route => route.Code, StringComparer.OrdinalIgnoreCase).ThenBy(route => route.Destination)
            .Select(route => new WidgetSettingOption(route.Id, route.Id)).ToArray();

    /// <summary>Lists only the boarding points that occur in the selected route's trips.</summary>
    private async Task<IReadOnlyList<WidgetSettingOption>> LoadStopsAsync(string? routeId, CancellationToken token, WidgetContext context = default)
    {
        if (string.IsNullOrWhiteSpace(routeId)) return [];
        var route = await Feed.GetRouteAsync(routeId, token, context).ConfigureAwait(false);
        return route is null ? [] : route.Stops.Values.OrderBy(stop => stop.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(stop => stop.Code).ThenBy(stop => stop.Id)
            .Select(stop => new WidgetSettingOption(stop.Id, route.StopLabel(stop))).ToArray();
    }
}
