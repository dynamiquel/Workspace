using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed class ContentServiceTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "content-" + Guid.NewGuid().ToString("N")[..12]);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task GetRevisionBytes_ReturnsTheDepotBytesUnchanged()
    {
        var service = CreateService();

        var bytes = await service.GetRevisionBytesAsync(
            new P4Context(fixture.Server.Port, fixture.Server.User, fixture.Server.ClientName, null),
            fixture.Seed.CrlfFile + "#head", Ct);

        Assert.Equal(Encoding.ASCII.GetBytes("line one\r\nline two\r\n"), bytes);
    }

    private ContentService CreateService()
    {
        var server = fixture.Server;
        var options = new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase) };
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), new RecordingCommandLog(), TimeProvider.System,
                                  NullLogger<P4Runner>.Instance);
        var paths = AppPaths.Create(_root);
        Directory.CreateDirectory(paths.TempDirectory);
        return new ContentService(runner, paths);
    }
}
