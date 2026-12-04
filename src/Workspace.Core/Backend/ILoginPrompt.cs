namespace Workspace.Core.Backend;

/// <summary>Asks the user for what <see cref="LoginRetryRunner"/> needs. Called on a background thread.</summary>
public interface ILoginPrompt
{
    /// <param name="error">Why the previous attempt failed (e.g. wrong password); null on the first ask.</param>
    /// <returns>The password, or null when the user cancels.</returns>
    Task<string?> RequestPasswordAsync(P4Context ctx, string? error, CancellationToken ct);

    /// <param name="serverMessage">The server's full trust message, which says whether the key is new or changed.</param>
    Task<bool> ConfirmTrustAsync(P4Context ctx, string serverMessage, string? fingerprint, CancellationToken ct);
}
