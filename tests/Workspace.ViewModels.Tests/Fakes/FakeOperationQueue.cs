using Workspace.Core.Operations;

namespace Workspace.ViewModels.Tests.Fakes;

/// <summary>A queue whose <see cref="Active"/> list and handles the test drives by hand.</summary>
internal sealed class FakeOperationQueue : IOperationQueue
{
    private IReadOnlyList<IOperationHandle> _active = [];

    public IReadOnlyList<IOperationHandle> Active => _active;

    public event EventHandler? ActiveChanged;

    public void SetActive(params IOperationHandle[] handles)
    {
        _active = handles;
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }

    public IOperationHandle Enqueue(OperationRequest request) => throw new NotSupportedException();

    public Task<T> RunAsync<T>(string title, OperationLane lane, Func<OperationContext, Task<T>> body, CancellationToken ct = default,
                               bool showInUi = false) => throw new NotSupportedException();

    internal sealed class Handle(long id, string title) : IOperationHandle
    {
        public long Id { get; } = id;

        public string Title { get; } = title;

        public OperationLane Lane => OperationLane.Read;

        public OperationState State { get; private set; } = OperationState.Queued;

        public OperationProgress? LastProgress { get; private set; }

        public Exception? Error { get; private set; }

        public Task Completion => Task.CompletedTask;

        public int Cancels { get; private set; }

        public int Subscribers => Changed?.GetInvocationList().Length ?? 0;

        public event EventHandler? Changed;

        public void Cancel() => Cancels++;

        public void Set(OperationState state, OperationProgress? progress = null, Exception? error = null)
        {
            State = state;
            LastProgress = progress;
            Error = error;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
