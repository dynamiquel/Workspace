using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Settings;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Backend;

[Trait("Category", "Integration")]
public sealed class P4RunnerTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>
{
    private readonly RecordingCommandLog _log = new();

    [IntegrationFact]
    public async Task Info_ReturnsServerRecord()
    {
        var result = await CreateRunner(fixture.Server).RunAsync(Context(fixture.Server), new P4Command("info", []), Ct);

        var info = Assert.Single(result.Records);
        Assert.Equal(fixture.Seed.DevStream, info.Get("clientStream"));
        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.Messages);
    }

    [IntegrationFact]
    public async Task ChangeOut_Untagged_ReturnsRawText()
    {
        var command = new P4Command("change", ["-o", fixture.Seed.PendingChange.ToString()]) { Tagged = false };

        var result = await CreateRunner(fixture.Server).RunAsync(Context(fixture.Server), command, Ct);

        Assert.Empty(result.Records);
        Assert.Contains($"\nChange:\t{fixture.Seed.PendingChange}\n", result.RawText);
        Assert.Contains("\nDescription:\n\tPending work\n", result.RawText);
    }

    [IntegrationFact]
    public async Task ChangeIn_Untagged_CreatesChangelist()
    {
        var server = fixture.Server;
        var spec = $"Change:\tnew\nClient:\t{server.ClientName}\nUser:\t{server.User}\nStatus:\tnew\nDescription:\n\tFrom P4RunnerTests\n";
        var command = new P4Command("change", ["-i"]) { Tagged = false, StdinText = spec };

        var result = await CreateRunner(server).RunAsync(Context(server), command, Ct);

        Assert.Matches(@"^Change \d+ created\.", result.RawText);
    }

    [IntegrationFact]
    public async Task FileArgsViaStdin_SixtyFiles_ReturnsRecordsAndWarnings()
    {
        var seed = fixture.Seed;
        string[] existing = [seed.HistoryFile, seed.OutdatedFile, seed.UnresolvedFile, seed.BinaryFile, seed.OddNameFile];
        var files = existing.Concat(Enumerable.Range(0, 55).Select(i => $"{seed.DevStream}/Missing/file{i}.txt")).ToList();
        var command = new P4Command("fstat", ["-T", "depotFile"]) { FileArgsViaStdin = files };

        var result = await CreateRunner(fixture.Server).RunAsync(Context(fixture.Server), command, Ct);

        Assert.Equal(60, files.Count);
        Assert.Equal(existing.Order(), result.Records.Select(r => r.Require("depotFile")).Order());
        Assert.Equal(55, result.Messages.Count(m => m.Severity == P4Severity.Warning));
        Assert.False(result.HasErrors);
    }

    [IntegrationFact]
    public async Task StreamAsync_YieldsRecordsAsTheyArrive()
    {
        var command = new P4Command("fstat", ["-T", "depotFile", $"//{fixture.Seed.DevClient}/..."]);
        var count = 0;

        await foreach (var output in CreateRunner(fixture.Server).StreamAsync(Context(fixture.Server), command, Ct))
        {
            Assert.IsType<P4RecordOutput>(output);
            count++;
        }

        Assert.True(count >= 10);
        Assert.Equal(count, Assert.Single(_log.Finished).Records);
        Assert.NotEmpty(_log.ProgressUpdates);
        Assert.Equal(1, _log.ProgressUpdates.First().Records);
    }

    [IntegrationFact]
    public async Task RunAsync_Error_ThrowsGenericUnlessSuppressed()
    {
        var runner = CreateRunner(fixture.Server);
        var command = new P4Command("files", ["//nodepot/..."]);

        var error = await Assert.ThrowsAsync<P4Exception>(() => runner.RunAsync(Context(fixture.Server), command, Ct));
        var result = await runner.RunAsync(Context(fixture.Server), command, Ct, throwOnError: false);

        Assert.Equal(P4ErrorKind.Generic, error.Kind);
        Assert.Contains("must refer to client", error.Message);
        Assert.Equal(1, result.ExitCode);
        Assert.True(result.HasErrors);
    }

    [IntegrationFact]
    public async Task Login_RedactsPasswordInCommandLog()
    {
        var server = fixture.Server;
        var command = new P4Command("login", []) { Tagged = false, StdinText = server.Password + "\n" };

        await CreateRunner(server).RunAsync(Context(server), command, Ct);

        Assert.Equal("<redacted>", Assert.Single(_log.Started).Command.StdinText);
    }

    [IntegrationFact]
    public async Task VersionProbe_RunsTheCandidateExecutable()
    {
        var version = await CreateRunner(fixture.Server).GetVersionAsync(fixture.Server.P4Path, Ct);

        Assert.Contains("Perforce", version, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VersionProbe_MissingExecutable_ThrowsGeneric()
    {
        var options = new P4Options();
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), _log, TimeProvider.System,
                                  NullLogger<P4Runner>.Instance);

        var error = await Assert.ThrowsAsync<P4Exception>(() =>
            runner.GetVersionAsync(Path.Combine(Path.GetTempPath(), "no-such-p4-" + Guid.NewGuid().ToString("N")), Ct));

        Assert.Equal(P4ErrorKind.Generic, error.Kind);
    }

    [IntegrationFact]
    public async Task Cancel_KillsProcessAndThrows()
    {
        // Accepts the TCP connection but never answers, so p4 waits until it is killed.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            cancel.CancelAfter(TimeSpan.FromMilliseconds(500));
            var stopwatch = Stopwatch.StartNew();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                CreateRunner(fixture.Server).RunAsync(new P4Context($"localhost:{port}", "tester", null, null), new P4Command("info", []), cancel.Token));

            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Cancellation took {stopwatch.Elapsed}");
            Assert.Equal(-1, Assert.Single(_log.Finished).ExitCode);
        }
        finally
        {
            listener.Stop();
        }
    }

    [IntegrationFact]
    public async Task ConnectFailed_Throws()
    {
        var context = new P4Context($"localhost:{TestTools.FindFreePort()}", "tester", null, null);

        var error = await Assert.ThrowsAsync<P4Exception>(() => CreateRunner(fixture.Server).RunAsync(context, new P4Command("info", []), Ct));

        Assert.Equal(P4ErrorKind.ConnectFailed, error.Kind);
    }

    [IntegrationFact]
    public async Task LoggedOut_ThrowsLoginRequired()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        await server.RunP4Async(["logout"], ct: Ct);

        var error = await Assert.ThrowsAsync<P4Exception>(() =>
            CreateRunner(server).RunAsync(Context(server), new P4Command("changes", ["-m1"]), Ct));

        Assert.Equal(P4ErrorKind.LoginRequired, error.Kind);
    }

    [IntegrationFact]
    public async Task UntrustedSsl_ThrowsTrustRequired()
    {
        await using var server = await P4TestServer.StartAsync(Ct, ssl: true);
        await server.RunP4Async(["trust", "-d"], ct: Ct);

        var error = await Assert.ThrowsAsync<P4Exception>(() =>
            CreateRunner(server).RunAsync(Context(server), new P4Command("info", []), Ct));

        Assert.Equal(P4ErrorKind.TrustRequired, error.Kind);
        Assert.Contains("fingerprint", error.Message);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static P4Context Context(P4TestServer server) => new(server.Port, server.User, server.ClientName, null);

    private P4Runner CreateRunner(P4TestServer server)
    {
        var options = new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase) };
        return new P4Runner(new TestOptionsMonitor<P4Options>(options), _log, TimeProvider.System, NullLogger<P4Runner>.Instance);
    }
}
