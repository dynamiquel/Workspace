namespace Workspace.Core.Operations;

public interface IOperationHandle
{
    long Id { get; }
    string Title { get; }
    OperationLane Lane { get; }
    OperationState State { get; }
    OperationProgress? LastProgress { get; }

    /// <summary>The body's exception when <see cref="State"/> is Failed.</summary>
    Exception? Error { get; }

    /// <summary>Completes when the operation finishes; never faults.</summary>
    Task Completion { get; }

    void Cancel();

    /// <summary>State or progress changed. Raised on any thread.</summary>
    event EventHandler? Changed;
}
