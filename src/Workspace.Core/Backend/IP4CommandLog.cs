namespace Workspace.Core.Backend;

/// <summary>Receives every p4 call; implemented by the log panel source. Called from background threads.</summary>
public interface IP4CommandLog
{
    void Started(long id, P4Context ctx, P4Command cmd);

    /// <summary>Live record count, throttled by the runner; lets the log show activity before a command finishes.</summary>
    void Progress(long id, int records);

    void Finished(long id, TimeSpan duration, int records, int exitCode, IReadOnlyList<P4Message> errors);
}
