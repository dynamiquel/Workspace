using Workspace.Core.Backend;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeVersionProbe : IP4VersionProbe
{
    public List<string> Requests { get; } = [];

    public string Version { get; set; } = "Perforce - test";

    public Exception? Failure { get; set; }

    public Task<string> GetVersionAsync(string p4Path, CancellationToken ct)
    {
        Requests.Add(p4Path);
        return Failure is null ? Task.FromResult(Version) : Task.FromException<string>(Failure);
    }
}
