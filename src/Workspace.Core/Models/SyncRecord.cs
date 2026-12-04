namespace Workspace.Core.Models;

public sealed record SyncRecord(string Client, int Change, DateTimeOffset SyncedUtc);
