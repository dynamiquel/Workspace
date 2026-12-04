using Workspace.Core.Backend;
using Workspace.Core.Commands;

namespace Workspace.Core.Tests.Commands;

public sealed class ChangeSpecTests
{
    private static readonly string Raw = Fixtures.Text("change_o_untagged");

    [Fact]
    public void ChangeSpec_RoundTrip_Lossless()
    {
        Assert.Equal(Raw, ChangeSpec.Parse(Raw).ToText());

        var crlf = Raw.ReplaceLineEndings("\r\n");
        Assert.Equal(crlf, ChangeSpec.Parse(crlf).ToText());
    }

    [Fact]
    public void Description_StripsTabs()
    {
        Assert.Equal("Pending work\n\nSecond line of the description", ChangeSpec.Parse(Raw).Description);
    }

    [Fact]
    public void ChangeSpec_WithDescription_TabsEveryLine()
    {
        var edited = ChangeSpec.Parse(Raw).WithDescription("New subject\r\n\r\nBody line\n").ToText();

        Assert.Contains("\nDescription:\n\tNew subject\n\t\n\tBody line\n\nFiles:\n", edited);
        Assert.DoesNotContain("Pending work", edited);
    }

    [Fact]
    public void WithDescription_KeepsEverythingElse()
    {
        var spec = ChangeSpec.Parse(Raw);

        var edited = spec.WithDescription("Other").ToText();

        var descriptionAt = Raw.IndexOf("Description:\n", StringComparison.Ordinal);
        var filesAt = Raw.IndexOf("\nFiles:\n", StringComparison.Ordinal);
        Assert.StartsWith(Raw[..descriptionAt], edited);
        Assert.EndsWith(Raw[filesAt..], edited);
        Assert.Equal(Raw, spec.WithDescription(spec.Description).WithDescription("Pending work\n\nSecond line of the description").ToText());
    }

    [Fact]
    public void WithDescription_KeepsCrlf()
    {
        var crlf = Raw.ReplaceLineEndings("\r\n");

        var edited = ChangeSpec.Parse(crlf).WithDescription("a\nb").ToText();

        Assert.Contains("Description:\r\n\ta\r\n\tb\r\n\r\nFiles:", edited);
        Assert.DoesNotContain("\r\r", edited);
    }

    [Fact]
    public void NewSpec_HasNoFilesField()
    {
        var spec = ChangeSpec.NewSpec("tester-dev", "tester", "Fix it\n\nWhy");

        Assert.Equal("Change:\tnew\nClient:\ttester-dev\nUser:\ttester\nStatus:\tnew\nDescription:\n\tFix it\n\t\n\tWhy\n", spec.ToText());
        Assert.DoesNotContain("Files:", spec.ToText());
        Assert.Equal("Fix it\n\nWhy", spec.Description);
    }

    [Fact]
    public void Parse_NoDescription_Throws()
    {
        Assert.Equal(P4ErrorKind.ParseError, Assert.Throws<P4Exception>(() => ChangeSpec.Parse("Change:\tnew\n")).Kind);
    }
}
