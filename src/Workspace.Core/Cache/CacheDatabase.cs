using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Workspace.Core.Cache;

/// <summary>
/// The SQLite file behind <see cref="ICacheStore"/> and <see cref="SyncHistoryStore"/>: one per (port, user),
/// <c>cache/&lt;sha1(port|user)&gt;.db</c>. The session selects it with <see cref="UseConnection"/>.
/// </summary>
public sealed partial class CacheDatabase(AppPaths paths, ILogger<CacheDatabase> logger)
{
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    // Cached JSON is only trusted by the Core build that wrote it (deterministic builds keep this stable).
    private static readonly int BuildVersion =
        BitConverter.ToInt32(typeof(CacheDatabase).Assembly.ManifestModule.ModuleVersionId.ToByteArray());

    private readonly Lock _initLock = new();
    private readonly HashSet<string> _initialized = new(StringComparer.Ordinal);
    private volatile Target? _current;

    /// <summary>The file for the selected connection, or null before <see cref="UseConnection"/>.</summary>
    public string? FilePath => _current?.Path;

    public void UseConnection(string port, string user)
    {
        ArgumentException.ThrowIfNullOrEmpty(port);
        ArgumentException.ThrowIfNullOrEmpty(user);

        var hash = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(port + "|" + user)));
        var path = Path.Combine(paths.CacheDirectory, hash + ".db");
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString();
        _current = new Target(path, connectionString);
    }

    /// <summary>Opens a pooled connection, creating the file on first use. Blocks; call off the UI thread.</summary>
    internal SqliteConnection Open()
    {
        var target = _current ?? throw new InvalidOperationException("No cache selected; call UseConnection first.");
        lock (_initLock)
        {
            if (!_initialized.Contains(target.Path))
            {
                Initialize(target);
                _initialized.Add(target.Path);
            }
        }

        var connection = new SqliteConnection(target.ConnectionString);
        connection.Open();
        // Native busy wait queues writers fairly (the provider's own retry sleeps 150 ms and starves them).
        // NORMAL skips the fsync per commit; with WAL a crash loses at most the last writes, fine for a cache.
        Execute(connection, "PRAGMA busy_timeout = 10000; PRAGMA synchronous = NORMAL;");
        return connection;
    }

    private void Initialize(Target target)
    {
        Directory.CreateDirectory(paths.CacheDirectory);
        try
        {
            CreateSchema(target);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
        {
            // It is only a cache: start over rather than fail every query.
            LogCorruptCacheDeleted(logger, target.Path, ex);
            SqliteConnection.ClearAllPools();
            File.Delete(target.Path);
            File.Delete(target.Path + "-wal");
            File.Delete(target.Path + "-shm");
            CreateSchema(target);
        }
    }

    private void CreateSchema(Target target)
    {
        using var connection = new SqliteConnection(target.ConnectionString);
        connection.Open();
        Execute(connection, "PRAGMA journal_mode=WAL;");
        Execute(connection, """
            CREATE TABLE IF NOT EXISTS kv(key TEXT PRIMARY KEY, value TEXT NOT NULL, fetched_utc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS sync_history(client TEXT NOT NULL, change INTEGER NOT NULL, synced_utc INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS sync_history_latest ON sync_history(client, synced_utc);
            """);

        using var version = connection.CreateCommand();
        version.CommandText = "PRAGMA user_version;";
        if ((long)version.ExecuteScalar()! != BuildVersion)
        {
            var cleared = Execute(connection, "DELETE FROM kv;");
            Execute(connection, $"PRAGMA user_version = {BuildVersion};");
            if (cleared > 0)
            {
                LogCacheFromOtherBuildCleared(logger, target.Path, cleared);
            }
        }
    }

    private static int Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteNonQuery();
    }

    private sealed record Target(string Path, string ConnectionString);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cache {Path} was corrupt; deleted it and started a new one")]
    private static partial void LogCorruptCacheDeleted(ILogger logger, string path, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cache {Path} was written by another build; cleared {Count} entries")]
    private static partial void LogCacheFromOtherBuildCleared(ILogger logger, string path, int count);
}
