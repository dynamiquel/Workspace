namespace Workspace.Core.Operations;

/// <summary>What an operation body gets: its cancellation and a (coalesced) progress sink.</summary>
public sealed class OperationContext(CancellationToken cancellationToken, IProgress<OperationProgress> progress)
{
    public CancellationToken CancellationToken { get; } = cancellationToken;
    public IProgress<OperationProgress> Progress { get; } = progress;
}
