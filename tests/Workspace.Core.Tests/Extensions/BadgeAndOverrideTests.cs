using Workspace.Core.Extensions;
using Workspace.Core.Services;

namespace Workspace.Core.Tests.Extensions;

public sealed class BadgeAndOverrideTests
{
    private static readonly ExtensionManifest Manifest = new()
    {
        Id = "example.badges",
        Name = "Example",
        When = new ExtensionWhen { Port = "ssl:perforce*", User = "*" },
        Tools = [new ExtensionTool { Id = "ex.submit", Label = "Submit", Exe = "echo", Contexts = [ToolMenuContext.Changelist] }],
        Overrides = new Dictionary<string, string> { ["changelist.submit"] = "ex.submit" },
        Badges =
        [
            new BadgeRule
            {
                Pattern = @"(?i)\[jira:([A-Z]+-[0-9]+)\]",
                Name = "$1",
                Color = "#95b1cc",
                Url = "https://jira.example.com/browse/$1",
            },
        ],
    };

    [Fact]
    public void BadgeMatcher_MatchingDescription_SubstitutesGroups()
    {
        var badges = BadgeMatcher.Compute(
            [Manifest], "ssl:perforce:1666", "bob", "Fix [jira:ABC-123] login");

        var badge = Assert.Single(badges);
        Assert.Equal("ABC-123", badge.Text);
        Assert.Equal("https://jira.example.com/browse/ABC-123", badge.Url);
        Assert.Equal("#95b1cc", badge.Color);
    }

    [Fact]
    public void BadgeMatcher_WhenDoesNotMatch_ReturnsNothing()
    {
        Assert.Empty(BadgeMatcher.Compute([Manifest], "localhost:1666", "bob", "[jira:ABC-123]"));
    }

    [Fact]
    public void BadgeMatcher_InvalidPattern_IsSkipped()
    {
        var invalid = Manifest with { Badges = [new BadgeRule { Pattern = "(", Name = "x" }] };

        Assert.Empty(BadgeMatcher.Compute([invalid], "ssl:perforce:1666", "bob", "anything"));
    }

    [Fact]
    public void BadgeMatcher_MoreThanSix_IsClamped()
    {
        var rules = Enumerable.Range(0, 9).Select(index => new BadgeRule { Pattern = "x", Name = $"$0{index}" }).ToList();
        var manifest = Manifest with { Badges = rules };

        Assert.Equal(BadgeMatcher.MaxBadges, BadgeMatcher.Compute([manifest], "ssl:perforce:1666", "bob", "x").Count);
    }

    [Fact]
    public void ActionOverride_MatchingSelection_ReturnsTheTool()
    {
        var registry = new ActionOverrideRegistry();
        registry.Update([Manifest]);
        var selection = new ToolSelection("ssl:perforce:1666", "bob");

        var action = registry.TryGetOverride("changelist.submit", selection);

        Assert.NotNull(action);
        Assert.Equal("ex.submit", action.Tool.Id);
    }

    [Fact]
    public void ActionOverride_NonMatchingSelection_ReturnsNull()
    {
        var registry = new ActionOverrideRegistry();
        registry.Update([Manifest]);

        Assert.Null(registry.TryGetOverride("changelist.submit", new ToolSelection("localhost:1666", "bob")));
        Assert.Null(registry.TryGetOverride("changelist.revert", new ToolSelection("ssl:perforce:1666", "bob")));
    }
}
