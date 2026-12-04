namespace Workspace.Core.Backend;

/// <summary>Everything a p4 command produced. <paramref name="RawText"/> is stdout of untagged commands, else empty.</summary>
public sealed record P4Result(
    IReadOnlyList<P4Record> Records,
    IReadOnlyList<P4Message> Messages,
    int ExitCode,
    string RawText)
{
    public bool HasErrors => Messages.Any(m => m.Severity >= P4Severity.Failed);

    public IEnumerable<P4Message> Errors => Messages.Where(m => m.Severity >= P4Severity.Failed);
}
