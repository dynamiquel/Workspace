using System.Text.Json;

namespace Workspace.TestServer;

/// <summary>Raw output of one p4 CLI call made by the test harness.</summary>
public sealed class P4CliResult(string commandLine, int exitCode, string stdout, string stderr)
{
    private IReadOnlyList<IReadOnlyDictionary<string, string>>? _records;

    public string CommandLine => commandLine;

    public int ExitCode => exitCode;

    public string Stdout => stdout;

    public string Stderr => stderr;

    /// <summary>Stdout lines of a <c>-ztag -Mj</c> call as field maps. Messages appear too (severity/data keys).</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> Records => _records ??= ParseRecords(stdout);

    public override string ToString() => $"{CommandLine} -> exit {ExitCode}\n{Stdout}{Stderr}";

    private static List<IReadOnlyDictionary<string, string>> ParseRecords(string text)
    {
        var records = new List<IReadOnlyDictionary<string, string>>();
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith('{'))
            {
                continue;
            }

            using var document = JsonDocument.Parse(trimmed);
            var record = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                record[property.Name] = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? ""
                    : property.Value.GetRawText();
            }

            records.Add(record);
        }

        return records;
    }
}
