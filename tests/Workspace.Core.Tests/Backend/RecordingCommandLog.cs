using System.Collections.Concurrent;
using Workspace.Core.Backend;

namespace Workspace.Core.Tests.Backend;

internal sealed class RecordingCommandLog : IP4CommandLog
{
    public ConcurrentQueue<(long Id, P4Command Command)> Started { get; } = new();

    public ConcurrentQueue<(long Id, int ExitCode, int Records)> Finished { get; } = new();

    public ConcurrentQueue<(long Id, int Records)> ProgressUpdates { get; } = new();

    void IP4CommandLog.Started(long id, P4Context ctx, P4Command cmd) => Started.Enqueue((id, cmd));

    void IP4CommandLog.Progress(long id, int records) => ProgressUpdates.Enqueue((id, records));

    void IP4CommandLog.Finished(long id, TimeSpan duration, int records, int exitCode, IReadOnlyList<P4Message> errors) =>
        Finished.Enqueue((id, exitCode, records));
}
