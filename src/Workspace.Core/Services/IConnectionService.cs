using Workspace.Core.Backend;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

public interface IConnectionService
{
    Task<ServerInfo> GetInfoAsync(P4Context ctx, CancellationToken ct);
    Task<bool> IsLoggedInAsync(P4Context ctx, CancellationToken ct);
    Task LoginAsync(P4Context ctx, string password, CancellationToken ct);
    Task LogoutAsync(P4Context ctx, CancellationToken ct);
    Task<string?> GetTrustFingerprintAsync(P4Context ctx, CancellationToken ct);
    Task TrustAsync(P4Context ctx, CancellationToken ct);

    /// <summary>Fills Charset=utf8 for unicode servers.</summary>
    Task<P4Context> NormalizeAsync(P4Context ctx, CancellationToken ct);
}
