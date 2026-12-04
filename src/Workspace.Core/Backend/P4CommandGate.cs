namespace Workspace.Core.Backend;

/// <summary>
/// Process-wide limit on p4 commands: at most <c>maxConcurrent</c> running and a steady start rate (a burst of
/// one second's worth, then one per interval). Every p4 process is one server connection, so this bounds what
/// any caller bug can do to the server. Excess commands wait; none are dropped.
/// </summary>
internal sealed class P4CommandGate
{
    private readonly SemaphoreSlim _slots;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _burst;
    private readonly long _origin;
    private readonly Lock _lock = new();

    // Earliest start the next reservation gets, relative to _origin (the GCRA "theoretical arrival time").
    private TimeSpan _nextStart;

    public P4CommandGate(int maxConcurrent, int maxPerSecond, TimeProvider time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrent, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPerSecond, 1);

        _slots = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        _time = time;
        _interval = TimeSpan.FromSeconds(1.0 / maxPerSecond);
        _burst = _interval * (maxPerSecond - 1);
        _origin = time.GetTimestamp();
    }

    /// <summary>Waits for a free slot and a start time. Returns how long the rate limit delayed the start. Call <see cref="Exit"/> after.</summary>
    public async Task<TimeSpan> EnterAsync(CancellationToken ct)
    {
        await _slots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var delay = Reserve();
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, _time, ct).ConfigureAwait(false);
            }

            return delay;
        }
        catch
        {
            _slots.Release();
            throw;
        }
    }

    public void Exit() => _slots.Release();

    private TimeSpan Reserve()
    {
        lock (_lock)
        {
            var now = _time.GetElapsedTime(_origin);
            var start = _nextStart > now ? _nextStart : now;
            _nextStart = start + _interval;
            var delay = start - _burst - now;
            return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
        }
    }
}
