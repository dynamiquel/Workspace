using System.Text.Json;
using System.Text.Json.Nodes;

namespace Workspace.Core.Settings;

/// <summary>Reading and recovery for the user <c>settings.json</c>.</summary>
public static class UserSettingsFile
{
    public const string BadFileSuffix = ".bad";

    // Same leniency as the configuration JSON provider, so both agree on what is corrupt.
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Moves an unreadable file to <c>settings.json.bad</c> (replacing an older one) so defaults apply.
    /// Returns true when it did. Call before the file is added as a configuration source.
    /// </summary>
    public static bool QuarantineIfCorrupt(string path)
    {
        if (!File.Exists(path) || TryRead(path, out _))
        {
            return false;
        }

        File.Move(path, path + BadFileSuffix, overwrite: true);
        return true;
    }

    /// <summary>False when the file exists but is not a JSON object. A missing or blank file reads as empty.</summary>
    public static bool TryRead(string path, out JsonObject root)
    {
        root = [];
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        try
        {
            if (JsonNode.Parse(text, documentOptions: DocumentOptions) is not JsonObject parsed)
            {
                return false;
            }

            root = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
