namespace Workspace.Core.Extensions;

/// <summary>A description badge rule: a regex over the CL description, with <c>$1</c> substitutions.</summary>
public sealed record BadgeRule
{
    public string Pattern { get; init; } = "";

    public string Name { get; init; } = "";

    public string Color { get; init; } = "";

    public string? Url { get; init; }
}
