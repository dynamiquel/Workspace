namespace Workspace.Core.Settings;

/// <summary>Saved connections, section <c>Connections</c>. User settings only, never in appsettings.json.</summary>
public sealed class ConnectionsState
{
    public const string SectionName = "Connections";

    public List<ConnectionProfile> Profiles { get; set; } = [];

    public string? LastConnectionId { get; set; }
}
