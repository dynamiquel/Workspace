using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Logging;

namespace Workspace.Core.Tests.Logging;

public sealed class P4CommandLogSinkTests
{
    private static readonly P4Context Ctx = new("ssl:perforce:1666", "bob", "bob-dev", null);

    [Fact]
    public void StartedThenFinished_UpdatesTheCommandLineInPlace()
    {
        var sink = new P4CommandLogSink(TimeProvider.System);
        var changes = 0;
        sink.Changed += (_, _) => changes++;

        sink.Started(7, Ctx, new P4Command("fstat", ["//depot/a file.txt"]));
        var running = Assert.Single(sink.Snapshot());
        Assert.Equal("p4 -c bob-dev fstat \"//depot/a file.txt\"", running.Text);
        Assert.True(running.IsRunning);
        Assert.Equal(7, running.CommandId);

        sink.Finished(7, TimeSpan.FromMilliseconds(42), 3, 1,
                      [new P4Message(P4Severity.Failed, "no such file\n", 17), new P4Message(P4Severity.Failed, "other", 17)]);

        var done = Assert.Single(sink.Snapshot());
        Assert.Equal(running.Sequence, done.Sequence);
        Assert.False(done.IsRunning);
        Assert.Equal((TimeSpan.FromMilliseconds(42), 3, 1), (done.Duration!.Value, done.Records!.Value, done.ExitCode!.Value));
        Assert.Equal("no such file (+1 more)", done.ErrorText);
        Assert.True(done.IsError);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Progress_UpdatesTheRunningCommandInPlace()
    {
        var sink = new P4CommandLogSink(TimeProvider.System);
        var changes = 0;
        sink.Changed += (_, _) => changes++;
        sink.Started(9, Ctx, new P4Command("sync", ["//bob-dev/...@12"]));

        sink.Progress(9, 1234);

        var running = Assert.Single(sink.Snapshot());
        Assert.True(running.IsRunning);
        Assert.Equal(1234, running.Records);
        Assert.Equal(2, changes);

        sink.Finished(9, TimeSpan.FromSeconds(1), 2000, 0, []);
        Assert.Equal(2000, Assert.Single(sink.Snapshot()).Records);
    }

    [Fact]
    public void FormatCommand_NoClientCommandAndStdinPaths()
    {
        var cmd = new P4Command("info", []) { UseClient = false };
        var batch = new P4Command("fstat", ["-Ol"]) { FileArgsViaStdin = ["//a", "//b"] };

        Assert.Equal("p4 info", P4CommandLogSink.FormatCommand(Ctx, cmd));
        Assert.Equal("p4 -c bob-dev fstat -Ol (2 paths via -x -)", P4CommandLogSink.FormatCommand(Ctx, batch));
        Assert.Equal("p4 -c bob-dev -d \"/ws/my root\" switch //demo/Dev",
            P4CommandLogSink.FormatCommand(Ctx, P4Commands.Switch("//demo/Dev", "/ws/my root")));
    }

    [Fact]
    public void Ring_EvictsOldestAndKeepsSequencesContiguous()
    {
        var sink = new P4CommandLogSink(TimeProvider.System, capacity: 3);
        for (var i = 0; i < 5; i++)
        {
            sink.Write(P4LogEntryKind.ToolOutput, $"line {i}");
        }

        var entries = sink.Snapshot();
        Assert.Equal(["line 2", "line 3", "line 4"], entries.Select(e => e.Text));
        Assert.Equal([2L, 3L, 4L], entries.Select(e => e.Sequence));
    }

    [Fact]
    public void Finished_AfterEvictionOrClear_IsIgnored()
    {
        var sink = new P4CommandLogSink(TimeProvider.System, capacity: 2);
        sink.Started(1, Ctx, new P4Command("sync", []));
        sink.Write(P4LogEntryKind.ToolOutput, "a");
        sink.Write(P4LogEntryKind.ToolOutput, "b");

        sink.Finished(1, TimeSpan.Zero, 0, 0, []);
        Assert.Equal(["a", "b"], sink.Snapshot().Select(e => e.Text));

        sink.Started(2, Ctx, new P4Command("sync", []));
        sink.Clear();
        sink.Finished(2, TimeSpan.Zero, 0, 0, []);
        Assert.Empty(sink.Snapshot());

        sink.Write(P4LogEntryKind.ToolStatus, "after", exitCode: 2);
        var after = Assert.Single(sink.Snapshot());
        Assert.True(after.Sequence > 3);
        Assert.True(after.IsError);
    }

    [Fact]
    public void LongError_IsTruncated()
    {
        var sink = new P4CommandLogSink(TimeProvider.System);
        sink.Started(1, Ctx, new P4Command("submit", []));

        sink.Finished(1, TimeSpan.Zero, 0, 1, [new P4Message(P4Severity.Failed, new string('x', 2000), null)]);

        var text = Assert.Single(sink.Snapshot()).ErrorText!;
        Assert.True(text.Length < 600);
        Assert.EndsWith("...", text, StringComparison.Ordinal);
    }
}
