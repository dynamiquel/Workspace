using System.Xml;
using Workspace.Core.Extensions;

namespace Workspace.Core.Tests.Extensions;

public sealed class P4VCustomToolsImporterTests
{
    private static readonly string SampleFile = Path.Combine(AppContext.BaseDirectory, "Fixtures", "p4v_customtools.xml");

    [Fact]
    public void Import_Sample_MapsEveryTool()
    {
        var extension = P4VCustomToolsImporter.Import(File.ReadAllText(SampleFile));

        Assert.Equal((P4VCustomToolsImporter.ExtensionId, P4VCustomToolsImporter.ExtensionName), (extension.Id, extension.Name));
        Assert.Equal(["Open in Editor", "Describe changelist", "Run script", "Job report", "Ask"],
                     extension.Tools.Select(t => t.Label));
        Assert.Equal([[], [], ["Build"], ["Build"], ["Build"]], extension.Tools.Select(t => t.MenuPath));
        Assert.Equal(["p4v.1", "p4v.2", "p4v.3", "p4v.4", "p4v.5"], extension.Tools.Select(t => t.Id));

        var editor = extension.Tools[0];
        Assert.Equal(("code", "{localPaths}"), (editor.Exe, editor.Args));
        Assert.Equal([ToolMenuContext.Global, ToolMenuContext.File], editor.Contexts);
        Assert.False(editor.SingleSelection);
        Assert.False(editor.ShowOutput);
        Assert.Empty(editor.RefreshOnExit);
        Assert.Null(editor.DisabledReason);

        var describe = extension.Tools[1];
        Assert.Equal("-p {port} -u {user} -c {client} describe -s {cl}", describe.Args);
        Assert.Equal([ToolMenuContext.Global, ToolMenuContext.Changelist], describe.Contexts);
        Assert.True(describe.ShowOutput);
        Assert.Equal([ToolRefresh.Pending, ToolRefresh.Submitted, ToolRefresh.Have, ToolRefresh.Files], describe.RefreshOnExit);

        var script = extension.Tools[2];
        Assert.Equal(@"C:\Tools\build {{fast}}.cmd", script.Exe);
        Assert.Equal("\"{depotPath}\" 100% $HOME $x", script.Args);
        Assert.Equal("{localDir}", script.WorkingDirectory);
        Assert.Equal([ToolMenuContext.Global, ToolMenuContext.File, ToolMenuContext.Folder], script.Contexts);
        Assert.True(script.SingleSelection);

        Assert.Equal("P4V tool uses %j (selected jobs), which Workspace does not support.", extension.Tools[3].DisabledReason);
        Assert.Equal([ToolMenuContext.Global], extension.Tools[3].Contexts);
        Assert.Equal("P4V tool uses $D (arguments from a prompt), which Workspace does not support.", extension.Tools[4].DisabledReason);
    }

    [Fact]
    public void ImportedTool_ExpandsWithASelection()
    {
        var script = P4VCustomToolsImporter.Import(File.ReadAllText(SampleFile)).Tools[2];
        var local = Path.Combine(Path.GetTempPath(), "ws", "a b.txt");
        var selection = new ToolSelection("ssl:p:1666", "bob") { DepotPaths = ["//demo/Dev/a b.txt"], LocalPaths = [local] };

        var expansion = ToolArgumentExpander.Expand(script, selection);

        Assert.True(expansion.IsEnabled, expansion.DisabledReason);
        Assert.Equal(@"C:\Tools\build {fast}.cmd", expansion.Executable);
        Assert.Equal(["//demo/Dev/a b.txt", "100%", "$HOME", "$x"], expansion.Arguments);
        Assert.Equal(Path.GetDirectoryName(local), expansion.WorkingDirectory);
    }

    [Theory]
    [InlineData("%C", "{cl}")]
    [InlineData("%S", "{cl}")]
    [InlineData("%D", "{depotPaths}")]
    [InlineData("%t", "{stream}")]
    [InlineData("$r/x {y}", "{root}/x {{y}}")]
    [InlineData("50$%", "50%")]
    [InlineData("100%", "100%")]
    public void Convert_MapsPlaceholders(string p4v, string template)
    {
        var converted = P4VCustomToolsImporter.Convert(p4v);

        Assert.Equal(template, converted.Template);
        Assert.Null(converted.Unsupported);
    }

    [Theory]
    [InlineData("%a")]
    [InlineData("%i")]
    [InlineData("%o")]
    [InlineData("%u")]
    [InlineData("%v")]
    public void Convert_UnsupportedSelection_IsReported(string p4v) =>
        Assert.StartsWith("uses " + p4v, P4VCustomToolsImporter.Convert(p4v).Unsupported, StringComparison.Ordinal);

    [Fact]
    public void Import_WrongRoot_Throws()
    {
        Assert.Throws<InvalidDataException>(() => P4VCustomToolsImporter.Import("<Other />"));
        Assert.Throws<XmlException>(() => P4VCustomToolsImporter.Import("<CustomToolDefList>"));
    }

    [Fact]
    public void Import_NoTools_GivesAnEmptyExtension() =>
        Assert.Empty(P4VCustomToolsImporter.Import("<CustomToolDefList varName=\"customtooldeflist\" />").Tools);
}
