namespace Workspace.Core.Models;

public sealed record PendingChangelist(
    ChangelistSummary Summary,
    int OpenedCount,
    int ShelvedCount,
    bool AnyNeedsResolve,
    bool AnyOutdated);
