using System.Windows.Threading;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Identifies the tile that initiated an interaction or a per-bar reading.</summary>
internal sealed record WidgetNotificationAnchor(BarWindow Bar, string TileId);

/// <summary>Queues notifications until their widget can present them and dispatches registered actions.</summary>
internal sealed class WidgetNotificationHost(
    Func<string, WidgetInfo?> findWidget, Func<string, IEnumerable<WidgetNotificationAnchor>> findAnchors) : IDisposable
{
    // Shared readings use a null source. Per-bar readings retain the exact tile even when its window is temporarily unavailable.
    private sealed record Key(string WidgetId, WidgetNotificationAnchor? Source);
    private sealed class Delivery(Key key, WidgetNotification notice,
        (string Scope, string Id)? activity = null, Action? delivered = null)
    {
        internal Key Key { get; } = key;
        internal WidgetNotification Notice { get; set; } = notice;
        internal (string Scope, string Id)? Activity { get; } = activity;
        internal Action? Delivered { get; set; } = delivered;
        internal HashSet<string>? Items { get; set; }
        internal Action<IReadOnlySet<string>>? ItemsPresented { get; init; }
        internal Func<IReadOnlySet<string>, bool>? ItemsCurrent { get; init; }
        internal WidgetNotificationAnchor? Anchor { get; set; }
        internal WidgetNotificationWindow? Window { get; set; }
        internal DispatcherTimer? Timer { get; set; }
        internal bool Presented { get; set; }
    }

    private readonly List<Delivery> deliveries = [];
    private readonly Dictionary<Key, HashSet<string>> shownItems = [];
    private readonly Dictionary<string, WidgetNotificationAnchor> preferred = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string WidgetId, string ActionId), Action<Delivery>> actions = [];

    internal void RegisterAction(string widgetId, string actionId, Action<WidgetNotificationAnchor> run) =>
        actions.Add((widgetId, actionId), delivery =>
        {
            var anchor = delivery.Anchor!;
            Remove(delivery);
            run(anchor);
        });

    internal void RegisterSnooze(string widgetId, string actionId, TimeSpan delay) =>
        actions.Add((widgetId, actionId), delivery =>
        {
            CloseWindow(delivery);
            var timer = new DispatcherTimer { Interval = delay };
            delivery.Timer = timer;
            timer.Tick += (_, _) =>
            {
                StopTimer(delivery);
                RetryPending();
            };
            timer.Start();
        });

    internal void RememberSource(string widgetId, WidgetNotificationAnchor anchor)
    {
        if (anchor.Bar.FindNotificationAnchor(widgetId, anchor.TileId) is not null)
            preferred[widgetId] = anchor;
    }

    /// <summary>Queues a discrete notice and acknowledges delivery only after a window has been shown.</summary>
    internal void Enqueue(string widgetId, WidgetNotification notice, WidgetNotificationAnchor? source = null,
        (string Scope, string Id)? activity = null, Action? delivered = null)
    {
        if (findWidget(widgetId) is not { } widget) return;
        var key = new Key(widget.Id, source);
        if (activity is not null && deliveries.Any(item => item.Key == key && item.Activity == activity)) return;
        deliveries.Add(new(key, notice, activity, delivered));
    }

    internal IReadOnlySet<string>? RetainedItems(string widgetId, WidgetNotificationAnchor? source) =>
        deliveries.FirstOrDefault(item => item.Key == new Key(widgetId, source) && item.Presented && item.Items is not null)?.Items;

    /// <summary>Reconciles a replaceable notice against the complete current set of item identities from the provider.</summary>
    internal void UpdateItems(string widgetId, WidgetNotification? notice, IReadOnlyList<string> items,
        WidgetNotificationAnchor? source = null, Action<IReadOnlySet<string>>? itemsPresented = null,
        Func<IReadOnlySet<string>, bool>? itemsCurrent = null)
    {
        if (findWidget(widgetId) is not { } widget) return;
        var key = new Key(widget.Id, source);
        var delivery = deliveries.FirstOrDefault(item => item.Key == key && item.Items is not null);
        if (notice is null || items.Count == 0)
        {
            shownItems.Remove(key);
            if (delivery is not null) Remove(delivery);
            return;
        }

        var current = items.ToHashSet(StringComparer.Ordinal);
        shownItems.TryGetValue(key, out var shown);
        shown?.IntersectWith(current);
        if (delivery is null)
        {
            if (shown?.IsSupersetOf(current) != true)
                deliveries.Add(new(key, notice) { Items = current, ItemsPresented = itemsPresented, ItemsCurrent = itemsCurrent });
            return;
        }
        if (!delivery.Presented && shown?.IsSupersetOf(current) == true)
        {
            Remove(delivery);
            return;
        }

        if (delivery.Items!.SetEquals(current) && delivery.Notice.Title == notice.Title &&
            delivery.Notice.Message == notice.Message) return;
        var added = !current.IsSubsetOf(delivery.Items);
        delivery.Items = current;
        delivery.Notice = notice;
        // A freshly eligible item can alert immediately. Changes to text or removals preserve the existing snooze.
        if (added) StopTimer(delivery);
        if (delivery.Window is { } window)
        {
            window.UpdateText(notice);
            shownItems[key] = new(current, StringComparer.Ordinal);
            delivery.ItemsPresented?.Invoke(current);
        }
    }

    /// <summary>Tries pending notices after the bar tiles are updated.</summary>
    internal void RetryPending()
    {
        var busy = deliveries.Where(item => item.Window is not null || item.Timer is not null)
            .Select(item => item.Key).ToHashSet();
        foreach (var delivery in deliveries.ToArray())
        {
            if (delivery.Items is { } items && delivery.ItemsCurrent?.Invoke(items) == false)
            {
                Remove(delivery);
                continue;
            }
            if (busy.Contains(delivery.Key)) continue;
            if (findWidget(delivery.Key.WidgetId) is not { } widget)
            {
                Remove(delivery);
                continue;
            }
            if (Present(delivery, widget.Name)) busy.Add(delivery.Key);
        }
    }

    private IEnumerable<WidgetNotificationAnchor> Anchors(Delivery delivery)
    {
        if (delivery.Key.Source is { } source)
        {
            yield return source;
            yield break;
        }
        if (delivery.Anchor is { } previous) yield return previous;
        if (preferred.TryGetValue(delivery.Key.WidgetId, out var anchor)) yield return anchor;
        foreach (var candidate in findAnchors(delivery.Key.WidgetId)) yield return candidate;
    }

    private bool Present(Delivery delivery, string name)
    {
        var key = delivery.Key;
        foreach (var anchor in Anchors(delivery).Distinct())
        {
            if (anchor.Bar.FindNotificationAnchor(key.WidgetId, anchor.TileId) is not { } tile) continue;
            var offered = delivery.Notice.Actions.Where(action => action is not null &&
                !string.IsNullOrWhiteSpace(action.Id) && !string.IsNullOrWhiteSpace(action.Label) &&
                actions.ContainsKey((key.WidgetId, action.Id))).DistinctBy(action => action.Id).ToArray();
            var window = new WidgetNotificationWindow(name, delivery.Notice, offered, id =>
            {
                if (actions.TryGetValue((key.WidgetId, id), out var run)) run(delivery);
            }) { Owner = anchor.Bar };
            if (!window.ShowAt(anchor.Bar, tile))
            {
                window.Close();
                continue;
            }
            delivery.Anchor = anchor;
            delivery.Window = window;
            delivery.Presented = true;
            window.Closed += (_, _) =>
            {
                if (delivery.Window == window) Remove(delivery, closeWindow: false);
            };
            if (delivery.Items is { } items)
            {
                shownItems[key] = new(items, StringComparer.Ordinal);
                delivery.ItemsPresented?.Invoke(items);
            }
            delivery.Delivered?.Invoke();
            delivery.Delivered = null;
            return true;
        }
        return false;
    }

    internal void Refresh(BarWindow bar)
    {
        foreach (var delivery in deliveries.Where(item => item.Anchor?.Bar == bar).ToArray())
        {
            if (delivery.Window is not { } window) continue;
            var anchor = delivery.Anchor!;
            if (bar.FindNotificationAnchor(delivery.Key.WidgetId, anchor.TileId) is not { } tile ||
                !window.Reposition(bar, tile))
                CloseWindow(delivery);
        }
    }

    internal void RemoveBar(BarWindow bar)
    {
        foreach (var delivery in deliveries.Where(item => item.Key.Source?.Bar == bar).ToArray())
            Remove(delivery);
        foreach (var delivery in deliveries.Where(item => item.Anchor?.Bar == bar).ToArray())
        {
            CloseWindow(delivery);
            delivery.Anchor = null;
        }
        foreach (var key in shownItems.Keys.Where(key => key.Source?.Bar == bar).ToArray())
            shownItems.Remove(key);
        foreach (var id in preferred.Where(item => item.Value.Bar == bar).Select(item => item.Key).ToArray())
            preferred.Remove(id);
    }

    private static void CloseWindow(Delivery delivery)
    {
        var window = delivery.Window;
        delivery.Window = null;
        window?.Close();
    }

    private static void StopTimer(Delivery delivery)
    {
        delivery.Timer?.Stop();
        delivery.Timer = null;
    }

    private void Remove(Delivery delivery, bool closeWindow = true)
    {
        deliveries.Remove(delivery);
        StopTimer(delivery);
        if (closeWindow) CloseWindow(delivery);
        else delivery.Window = null;
    }

    public void Dispose()
    {
        foreach (var delivery in deliveries.ToArray()) Remove(delivery);
        preferred.Clear();
        shownItems.Clear();
    }
}
