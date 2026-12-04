namespace Workspace.Core.Models;

public sealed record ChangelistFiles(
    ChangelistSummary Summary,
    IReadOnlyList<FileState> Opened,
    IReadOnlyList<ShelvedFile> Shelved);
