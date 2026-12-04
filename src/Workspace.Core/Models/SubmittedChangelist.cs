namespace Workspace.Core.Models;

public sealed record SubmittedChangelist(ChangelistSummary Summary, IReadOnlyList<SubmittedFile> Files);
