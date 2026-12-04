using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Settings;
using Workspace.TestServer;

namespace Workspace.Core.Tests.Commands;

[Trait("Category", "Integration")]
public sealed class ChangeSpecIntegrationTests(P4TestServerFixture fixture) : IClassFixture<P4TestServerFixture>
{
    [IntegrationFact]
    public async Task EditDescription_KeepsFilesInChange()
    {
        var server = fixture.Server;
        var runner = new P4Runner(
            new TestOptionsMonitor<P4Options>(new P4Options { P4Path = server.P4Path, Environment = new(server.P4Environment) }),
            new NullP4CommandLog(),
            TimeProvider.System,
            NullLogger<P4Runner>.Instance);
        var ctx = new P4Context(server.Port, server.User, server.ClientName, null);
        var ct = TestContext.Current.CancellationToken;

        var created = await runner.RunAsync(ctx, P4Commands.ChangeSpecIn(ChangeSpec.NewSpec(server.ClientName, server.User, "Before").ToText()), ct);
        var change = RecordMappers.ToCreatedChange(created.RawText);
        await runner.RunAsync(ctx, P4Commands.Edit(change, [fixture.Seed.CrlfFile]), ct);

        var spec = ChangeSpec.Parse((await runner.RunAsync(ctx, P4Commands.ChangeSpecOut(change), ct)).RawText);
        await runner.RunAsync(ctx, P4Commands.ChangeSpecIn(spec.WithDescription("After\n\nSecond paragraph").ToText()), ct);

        var described = await runner.RunAsync(ctx, P4Commands.DescribeShelved([change]), ct);
        var summary = RecordMappers.ToChangelistSummary(Assert.Single(described.Records));
        var opened = await runner.RunAsync(ctx, P4Commands.Fstat([fixture.Seed.CrlfFile]), ct);
        var state = RecordMappers.ToFileState(Assert.Single(opened.Records), server.ClientName, server.ClientRoot);
        Assert.Equal("After\n\nSecond paragraph", summary.Description);
        Assert.Equal(change, state.OpenChange);

        await runner.RunAsync(ctx, P4Commands.Revert(change, [fixture.Seed.CrlfFile], unchangedOnly: false), ct);
        await runner.RunAsync(ctx, P4Commands.DeleteChange(change), ct);
    }
}
