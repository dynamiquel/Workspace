namespace Workspace.Core.Extensions;

/// <summary>A tool's command for one selection, or why it cannot run (<see cref="DisabledReason"/>, shown as a tooltip).</summary>
public sealed record ToolExpansion
{
    public string Executable { get; init; } = "";

    public IReadOnlyList<string> Arguments { get; init; } = [];

    public string? WorkingDirectory { get; init; }

    public string? DisabledReason { get; init; }

    public bool IsEnabled => DisabledReason is null;

    /// <summary>For the log: arguments with spaces are quoted.</summary>
    public string CommandLine => string.Join(' ', new[] { Executable }.Concat(Arguments).Select(ToolArgumentExpander.QuoteIfNeeded));

    public static ToolExpansion Disabled(string reason) => new() { DisabledReason = reason };
}
