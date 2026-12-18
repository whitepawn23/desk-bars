using System;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;

namespace DeskBars.Widgets;

/// <summary>Derives throughput from successive snapshots of active network adapters.</summary>
internal sealed class NetworkRateSampler
{
    private (long Received, long Sent, long Timestamp, string[] Adapters)? previousNetwork;

    /// <summary>Reads rates in bytes per second. The first sample or a changed adapter set establishes a baseline.</summary>
    internal (double? Download, double? Upload) Read()
    {
        try
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces().Where(adapter =>
                adapter.OperationalStatus == OperationalStatus.Up &&
                adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .OrderBy(adapter => adapter.Id, StringComparer.Ordinal).ToArray();
            long received = 0, sent = 0;
            var ids = new string[adapters.Length];
            for (var index = 0; index < adapters.Length; index++)
            {
                var adapter = adapters[index];
                var stats = adapter.GetIPStatistics();
                ids[index] = adapter.Id;
                received += stats.BytesReceived;
                sent += stats.BytesSent;
            }
            var timestamp = Stopwatch.GetTimestamp();
            var previous = previousNetwork;
            previousNetwork = (received, sent, timestamp, ids);
            // Different adapter sets or reset counters do not produce comparable totals.
            if (previous is not { } value || timestamp <= value.Timestamp ||
                !value.Adapters.SequenceEqual(ids, StringComparer.Ordinal)) return default;

            var seconds = Stopwatch.GetElapsedTime(value.Timestamp, timestamp).TotalSeconds;
            return (received >= value.Received ? (received - value.Received) / seconds : null,
                sent >= value.Sent ? (sent - value.Sent) / seconds : null);
        }
        catch (NetworkInformationException)
        {
            previousNetwork = null;
            return default;
        }
    }

    /// <summary>Formats a directional rate using the compact readout precision.</summary>
    internal static string FormatDirectionalRate(double? rate) => rate switch
    {
        >= 10 * 1024 * 1024 and double bytes => $"{bytes / (1024 * 1024):0} MiB/s",
        >= 1024 * 1024 and double bytes => $"{bytes / (1024 * 1024):0.0} MiB/s",
        >= 1024 and double bytes => $"{bytes / 1024:0} KiB/s",
        double bytes => $"{bytes:0} B/s",
        _ => "—"
    };

    /// <summary>Describes the current rate and the average and peak of the retained samples.</summary>
    internal static string DescribeDirection(string direction, double? rate, double[] history)
    {
        var current = rate is null ? "Waiting for a network sample" : FormatDirectionalRate(rate);
        var detail = $"{direction}: {current}";
        if (history.Length == 0) return detail;

        return $"{detail}\nAverage (last {history.Length}): {FormatDirectionalRate(history.Average())}" +
            $"\nPeak (last {history.Length}): {FormatDirectionalRate(history.Max())}";
    }
}
