using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed class ConnectionServiceTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>
{
    private readonly RecordingCommandLog _log = new();

    [IntegrationFact]
    public async Task NormalizeThenGetInfo_RunsInfoOnce()
    {
        var service = new ConnectionService(CreateRunner(fixture.Server), TimeProvider.System);

        var ctx = await service.NormalizeAsync(Context(fixture.Server), Ct);
        var info = await service.GetInfoAsync(ctx, Ct);

        Assert.Equal(fixture.Server.ClientName, info.ClientName);
        Assert.Equal(1, InfoRuns());

        await service.GetInfoAsync(ctx, Ct);
        Assert.Equal(2, InfoRuns());
    }

    [IntegrationFact]
    public async Task GetInfo_DifferentContext_DoesNotTakeSharedInfo()
    {
        var service = new ConnectionService(CreateRunner(fixture.Server), TimeProvider.System);

        await service.NormalizeAsync(Context(fixture.Server), Ct);
        var info = await service.GetInfoAsync(Context(fixture.Server) with { Client = null }, Ct);

        Assert.Null(info.ClientName);
        Assert.Equal(2, InfoRuns());
    }

    [IntegrationFact]
    public async Task LogoutAndLogin_ChangeLoginState()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        var service = new ConnectionService(CreateRunner(server), TimeProvider.System);
        var ctx = Context(server);

        Assert.True(await service.IsLoggedInAsync(ctx, Ct));
        await service.LogoutAsync(ctx, Ct);
        Assert.False(await service.IsLoggedInAsync(ctx, Ct));

        var wrong = await Assert.ThrowsAsync<P4Exception>(() => service.LoginAsync(ctx, "not-the-password", Ct));
        Assert.Contains("Password invalid", wrong.Message, StringComparison.Ordinal);

        await service.LoginAsync(ctx, server.Password, Ct);
        Assert.True(await service.IsLoggedInAsync(ctx, Ct));
    }

    [IntegrationFact]
    public async Task UntrustedSsl_ReportsFingerprintUntilTrusted()
    {
        await using var server = await P4TestServer.StartAsync(Ct, ssl: true);
        await server.RunP4Async(["trust", "-d"], ct: Ct);
        var service = new ConnectionService(CreateRunner(server), TimeProvider.System);
        var ctx = Context(server);

        var fingerprint = await service.GetTrustFingerprintAsync(ctx, Ct);
        Assert.NotNull(fingerprint);
        Assert.Equal(fingerprint, TrustFingerprint.Find(fingerprint));

        await service.TrustAsync(ctx, Ct);

        Assert.Null(await service.GetTrustFingerprintAsync(ctx, Ct));
        Assert.NotNull((await service.GetInfoAsync(ctx, Ct)).ServerVersion);
    }

    [IntegrationFact]
    public async Task GetTrustFingerprint_PlainTcp_ReturnsNullWithoutRunningP4()
    {
        var service = new ConnectionService(CreateRunner(fixture.Server), TimeProvider.System);

        Assert.Null(await service.GetTrustFingerprintAsync(Context(fixture.Server), Ct));
        Assert.Empty(_log.Started);
    }

    [IntegrationFact]
    public async Task LoginRetryRunner_LoggedOut_PromptsAndRunsCommand()
    {
        await using var server = await P4TestServer.StartAsync(Ct);
        await server.RunP4Async(["logout"], ct: Ct);
        var prompt = new PasswordPrompt(server.Password);
        var runner = new LoginRetryRunner(CreateRunner(server), prompt, NullLogger<LoginRetryRunner>.Instance);

        var result = await runner.RunAsync(Context(server), P4Commands.ClientSpec(), Ct);

        Assert.Equal(server.ClientName, Assert.Single(result.Records).Get("Client"));
        Assert.Equal(1, prompt.Requests);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static P4Context Context(P4TestServer server) => new(server.Port, server.User, server.ClientName, null);

    private int InfoRuns() => _log.Started.Count(s => s.Command.Name == "info");

    private P4Runner CreateRunner(P4TestServer server)
    {
        var options = new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase) };
        return new P4Runner(new TestOptionsMonitor<P4Options>(options), _log, TimeProvider.System, NullLogger<P4Runner>.Instance);
    }

    private sealed class PasswordPrompt(string password) : ILoginPrompt
    {
        public int Requests { get; private set; }

        public Task<string?> RequestPasswordAsync(P4Context ctx, string? error, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult<string?>(error is null ? password : null);
        }

        public Task<bool> ConfirmTrustAsync(P4Context ctx, string serverMessage, string? fingerprint, CancellationToken ct) =>
            Task.FromResult(false);
    }
}
