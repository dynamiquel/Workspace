namespace Workspace.Core.Services;

/// <summary>Submit was refused because the changelist still has shelved files.</summary>
public sealed class ShelvedFilesExistException(int change)
    : Exception($"Change {change} has shelved files and cannot be submitted.")
{
    public int Change { get; } = change;
}
