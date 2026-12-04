namespace Workspace.Core.Extensions;

/// <summary>Values for a tool's placeholders: the connection, plus what the menu was opened on.</summary>
public sealed record ToolSelection(string Port, string User)
{
    public string? Client { get; init; }

    public string? Stream { get; init; }

    public string? Root { get; init; }

    public string? Charset { get; init; }

    /// <summary>0 is the default changelist.</summary>
    public int? Changelist { get; init; }

    public IReadOnlyList<string> DepotPaths { get; init; } = [];

    public IReadOnlyList<string> LocalPaths { get; init; } = [];
}
