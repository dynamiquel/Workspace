using CommunityToolkit.Mvvm.Input;

namespace Workspace.ViewModels.Trees;

/// <summary>Shown under a row whose children failed to load; Retry loads them again.</summary>
public sealed class FlatTreeErrorRow : FlatTreeRow
{
    internal FlatTreeErrorRow(FlatTreeNodeRow parent, string message, IAsyncRelayCommand retry)
        : base(parent)
    {
        Message = message;
        RetryCommand = retry;
    }

    public string Message { get; }

    public IAsyncRelayCommand RetryCommand { get; }
}
