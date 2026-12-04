using Workspace.Core.Models;

namespace Workspace.Core.Cache;

/// <summary>Full-workspace syncs in the <c>sync_history</c> table of <see cref="CacheDatabase"/>.</summary>
public sealed class SyncHistoryStore(CacheDatabase database)
{
    public Task AddAsync(SyncRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return Task.Run(() =>
        {
            using var connection = database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO sync_history(client, change, synced_utc) VALUES($client, $change, $synced);";
            command.Parameters.AddWithValue("$client", record.Client);
            command.Parameters.AddWithValue("$change", record.Change);
            command.Parameters.AddWithValue("$synced", record.SyncedUtc.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }, ct);
    }

    /// <summary>The most recent sync of the client (by time, not change number), or null if it was never synced.</summary>
    public Task<SyncRecord?> GetLatestAsync(string client, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        return Task.Run(() =>
        {
            using var connection = database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT change, synced_utc FROM sync_history WHERE client = $client
                ORDER BY synced_utc DESC, rowid DESC LIMIT 1;
                """;
            command.Parameters.AddWithValue("$client", client);
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new SyncRecord(client, reader.GetInt32(0), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1)))
                : null;
        }, ct);
    }
}
