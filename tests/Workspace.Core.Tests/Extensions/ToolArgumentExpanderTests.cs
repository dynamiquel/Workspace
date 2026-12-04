using Workspace.Core.Extensions;

namespace Workspace.Core.Tests.Extensions;

public sealed class ToolArgumentExpanderTests
{
    private static readonly ToolSelection Connected = new("ssl:perforce:1666", "bob")
    {
        Client = "bob dev",
        Stream = "//demo/Dev",
        Root = "/ws/bob",
    };

    [Fact]
    public void Expand_ValueWithSpaces_StaysOneArgument()
    {
        var expansion = Expand("-p {port} -u {user} -c {client} --stream={stream} --root {root}");

        Assert.Equal(["-p", "ssl:perforce:1666", "-u", "bob", "-c", "bob dev", "--stream=//demo/Dev", "--root", "/ws/bob"],
                     expansion.Arguments);
        Assert.Equal("tool -p ssl:perforce:1666 -u bob -c \"bob dev\" --stream=//demo/Dev --root /ws/bob", expansion.CommandLine);
    }

    [Fact]
    public void Expand_PathListToken_BecomesOneArgumentPerPath()
    {
        var selection = Connected with { DepotPaths = ["//demo/Dev/a.txt", "//demo/Dev/b c.txt"] };

        var alone = Expand("files {depotPaths} end", selection);
        var joined = Expand("--files={depotPaths}", selection);

        Assert.Equal(["files", "//demo/Dev/a.txt", "//demo/Dev/b c.txt", "end"], alone.Arguments);
        Assert.Equal(["--files=//demo/Dev/a.txt \"//demo/Dev/b c.txt\""], joined.Arguments);
    }

    [Theory]
    [InlineData(0, "default")]
    [InlineData(42, "42")]
    public void Expand_Changelist(int change, string expected) =>
        Assert.Equal(["-c", expected], Expand("-c {cl}", Connected with { Changelist = change }).Arguments);

    [Theory]
    [InlineData("{cl}", "Needs a changelist; run it from a changelist's menu.")]
    [InlineData("{depotPath}", "Needs selected files; run it from a file's menu.")]
    [InlineData("{localPaths}", "Needs selected files in the workspace.")]
    public void Expand_MissingValue_DisablesWithReason(string args, string reason) =>
        Assert.Equal(reason, Expand(args).DisabledReason);

    [Fact]
    public void Expand_NoWorkspace_DisablesClientAndStreamTools()
    {
        var bare = new ToolSelection("p", "u");

        Assert.Equal("Needs a workspace.", Expand("{client}", bare).DisabledReason);
        Assert.Equal("Needs a stream workspace.", Expand("{stream}", bare).DisabledReason);
        Assert.True(Expand("{port} {user}", bare).IsEnabled);
    }

    [Theory]
    [InlineData("{nope}", "Unknown placeholder {nope}.")]
    [InlineData("a } b", "Unmatched '}'")]
    [InlineData("a { b", "Unclosed '{'")]
    public void Expand_BadTemplate_Disables(string args, string reasonStart) =>
        Assert.StartsWith(reasonStart, Expand(args).DisabledReason, StringComparison.Ordinal);

    [Fact]
    public void Expand_DoubledBraces_AreLiteral() =>
        Assert.Equal(["{x}", "{{port}}"], Expand("{{x}} {{{{port}}}}").Arguments);

    [Fact]
    public void Expand_SingleSelectionWithTwoFiles_Disables()
    {
        var tool = new ExtensionTool { Id = "t", Label = "T", Exe = "tool", Args = "{localPath}", SingleSelection = true };
        var two = Connected with { LocalPaths = ["/ws/a", "/ws/b"] };

        Assert.Equal("This tool runs on one file at a time; select a single file.", ToolArgumentExpander.Expand(tool, two).DisabledReason);
        Assert.Equal(["/ws/a"], ToolArgumentExpander.Expand(tool, two with { LocalPaths = ["/ws/a"] }).Arguments);
    }

    [Fact]
    public void Expand_ExecutableWithSpacesAndPlaceholder()
    {
        var tool = new ExtensionTool { Id = "t", Label = "T", Exe = "{root}/My Tools/run.exe", Args = "" };

        var expansion = ToolArgumentExpander.Expand(tool, Connected);

        Assert.Equal("/ws/bob/My Tools/run.exe", expansion.Executable);
        Assert.Empty(expansion.Arguments);
    }

    [Fact]
    public void Expand_PathListInExecutable_Disables()
    {
        var tool = new ExtensionTool { Id = "t", Label = "T", Exe = "{depotPaths}" };

        Assert.Equal("A path list cannot be part of the executable.",
                     ToolArgumentExpander.Expand(tool, Connected with { DepotPaths = ["//a"] }).DisabledReason);
    }

    [Fact]
    public void Expand_ToolDisabledByImport_KeepsItsReason()
    {
        var tool = new ExtensionTool { Id = "t", Label = "T", Exe = "x", DisabledReason = "Nope." };

        Assert.Equal("Nope.", ToolArgumentExpander.Expand(tool, Connected).DisabledReason);
    }

    private static ToolExpansion Expand(string args, ToolSelection? selection = null) =>
        ToolArgumentExpander.Expand(new ExtensionTool { Id = "t", Label = "T", Exe = "tool", Args = args }, selection ?? Connected);
}
