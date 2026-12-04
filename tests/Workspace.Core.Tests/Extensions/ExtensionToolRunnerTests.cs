using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Extensions;
using Workspace.Core.Logging;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;

namespace Workspace.Core.Tests.Extensions;

public sealed class ExtensionToolRunnerTests : IDisposable
{
    private static readonly ToolSelection Selection = new("ssl:perforce:1666", "bob") { Client = "bob-dev", Root = Path.GetTempPath() };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "run-" + Guid.NewGuid().ToString("N")[..12]);
    private readonly P4CommandLogSink _log = new(TimeProvider.System);
    private readonly ChangeNotifier _notifier = new(NullLogger<ChangeNotifier>.Instance);
    private readonly List<ChangeScope> _published = [];
    private readonly OperationQueue _queue = new(TimeProvider.System, NullLogger<OperationQueue>.Instance);

    public ExtensionToolRunnerTests()
    {
        _notifier.Changed += (_, scope) =>
        {
            lock (_published)
            {
                _published.Add(scope);
            }
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SampleExtension_EchoesArgumentsAndEnvironmentIntoTheLog()
    {
        var sample = LoadSample();
        var tool = sample.Tools.Single(t => t.Id == "echo-context");

        var exitCode = await Runner().RunAsync(sample, tool, Selection, Ct);

        Assert.Equal(0, exitCode);
        var output = _log.Snapshot().Where(e => e.Kind == P4LogEntryKind.ToolOutput).Select(e => e.Text.TrimEnd()).ToList();
        Assert.Equal(["arg: --port", "arg: ssl:perforce:1666", "arg: --user", "arg: bob", "arg: --client", "arg: bob-dev",
                      "P4PORT=ssl:perforce:1666", "P4USER=bob", "P4CLIENT=bob-dev"], output);
        var status = _log.Snapshot().Where(e => e.Kind == P4LogEntryKind.ToolStatus).ToList();
        Assert.StartsWith("Echo context: echo-args --port", status[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("Echo context exited with code 0", status[^1].Text, StringComparison.Ordinal);
        Assert.False(status[^1].IsError);
    }

    [Fact]
    public async Task ChangelistTool_PublishesItsRefreshScopes()
    {
        var sample = LoadSample();
        var tool = sample.Tools.Single(t => t.Id == "echo-changelist");
        Assert.Equal([ToolMenuContext.Changelist], tool.Contexts);

        await Runner().RunAsync(sample, tool, Selection with { Changelist = 0 }, Ct);

        Assert.Contains(_log.Snapshot(), e => e.Text.TrimEnd() == "arg: default");
        Assert.Contains(_published, s => s is ChangeScope.Pending);
    }

    [Fact]
    public async Task NonZeroExit_IsReturnedAndMarkedAsAnError()
    {
        var (exe, args) = OperatingSystem.IsWindows() ? ("cmd", "/c exit 3") : ("/bin/sh", "-c \"exit 3\"");
        var (extension, tool) = Inline(exe, args, refresh: [ToolRefresh.Have, ToolRefresh.Files]);

        var exitCode = await Runner().RunAsync(extension, tool, Selection with { DepotPaths = ["//demo/a"] }, Ct);

        Assert.Equal(3, exitCode);
        Assert.True(_log.Snapshot()[^1].IsError);
        Assert.Contains(_published, s => s is ChangeScope.Have);
        Assert.Contains(_published, s => s is ChangeScope.Files { DepotPaths: ["//demo/a"] });
    }

    [Fact]
    public async Task Cancel_KillsTheProcess()
    {
        var (exe, args) = OperatingSystem.IsWindows() ? ("ping", "-n 30 127.0.0.1") : ("/bin/sh", "-c \"sleep 30\"");
        var (extension, tool) = Inline(exe, args);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(300));
        var started = TimeProvider.System.GetTimestamp();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner().RunAsync(extension, tool, Selection, cts.Token));

        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(15));
        Assert.Contains(_log.Snapshot(), e => e.Text == "Tool was cancelled");
    }

    [Fact]
    public async Task MissingExecutable_ThrowsAndLogs()
    {
        var (extension, tool) = Inline("workspace-no-such-tool", "");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Runner().RunAsync(extension, tool, Selection, Ct));

        Assert.Contains(_log.Snapshot(), e => e.Kind == P4LogEntryKind.ToolError);
        Assert.Empty(_published);
    }

    [Fact]
    public async Task DisabledTool_Throws()
    {
        var (extension, tool) = Inline("x", "{cl}");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Runner().RunAsync(extension, tool, Selection, Ct));

        Assert.Equal("Needs a changelist; run it from a changelist's menu.", error.Message);
    }

    [Fact]
    public void ResolveCommand_PrefersTheExtensionFolder()
    {
        Directory.CreateDirectory(_root);
        var script = Path.Combine(_root, OperatingSystem.IsWindows() ? "tool.cmd" : "tool");
        File.WriteAllText(script, "");

        Assert.Equal([script, "a"], ExtensionToolRunner.ResolveCommand("tool", ["a"], _root).Skip(OperatingSystem.IsWindows() ? 0 : 1));
        Assert.Equal(["other", "a"], ExtensionToolRunner.ResolveCommand("other", ["a"], _root));
        Assert.Equal(["tool"], ExtensionToolRunner.ResolveCommand("tool", [], null));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Assert.Equal(["/bin/sh", script], ExtensionToolRunner.ResolveCommand("tool", [], _root));
        }
    }

    private ExtensionToolRunner Runner() =>
        new(_queue, _log, _notifier, new TestOptionsMonitor<P4Options>(new P4Options()), TimeProvider.System,
            NullLogger<ExtensionToolRunner>.Instance);

    private static (ExtensionManifest Extension, ExtensionTool Tool) Inline(string exe, string args, IReadOnlyList<ToolRefresh>? refresh = null)
    {
        var tool = new ExtensionTool { Id = "t", Label = "Tool", Exe = exe, Args = args, RefreshOnExit = refresh ?? [] };
        return (new ExtensionManifest { Id = "inline", Name = "Inline", Tools = [tool] }, tool);
    }

    private static ExtensionManifest LoadSample()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Workspace.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var folder = Path.Combine(directory.FullName, "examples", "echo-extension");
        return ExtensionLoader.Parse(File.ReadAllText(Path.Combine(folder, ExtensionLoader.ManifestFileName)), folder);
    }
}
