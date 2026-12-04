namespace Workspace.ViewModels.Trees;

/// <summary>The state a tree row shows; one primary icon per row.</summary>
public enum ExplorerFileStatus
{
    None,
    Folder,
    LocalOnly,
    OpenedEdit,
    OpenedAdd,
    OpenedDelete,
    OpenedMove,
    Outdated,
    NotSynced,
    LockedByOther,
    OpenedByOther,
    NeedsResolve,
}
