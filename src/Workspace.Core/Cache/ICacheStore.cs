namespace Workspace.Core.Cache;

/// <summary>
/// JSON key/value cache for the current connection. <c>T</c> must be registered in
/// <see cref="CoreJsonContext"/>. Keys look like <c>describe:-:123456</c>.
/// </summary>
public interface ICacheStore
{
    /// <summary>The cached value, or default when the key is missing.</summary>
    Task<T?> GetAsync<T>(string key, CancellationToken ct);

    /// <summary>Stores the value and stamps it with the current time.</summary>
    Task SetAsync<T>(string key, T value, CancellationToken ct);

    /// <summary>When the value was stored, or null when the key is missing.</summary>
    Task<DateTimeOffset?> GetFetchedAsync(string key, CancellationToken ct);

    Task RemoveByPrefixAsync(string prefix, CancellationToken ct);
}
