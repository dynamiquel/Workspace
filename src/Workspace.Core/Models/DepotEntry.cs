namespace Workspace.Core.Models;

/// <param name="Name">Display name, unescaped.</param>
/// <param name="ClientPath"><c>//client/...</c> form, escaped.</param>
public sealed record DepotEntry(DepotEntryKind Kind, string Name, string ClientPath, FileState? State)
{
    /// <summary>The mapped depot path when known, also for folders.</summary>
    public string? DepotPath { get; init; }
}
