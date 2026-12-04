using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Workspace.Core.Models;
using Workspace.ViewModels.Extensions;

namespace Workspace.ViewModels.Submitted;

/// <summary>One four-line submitted changelist card.</summary>
public sealed partial class SubmittedCardViewModel : ViewModelBase
{
    public SubmittedCardViewModel(ChangelistSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        Summary = summary;
        Number = summary.Number;
        NumberText = summary.Number.ToString(CultureInfo.InvariantCulture);
        Description = string.IsNullOrWhiteSpace(summary.Description) ? "(no description)" : summary.Description;
        DateText = summary.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
        UserLine = $"{summary.User} - {DateText}";
    }

    public int Number { get; }

    public ChangelistSummary Summary { get; }

    public string NumberText { get; }

    public string Description { get; }

    public string DateText { get; }

    public string UserLine { get; }

    public string ToolTip => Summary.Description;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadges))]
    public partial IReadOnlyList<BadgeViewModel> Badges { get; private set; } = [];

    public bool HasBadges => Badges.Count > 0;

    public void SetBadges(IReadOnlyList<BadgeViewModel> badges) => Badges = badges;
}
