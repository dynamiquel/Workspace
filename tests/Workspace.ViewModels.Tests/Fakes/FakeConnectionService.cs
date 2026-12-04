using System.Collections.Concurrent;
using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

/// <summary>A server with one existing workspace (<see cref="ExistingClient"/>); <see cref="Failure"/> fails every call.</summary>
internal sealed class FakeConnectionService : IConnectionService
{
    public const string ExistingClient = "bob-dev";

    public const string LocalHost = "BOB-PC";

    public ConcurrentQueue<string> Calls { get; } = new();

    public Exception? Failure { get; set; }

    public bool Unicode { get; set; }

    public Task<P4Context> NormalizeAsync(P4Context ctx, CancellationToken ct)
    {
        Calls.Enqueue("normalize");
        ThrowIfFailing();
        return Task.FromResult(Unicode && ctx.Charset is null ? ctx with { Charset = "utf8" } : ctx);
    }

    public Task<ServerInfo> GetInfoAsync(P4Context ctx, CancellationToken ct)
    {
        Calls.Enqueue("info");
        ThrowIfFailing();
        var client = ctx.Client == ExistingClient ? ExistingClient : null;
        return Task.FromResult(new ServerInfo(ctx.Port, "P4D/LINUX26X86_64/2025.1/1", Unicode, CaseSensitive: true, client,
                                              client is null ? null : "/ws/bob-dev", client is null ? null : "//stream/dev", ctx.User)
        {
            ClientHost = LocalHost,
        });
    }

    public Task<bool> IsLoggedInAsync(P4Context ctx, CancellationToken ct) => Task.FromResult(true);

    public Task LoginAsync(P4Context ctx, string password, CancellationToken ct) => Task.CompletedTask;

    public Task LogoutAsync(P4Context ctx, CancellationToken ct) => Task.CompletedTask;

    public Task<string?> GetTrustFingerprintAsync(P4Context ctx, CancellationToken ct) => Task.FromResult<string?>(null);

    public Task TrustAsync(P4Context ctx, CancellationToken ct) => Task.CompletedTask;

    private void ThrowIfFailing()
    {
        if (Failure is not null)
        {
            throw Failure;
        }
    }
}
