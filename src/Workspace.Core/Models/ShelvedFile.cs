namespace Workspace.Core.Models;

public sealed record ShelvedFile(string DepotPath, string Action, string Type, string? Digest, long? FileSize);
