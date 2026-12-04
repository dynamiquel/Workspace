using Xunit;

namespace Workspace.TestServer;

/// <summary>xUnit class fixture: one started and seeded server shared by every test in the class.</summary>
public sealed class P4TestServerFixture : IAsyncLifetime
{
    private P4TestServer? _server;
    private SeedInfo? _seed;

    public P4TestServer Server => _server ?? throw new InvalidOperationException(TestTools.MissingBinariesReason ?? "Fixture not initialized.");

    public SeedInfo Seed => _seed ?? throw new InvalidOperationException(TestTools.MissingBinariesReason ?? "Fixture not initialized.");

    public async ValueTask InitializeAsync()
    {
        // Tests using this fixture are skipped when binaries are missing; don't fail the class here.
        if (TestTools.MissingBinariesReason is not null)
        {
            return;
        }

        _server = await P4TestServer.StartAsync();
        try
        {
            _seed = await SeedData.SeedStandardAsync(_server);
        }
        catch
        {
            await _server.DisposeAsync();
            _server = null;
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }
    }
}
