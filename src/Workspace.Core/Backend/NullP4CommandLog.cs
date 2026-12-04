namespace Workspace.Core.Backend;

/// <summary>Default <see cref="IP4CommandLog"/> until the log panel registers its own.</summary>
public sealed class NullP4CommandLog : IP4CommandLog
{
    public void Started(long id, P4Context ctx, P4Command cmd)
    {
    }

    public void Progress(long id, int records)
    {
    }

    public void Finished(long id, TimeSpan duration, int records, int exitCode, IReadOnlyList<P4Message> errors)
    {
    }
}
