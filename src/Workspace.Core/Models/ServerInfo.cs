namespace Workspace.Core.Models;

public sealed record ServerInfo(
    string ServerAddress,
    string ServerVersion,
    bool Unicode,
    bool CaseSensitive,
    string? ClientName,
    string? ClientRoot,
    string? ClientStream,
    string UserName)
{
    /// <summary>The host p4 reports for this machine (P4HOST or the hostname); workspaces with
    /// another Host refuse commands from here.</summary>
    public string? ClientHost { get; init; }

    /// <summary>True when <c>p4 info</c> reports SSO/external auth; login should try the browser first.</summary>
    public bool UsesSso { get; init; }
}
