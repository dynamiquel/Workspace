using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Settings;

namespace Workspace.Core.Tests.Backend;

public sealed class P4CommandGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Enter_BlocksBeyondConcurrencyLimitUntilExit()
    {
        var gate = new P4CommandGate(maxConcurrent: 2, maxPerSecond: 50, TimeProvider.System);
        await gate.EnterAsync(Ct);
        await gate.EnterAsync(Ct);

        var third = gate.EnterAsync(Ct);
        await Task.Delay(100, Ct);
        Assert.False(third.IsCompleted);

        gate.Exit();
        await third.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    [Fact]
    public async Task Enter_AllowsOneSecondBurstThenSpacesStarts()
    {
        var gate = new P4CommandGate(maxConcurrent: 16, maxPerSecond: 50, new FrozenClock());
        var delays = new List<TimeSpan>();

        for (var i = 0; i < 55; i++)
        {
            delays.Add(await gate.EnterAsync(Ct));
            gate.Exit();
        }

        Assert.All(delays.Take(50), delay => Assert.Equal(TimeSpan.Zero, delay));
        Assert.Equal([20, 40, 60, 80, 100], delays.Skip(50).Select(delay => (int)Math.Round(delay.TotalMilliseconds)));
    }

    [Fact]
    public async Task Enter_CancelledWhileWaiting_DoesNotLeakSlot()
    {
        var gate = new P4CommandGate(maxConcurrent: 1, maxPerSecond: 50, TimeProvider.System);
        await gate.EnterAsync(Ct);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.EnterAsync(cancel.Token));
        gate.Exit();

        await gate.EnterAsync(Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    [Fact]
    public async Task Runner_FailedLogin_RedactsPasswordInException()
    {
        var options = new P4Options { P4Path = Path.Combine(Path.GetTempPath(), "no-such-p4-" + Guid.NewGuid().ToString("N")) };
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), new NullP4CommandLog(), TimeProvider.System, NullLogger<P4Runner>.Instance);

        var error = await Assert.ThrowsAsync<P4Exception>(() =>
            runner.RunAsync(new P4Context("localhost:1666", "alice", null, null), P4Commands.Login("hunter2"), Ct));

        Assert.Equal("<redacted>", error.Command!.StdinText);
        Assert.DoesNotContain("hunter2", error.ToString(), StringComparison.Ordinal);
    }

    // Time never advances, so the reserved delays are exact; the waits themselves still use real timers.
    private sealed class FrozenClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
