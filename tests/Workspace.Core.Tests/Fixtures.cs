using Workspace.Core.Backend;

namespace Workspace.Core.Tests;

/// <summary>Reads the p4 output captured by tools/Workspace.CaptureFixtures (tests/Fixtures).</summary>
internal static class Fixtures
{
    private static readonly string Directory = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    /// <summary>Stdout of a tagged capture, parsed the way P4Runner parses it.</summary>
    public static IReadOnlyList<P4Output> Parse(string name) =>
        [.. File.ReadAllLines(Path.Combine(Directory, name + ".jsonl")).Select(P4OutputParser.ParseTaggedLine).OfType<P4Output>()];

    public static IReadOnlyList<P4Record> Records(string name) => [.. Parse(name).OfType<P4RecordOutput>().Select(o => o.Record)];

    public static IReadOnlyList<P4Message> Messages(string name) => [.. Parse(name).OfType<P4MessageOutput>().Select(o => o.Message)];

    /// <summary>Stdout of an untagged capture.</summary>
    public static string Text(string name) => File.ReadAllText(Path.Combine(Directory, name + ".txt"));

    /// <summary>The stderr block of a capture's meta file.</summary>
    public static string Stderr(string name)
    {
        var meta = File.ReadAllText(Path.Combine(Directory, name + ".meta.txt"));
        var start = meta.IndexOf("stderr:\n", StringComparison.Ordinal) + "stderr:\n".Length;
        var end = meta.IndexOf("printed file bytes", start, StringComparison.Ordinal);
        return end < 0 ? meta[start..] : meta[start..end];
    }
}
