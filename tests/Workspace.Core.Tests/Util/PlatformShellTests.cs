using Workspace.Core.Util;

namespace Workspace.Core.Tests.Util;

public sealed class PlatformShellTests
{
    [Theory]
    [InlineData("code -g \"{file}:{line}\"", new[] { "code", "-g", "{file}:{line}" })]
    [InlineData("  notepad++   -n{line}  {file} ", new[] { "notepad++", "-n{line}", "{file}" })]
    [InlineData("\"C:\\Program Files\\Sublime Text\\subl.exe\" \"{file}:{line}\"", new[] { @"C:\Program Files\Sublime Text\subl.exe", "{file}:{line}" })]
    [InlineData("vim +{line} \"\"", new[] { "vim", "+{line}", "" })]
    [InlineData("a\"b c\"d e", new[] { "ab cd", "e" })]
    [InlineData("", new string[0])]
    public void SplitCommandLine_RespectsQuotes(string commandLine, string[] expected)
    {
        Assert.Equal(expected, PlatformShell.SplitCommandLine(commandLine));
    }

    [Fact]
    public void ExpandEditorCommand_PathWithSpaces_StaysOneArgument()
    {
        var command = PlatformShell.ExpandEditorCommand("code -g \"{file}:{line}\"", @"D:\My Work\a b.cpp", 42);

        Assert.Equal(["code", "-g", @"D:\My Work\a b.cpp:42"], command);
    }

    [Fact]
    public void ExpandDiffCommand_PathsWithSpaces_StayOneArgumentEach()
    {
        var command = PlatformShell.ExpandDiffCommand("bc4 {left} {right} /title1=Have", "/tmp/a b/A.cpp", @"D:\My Work\A.cpp");

        Assert.Equal(["bc4", "/tmp/a b/A.cpp", @"D:\My Work\A.cpp", "/title1=Have"], command);
    }

    [Fact]
    public void ExpandEditorCommand_NoLine_DefaultsToOne()
    {
        var command = PlatformShell.ExpandEditorCommand("subl {file}:{line}", "/home/bob/a.txt", null);

        Assert.Equal(["subl", "/home/bob/a.txt:1"], command);
    }

    [Fact]
    public void ExpandEditorCommand_QuotesInFileName_AreNotReparsed()
    {
        var command = PlatformShell.ExpandEditorCommand("edit {file}", "/tmp/say \"hi\" now.txt", 3);

        Assert.Equal(["edit", "/tmp/say \"hi\" now.txt"], command);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ExpandEditorCommand_EmptyTemplate_Throws(string template)
    {
        Assert.Throws<ArgumentException>(() => PlatformShell.ExpandEditorCommand(template, "a.txt", 1));
    }

    [Fact]
    public void BuildCmdArguments_QuotesEveryArgument()
    {
        var arguments = PlatformShell.BuildCmdArguments(@"C:\Tools\code.cmd", ["-g", @"D:\a&b\c.cpp:3"]);

        Assert.Equal("/d /s /c \"\"C:\\Tools\\code.cmd\" \"-g\" \"D:\\a&b\\c.cpp:3\"\"", arguments);
    }

    [Fact]
    public void BuildCmdArguments_DoubleQuoteInArgument_Throws()
    {
        Assert.Throws<ArgumentException>(() => PlatformShell.BuildCmdArguments("code.cmd", ["a\"b"]));
    }

    [Fact]
    public void CreateStartInfo_PassesArgumentsSeparately()
    {
        var startInfo = PlatformShell.CreateStartInfo(["/usr/bin/editor", "--line", "a b.txt"]);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal("/usr/bin/editor", startInfo.FileName);
            Assert.Equal(["--line", "a b.txt"], startInfo.ArgumentList);
        }

        Assert.False(startInfo.UseShellExecute);
    }

    [Fact]
    public void CreateRevealStartInfo_UsesThePlatformFileManager()
    {
        var path = Path.Combine(Path.GetTempPath(), "workspace reveal.txt");

        var startInfo = PlatformShell.CreateRevealStartInfo(path);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("explorer.exe", startInfo.FileName);
            Assert.Equal($"/select,\"{path}\"", startInfo.Arguments);
        }
        else if (OperatingSystem.IsMacOS())
        {
            Assert.Equal(["-R", path], startInfo.ArgumentList);
        }
        else
        {
            Assert.Equal("xdg-open", startInfo.FileName);
            Assert.Equal([Path.GetDirectoryName(path)!], startInfo.ArgumentList);
        }
    }
}
