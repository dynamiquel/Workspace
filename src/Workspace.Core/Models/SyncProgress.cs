namespace Workspace.Core.Models;

public sealed record SyncProgress(long FilesDone, long? FilesTotal, long BytesDone, long? BytesTotal, string? CurrentFile);
