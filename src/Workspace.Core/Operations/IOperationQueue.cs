namespace Workspace.Core.Operations;

public interface IOperationQueue
{
    /// <summary>Queues the body on its lane and returns at once; the body runs on the thread pool.</summary>
    IOperationHandle Enqueue(OperationRequest request);

    /// <summary>Enqueues and awaits: returns the result or rethrows the body's exception. <paramref name="ct"/> cancels the operation.</summary>
    Task<T> RunAsync<T>(string title, OperationLane lane, Func<OperationContext, Task<T>> body,
                        CancellationToken ct = default, bool showInUi = false);

    /// <summary>Queued and running operations, plus finished ones for 3 s after they finish.</summary>
    IReadOnlyList<IOperationHandle> Active { get; }

    /// <summary>Raised on any thread.</summary>
    event EventHandler? ActiveChanged;
}
