using System;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace DeskBars.Widgets;

/// <summary>Derives throughput from successive snapshots of active network adapters.</summary>
internal sealed class NetworkRateSampler
{
    private (long Received, long Sent, long Timestamp, string[] Adapters)? previousNetwork;
    private bool awaitingSample;

    /// <summary>Reads rates and supplies a second sample when the adapter baseline changes.</summary>
    internal async ValueTask<(double? Download, double? Upload)> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rates = Read();
        // An interface change establishes a new baseline rather than comparing unrelated byte counters.
        if (!awaitingSample) return rates;
        await Task.Delay(300, cancellationToken).ConfigureAwait(false);
        return Read();
    }

    private (double? Download, double? Upload) Read()
    {
        awaitingSample = false;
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
                !value.Adapters.SequenceEqual(ids, StringComparer.Ordinal))
            {
                awaitingSample = true;
                return default;
            }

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
        var current = rate is null ? "Esperando una medición de red" : FormatDirectionalRate(rate);
        var detail = $"{direction}: {current}";
        if (history.Length == 0) return detail;

        return $"{detail}\nPromedio (últimas {history.Length} mediciones): {FormatDirectionalRate(history.Average())}" +
            $"\nPico (últimas {history.Length} mediciones): {FormatDirectionalRate(history.Max())}";
    }
}
