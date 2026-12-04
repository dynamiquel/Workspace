using CommunityToolkit.Mvvm.ComponentModel;
using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.ViewModels.Documents;

/// <summary>One opened or shelved file in a pending CL document.</summary>
public sealed partial class ChangelistFileRowViewModel : ViewModelBase
{
    public ChangelistFileRowViewModel(FileState state, bool changelistHasShelf, bool fileIsShelved)
    {
        ArgumentNullException.ThrowIfNull(state);
        State = state;
        DepotPath = state.DepotPath;
        FileName = P4Path.Unescape(P4Path.FileName(state.DepotPath));
        FolderPath = P4Path.Parent(state.DepotPath);
        Action = state.OpenAction ?? "";
        IsOpened = true;
        IsOutdated = state.IsOutdated;
        NeedsResolve = state.NeedsResolve;
        LockedByOther = state.LockedByOther;
        OpenedByOther = state.OtherOpenedBy.Count > 0;
        OtherOpenText = state.OtherOpenedBy.Count > 0 ? "also opened by " + string.Join(", ", state.OtherOpenedBy) : "";
        ShowNotShelved = changelistHasShelf && !fileIsShelved;
        IsShelved = fileIsShelved;
    }

    public ChangelistFileRowViewModel(ShelvedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        ShelvedFile = file;
        DepotPath = file.DepotPath;
        FileName = P4Path.Unescape(P4Path.FileName(file.DepotPath));
        FolderPath = P4Path.Parent(file.DepotPath);
        Action = file.Action;
        IsShelved = true;
        IsShelvedFile = true;
    }

    public FileState? State { get; }

    public ShelvedFile? ShelvedFile { get; }

    public string DepotPath { get; }

    public string FileName { get; }

    public string FolderPath { get; }

    public string Action { get; }

    public bool IsOpened { get; }

    public bool IsShelved { get; }

    public bool IsShelvedFile { get; }

    public bool IsOutdated { get; }

    public bool NeedsResolve { get; }

    public bool LockedByOther { get; }

    public string LockedText => LockedByOther ? "LOCKED by another user" : "";

    public bool OpenedByOther { get; }

    public string OtherOpenText { get; } = "";

    public bool ShowNotShelved { get; }

    public bool IsEdit => Action == "edit";

    public bool IsAdd => Action is "add" or "branch" or "integrate" or "move/add";

    public bool IsDelete => Action is "delete" or "move/delete";

    public bool IsMove => Action.StartsWith("move", StringComparison.Ordinal);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MatchText), nameof(IsChecking), nameof(IsMatches), nameof(IsDiffers),
                               nameof(IsNotOpened), nameof(HasMatchBadge))]
    public partial ShelfMatch Match { get; set; } = ShelfMatch.Checking;

    public bool HasMatchBadge => IsShelved;

    public bool IsChecking => Match == ShelfMatch.Checking;

    public bool IsMatches => Match == ShelfMatch.Matches;

    public bool IsDiffers => Match == ShelfMatch.Differs;

    public bool IsNotOpened => Match is ShelfMatch.NotOpened or ShelfMatch.NotShelved or ShelfMatch.Unknown;

    public string MatchText => Match switch
    {
        ShelfMatch.Checking => "checking...",
        ShelfMatch.Matches => "matches",
        ShelfMatch.Differs => "differs",
        ShelfMatch.NotOpened => "not opened",
        ShelfMatch.NotShelved => "not shelved",
        _ => "unknown",
    };
}
