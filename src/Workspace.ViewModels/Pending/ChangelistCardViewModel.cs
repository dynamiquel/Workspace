using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Workspace.Core.Models;
using Workspace.ViewModels.Extensions;

namespace Workspace.ViewModels.Pending;

/// <summary>One four-line pending changelist card. The same instance is updated on refresh.</summary>
public sealed partial class ChangelistCardViewModel : ViewModelBase
{
    public ChangelistCardViewModel(PendingChangelist pending) => Update(pending);

    public int Number { get; private set; }

    public PendingChangelist Pending { get; private set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadges))]
    public partial IReadOnlyList<BadgeViewModel> Badges { get; private set; } = [];

    public bool HasBadges => Badges.Count > 0;

    public void SetBadges(IReadOnlyList<BadgeViewModel> badges) => Badges = badges;

    [ObservableProperty]
    public partial string NumberText { get; private set; } = "";

    [ObservableProperty]
    public partial string Description { get; private set; } = "";

    [ObservableProperty]
    public partial string UserLine { get; private set; } = "";

    [ObservableProperty]
    public partial int ShelvedCount { get; private set; }

    [ObservableProperty]
    public partial bool HasShelf { get; private set; }

    [ObservableProperty]
    public partial bool NeedsResolve { get; private set; }

    [ObservableProperty]
    public partial bool IsOutdated { get; private set; }

    public string ToolTip => Pending.Summary.Description;

    public void Update(PendingChangelist pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        Number = pending.Summary.Number;
        Pending = pending;
        NumberText = Number == 0 ? "default" : Number.ToString(CultureInfo.InvariantCulture);
        Description = string.IsNullOrWhiteSpace(pending.Summary.Description) ? "(no description)" : pending.Summary.Description;
        UserLine = $"{pending.Summary.User} - {pending.OpenedCount} {(pending.OpenedCount == 1 ? "file" : "files")}";
        ShelvedCount = pending.ShelvedCount;
        HasShelf = pending.ShelvedCount > 0 || pending.Summary.HasShelvedFiles;
        NeedsResolve = pending.AnyNeedsResolve;
        IsOutdated = pending.AnyOutdated;
        OnPropertyChanged(nameof(ToolTip));
    }
}
