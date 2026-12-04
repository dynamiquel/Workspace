using System.Collections.Concurrent;
using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeWorkspaceService : IWorkspaceService
{
    public ConcurrentQueue<P4Context> ClientRequests { get; } = new();

    public ConcurrentQueue<string> Switches { get; } = new();

    /// <summary>The stream <see cref="GetClientAsync"/> reports; a successful switch changes it.</summary>
    public string? ClientStream { get; set; } = "//stream/dev";

    public IReadOnlyList<ClientInfo>? CachedClients { get; set; }

    public IReadOnlyList<ClientInfo> Clients { get; set; } = [];

    public IReadOnlyList<StreamInfo>? CachedStreams { get; set; }

    public IReadOnlyList<StreamInfo> Streams { get; set; } = [];

    /// <summary>Thrown by the fresh list and switch calls when set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>When set, the fresh list calls wait for it, so a test can see the cached list first.</summary>
    public TaskCompletionSource? ListGate { get; set; }

    public Task<ClientInfo> GetClientAsync(P4Context ctx, CancellationToken ct)
    {
        ClientRequests.Enqueue(ctx);
        return Task.FromResult(new ClientInfo(ctx.Client!, "/ws/bob-dev", ClientStream, ctx.User, "Dev work",
                                              ["//stream/dev/... //bob-dev/..."], "local", null));
    }

    public async Task<IReadOnlyList<ClientInfo>> GetMyClientsAsync(P4Context ctx, CancellationToken ct)
    {
        await WaitForGateAsync(ct);
        return Failure is { } e ? throw e : Clients;
    }

    public Task<IReadOnlyList<ClientInfo>?> GetCachedClientsAsync(P4Context ctx, CancellationToken ct) => Task.FromResult(CachedClients);

    public async Task<IReadOnlyList<StreamInfo>> GetStreamsAsync(P4Context ctx, string streamDepot, CancellationToken ct)
    {
        StreamDepots.Enqueue(streamDepot);
        await WaitForGateAsync(ct);
        return Failure is { } e ? throw e : Streams;
    }

    public ConcurrentQueue<string> StreamDepots { get; } = new();

    public Task<IReadOnlyList<StreamInfo>?> GetCachedStreamsAsync(P4Context ctx, string streamDepot, CancellationToken ct) =>
        Task.FromResult(CachedStreams);

    public Task SwitchStreamAsync(P4Context ctx, string streamPath, CancellationToken ct) =>
        SwitchStreamAsync(ctx, streamPath, "/ws/bob-dev", ct);

    public ConcurrentQueue<string> SwitchRoots { get; } = new();

    public Task SwitchStreamAsync(P4Context ctx, string streamPath, string clientRoot, CancellationToken ct)
    {
        SwitchRoots.Enqueue(clientRoot);
        if (Failure is { } e)
        {
            return Task.FromException(e);
        }

        Switches.Enqueue(streamPath);
        ClientStream = streamPath;
        return Task.CompletedTask;
    }

    private Task WaitForGateAsync(CancellationToken ct) => ListGate is { } gate ? gate.Task.WaitAsync(ct) : Task.CompletedTask;
}
