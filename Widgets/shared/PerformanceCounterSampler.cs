using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace DeskBars.Widgets;

/// <summary>Owns a PDH query and reads the named instances of a Windows performance counter.</summary>
internal sealed class PerformanceCounterSampler : IDisposable
{
    private const uint DoubleFormat = 0x200;
    private const uint MoreData = 0x800007D2;
    private readonly nint counter;
    private nint query;
    private nint buffer;
    private uint capacity;
    private bool primed;
    private bool awaitingSample;

    /// <summary>Opens a query using the English counter path on any Windows display language.</summary>
    internal PerformanceCounterSampler(string path)
    {
        if (PdhOpenQuery(null, 0, out query) != 0)
        {
            query = 0;
            return;
        }

        if (PdhAddEnglishCounter(query, path, 0, out counter) != 0)
        {
            counter = 0;
            Dispose();
        }
    }

    /// <summary>Collects the pair of samples needed to establish a rate on a fresh counter.</summary>
    internal async ValueTask<(string Name, double Value)[]> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var samples = Read().ToArray();
        if (!awaitingSample) return samples;
        await Task.Delay(300, cancellationToken).ConfigureAwait(false);
        return Read().ToArray();
    }

    private IEnumerable<(string Name, double Value)> Read()
    {
        awaitingSample = false;
        if (query == 0 || counter == 0) yield break;
        if (PdhCollectQueryData(query) != 0)
        {
            primed = false;
            yield break;
        }
        if (!primed)
        {
            primed = true;
            awaitingSample = true;
            yield break;
        }

        var size = capacity;
        var status = PdhGetFormattedCounterArray(counter, DoubleFormat, ref size, out var count, buffer);
        if (status == MoreData && size > capacity)
        {
            buffer = buffer == 0 ? Marshal.AllocHGlobal(checked((int)size)) :
                Marshal.ReAllocHGlobal(buffer, checked((nint)size));
            capacity = size;
            status = PdhGetFormattedCounterArray(counter, DoubleFormat, ref size, out count, buffer);
        }
        if (status != 0) yield break;

        var stride = Marshal.SizeOf<CounterItem>();
        for (var index = 0; index < count; index++)
        {
            var item = Marshal.PtrToStructure<CounterItem>(buffer + checked(index * stride));
            if (item.Value.Status <= 1 && double.IsFinite(item.Value.Number) &&
                Marshal.PtrToStringUni(item.Name) is { } name)
                yield return (name, item.Value.Number);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (query != 0) PdhCloseQuery(query);
        if (buffer != 0) Marshal.FreeHGlobal(buffer);
        query = buffer = 0;
        capacity = 0;
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct CounterValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Number;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem
    {
        public nint Name;
        public CounterValue Value;
    }

    /// <summary>Opens a Windows Performance Data Helper query.</summary>
    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, nint userData, out nint query);

    /// <summary>Binds a locale-independent counter path to an existing query.</summary>
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(nint query, string path, nint userData, out nint counter);

    /// <summary>Collects the next sample for an open counter query.</summary>
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    /// <summary>Reads the counter values for the instances matched by the query.</summary>
    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint bytes, out uint count, nint buffer);

    /// <summary>Closes a query and releases its counter handles.</summary>
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
