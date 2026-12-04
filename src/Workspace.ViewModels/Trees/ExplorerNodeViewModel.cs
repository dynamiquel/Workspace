using Workspace.Core.Models;

namespace Workspace.ViewModels.Trees;

/// <summary>One depot or workspace tree row. Identity is the client path, so both trees agree on a file.</summary>
public sealed class ExplorerNodeViewModel
{
    public ExplorerNodeViewModel(DepotEntry entry, string? localPath)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Entry = entry;
        LocalPath = localPath ?? entry.State?.LocalPath;
    }

    public DepotEntry Entry { get; }

    public string Name => Entry.Name;

    public string ClientPath => Entry.ClientPath;

    public bool IsFolder => Entry.Kind == DepotEntryKind.Folder;

    public FileState? State => Entry.State;

    public string? DepotPath => Entry.DepotPath ?? Entry.State?.DepotPath;

    public string? LocalPath { get; }

    public bool IsOpened => State?.IsOpened == true;

    public bool IsLocalOnly => !IsFolder && State is null;

    public bool IsOutdated => State?.IsOutdated == true;

    public bool IsNotSynced => State is { IsSynced: false, HeadRev: not null };

    public bool IsLockedByOther => State?.LockedByOther == true;

    public bool IsOpenedByOther => State is { OtherOpenedBy.Count: > 0 };

    public bool NeedsResolve => State?.NeedsResolve == true;

    public string? OpenAction => State?.OpenAction;

    public bool IsOpenedEdit => !IsFolder && OpenAction is "edit";

    public bool IsOpenedAdd => !IsFolder && OpenAction is "add";

    public bool IsOpenedDelete => !IsFolder && OpenAction is "delete" or "move/delete";

    public bool IsOpenedMove => !IsFolder && OpenAction is "move/add";

    /// <summary>The icon shown; conflicts and locks win over the action color because they need attention.</summary>
    public ExplorerFileStatus Status =>
        IsFolder ? ExplorerFileStatus.Folder
        : IsLocalOnly ? ExplorerFileStatus.LocalOnly
        : NeedsResolve ? ExplorerFileStatus.NeedsResolve
        : IsLockedByOther ? ExplorerFileStatus.LockedByOther
        : IsOutdated ? ExplorerFileStatus.Outdated
        : OpenAction switch
        {
            "edit" => ExplorerFileStatus.OpenedEdit,
            "add" => ExplorerFileStatus.OpenedAdd,
            "delete" or "move/delete" => ExplorerFileStatus.OpenedDelete,
            "move/add" => ExplorerFileStatus.OpenedMove,
            _ => IsNotSynced ? ExplorerFileStatus.NotSynced
                : IsOpenedByOther ? ExplorerFileStatus.OpenedByOther
                : ExplorerFileStatus.None,
        };

    /// <summary>Matches rows for reloads and reveal; the client path is the node identity.</summary>
    public static IEqualityComparer<ExplorerNodeViewModel> Identity { get; } = new ClientPathComparer();

    private sealed class ClientPathComparer : IEqualityComparer<ExplorerNodeViewModel>
    {
        public bool Equals(ExplorerNodeViewModel? x, ExplorerNodeViewModel? y) =>
            x is not null && y is not null && string.Equals(x.ClientPath, y.ClientPath, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(ExplorerNodeViewModel obj) =>
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ClientPath);
    }
}
