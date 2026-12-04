namespace Workspace.Core.Models;

public sealed record FileRevision(
    string DepotPath,
    int Rev,
    int Change,
    string Action,
    string Type,
    DateTimeOffset Time,
    string User,
    string Client,
    string Description,
    string? Digest,
    long? FileSize);
