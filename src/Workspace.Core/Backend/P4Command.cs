namespace Workspace.Core.Backend;

/// <summary>One p4 invocation: <c>p4 [global flags] Name Args...</c>.</summary>
public sealed record P4Command(string Name, IReadOnlyList<string> Args)
{
    /// <summary>Adds <c>-ztag -Mj</c>: one JSON object per stdout line.</summary>
    public bool Tagged { get; init; } = true;

    /// <summary>File arguments passed one per line on stdin with <c>-x -</c>, to stay under command-line limits.</summary>
    public IReadOnlyList<string>? FileArgsViaStdin { get; init; }

    /// <summary>Text written to stdin, e.g. a spec for <c>change -i</c> or a password for <c>login</c>.</summary>
    public string? StdinText { get; init; }

    public P4Priority Priority { get; init; } = P4Priority.Interactive;

    /// <summary>Pass <c>-c client</c> when the context has one.</summary>
    public bool UseClient { get; init; } = true;

    /// <summary>Passed as <c>-d</c>, the folder relative paths resolve against (e.g. the sync <c>switch</c> runs).</summary>
    public string? Directory { get; init; }
}
