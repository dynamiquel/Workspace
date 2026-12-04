using Workspace.Core.Backend;

namespace Workspace.Core.Tests.Backend;

public sealed class P4PathTests
{
    [Theory]
    [InlineData("Docs/odd@name#1.txt", "Docs/odd%40name%231.txt")]
    [InlineData("100%.txt", "100%25.txt")]
    [InlineData("a*b.txt", "a%2Ab.txt")]
    [InlineData("%40literal.txt", "%2540literal.txt")]
    [InlineData("plain/path.cpp", "plain/path.cpp")]
    public void EscapeForArg_EscapesWildcards_AndRoundTrips(string path, string escaped)
    {
        Assert.Equal(escaped, P4Path.EscapeForArg(path));
        Assert.Equal(path, P4Path.Unescape(escaped));
    }

    [Fact]
    public void Unescape_MatchesServerEscaping()
    {
        var record = Assert.Single(Fixtures.Records("fstat_odd_name"));

        Assert.Equal("odd@name#1.txt", P4Path.FileName(P4Path.Unescape(record.Require("depotFile"))));
    }

    [Theory]
    [InlineData("//demo/Dev/Source/A.cpp", "A.cpp", "//demo/Dev/Source")]
    [InlineData("//demo/Dev", "Dev", "//demo")]
    [InlineData("//demo", "demo", "")]
    [InlineData("//tester-dev/Source/", "", "//tester-dev")]
    public void FileName_And_Parent(string path, string fileName, string parent)
    {
        Assert.Equal(fileName, P4Path.FileName(path));
        Assert.Equal(parent, P4Path.Parent(path));
    }

    [Theory]
    [InlineData("//demo/Dev", "Source", "//demo/Dev/Source")]
    [InlineData("//demo/Dev/", "/Source", "//demo/Dev/Source")]
    public void Combine_UsesSingleSlash(string dir, string child, string expected)
    {
        Assert.Equal(expected, P4Path.Combine(dir, child));
    }
}
