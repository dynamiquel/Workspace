namespace Workspace.Core.Models;

public sealed record SubmittedFile(string DepotPath, int Rev, string Action, string Type, string? Digest, long? FileSize);
