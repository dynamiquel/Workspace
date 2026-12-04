namespace Workspace.Core.Backend;

/// <summary>Runs <c>p4 -V</c> for a candidate executable. This never contacts a server.</summary>
public interface IP4VersionProbe
{
    Task<string> GetVersionAsync(string p4Path, CancellationToken ct);
}
