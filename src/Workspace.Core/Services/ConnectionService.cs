using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Models;

namespace Workspace.Core.Services;

/// <summary>
/// Info, login and trust. <see cref="NormalizeAsync"/> keeps its <c>info</c> result, and the next
/// <see cref="GetInfoAsync"/> for the same context takes it, so a connect runs <c>info</c> once.
/// </summary>
public sealed class ConnectionService(IP4Runner runner, TimeProvider time) : IConnectionService
{
    private static readonly TimeSpan SharedInfoLifetime = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private SharedInfo? _shared;

    public async Task<ServerInfo> GetInfoAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return TakeShared(ctx) ?? await RunInfoAsync(ctx, ct).ConfigureAwait(false);
    }

    public async Task<P4Context> NormalizeAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var info = await RunInfoAsync(ctx, ct).ConfigureAwait(false);
        var normalized = ctx with
        {
            Charset = info.Unicode && ctx.Charset is null ? "utf8" : ctx.Charset,
            UsesSso = info.UsesSso,
        };
        lock (_lock)
        {
            _shared = new SharedInfo(normalized, info, time.GetTimestamp());
        }

        return normalized;
    }

    public async Task<bool> IsLoggedInAsync(P4Context ctx, CancellationToken ct)
    {
        try
        {
            await runner.RunAsync(ctx, P4Commands.LoginStatus(), ct).ConfigureAwait(false);
            return true;
        }
        catch (P4Exception e) when (e.Kind == P4ErrorKind.LoginRequired)
        {
            return false;
        }
    }

    public async Task LoginAsync(P4Context ctx, string password, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(password);
        await runner.RunAsync(ctx, P4Commands.Login(password), ct).ConfigureAwait(false);
    }

    public async Task LogoutAsync(P4Context ctx, CancellationToken ct) =>
        await runner.RunAsync(ctx, P4Commands.Logout(), ct).ConfigureAwait(false);

    /// <summary>The fingerprint of an SSL server that is not trusted yet; null when it is trusted or not SSL.</summary>
    public async Task<string?> GetTrustFingerprintAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (!ctx.Port.StartsWith("ssl", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var result = await runner.RunAsync(ctx, P4Commands.TrustPreview(), ct, throwOnError: false).ConfigureAwait(false);
            return result.Messages.Select(m => TrustFingerprint.Find(m.Text)).FirstOrDefault(f => f is not null);
        }
        catch (P4Exception e) when (e.Kind == P4ErrorKind.TrustRequired)
        {
            return TrustFingerprint.Find(e.Message);
        }
    }

    public async Task TrustAsync(P4Context ctx, CancellationToken ct) =>
        await runner.RunAsync(ctx, P4Commands.TrustAccept(), ct).ConfigureAwait(false);

    private async Task<ServerInfo> RunInfoAsync(P4Context ctx, CancellationToken ct)
    {
        var result = await runner.RunAsync(ctx, P4Commands.Info(), ct).ConfigureAwait(false);
        var record = result.Records.Count > 0
            ? result.Records[0]
            : throw new P4Exception(P4ErrorKind.ParseError, "'p4 info' returned no record.", P4Commands.Info());
        return RecordMappers.ToServerInfo(record, ctx.Port);
    }

    private ServerInfo? TakeShared(P4Context ctx)
    {
        lock (_lock)
        {
            if (_shared is not { } shared || shared.Context != ctx)
            {
                return null;
            }

            _shared = null;
            return time.GetElapsedTime(shared.Timestamp) < SharedInfoLifetime ? shared.Info : null;
        }
    }

    private sealed record SharedInfo(P4Context Context, ServerInfo Info, long Timestamp);
}
