using System.Collections.Specialized;
using Workspace.Core.Backend;
using Workspace.Core.Logging;
using Workspace.ViewModels.Logging;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Logging;

public sealed class LogViewModelTests
{
    private static readonly P4Context Ctx = new("ssl:perforce:1666", "bob", "bob-dev", null);

    private readonly ManualTimeProvider _time = new();
    private readonly FakePlatformService _platform = new();

    [Fact]
    public void Burst_IsAppliedAsOneUpdatePerInterval()
    {
        var sink = new P4CommandLogSink(_time);
        using var log = Create(sink);
        var events = new List<NotifyCollectionChangedEventArgs>();
        log.Lines.CollectionChanged += (_, e) => events.Add(e);

        for (var i = 0; i < 200; i++)
        {
            sink.Write(P4LogEntryKind.ToolOutput, $"line {i}");
        }

        Assert.Empty(log.Lines);
        _time.Advance(LogViewModel.FlushInterval - TimeSpan.FromMilliseconds(1));
        Assert.Empty(log.Lines);

        _time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(200, log.Lines.Count);
        var added = Assert.Single(events);
        Assert.Equal((NotifyCollectionChangedAction.Add, 200), (added.Action, added.NewItems!.Count));
        Assert.Equal("line 199", log.Lines[^1].Text);

        sink.Write(P4LogEntryKind.ToolOutput, "later");
        _time.Advance(LogViewModel.FlushInterval);
        Assert.Equal(201, log.Lines.Count);
    }

    [Fact]
    public void FinishedCommand_UpdatesItsLineInPlace()
    {
        var sink = new P4CommandLogSink(_time);
        using var log = Create(sink);
        sink.Started(1, Ctx, new P4Command("fstat", ["//demo/..."]));
        _time.Advance(LogViewModel.FlushInterval);
        var line = Assert.Single(log.Lines);
        Assert.True(line.IsRunning);
        Assert.Equal("running...", line.StatusText);
        var changed = new List<string?>();
        line.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        sink.Finished(1, TimeSpan.FromMilliseconds(42), 3, 1, [new P4Message(P4Severity.Failed, "no such file(s).", 17)]);
        _time.Advance(LogViewModel.FlushInterval);

        Assert.Same(line, Assert.Single(log.Lines));
        Assert.False(line.IsRunning);
        Assert.Equal("42 ms, 3 records, exit 1", line.StatusText);
        Assert.Equal("no such file(s).", line.ErrorText);
        Assert.True(line.IsError);
        Assert.Contains(nameof(LogLineViewModel.StatusText), changed);
    }

    [Fact]
    public void RunningCommand_ShowsLiveRecordCount()
    {
        var sink = new P4CommandLogSink(_time);
        using var log = Create(sink);
        sink.Started(1, Ctx, new P4Command("sync", ["//bob-dev/...@12"]));
        _time.Advance(LogViewModel.FlushInterval);

        sink.Progress(1, 1234);
        _time.Advance(LogViewModel.FlushInterval);

        var line = Assert.Single(log.Lines);
        Assert.True(line.IsRunning);
        Assert.Equal("running... 1234 records", line.StatusText);
    }

    [Fact]
    public void EvictedEntries_LeaveTheTop()
    {
        var sink = new P4CommandLogSink(_time, capacity: 3);
        using var log = Create(sink);
        sink.Write(P4LogEntryKind.ToolOutput, "a");
        sink.Write(P4LogEntryKind.ToolOutput, "b");
        _time.Advance(LogViewModel.FlushInterval);
        var b = log.Lines[1];

        sink.Write(P4LogEntryKind.ToolOutput, "c");
        sink.Write(P4LogEntryKind.ToolOutput, "d");
        sink.Write(P4LogEntryKind.ToolOutput, "e");
        _time.Advance(LogViewModel.FlushInterval);

        Assert.Equal(["c", "d", "e"], log.Lines.Select(l => l.Text));
        Assert.DoesNotContain(b, log.Lines);
    }

    [Fact]
    public async Task ClearAndCopyAll()
    {
        var sink = new P4CommandLogSink(_time);
        using var log = Create(sink);
        sink.Write(P4LogEntryKind.ToolStatus, "Echo: echo-args", exitCode: 2);
        sink.Write(P4LogEntryKind.ToolOutput, "arg: x");
        _time.Advance(LogViewModel.FlushInterval);

        await log.CopyAllCommand.ExecuteAsync(null);
        var copied = Assert.Single(_platform.Copied).Split(Environment.NewLine);
        Assert.Equal(2, copied.Length);
        Assert.EndsWith("Echo: echo-args", copied[0], StringComparison.Ordinal);
        Assert.True(log.Lines[0].IsError);
        Assert.True(log.Lines[1].IsToolOutput);

        log.ClearCommand.Execute(null);
        Assert.Empty(log.Lines);
        Assert.Empty(sink.Snapshot());

        sink.Write(P4LogEntryKind.ToolOutput, "after");
        _time.Advance(LogViewModel.FlushInterval);
        Assert.Equal("after", Assert.Single(log.Lines).Text);
    }

    [Fact]
    public void Constructor_ShowsWhatIsAlreadyLogged()
    {
        var sink = new P4CommandLogSink(_time);
        sink.Write(P4LogEntryKind.ToolOutput, "early");

        using var log = Create(sink);

        Assert.Equal("early", Assert.Single(log.Lines).Text);
    }

    private LogViewModel Create(P4CommandLogSink sink) => new(sink, new ImmediateDispatcher(), _platform, _time);
}
