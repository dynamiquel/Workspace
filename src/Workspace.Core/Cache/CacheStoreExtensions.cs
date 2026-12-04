using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Workspace.Core.Cache;

/// <summary>Best-effort cache access. The cache only speeds up the next read, so a broken entry or file never fails the caller.</summary>
internal static partial class CacheStoreExtensions
{
    public static async Task TrySetAsync<T>(this ICacheStore cache, string key, T value, ILogger logger, CancellationToken ct)
    {
        try
        {
            await cache.SetAsync(key, value, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (IsCacheFailure(e))
        {
            LogCacheFailed(logger, key, e);
        }
    }

    /// <summary>The cached value, or default when it is missing or unreadable.</summary>
    public static async Task<T?> TryGetAsync<T>(this ICacheStore cache, string key, ILogger logger, CancellationToken ct)
    {
        try
        {
            return await cache.GetAsync<T>(key, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (IsCacheFailure(e))
        {
            LogCacheFailed(logger, key, e);
            return default;
        }
    }

    private static bool IsCacheFailure(Exception e) =>
        e is SqliteException or InvalidOperationException or IOException or JsonException;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cache entry {Key} could not be read or written")]
    private static partial void LogCacheFailed(ILogger logger, string key, Exception exception);
}
