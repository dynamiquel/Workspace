using Workspace.Core.Operations;
using Workspace.ViewModels.Operations;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Operations;

public sealed class OperationsViewModelTests
{
    private readonly FakeOperationQueue _queue = new();
    private readonly ManualTimeProvider _time = new();

    [Fact]
    public void ReflectsQueueAndHandleChanges()
    {
        using var operations = new OperationsViewModel(_queue, new ImmediateDispatcher(), _time);
        Assert.False(operations.IsBusy);
        Assert.Equal("No operations running", operations.Summary);

        var sync = new FakeOperationQueue.Handle(1, "Syncing");
        var submit = new FakeOperationQueue.Handle(2, "Submitting 42");
        _queue.SetActive(sync, submit);

        Assert.Equal(["Syncing", "Submitting 42"], operations.Items.Select(i => i.Title));
        Assert.Equal(2, operations.ActiveCount);
        Assert.Equal("Waiting", operations.Items[0].StatusText);

        sync.Set(OperationState.Running, new OperationProgress(0.25, "12 of 48 files"));
        var item = operations.Items[0];
        Assert.Equal((25.0, false, "12 of 48 files"), (item.Percent, item.IsIndeterminate, item.StatusText));
        Assert.Equal("25% 12 of 48 files (0:00)", operations.CurrentText);

        submit.Set(OperationState.Running, new OperationProgress(null, null));
        Assert.True(operations.Items[1].IsIndeterminate);
        Assert.Equal("Running", operations.Items[1].StatusText);

        sync.Set(OperationState.Succeeded);
        Assert.Equal((100.0, "Done", false), (item.Percent, item.StatusText, item.IsActive));
        Assert.Equal(1, operations.ActiveCount);
        Assert.Equal("1 operation running", operations.Summary);

        submit.Set(OperationState.Failed, error: new InvalidOperationException("Out of date."));
        Assert.Equal("Failed: Out of date.", operations.Items[1].StatusText);
        Assert.True(operations.Items[1].IsFailed);
        Assert.False(operations.IsBusy);
    }

    [Fact]
    public void CurrentText_ShowsTheRunningOperationAndElapsedTime()
    {
        using var operations = new OperationsViewModel(_queue, new ImmediateDispatcher(), _time);
        var sync = new FakeOperationQueue.Handle(1, "Syncing");
        _queue.SetActive(sync);
        Assert.Equal("Waiting: Syncing", operations.CurrentText);

        sync.Set(OperationState.Running, new OperationProgress(null, null));
        _time.Advance(TimeSpan.FromSeconds(65));

        Assert.Equal("Syncing (1:05)", operations.CurrentText);
        Assert.Equal("1:05", operations.Items[0].ElapsedText);
    }

    [Fact]
    public void RemovedOperations_AreDroppedAndUnsubscribed()
    {
        using var operations = new OperationsViewModel(_queue, new ImmediateDispatcher(), _time);
        var a = new FakeOperationQueue.Handle(1, "A");
        var b = new FakeOperationQueue.Handle(2, "B");
        _queue.SetActive(a, b);
        var kept = operations.Items[1];

        _queue.SetActive(b);

        Assert.Same(kept, Assert.Single(operations.Items));
        Assert.Equal(0, a.Subscribers);
        Assert.Equal(1, b.Subscribers);
        Assert.True(operations.HasItems);
    }

    [Fact]
    public void Cancel_CancelsTheHandleWhileActive()
    {
        using var operations = new OperationsViewModel(_queue, new ImmediateDispatcher(), _time);
        var handle = new FakeOperationQueue.Handle(1, "Sync");
        _queue.SetActive(handle);
        var item = operations.Items[0];

        item.CancelCommand.Execute(null);
        Assert.Equal(1, handle.Cancels);

        handle.Set(OperationState.Cancelled);
        Assert.False(item.CancelCommand.CanExecute(null));
        Assert.Equal("Cancelled", item.StatusText);
    }

    [Fact]
    public void Dispose_Unsubscribes()
    {
        var operations = new OperationsViewModel(_queue, new ImmediateDispatcher(), _time);
        var handle = new FakeOperationQueue.Handle(1, "Sync");
        _queue.SetActive(handle);

        operations.Dispose();
        _queue.SetActive();

        Assert.Equal(0, handle.Subscribers);
        Assert.Single(operations.Items);
    }

    [Fact]
    public async Task RealQueue_ShownOperationAppearsAndCancels()
    {
        var queue = new OperationQueue(TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<OperationQueue>.Instance);
        using var operations = new OperationsViewModel(queue, new ImmediateDispatcher(), TimeProvider.System);

        var running = queue.RunAsync("Long", OperationLane.Background, async op =>
        {
            await Task.Delay(Timeout.Infinite, op.CancellationToken);
            return 0;
        }, TestContext.Current.CancellationToken, showInUi: true);
        await Wait.UntilAsync(() => operations.Items.Count == 1 && operations.Items[0].IsActive);

        operations.Items[0].CancelCommand.Execute(null);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        await Wait.UntilAsync(() => !operations.IsBusy);
    }
}
