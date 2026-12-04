using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Workspace.Core.Extensions;

/// <summary>
/// Reads P4V's <c>customtools.xml</c> (read-only) into a synthetic "P4V tools" extension. P4V arguments are mapped
/// to extension tool placeholders; tools using one Workspace cannot supply stay visible but disabled.
/// </summary>
public static class P4VCustomToolsImporter
{
    public const string ExtensionId = "p4v.customtools";
    public const string ExtensionName = "P4V tools";

    private static readonly ToolRefresh[] RefreshAll = [ToolRefresh.Pending, ToolRefresh.Submitted, ToolRefresh.Have, ToolRefresh.Files];

    /// <summary><c>~/.p4qt/customtools.xml</c> (macOS: the P4V preferences folder), or null when there is none.</summary>
    public static string? FindToolsFile()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates = OperatingSystem.IsMacOS()
            ? [Path.Combine(home, "Library", "Preferences", "com.perforce.p4v", "customtools.xml"), Path.Combine(home, ".p4qt", "customtools.xml")]
            : [Path.Combine(home, ".p4qt", "customtools.xml")];
        return candidates.FirstOrDefault(File.Exists);
    }

    /// <exception cref="System.Xml.XmlException">Not well-formed XML.</exception>
    /// <exception cref="InvalidDataException">Not a P4V custom tools file.</exception>
    public static ExtensionManifest Import(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = XDocument.Parse(xml).Root;
        if (root is null || root.Name.LocalName != "CustomToolDefList")
        {
            throw new InvalidDataException($"Expected a CustomToolDefList root element, found {root?.Name.LocalName ?? "nothing"}.");
        }

        var tools = root.Descendants("CustomToolDef").Select((definition, index) => ToTool(definition, index)).ToList();
        return new ExtensionManifest { Id = ExtensionId, Name = ExtensionName, Tools = tools };
    }

    private static ExtensionTool ToTool(XElement definition, int index)
    {
        var body = definition.Element("Definition");
        var name = Text(body, "Name") ?? $"Tool {index + 1}";
        var menuPath = definition.Ancestors("CustomToolFolder").Reverse()
            .Select(folder => Text(folder, "Name"))
            .OfType<string>()
            .ToList();

        var arguments = Convert(Text(body, "Arguments") ?? "");
        var workingDirectory = ConvertInitDir(Text(body, "InitDir"));
        var unsupported = arguments.Unsupported ?? workingDirectory.Unsupported;
        if (unsupported is null && definition.Element("Prompt") is not null)
        {
            unsupported = "prompts for arguments";
        }

        // P4V lists every tool in its Tools menu; ours shows the ones needing a selection disabled, with the reason.
        var contexts = new List<ToolMenuContext> { ToolMenuContext.Global };
        if (IsTrue(definition, "AddToContext"))
        {
            AddContext(contexts, [.. arguments.Contexts, .. workingDirectory.Contexts]);
        }

        return new ExtensionTool
        {
            Id = string.Create(CultureInfo.InvariantCulture, $"p4v.{index + 1}"),
            Label = name,
            MenuPath = menuPath,
            Exe = Escape(Text(body, "Command") ?? ""),
            Args = arguments.Template,
            WorkingDirectory = workingDirectory.Template is { Length: > 0 } dir ? dir : null,
            Contexts = contexts,
            RefreshOnExit = IsTrue(definition, "Refresh") ? RefreshAll : [],
            ShowOutput = definition.Element("Console") is not null,
            SingleSelection = arguments.SingleSelection || workingDirectory.SingleSelection,
            DisabledReason = unsupported is null ? null : $"P4V tool {unsupported}, which Workspace does not support.",
        };
    }

    /// <summary>P4V argument string to an extension tool template.</summary>
    internal static ConvertedArguments Convert(string p4vArguments)
    {
        var template = new StringBuilder(p4vArguments.Length);
        var contexts = new List<ToolMenuContext>();
        string? unsupported = null;
        var single = false;
        for (var i = 0; i < p4vArguments.Length; i++)
        {
            var c = p4vArguments[i];
            var next = i + 1 < p4vArguments.Length ? p4vArguments[i + 1] : '\0';
            if (c == '%' && char.IsAsciiLetter(next))
            {
                i++;
                switch (next)
                {
                    case 'c' or 'C' or 'p' or 'P' or 's' or 'S':
                        template.Append("{cl}");
                        AddContext(contexts, ToolMenuContext.Changelist);
                        break;
                    case 'D':
                        template.Append("{depotPaths}");
                        AddContext(contexts, ToolMenuContext.File, ToolMenuContext.Folder);
                        break;
                    case 'd':
                        template.Append("{depotPath}");
                        single = true;
                        AddContext(contexts, ToolMenuContext.File, ToolMenuContext.Folder);
                        break;
                    case 'F':
                        template.Append("{localPaths}");
                        AddContext(contexts, ToolMenuContext.File);
                        break;
                    case 'f':
                        template.Append("{localPath}");
                        single = true;
                        AddContext(contexts, ToolMenuContext.File);
                        break;
                    case 't':
                        template.Append("{stream}");
                        break;
                    default:
                        unsupported ??= $"uses %{next} ({Describe(next)})";
                        template.Append('%').Append(next);
                        break;
                }
            }
            else if (c == '$' && next != '\0')
            {
                i++;
                switch (next)
                {
                    case 'c': template.Append("{client}"); break;
                    case 'p': template.Append("{port}"); break;
                    case 'r': template.Append("{root}"); break;
                    case 'u': template.Append("{user}"); break;
                    case '%': template.Append('%'); break;
                    case '$': template.Append('$'); break;
                    case 'D':
                        unsupported ??= "uses $D (arguments from a prompt)";
                        template.Append("$D");
                        break;
                    default:
                        template.Append('$');
                        i--;
                        break;
                }
            }
            else
            {
                AppendEscaped(template, c);
            }
        }

        return new ConvertedArguments(template.ToString(), contexts, unsupported, single);
    }

    // P4V's Start in: a folder, or %f alone for the selected file's folder.
    private static ConvertedArguments ConvertInitDir(string? initDir)
    {
        if (string.IsNullOrWhiteSpace(initDir))
        {
            return new ConvertedArguments("", [], null, false);
        }

        return initDir.Trim() == "%f" ? new ConvertedArguments("{localDir}", [ToolMenuContext.File], null, true) : Convert(initDir.Trim());
    }

    private static string Describe(char argument) => argument switch
    {
        'a' => "selected label",
        'b' => "selected branch",
        'i' => "selected workspace specs",
        'J' or 'j' => "selected jobs",
        'O' or 'o' => "checked out files of the focused pane",
        'u' => "selected user",
        'v' => "selected file revision",
        _ => "unknown P4V argument",
    };

    private static void AddContext(List<ToolMenuContext> contexts, params ToolMenuContext[] add)
    {
        foreach (var context in add)
        {
            if (!contexts.Contains(context))
            {
                contexts.Add(context);
            }
        }
    }

    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            AppendEscaped(builder, c);
        }

        return builder.ToString();
    }

    private static void AppendEscaped(StringBuilder builder, char c)
    {
        builder.Append(c);
        if (c is '{' or '}')
        {
            builder.Append(c);
        }
    }

    private static string? Text(XElement? parent, string name) => parent?.Element(name)?.Value.Trim() is { Length: > 0 } value ? value : null;

    private static bool IsTrue(XElement parent, string name) => string.Equals(Text(parent, name), "true", StringComparison.OrdinalIgnoreCase);

    internal sealed record ConvertedArguments(string Template, IReadOnlyList<ToolMenuContext> Contexts, string? Unsupported, bool SingleSelection);
}
