namespace Workspace.Core.Extensions;

/// <summary>The extensions that loaded, and one line per folder or file that was skipped.</summary>
public sealed record ExtensionLoadResult(IReadOnlyList<ExtensionManifest> Extensions, IReadOnlyList<string> Problems)
{
    public static ExtensionLoadResult Empty { get; } = new([], []);
}
