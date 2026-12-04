using System.Text;
using System.Text.Json;

namespace Workspace.Core.Backend;

/// <summary>
/// Turns p4 output into records and messages, per the observed <c>-ztag -Mj</c> shapes (04-p4-reference section 11).
/// Errors/warnings: <c>{"code0":..,"data":..,"fmt0":..,"generic":17,"severity":2,"severityformat":"warning"}</c>.
/// Info: <c>{"data":"...","level":0}</c> or just <c>{"data":"..."}</c>. Everything else is a record.
/// </summary>
public static class P4OutputParser
{
    private static readonly string[] LoginRequiredPatterns =
    [
        "Perforce password (P4PASSWD) invalid or unset",
        "Your session has expired",
        "Your session was logged out",
        "please login again",
    ];

    private static readonly string[] ConnectFailedPatterns =
    [
        "Connect to server failed",
        "TCP connect to",
        "check $P4PORT",
        "Unable to connect",
    ];

    private static readonly string[] TrustRequiredPatterns =
    [
        "The authenticity of",
        "can't be established",
        "p4 trust",
    ];

    /// <summary>
    /// One stdout line of a tagged command. Null for blank lines and empty objects. A line that is not a JSON
    /// object (some commands, e.g. <c>tickets</c>, ignore <c>-Mj</c>) becomes an Info message.
    /// </summary>
    public static P4Output? ParseTaggedLine(string line)
    {
        var trimmed = line.TrimEnd('\r');
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (trimmed[0] != '{')
        {
            return new P4MessageOutput(new P4Message(P4Severity.Info, trimmed, null));
        }

        Dictionary<string, string> fields;
        try
        {
            fields = ParseObject(trimmed);
        }
        catch (JsonException)
        {
            return new P4MessageOutput(new P4Message(P4Severity.Info, trimmed, null));
        }

        if (fields.Count == 0)
        {
            return null;
        }

        return IsMessage(fields)
            ? new P4MessageOutput(ToMessage(fields))
            : new P4RecordOutput(new P4Record(fields));
    }

    /// <summary>
    /// stderr text as Failed messages. A line starting with a tab continues the previous message, so
    /// "Perforce client error:" plus its indented details become one message.
    /// </summary>
    public static IReadOnlyList<P4Message> ParseStderr(string text)
    {
        var messages = new List<P4Message>();
        var current = new StringBuilder();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] == '\t' && current.Length > 0)
            {
                current.Append('\n').Append(line.TrimStart('\t'));
                continue;
            }

            Flush();
            current.Append(line);
        }

        Flush();
        return messages;

        void Flush()
        {
            if (current.Length > 0)
            {
                messages.Add(new P4Message(P4Severity.Failed, current.ToString(), null));
                current.Clear();
            }
        }
    }

    /// <summary>The error kind that must abort the command, or null for an ordinary message.</summary>
    public static P4ErrorKind? Classify(P4Message message)
    {
        if (message.Severity < P4Severity.Failed)
        {
            return null;
        }

        if (ContainsAny(message.Text, LoginRequiredPatterns))
        {
            return P4ErrorKind.LoginRequired;
        }

        if (ContainsAny(message.Text, TrustRequiredPatterns))
        {
            return P4ErrorKind.TrustRequired;
        }

        return ContainsAny(message.Text, ConnectFailedPatterns) ? P4ErrorKind.ConnectFailed : null;
    }

    private static Dictionary<string, string> ParseObject(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Not a JSON object.");
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            // Values are normally strings; message severity/generic/code are numbers.
            fields[property.Name] = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? ""
                : property.Value.GetRawText();
        }

        return fields;
    }

    private static bool IsMessage(Dictionary<string, string> fields)
    {
        if (!fields.ContainsKey("data"))
        {
            return false;
        }

        foreach (var key in fields.Keys)
        {
            if (key is not ("data" or "severity" or "severityformat" or "generic" or "level")
                && !IsIndexedMessageKey(key, "code")
                && !IsIndexedMessageKey(key, "fmt"))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsIndexedMessageKey(string key, string prefix) =>
        key.Length > prefix.Length
        && key.StartsWith(prefix, StringComparison.Ordinal)
        && !key.AsSpan(prefix.Length).ContainsAnyExceptInRange('0', '9');

    private static P4Message ToMessage(Dictionary<string, string> fields)
    {
        var severity = int.TryParse(fields.GetValueOrDefault("severity"), out var value) && Enum.IsDefined((P4Severity)value)
            ? (P4Severity)value
            : P4Severity.Info;
        int? generic = int.TryParse(fields.GetValueOrDefault("generic"), out var g) ? g : null;
        return new P4Message(severity, fields["data"].TrimEnd('\n'), generic);
    }

    private static bool ContainsAny(string text, string[] patterns)
    {
        foreach (var pattern in patterns)
        {
            if (text.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
