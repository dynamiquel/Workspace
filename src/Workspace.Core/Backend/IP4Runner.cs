namespace Workspace.Core.Backend;

/// <summary>The only way to run p4. Never call from the UI thread.</summary>
public interface IP4Runner
{
    /// <summary>
    /// Streams outputs as the process produces them. Throws <see cref="P4Exception"/> on LoginRequired /
    /// ConnectFailed / TrustRequired; other errors are yielded as messages.
    /// </summary>
    IAsyncEnumerable<P4Output> StreamAsync(P4Context ctx, P4Command cmd, CancellationToken ct);

    /// <summary>Collects everything. Throws <see cref="P4Exception"/> (Generic) if HasErrors and throwOnError is true.</summary>
    Task<P4Result> RunAsync(P4Context ctx, P4Command cmd, CancellationToken ct, bool throwOnError = true);
}
