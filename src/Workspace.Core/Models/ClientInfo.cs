namespace Workspace.Core.Models;

public sealed record ClientInfo(
    string Name,
    string Root,
    string? Stream,
    string Owner,
    string? Description,
    IReadOnlyList<string> ViewLines,
    string LineEnd,
    string? Host);
