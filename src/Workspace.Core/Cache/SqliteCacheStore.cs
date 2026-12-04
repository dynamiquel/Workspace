using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Workspace.Core.Cache;

/// <summary>The <c>kv</c> table of <see cref="CacheDatabase"/>. Every call runs on the thread pool.</summary>
public sealed class SqliteCacheStore(CacheDatabase database, TimeProvider time) : ICacheStore
{
    public Task<T?> GetAsync<T>(string key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(key);
        var typeInfo = TypeInfo<T>();
        return Task.Run(() =>
        {
            using var connection = database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT value FROM kv WHERE key = $key;";
            command.Parameters.AddWithValue("$key", key);
            return command.ExecuteScalar() is string json ? JsonSerializer.Deserialize(json, typeInfo) : default;
        }, ct);
    }

    public Task SetAsync<T>(string key, T value, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(key);
        var typeInfo = TypeInfo<T>();
        return Task.Run(() =>
        {
            var json = JsonSerializer.Serialize(value, typeInfo);
            using var connection = database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT OR REPLACE INTO kv(key, value, fetched_utc) VALUES($key, $value, $fetched);";
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$value", json);
            command.Parameters.AddWithValue("$fetched", time.GetUtcNow().ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }, ct);
    }

    public Task<DateTimeOffset?> GetFetchedAsync(string key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Task.Run(() =>
        {
            using var connection = database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT fetched_utc FROM kv WHERE key = $key;";
            command.Parameters.AddWithValue("$key", key);
            return command.ExecuteScalar() is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : (DateTimeOffset?)null;
        }, ct);
    }

    public Task RemoveByPrefixAsync(string prefix, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return Task.Run(() =>
        {
            using var connection = database.Open();
            using var command = connection.CreateCommand();
            // substr, not LIKE: keys contain '_' and '%'.
            command.CommandText = "DELETE FROM kv WHERE substr(key, 1, length($prefix)) = $prefix;";
            command.Parameters.AddWithValue("$prefix", prefix);
            command.ExecuteNonQuery();
        }, ct);
    }

    private static JsonTypeInfo<T> TypeInfo<T>() =>
        CoreJsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
        ?? throw new NotSupportedException($"Add [JsonSerializable(typeof({typeof(T).Name}))] to CoreJsonContext to cache it.");
}
