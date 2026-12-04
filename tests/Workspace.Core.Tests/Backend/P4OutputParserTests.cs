using Workspace.Core.Backend;

namespace Workspace.Core.Tests.Backend;

public sealed class P4OutputParserTests
{
    [Fact]
    public void ParseTaggedLine_Info_ReturnsRecordWithStringFields()
    {
        var info = Assert.Single(Fixtures.Records("info"));

        Assert.StartsWith("P4D/", info.Require("serverVersion"));
        Assert.Equal("tester", info.Get("userName"));
        Assert.Equal("sensitive", info.Get("caseHandling"));
    }

    [Fact]
    public void ParseTaggedLine_Warning_ReturnsWarningWithGeneric()
    {
        var message = Assert.Single(Fixtures.Messages("error_no_such_file"));

        Assert.Equal(new P4Message(P4Severity.Warning, "//demo/Dev/nope.txt - no such file(s).", 17), message);
    }

    [Fact]
    public void ParseTaggedLine_Error_ReturnsFailedMessage()
    {
        var message = Assert.Single(Fixtures.Messages("error_not_in_client_view"));

        Assert.Equal(P4Severity.Failed, message.Severity);
        Assert.Equal(2, message.Generic);
        Assert.Contains("must refer to client", message.Text);
    }

    [Fact]
    public void ParseTaggedLine_MultiLineError_KeepsWholeText()
    {
        var message = Assert.Single(Fixtures.Messages("error_bad_command_usage"));

        Assert.Equal(P4Severity.Failed, message.Severity);
        Assert.StartsWith("Usage: changes", message.Text);
        Assert.EndsWith("needs a non-negative integer argument.", message.Text);
    }

    [Fact]
    public void ParseTaggedLine_RecordThenWarning_KeepsOrder()
    {
        var outputs = Fixtures.Parse("error_mixed_record_and_warning");

        Assert.Collection(
            outputs,
            o => Assert.Equal("//demo/Dev/Source/A.cpp", Assert.IsType<P4RecordOutput>(o).Record.Get("depotFile")),
            o => Assert.Equal(P4Severity.Warning, Assert.IsType<P4MessageOutput>(o).Message.Severity));
    }

    [Theory]
    [InlineData("change_d", "Change 9 deleted.")]
    [InlineData("shelve_delete", "Shelved change 9 deleted.")]
    [InlineData("logout", "User other logged out.")]
    public void ParseTaggedLine_LevelMessage_ReturnsInfo(string fixture, string text)
    {
        Assert.Equal(new P4Message(P4Severity.Info, text, null), Assert.Single(Fixtures.Messages(fixture)));
    }

    [Fact]
    public void ParseTaggedLine_DataOnlyObject_ReturnsInfo()
    {
        var message = Assert.Single(Fixtures.Messages("trust_l"));

        Assert.Equal(P4Severity.Info, message.Severity);
    }

    [Fact]
    public void ParseTaggedLine_SubmitFailure_SkipsEmptyObjectAndKeepsRecords()
    {
        var outputs = Fixtures.Parse("submit_unresolved_fails");

        Assert.Equal(2, outputs.Count);
        Assert.Equal(P4Severity.Info, Assert.IsType<P4MessageOutput>(outputs[0]).Message.Severity);
        Assert.Equal(P4Severity.Failed, Assert.IsType<P4MessageOutput>(outputs[1]).Message.Severity);
    }

    [Fact]
    public void ParseTaggedLine_NonJsonLine_ReturnsInfo()
    {
        var messages = Fixtures.Messages("tickets");

        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.Equal(P4Severity.Info, m.Severity));
        Assert.Contains("(tester)", messages[0].Text);
    }

    [Fact]
    public void ParseTaggedLine_SubmitOk_EndsWithSubmittedChange()
    {
        var records = Fixtures.Records("submit_ok");

        Assert.Equal("11", records[^1].Require("submittedChange"));
        Assert.Equal("11", records[0].Require("change"));
    }

    [Fact]
    public void ParseStderr_ConnectFailure_GroupsIndentedLines()
    {
        var message = Assert.Single(P4OutputParser.ParseStderr(Fixtures.Stderr("connect_failed")));

        Assert.Equal(P4Severity.Failed, message.Severity);
        Assert.StartsWith("Perforce client error:\nConnect to server failed; check $P4PORT.\n", message.Text);
    }

    [Fact]
    public void ParseStderr_Empty_ReturnsNothing()
    {
        Assert.Empty(P4OutputParser.ParseStderr(""));
    }

    [Theory]
    [InlineData("login_required")]
    [InlineData("login_s_logged_out")]
    public void Classify_TaggedLoginRequired_ReturnsLoginRequired(string fixture)
    {
        Assert.Equal(P4ErrorKind.LoginRequired, P4OutputParser.Classify(Assert.Single(Fixtures.Messages(fixture))));
    }

    [Fact]
    public void Classify_TaggedTrustRequired_ReturnsTrustRequired()
    {
        Assert.Equal(P4ErrorKind.TrustRequired, P4OutputParser.Classify(Assert.Single(Fixtures.Messages("trust_required"))));
    }

    [Theory]
    [InlineData("connect_failed", P4ErrorKind.ConnectFailed)]
    [InlineData("connect_failed_untagged", P4ErrorKind.ConnectFailed)]
    [InlineData("login_required_untagged", P4ErrorKind.LoginRequired)]
    [InlineData("trust_required_untagged", P4ErrorKind.TrustRequired)]
    public void Classify_Stderr_ReturnsKind(string fixture, P4ErrorKind kind)
    {
        var first = P4OutputParser.ParseStderr(Fixtures.Stderr(fixture))[0];

        Assert.Equal(kind, P4OutputParser.Classify(first));
    }

    [Theory]
    [InlineData("error_no_such_file")]
    [InlineData("error_not_in_client_view")]
    [InlineData("submit_shelved_fails")]
    [InlineData("switch_with_opened_files")]
    public void Classify_OrdinaryMessage_ReturnsNull(string fixture)
    {
        Assert.All(Fixtures.Messages(fixture), m => Assert.Null(P4OutputParser.Classify(m)));
    }

    [Fact]
    public void Classify_WarningMentioningLogin_ReturnsNull()
    {
        Assert.Null(P4OutputParser.Classify(new P4Message(P4Severity.Warning, "Your session has expired", null)));
    }
}
