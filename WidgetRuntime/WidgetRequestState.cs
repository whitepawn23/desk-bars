using System.Diagnostics;

namespace DesktopBars;

/// <summary>Counts data requests scoped to one widget assignment.</summary>
internal sealed class WidgetRequestState
{
    private int active;
    private long lastStart;

    // Keep an actual request visible for at least one render even if it completed synchronously.
    internal bool IsLoading
    {
        get
        {
            var start = Volatile.Read(ref lastStart);
            return Volatile.Read(ref active) > 0 ||
                (start > 0 && Stopwatch.GetElapsedTime(start) < TimeSpan.FromMilliseconds(200));
        }
    }

    /// <summary>Records a request before I/O begins and returns a lease that can end on any thread.</summary>
    internal IDisposable Begin(Action? notify)
    {
        Interlocked.Increment(ref active);
        Volatile.Write(ref lastStart, Stopwatch.GetTimestamp());
        notify?.Invoke();
        return new Request(this);
    }

    private sealed class Request(WidgetRequestState state) : IDisposable
    {
        private WidgetRequestState? owner = state;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref owner, null) is { } requestState)
                Interlocked.Decrement(ref requestState.active);
        }
    }
}
