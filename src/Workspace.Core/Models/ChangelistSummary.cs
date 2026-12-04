namespace Workspace.Core.Models;

/// <param name="Number">0 = default changelist.</param>
/// <param name="Description">Full text, trimmed; may be empty.</param>
public sealed record ChangelistSummary(
    int Number,
    string User,
    string Client,
    DateTimeOffset Time,
    string Description,
    ChangelistStatus Status,
    bool HasShelvedFiles);
