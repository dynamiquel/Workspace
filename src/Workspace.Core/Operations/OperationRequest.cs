namespace Workspace.Core.Operations;

public sealed record OperationRequest(string Title, OperationLane Lane, Func<OperationContext, Task> Body)
{
    /// <summary>False for tiny background queries.</summary>
    public bool ShowInUi { get; init; } = true;
}
