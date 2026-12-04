using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Services;

[Trait("Category", "Integration")]
public sealed class HistoryServiceTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task GetFolderHistory_PagesWithoutOverlap()
    {
        var (service, ctx) = CreateService();
        var path = $"//{fixture.Server.ClientName}/Source";

        var first = await service.GetFolderHistoryAsync(ctx, path, null, 2, Ct);
        var second = await service.GetFolderHistoryAsync(ctx, path, first[^1].Number, 2, Ct);

        Assert.Equal(2, first.Count);
        Assert.NotEmpty(second);
        Assert.True(first[0].Number > first[1].Number);
        Assert.All(second, change => Assert.True(change.Number < first[^1].Number));
        Assert.Empty(first.Select(change => change.Number).Intersect(second.Select(change => change.Number)));
        Assert.Contains(first, change => change.Description.Length > 0);
    }

    [IntegrationFact]
    public async Task GetFileHistory_PagesByRevisionAndMapsEveryField()
    {
        var (service, ctx) = CreateService();
        var path = fixture.Seed.HistoryFile;

        var first = await service.GetFileHistoryAsync(ctx, path, null, 2, Ct);
        var second = await service.GetFileHistoryAsync(ctx, path, first[^1].Rev, 2, Ct);

        Assert.Equal([3, 2], first.Select(revision => revision.Rev));
        Assert.Equal([1], second.Select(revision => revision.Rev));
        var newest = first[0];
        Assert.Equal(path, newest.DepotPath);
        Assert.Equal(fixture.Seed.HistoryChanges[^1], newest.Change);
        Assert.Equal("edit", newest.Action);
        Assert.Equal("text", newest.Type);
        Assert.Equal(fixture.Server.User, newest.User);
        Assert.Equal(fixture.Server.ClientName, newest.Client);
        Assert.Equal("A.cpp revision 3", newest.Description);
        Assert.NotNull(newest.Digest);
        Assert.True(newest.FileSize > 0);
    }

    private (HistoryService Service, P4Context Context) CreateService()
    {
        var server = fixture.Server;
        var options = new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment, StringComparer.OrdinalIgnoreCase) };
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), new RecordingCommandLog(), TimeProvider.System,
                                  NullLogger<P4Runner>.Instance);
        return (new HistoryService(runner), new P4Context(server.Port, server.User, server.ClientName, null));
    }
}
