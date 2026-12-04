using System.Text.Json;
using System.Xml;
using Microsoft.Extensions.Logging;

namespace Workspace.Core.Extensions;

/// <summary>
/// Reads <c>&lt;AppPaths.ExtensionsDirectory&gt;/*/extension.json</c> and P4V's custom tools. Invalid files are
/// skipped and reported in <see cref="ExtensionLoadResult.Problems"/>. Blocking file I/O: call off the UI thread.
/// </summary>
public sealed partial class ExtensionLoader(AppPaths paths, ILogger<ExtensionLoader> logger)
{
    public const string ManifestFileName = "extension.json";

    public string ExtensionsDirectory => paths.ExtensionsDirectory;

    /// <summary>Where <see cref="Load()"/> finds P4V's tools file; tests replace it to skip the user's real one.</summary>
    public Func<string?> FindP4VToolsFile { get; init; } = P4VCustomToolsImporter.FindToolsFile;

    public ExtensionLoadResult Load() => Load(paths.ExtensionsDirectory, FindP4VToolsFile());

    /// <param name="p4vToolsFile">P4V's customtools.xml, or null to skip the import.</param>
    public ExtensionLoadResult Load(string extensionsDirectory, string? p4vToolsFile)
    {
        ArgumentNullException.ThrowIfNull(extensionsDirectory);
        var extensions = new List<ExtensionManifest>();
        var problems = new List<string>();
        foreach (var folder in ExtensionFolders(extensionsDirectory, problems))
        {
            var file = Path.Combine(folder, ManifestFileName);
            if (!File.Exists(file))
            {
                continue;
            }

            try
            {
                var manifest = Parse(File.ReadAllText(file), folder);
                if (extensions.Any(e => string.Equals(e.Id, manifest.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidDataException($"Another extension already uses the id '{manifest.Id}'.");
                }

                extensions.Add(manifest);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Report(problems, file, e);
            }
        }

        extensions.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        if (p4vToolsFile is not null)
        {
            try
            {
                var imported = P4VCustomToolsImporter.Import(File.ReadAllText(p4vToolsFile));
                if (imported.Tools.Count > 0)
                {
                    extensions.Add(imported);
                }
            }
            catch (Exception e) when (e is XmlException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Report(problems, p4vToolsFile, e);
            }
        }

        return new ExtensionLoadResult(extensions, problems);
    }

    /// <summary>Parses and checks one manifest. <paramref name="directory"/> resolves relative tool paths.</summary>
    /// <exception cref="InvalidDataException">The manifest is not valid; the message says why.</exception>
    public static ExtensionManifest Parse(string json, string? directory)
    {
        ArgumentNullException.ThrowIfNull(json);
        ExtensionManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(json, ExtensionJsonContext.Default.ExtensionManifest);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Not a valid extension manifest: {e.Message}", e);
        }

        if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id))
        {
            throw new InvalidDataException("The manifest has no \"id\".");
        }

        var tools = new List<ExtensionTool>();
        foreach (var tool in manifest.Tools ?? [])
        {
            if (tool is null || string.IsNullOrWhiteSpace(tool.Id))
            {
                throw new InvalidDataException($"Tool {tools.Count + 1} has no \"id\".");
            }

            if (string.IsNullOrWhiteSpace(tool.Label) || string.IsNullOrWhiteSpace(tool.Exe))
            {
                throw new InvalidDataException($"Tool '{tool.Id}' needs a \"label\" and an \"exe\".");
            }

            if (tools.Any(t => string.Equals(t.Id, tool.Id, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"Two tools use the id '{tool.Id}'.");
            }

            tools.Add(tool with
            {
                Args = tool.Args ?? "",
                Contexts = tool.Contexts is { Count: > 0 } contexts ? [.. contexts.Distinct()] : [ToolMenuContext.Global],
                RefreshOnExit = tool.RefreshOnExit is { } refresh ? [.. refresh.Distinct()] : [],
            });
        }

        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (action, toolId) in manifest.Overrides ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrWhiteSpace(action) && !string.IsNullOrWhiteSpace(toolId))
            {
                overrides[action] = toolId;
            }
        }

        return manifest with
        {
            Name = string.IsNullOrWhiteSpace(manifest.Name) ? manifest.Id : manifest.Name,
            Tools = tools,
            Overrides = overrides,
            Badges = manifest.Badges is null ? [] : [.. manifest.Badges.Where(badge => badge is not null)],
            Directory = directory,
        };
    }

    private IEnumerable<string> ExtensionFolders(string extensionsDirectory, List<string> problems)
    {
        try
        {
            return Directory.Exists(extensionsDirectory)
                ? Directory.GetDirectories(extensionsDirectory).Order(StringComparer.OrdinalIgnoreCase).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Report(problems, extensionsDirectory, e);
            return [];
        }
    }

    private void Report(List<string> problems, string path, Exception e)
    {
        LogSkipped(logger, path, e);
        problems.Add($"{path}: {e.Message}");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped extension file {Path}")]
    private static partial void LogSkipped(ILogger logger, string path, Exception exception);
}
