using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Operations;

namespace Workspace.Core.Tests.Operations;

public sealed class OperationQueueTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly OperationQueue _queue = new(TimeProvider.System, NullLogger<OperationQueue>.Instance);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(OperationLane.Read, 4)]
    [InlineData(OperationLane.Write, 1)]
    [InlineData(OperationLane.Background, 1)]
    public async Task Lane_LimitsConcurrency(OperationLane lane, int limit)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = 0;
        var maxRunning = 0;
        var handles = Enumerable.Range(0, 10).Select(i => _queue.Enqueue(new OperationRequest($"op{i}", lane, async _ =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref maxRunning, now);
            await release.Task;
            Interlocked.Decrement(ref running);
        }))).ToList();

        await WaitUntil(() => Volatile.Read(ref running) == limit);
        await Task.Delay(100, Ct);

        Assert.Equal(limit, handles.Count(handle => handle.State == OperationState.Running));
        Assert.Equal(10 - limit, handles.Count(handle => handle.State == OperationState.Queued));

        release.SetResult();
        await Task.WhenAll(handles.Select(handle => handle.Completion)).WaitAsync(Timeout, Ct);
        Assert.Equal(limit, maxRunning);
        Assert.All(handles, handle => Assert.Equal(OperationState.Succeeded, handle.State));
    }

    [Fact]
    public async Task WriteAndBackground_RunAlongsideEachOther()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var write = _queue.Enqueue(new OperationRequest("write", OperationLane.Write, _ => release.Task));
        await WaitUntil(() => write.State == OperationState.Running);

        var background = _queue.Enqueue(new OperationRequest("bg", OperationLane.Background, _ => Task.CompletedTask));
        await background.Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(OperationState.Succeeded, background.State);
        Assert.Equal(OperationState.Running, write.State);
        release.SetResult();
        await write.Completion.WaitAsync(Timeout, Ct);
    }

    [Fact]
    public async Task CancelQueued_NeverRunsBody()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = _queue.Enqueue(new OperationRequest("blocker", OperationLane.Write, _ => release.Task));
        await WaitUntil(() => blocker.State == OperationState.Running);
        var ran = false;
        var queued = _queue.Enqueue(new OperationRequest("queued", OperationLane.Write, _ =>
        {
            ran = true;
            return Task.CompletedTask;
        }));

        queued.Cancel();
        await queued.Completion.WaitAsync(Timeout, Ct);
        release.SetResult();
        await blocker.Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(OperationState.Cancelled, queued.State);
        Assert.False(ran);
        Assert.Null(queued.Error);
        Assert.Equal(OperationState.Succeeded, blocker.State);
    }

    [Fact]
    public async Task CancelRunning_CancelsBodyToken()
    {
        var handle = _queue.Enqueue(new OperationRequest("slow", OperationLane.Read,
            context => Task.Delay(System.Threading.Timeout.Infinite, context.CancellationToken)));
        await WaitUntil(() => handle.State == OperationState.Running);

        handle.Cancel();
        await handle.Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(OperationState.Cancelled, handle.State);
        Assert.Null(handle.Error);
    }

    [Fact]
    public async Task BodyThrows_FailedWithErrorAndCompletionDoesNotFault()
    {
        var error = new InvalidOperationException("boom");
        var handle = _queue.Enqueue(new OperationRequest("bad", OperationLane.Read, _ => throw error));

        await handle.Completion.WaitAsync(Timeout, Ct);

        Assert.True(handle.Completion.IsCompletedSuccessfully);
        Assert.Equal(OperationState.Failed, handle.State);
        Assert.Same(error, handle.Error);
    }

    [Fact]
    public async Task RunAsync_ReturnsResult()
    {
        var result = await _queue.RunAsync("answer", OperationLane.Read, _ => Task.FromResult(42), Ct);

        Assert.Equal(42, result);
    }

    [Fact]
    public async Task RunAsync_RethrowsBodyException()
    {
        var error = new InvalidOperationException("boom");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _queue.RunAsync<int>("bad", OperationLane.Write, _ => throw error, Ct));

        Assert.Same(error, thrown);
    }

    [Fact]
    public async Task RunAsync_CallerTokenCancelsRunningBody()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = _queue.RunAsync("slow", OperationLane.Read, async context =>
        {
            started.SetResult();
            await Task.Delay(System.Threading.Timeout.Infinite, context.CancellationToken);
            return 0;
        }, caller.Token);
        await started.Task.WaitAsync(Timeout, Ct);

        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Timeout, Ct));
    }

    [Fact]
    public async Task RunAsync_AlreadyCancelledToken_NeverRunsBody()
    {
        var ran = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _queue.RunAsync("never", OperationLane.Read, _ =>
        {
            ran = true;
            return Task.FromResult(0);
        }, new CancellationToken(canceled: true)));

        Assert.False(ran);
    }

    [Fact]
    public async Task Progress_CoalescedAndLastReportDelivered()
    {
        var events = 0;
        OperationProgress? seenLast = null;
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = _queue.Enqueue(new OperationRequest("progress", OperationLane.Background, async context =>
        {
            await go.Task;
            for (var i = 1; i <= 1000; i++)
            {
                context.Progress.Report(new OperationProgress(i / 1000.0, $"file {i}"));
            }

            reported.SetResult();
            await finish.Task;
        }));
        await WaitUntil(() => handle.State == OperationState.Running);
        handle.Changed += (_, _) =>
        {
            Interlocked.Increment(ref events);
            seenLast = handle.LastProgress;
        };
        go.SetResult();

        await reported.Task.WaitAsync(Timeout, Ct);
        await WaitUntil(() => seenLast?.Fraction == 1.0);
        await Task.Delay(300, Ct);

        // 1000 reports in well under 100 ms: the first raises at once, the rest coalesce into one.
        Assert.InRange(events, 2, 3);
        Assert.Equal("file 1000", handle.LastProgress!.Detail);
        finish.SetResult();
        await handle.Completion.WaitAsync(Timeout, Ct);
    }

    [Fact]
    public async Task Active_ListsShownOperationsUntilThreeSecondsAfterFinish()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = _queue.Enqueue(new OperationRequest("shown", OperationLane.Write, _ => release.Task));
        var hidden = _queue.Enqueue(new OperationRequest("hidden", OperationLane.Read, _ => release.Task) { ShowInUi = false });

        Assert.Equal([shown], _queue.Active);
        Assert.True(hidden.Id > shown.Id);

        var removed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.ActiveChanged += (_, _) =>
        {
            if (_queue.Active.Count == 0)
            {
                removed.TrySetResult();
            }
        };
        release.SetResult();
        await shown.Completion.WaitAsync(Timeout, Ct);
        var finished = Stopwatch.StartNew();
        Assert.Equal([shown], _queue.Active);

        await removed.Task.WaitAsync(Timeout, Ct);

        Assert.InRange(finished.Elapsed, TimeSpan.FromSeconds(2.8), TimeSpan.FromSeconds(6));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(deadline.Elapsed < Timeout, "Condition not met in time.");
            await Task.Delay(5, Ct);
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        var current = Volatile.Read(ref target);
        while (value > current)
        {
            var seen = Interlocked.CompareExchange(ref target, value, current);
            if (seen == current)
            {
                return;
            }

            current = seen;
        }
    }
}
