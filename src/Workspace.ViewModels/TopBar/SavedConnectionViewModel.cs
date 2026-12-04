using Workspace.Core.Settings;

namespace Workspace.ViewModels.TopBar;

/// <summary>A row of <see cref="ManageConnectionsDialogViewModel"/>.</summary>
public sealed class SavedConnectionViewModel(ConnectionProfile profile, bool isCurrent)
{
    public ConnectionProfile Profile { get; } = profile;

    public string Label { get; } = $"{profile.User}@{profile.Port}";

    public string Detail { get; } = profile.LastClient is { } client ? $"Last workspace: {client}" : "No workspace used yet";

    public bool IsCurrent { get; } = isCurrent;

    /// <summary>The connection in use cannot be removed.</summary>
    public bool CanRemove => !IsCurrent;

    public string RemoveToolTip => IsCurrent ? "This connection is in use." : "Remove this saved connection";
}
