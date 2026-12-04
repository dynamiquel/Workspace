using Microsoft.Extensions.Logging;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Commands;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>Client and stream queries. Lists are cached per connection for the pickers.</summary>
public sealed class WorkspaceService(IP4Runner runner, ICacheStore cache, ILogger<WorkspaceService> logger) : IWorkspaceService
{
    public async Task<ClientInfo> GetClientAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var result = await runner.RunAsync(ctx, P4Commands.ClientSpec(), ct).ConfigureAwait(false);
        var record = result.Records.Count > 0
            ? result.Records[0]
            : throw new P4Exception(P4ErrorKind.ParseError, "'p4 client -o' returned no record.", P4Commands.ClientSpec());
        return RecordMappers.ToClientInfo(record);
    }

    public async Task<IReadOnlyList<ClientInfo>> GetMyClientsAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var result = await runner.RunAsync(ctx, P4Commands.Clients(ctx.User), ct).ConfigureAwait(false);
        IReadOnlyList<ClientInfo> clients = [.. result.Records.Select(RecordMappers.ToClientInfo).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)];
        await cache.TrySetAsync(ClientsKey(ctx), clients, logger, ct).ConfigureAwait(false);
        return clients;
    }

    public async Task<IReadOnlyList<StreamInfo>> GetStreamsAsync(P4Context ctx, string streamDepot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(streamDepot);
        var result = await runner.RunAsync(ctx, P4Commands.Streams(streamDepot), ct).ConfigureAwait(false);
        IReadOnlyList<StreamInfo> streams = [.. result.Records.Select(RecordMappers.ToStreamInfo).OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase)];
        await cache.TrySetAsync(StreamsKey(streamDepot), streams, logger, ct).ConfigureAwait(false);
        return streams;
    }

    /// <exception cref="P4Exception">The server refused, e.g. files are open; the message is the server's.</exception>
    public async Task SwitchStreamAsync(P4Context ctx, string streamPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(streamPath);
        RequireClient(ctx);
        var client = await GetClientAsync(ctx, ct).ConfigureAwait(false);
        await SwitchStreamAsync(ctx, streamPath, client.Root, ct).ConfigureAwait(false);
    }

    /// <exception cref="P4Exception">The server refused, e.g. files are open; the message is the server's.</exception>
    public async Task SwitchStreamAsync(P4Context ctx, string streamPath, string clientRoot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(streamPath);
        ArgumentException.ThrowIfNullOrEmpty(clientRoot);
        RequireClient(ctx);
        await runner.RunAsync(ctx, P4Commands.Switch(streamPath, clientRoot), ct).ConfigureAwait(false);
    }

    private static void RequireClient(P4Context ctx)
    {
        if (ctx.Client is null)
        {
            throw new InvalidOperationException("Switching streams needs a workspace.");
        }
    }

    public Task<IReadOnlyList<ClientInfo>?> GetCachedClientsAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return cache.TryGetAsync<IReadOnlyList<ClientInfo>>(ClientsKey(ctx), logger, ct);
    }

    public Task<IReadOnlyList<StreamInfo>?> GetCachedStreamsAsync(P4Context ctx, string streamDepot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(streamDepot);
        return cache.TryGetAsync<IReadOnlyList<StreamInfo>>(StreamsKey(streamDepot), logger, ct);
    }

    /// <summary>The stream depot of a stream path: its first segment (<c>//demo/Dev</c> to <c>//demo</c>).</summary>
    public static string? StreamDepot(string? streamPath)
    {
        if (streamPath is null || !streamPath.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        var end = streamPath.IndexOf('/', 2);
        return end > 2 ? streamPath[..end] : null;
    }

    private static string ClientsKey(P4Context ctx) => $"clients:-:{ctx.User}";

    private static string StreamsKey(string streamDepot) => $"streams:-:{streamDepot.TrimEnd('/')}";
}
