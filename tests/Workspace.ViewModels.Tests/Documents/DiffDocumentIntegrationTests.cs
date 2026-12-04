using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Diff;
using Workspace.Core.Logging;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.Tests.Fakes;
using Workspace.ViewModels.Toasts;
using Workspace.TestServer;

namespace Workspace.ViewModels.Tests.Documents;

[Trait("Category", "Integration")]
public sealed class DiffDocumentIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "diff-vm-" + Guid.NewGuid().ToString("N")[..12]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [IntegrationFact]
    public async Task RevertHunk_RealCrlfFile_WritesTheLeftBytesAndKeepsCrlf()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var seed = await SeedData.SeedStandardAsync(server, Ct);
        var paths = AppPaths.Create(_root);
        Directory.CreateDirectory(paths.TempDirectory);

        var time = TimeProvider.System;
        var options = new TestOptionsMonitor<P4Options>(new P4Options
        {
            P4Path = server.P4Path,
            Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase),
        });
        var runner = new P4Runner(options, new NullP4CommandLog(), time, NullLogger<P4Runner>.Instance);
        var queue = new OperationQueue(time, NullLogger<OperationQueue>.Instance);
        var connection = new ConnectionService(runner, time);
        var cache = new CacheDatabase(paths, NullLogger<CacheDatabase>.Instance);
        var cacheStore = new SqliteCacheStore(cache, time);
        var notifier = new ChangeNotifier(NullLogger<ChangeNotifier>.Instance);
        var workspaces = new WorkspaceService(runner, cacheStore, NullLogger<WorkspaceService>.Instance);
        var dialogs = new ScriptedDialogService { Confirm = false };
        var toasts = new ToastsViewModel(new ImmediateDispatcher(), time);
        var session = new SessionViewModel(
            connection, workspaces, queue, notifier, cache, new TestOptionsMonitor<ConnectionsState>(new ConnectionsState()),
            new RecordingSettingsWriter(), dialogs, toasts, () => throw new NotSupportedException(),
            NullLogger<SessionViewModel>.Instance);

        await session.SwitchAsync(
            new ConnectionProfile { Id = "p", Port = server.Port, User = server.User, LastClient = server.ClientName },
            server.ClientName);
        Assert.True(session.IsReady);

        var content = new ContentService(runner, paths);
        var changelists = new ChangelistService(
            runner, notifier, cacheStore, time, NullLogger<ChangelistService>.Instance);
        await server.RunP4Async(["edit", seed.CrlfFile], ct: Ct);
        var local = seed.DevLocalPath(seed.CrlfFile);
        await File.WriteAllBytesAsync(local, Encoding.ASCII.GetBytes("changed line\r\nline two\r\n"), Ct);

        var state = new FileState(
            seed.CrlfFile, null, local, HaveRev: 1, HeadRev: 1, HeadAction: "edit", HeadType: "text", HeadChange: 1,
            OpenAction: "edit", OpenChange: 0, OpenType: "text",
            NeedsResolve: false, OurLock: false, LockedByOther: false, OtherOpenedBy: [], MovedFrom: null);
        var row = new ChangelistFileRowViewModel(state, changelistHasShelf: false, fileIsShelved: false);
        var document = new DiffDocumentViewModel(
            "diff:crlf", "Diff: crlf.txt", "crlf.txt", seed.CrlfFile, local,
            seed.CrlfFile + "#have", rightSpec: null, rightIsWorking: true, change: 0, fileIsOpened: true,
            serverType: "text", "Have", "Working", session, content, changelists, new DiffService(), queue,
            new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance), new FakePlatformService(), toasts,
            dialogs, options, NullLogger<DiffDocumentViewModel>.Instance);

        await document.LoadAsync(Ct);
        var hunk = document.Diff.Model!.Hunks[0];
        await document.RevertHunkAsync(hunk, Ct);

        var bytes = await File.ReadAllBytesAsync(local, Ct);
        Assert.Equal(Encoding.ASCII.GetBytes("line one\r\nline two\r\n"), bytes);
        document.Dispose();
    }
}
