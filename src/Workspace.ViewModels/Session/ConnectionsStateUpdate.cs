using Workspace.Core.Settings;

namespace Workspace.ViewModels.Session;

/// <summary>Copy-on-write edits of <see cref="ConnectionsState"/>; the monitor's instances are never mutated.</summary>
internal static class ConnectionsStateUpdate
{
    /// <summary>Adds or replaces <paramref name="profile"/> (by Id) and makes it the last used connection.</summary>
    public static ConnectionsState WithProfile(ConnectionsState state, ConnectionProfile profile)
    {
        var profiles = state.Profiles.Select(p => p.Id == profile.Id ? Copy(profile) : Copy(p)).ToList();
        if (!profiles.Any(p => p.Id == profile.Id))
        {
            profiles.Add(Copy(profile));
        }

        return new ConnectionsState { Profiles = profiles, LastConnectionId = profile.Id };
    }

    /// <summary>Drops the profile with <paramref name="id"/>; the last used connection is cleared if it was that one.</summary>
    public static ConnectionsState WithoutProfile(ConnectionsState state, string id) => new()
    {
        Profiles = [.. state.Profiles.Where(p => p.Id != id).Select(Copy)],
        LastConnectionId = state.LastConnectionId == id ? null : state.LastConnectionId,
    };

    public static ConnectionProfile? FindByPortAndUser(ConnectionsState state, string port, string user) =>
        state.Profiles.FirstOrDefault(p => string.Equals(p.Port, port, StringComparison.OrdinalIgnoreCase)
                                           && string.Equals(p.User, user, StringComparison.Ordinal));

    public static ConnectionProfile Copy(ConnectionProfile profile) => new()
    {
        Id = profile.Id,
        Port = profile.Port,
        User = profile.User,
        LastClient = profile.LastClient,
        Charset = profile.Charset,
    };
}
