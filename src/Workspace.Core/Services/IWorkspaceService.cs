using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

public interface IWorkspaceService
{
    Task<IReadOnlyList<ClientInfo>> GetMyClientsAsync(P4Context ctx, CancellationToken ct);
    Task<ClientInfo> GetClientAsync(P4Context ctx, CancellationToken ct);
    Task<IReadOnlyList<StreamInfo>> GetStreamsAsync(P4Context ctx, string streamDepot, CancellationToken ct);
    Task SwitchStreamAsync(P4Context ctx, string streamPath, CancellationToken ct);

    // What the last GetMyClientsAsync / GetStreamsAsync returned, or null. Never runs p4.
    Task<IReadOnlyList<ClientInfo>?> GetCachedClientsAsync(P4Context ctx, CancellationToken ct);
    Task<IReadOnlyList<StreamInfo>?> GetCachedStreamsAsync(P4Context ctx, string streamDepot, CancellationToken ct);

    // Switch syncs relative to the current folder, so it runs from the client root. The overload
    // without a root reads it with 'client -o' first.
    Task SwitchStreamAsync(P4Context ctx, string streamPath, string clientRoot, CancellationToken ct);
}
