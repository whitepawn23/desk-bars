using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>Tracks calendar reminders actually shown, by the recipient's local date and opaque event ID.</summary>
internal sealed class TaxReminderHistory(string path, TimeProvider clock)
{
    private const int ReceiptLength = 75;
    private const int MaxReceipts = 200_000;
    private const int MaxFileBytes = 16 * 1024 * 1024;
    private HashSet<string>? recorded;

    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    private string TodayPrefix => Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ":";

    internal (WidgetNotification? Notice, IReadOnlyList<string> Items) Prepare(
        WidgetNotification? notice, IReadOnlyList<string> items, IReadOnlySet<string>? retained)
    {
        if (notice is null) return (null, []);
        var prefix = TodayPrefix;
        var receipts = Receipts;
        var lines = new List<string>();
        var keys = new List<string>();
        foreach (var item in items)
        {
            if (item.Length <= ReceiptLength + 1 || item[ReceiptLength] != ':') continue;
            var key = item[..ReceiptLength];
            if (!key.StartsWith(prefix, StringComparison.Ordinal) || !IsReceipt(key) ||
                (receipts.Contains(key) && retained?.Contains(key) != true)) continue;
            keys.Add(key);
            lines.Add(item[(ReceiptLength + 1)..]);
        }
        return keys.Count == 0
            ? (null, [])
            : (notice with { Title = $"{keys.Count} por vencer", Message = string.Join("\n", lines) }, keys);
    }

    internal bool IsCurrent(IReadOnlySet<string> items)
    {
        var prefix = TodayPrefix;
        return items.All(item => item.StartsWith(prefix, StringComparison.Ordinal));
    }

    internal void Record(IReadOnlySet<string> items)
    {
        var receipts = Receipts;
        var prefix = TodayPrefix;
        receipts.RemoveWhere(item => !IsRecent(item));
        var changed = false;
        foreach (var item in items)
            if (receipts.Count < MaxReceipts && IsReceipt(item) && item.StartsWith(prefix, StringComparison.Ordinal))
                changed |= receipts.Add(item);
        if (!changed) return;

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew)) JsonSerializer.Serialize(file, receipts);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
        }
    }

    private HashSet<string> Receipts => recorded ??= Load();

    private HashSet<string> Load()
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length <= MaxFileBytes)
                return (JsonSerializer.Deserialize<string[]>(file) ?? [])
                    .Where(item => IsReceipt(item) && IsRecent(item)).Take(MaxReceipts).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine(error);
        }
        return new(StringComparer.Ordinal);
    }

    private bool IsRecent(string item) =>
        DateOnly.TryParseExact(item.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) &&
        day.DayNumber - Today.DayNumber is >= -2 and <= 1;

    private static bool IsReceipt(string? item) => item is { Length: ReceiptLength } && item[10] == ':' &&
        item.AsSpan(11).IndexOfAnyExcept("0123456789ABCDEF") < 0;
}
