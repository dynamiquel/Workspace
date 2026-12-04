namespace Workspace.Core.Backend;

/// <summary>Who and where a p4 command runs: passed as -p, -u, -c and -C on every call.</summary>
public sealed record P4Context(string Port, string User, string? Client, string? Charset)
{
    /// <summary>
    /// True when <c>p4 info</c> reports client-side SSO or external auth. Login then tries the SSO flow
    /// (P4LOGINSSO/browser) before falling back to a password prompt.
    /// </summary>
    public bool UsesSso { get; init; }
}
