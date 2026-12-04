using System.Globalization;

namespace Workspace.Core.Backend;

/// <summary>One tagged (<c>-ztag -Mj</c>) output object. All values are strings, as p4 sends them.</summary>
public sealed class P4Record(IReadOnlyDictionary<string, string> fields)
{
    private Dictionary<int, Dictionary<string, string>>? _indexed;

    public IReadOnlyDictionary<string, string> Fields { get; } = fields;

    public string? Get(string key) => Fields.GetValueOrDefault(key);

    /// <summary>Throws <see cref="P4Exception"/> with <see cref="P4ErrorKind.ParseError"/> when the field is missing.</summary>
    public string Require(string key) =>
        Fields.TryGetValue(key, out var value)
            ? value
            : throw new P4Exception(P4ErrorKind.ParseError, $"p4 output is missing field '{key}'. Fields: {string.Join(", ", Fields.Keys)}");

    public int? GetInt(string key) =>
        int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    public long? GetLong(string key) =>
        long.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>Epoch seconds as UTC.</summary>
    public DateTimeOffset? GetTime(string key) => GetLong(key) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

    public bool Has(string key) => Fields.ContainsKey(key);

    /// <summary>
    /// Indexed groups such as describe's <c>depotFile0, action0, depotFile1...</c>: one dictionary per index
    /// 0..N, keys without the suffix, for as long as <c>probeKey{i}</c> exists. Keys with commas
    /// (filelog's <c>how0,0</c> integration records) are ignored.
    /// </summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> GetIndexed(string probeKey)
    {
        _indexed ??= BuildIndex(Fields);

        var groups = new List<IReadOnlyDictionary<string, string>>();
        for (var i = 0; _indexed.TryGetValue(i, out var group) && group.ContainsKey(probeKey); i++)
        {
            groups.Add(group);
        }

        return groups;
    }

    private static Dictionary<int, Dictionary<string, string>> BuildIndex(IReadOnlyDictionary<string, string> fields)
    {
        var index = new Dictionary<int, Dictionary<string, string>>();
        foreach (var (key, value) in fields)
        {
            if (key.Contains(',', StringComparison.Ordinal))
            {
                continue;
            }

            var digitsStart = key.Length;
            while (digitsStart > 0 && char.IsAsciiDigit(key[digitsStart - 1]))
            {
                digitsStart--;
            }

            if (digitsStart == key.Length || digitsStart == 0
                || !int.TryParse(key.AsSpan(digitsStart), NumberStyles.None, CultureInfo.InvariantCulture, out var i))
            {
                continue;
            }

            if (!index.TryGetValue(i, out var group))
            {
                group = new Dictionary<string, string>(StringComparer.Ordinal);
                index[i] = group;
            }

            group[key[..digitsStart]] = value;
        }

        return index;
    }
}
