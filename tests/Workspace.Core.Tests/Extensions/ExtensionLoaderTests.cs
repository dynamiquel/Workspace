using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Extensions;

namespace Workspace.Core.Tests.Extensions;

public sealed class ExtensionLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "ext-" + Guid.NewGuid().ToString("N")[..12]);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Parse_FullManifest()
    {
        var manifest = ExtensionLoader.Parse("""
            // Comments and trailing commas are fine in hand-written manifests.
            {
              "id": "example.tool",
              "name": "Example",
              "when": { "port": "ssl:perforce*", "user": "*" },
              "tools": [
                { "id": "ex.submit", "label": "Submit with Example", "exe": "C:/Tools/Ex/ex.exe",
                  "args": "-c {cl}", "contexts": ["changelist", "Changelist"], "refreshOnExit": ["pending", "submitted"],
                  "showOutput": true, "workingDirectory": "{root}", "singleSelection": true },
              ],
            }
            """, "/ext/example");

        Assert.Equal(("example.tool", "Example", "/ext/example"), (manifest.Id, manifest.Name, manifest.Directory));
        Assert.Equal(("ssl:perforce*", "*"), (manifest.When!.Port, manifest.When.User));
        var tool = Assert.Single(manifest.Tools);
        Assert.Equal([ToolMenuContext.Changelist], tool.Contexts);
        Assert.Equal([ToolRefresh.Pending, ToolRefresh.Submitted], tool.RefreshOnExit);
        Assert.True(tool.ShowOutput);
        Assert.True(tool.SingleSelection);
        Assert.Equal("{root}", tool.WorkingDirectory);
    }

    [Fact]
    public void Parse_Minimal_AppliesDefaults()
    {
        var manifest = ExtensionLoader.Parse("""{ "id": "x", "tools": [ { "id": "a", "label": "A", "exe": "a" } ] }""", null);

        Assert.Equal("x", manifest.Name);
        Assert.Null(manifest.When);
        var tool = Assert.Single(manifest.Tools);
        Assert.Equal([ToolMenuContext.Global], tool.Contexts);
        Assert.Equal("", tool.Args);
        Assert.Empty(tool.RefreshOnExit);
    }

    [Theory]
    [InlineData("{ not json", "Not a valid extension manifest")]
    [InlineData("""{ "name": "x" }""", "The manifest has no \"id\".")]
    [InlineData("""{ "id": "x", "tools": [ { "label": "A", "exe": "a" } ] }""", "Tool 1 has no \"id\".")]
    [InlineData("""{ "id": "x", "tools": [ { "id": "a", "label": "A" } ] }""", "Tool 'a' needs a \"label\" and an \"exe\".")]
    [InlineData("""{ "id": "x", "tools": [ { "id": "a", "label": "A", "exe": "a" }, { "id": "A", "label": "B", "exe": "b" } ] }""",
                "Two tools use the id 'A'.")]
    [InlineData("""{ "id": "x", "tools": [ { "id": "a", "label": "A", "exe": "a", "contexts": ["nowhere"] } ] }""",
                "Not a valid extension manifest")]
    public void Parse_Invalid_ThrowsWithReason(string json, string messageStart)
    {
        var error = Assert.Throws<InvalidDataException>(() => ExtensionLoader.Parse(json, null));

        Assert.StartsWith(messageStart, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_SkipsBadManifestsAndAppendsP4VToolsLast()
    {
        Write("zeta", """{ "id": "zeta", "name": "Zeta", "tools": [ { "id": "z", "label": "Z", "exe": "z" } ] }""");
        Write("alpha", """{ "id": "alpha", "name": "Alpha", "tools": [ { "id": "a", "label": "A", "exe": "a" } ] }""");
        Write("broken", "{");
        Write("copy-of-alpha", """{ "id": "ALPHA", "tools": [] }""");
        Directory.CreateDirectory(Path.Combine(_root, "no-manifest"));
        var p4v = Path.Combine(_root, "customtools.xml");
        File.WriteAllText(p4v, """
            <CustomToolDefList><CustomToolDef><Definition><Name>T</Name><Command>t</Command></Definition></CustomToolDef></CustomToolDefList>
            """);

        var result = Loader().Load(_root, p4v);

        Assert.Equal(["Alpha", "Zeta", P4VCustomToolsImporter.ExtensionName], result.Extensions.Select(e => e.Name));
        Assert.Equal(Path.Combine(_root, "alpha"), result.Extensions[0].Directory);
        Assert.Equal(2, result.Problems.Count);
        Assert.Contains(result.Problems, p => p.Contains("broken", StringComparison.Ordinal));
        Assert.Contains(result.Problems, p => p.Contains("already uses the id 'ALPHA'", StringComparison.Ordinal));
    }

    [Fact]
    public void Load_MissingFolderAndBadP4VFile()
    {
        var p4v = Path.Combine(_root, "customtools.xml");
        Directory.CreateDirectory(_root);
        File.WriteAllText(p4v, "<Nope/>");

        var result = Loader().Load(Path.Combine(_root, "missing"), p4v);

        Assert.Empty(result.Extensions);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void Load_UsesTheP4VFileHook()
    {
        var called = false;
        var loader = new ExtensionLoader(AppPaths.Create(_root), NullLogger<ExtensionLoader>.Instance)
        {
            FindP4VToolsFile = () =>
            {
                called = true;
                return null;
            },
        };

        Assert.Empty(loader.Load().Extensions);
        Assert.True(called);
    }

    [Theory]
    [InlineData(null, "anything", true)]
    [InlineData("", "anything", true)]
    [InlineData("*", "", true)]
    [InlineData("ssl:perforce*", "SSL:Perforce-edge:1666", true)]
    [InlineData("ssl:perforce*", "perforce:1666", false)]
    [InlineData("*:1666", "ssl:perforce:1666", true)]
    [InlineData("*:1666", "ssl:perforce:16666", false)]
    [InlineData("a*b*c", "aXXbYYc", true)]
    [InlineData("a*b*c", "aXXbYY", false)]
    [InlineData("bob", "bobby", false)]
    public void When_WildcardMatch(string? pattern, string value, bool expected) =>
        Assert.Equal(expected, ExtensionWhen.IsMatch(pattern, value));

    [Fact]
    public void When_PortAndUserMustBothMatch()
    {
        var manifest = new ExtensionManifest { Id = "x", When = new ExtensionWhen { Port = "ssl:*", User = "bob" } };

        Assert.True(manifest.AppliesTo("ssl:p:1666", "Bob"));
        Assert.False(manifest.AppliesTo("ssl:p:1666", "alice"));
        Assert.False(manifest.AppliesTo("p:1666", "bob"));
        Assert.True(new ExtensionManifest { Id = "y" }.AppliesTo("p", "u"));
    }

    private ExtensionLoader Loader() => new(AppPaths.Create(_root), NullLogger<ExtensionLoader>.Instance);

    private void Write(string folder, string json)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, folder));
        File.WriteAllText(Path.Combine(directory.FullName, ExtensionLoader.ManifestFileName), json);
    }
}
