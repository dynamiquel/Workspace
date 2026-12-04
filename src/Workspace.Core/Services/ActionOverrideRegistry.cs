using Workspace.Core.Extensions;

namespace Workspace.Core.Services;

/// <summary>A manifest tool that replaces a built-in action for the current connection.</summary>
public sealed record ActionOverride(string Action, ExtensionManifest Extension, ExtensionTool Tool);

/// <summary>
/// Extension action overrides. <see cref="Update"/> is called whenever extensions are (re)loaded; the
/// lookup then matches the manifest's <c>when</c> against the current connection.
/// </summary>
public sealed class ActionOverrideRegistry
{
    private ExtensionManifest[] _extensions = [];

    public void Update(IReadOnlyList<ExtensionManifest> extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        _extensions = [.. extensions];
    }

    public ActionOverride? TryGetOverride(string action, ToolSelection selection)
    {
        ArgumentException.ThrowIfNullOrEmpty(action);
        ArgumentNullException.ThrowIfNull(selection);

        foreach (var extension in _extensions)
        {
            if (!extension.AppliesTo(selection.Port, selection.User)
                || !extension.Overrides.TryGetValue(action, out var toolId))
            {
                continue;
            }

            if (extension.Tools.FirstOrDefault(tool => string.Equals(tool.Id, toolId, StringComparison.OrdinalIgnoreCase))
                is { } tool)
            {
                return new ActionOverride(action, extension, tool);
            }
        }

        return null;
    }
}
