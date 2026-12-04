using Workspace.Core.Models;
using Workspace.ViewModels.Trees;

namespace Workspace.ViewModels.Explorer;

/// <summary>
/// Which file menu entries are valid. Pure state rules, so every FileState combination is tested
/// without a server or a UI.
/// </summary>
public static class FileMenuRules
{
    public static bool CanOpenInEditor(ExplorerNodeViewModel node) => node.LocalPath is not null;

    /// <summary>Synced and not already opened; a file deleted at head is not checked out.</summary>
    public static bool CanCheckOut(FileState? state) =>
        state is { IsSynced: true, IsOpened: false } && state.HeadAction is not "delete" and not "move/delete";

    /// <summary>Only a local file the depot does not know is added.</summary>
    public static bool CanAdd(FileState? state) => state is null;

    public static bool CanDelete(FileState? state) =>
        state is { IsSynced: true } && state.OpenAction is not "delete" and not "move/delete";

    public static bool CanRevert(FileState? state) => state?.IsOpened == true;

    public static bool CanGetLatest(FileState? state) => state is { HeadRev: not null };

    public static bool CanGetRevision(FileState? state) => state is { HeadRev: not null };

    public static bool CanDiffAgainstHave(FileState? state) => state is { HaveRev: not null };

    public static bool CanMove(ExplorerNodeViewModel node) =>
        !node.IsFolder && node.State is not null && node.LocalPath is not null
        && node.State.OpenAction is not ("move/delete" or "delete");

    public static bool CanCopyDepotPath(ExplorerNodeViewModel node) => node.DepotPath is not null;

    public static bool CanCopyLocalPath(ExplorerNodeViewModel node) => node.LocalPath is not null;
}
