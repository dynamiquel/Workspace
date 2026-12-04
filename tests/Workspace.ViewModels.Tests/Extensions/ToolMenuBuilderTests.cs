using CommunityToolkit.Mvvm.Input;
using Workspace.Core.Extensions;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Extensions;

public sealed class ToolMenuBuilderTests : IDisposable
{
    private readonly SessionHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task Build_GroupsByExtensionAndFiltersByContextAndWhen()
    {
        Write("b", """
            { "id": "b", "name": "Beta", "tools": [
              { "id": "g", "label": "Global B", "exe": "x" },
              { "id": "cl", "label": "Changelist B", "exe": "x", "args": "{cl}", "contexts": ["changelist"] } ] }
            """);
        Write("a", """{ "id": "a", "name": "Alpha", "tools": [ { "id": "g", "label": "Global A", "exe": "x", "args": "-p {port}" } ] }""");
        Write("other", """{ "id": "o", "when": { "port": "ssl:elsewhere*" }, "tools": [ { "id": "g", "label": "Hidden", "exe": "x" } ] }""");
        var tools = _harness.CreateTools();
        var changes = 0;
        tools.ExtensionsChanged += (_, _) => changes++;
        await tools.LoadAsync();
        await ConnectAsync();
        var selection = tools.CreateSelection()!;

        var global = tools.Build(ToolMenuContext.Global, selection);
        var changelist = tools.Build(ToolMenuContext.Changelist, selection with { Changelist = 42 });

        Assert.Equal(1, changes);
        Assert.Equal(["Alpha", "Global A", MenuItemViewModel.SeparatorHeader, "Beta", "Global B"], global.Select(i => i.Header));
        Assert.False(global[0].IsEnabled);
        Assert.Equal("x -p ssl:perforce:1666", global[1].ToolTip);
        Assert.Equal(["Beta", "Changelist B"], changelist.Select(i => i.Header));
        Assert.True(changelist[1].IsEnabled);
    }

    [Fact]
    public async Task BuildTree_GroupsToolsUnderTheirExtension()
    {
        Write("b", """
            { "id": "b", "name": "Beta", "tools": [
              { "id": "g", "label": "Global B", "exe": "x" },
              { "id": "cl", "label": "Changelist B", "exe": "x", "contexts": ["changelist"] } ] }
            """);
        Write("a", """{ "id": "a", "name": "Alpha", "tools": [ { "id": "g", "label": "Global A", "exe": "x" } ] }""");
        var tools = _harness.CreateTools();
        await tools.LoadAsync();
        await ConnectAsync();

        var grouped = tools.BuildTree(ToolMenuContext.Global, tools.CreateSelection()!);

        Assert.Equal(["Alpha", "Beta"], grouped.Select(i => i.Header));
        Assert.All(grouped, group => Assert.True(group.HasChildren));
        Assert.Equal(["Global A"], grouped[0].Children.Select(i => i.Header));
        Assert.Equal(["Global B"], grouped[1].Children.Select(i => i.Header));
    }

    [Fact]
    public async Task BuildTree_MenuPath_IsNestedUnderTheExtension()
    {
        Write("ue", """
            { "id": "ue", "name": "UE", "tools": [
              { "id": "convert", "label": "Convert to Edit", "exe": "x", "menuPath": ["UE Toolbox"] } ] }
            """);
        var tools = _harness.CreateTools();
        await tools.LoadAsync();
        await ConnectAsync();

        var extension = Assert.Single(tools.BuildTree(ToolMenuContext.Global, tools.CreateSelection()!));
        var folder = Assert.Single(extension.Children);
        var tool = Assert.Single(folder.Children);

        Assert.Equal("UE Toolbox", folder.Header);
        Assert.Equal("Convert to Edit", tool.Header);
    }

    [Fact]
    public async Task Build_ToolThatCannotRun_IsDisabledWithTheReason()
    {
        Write("a", """{ "id": "a", "tools": [ { "id": "s", "label": "Stream tool", "exe": "x", "args": "{stream} {nope}" } ] }""");
        var tools = _harness.CreateTools();
        await tools.LoadAsync();
        await ConnectAsync();

        var item = tools.Build(ToolMenuContext.Global, tools.CreateSelection()!)[1];

        Assert.False(item.IsEnabled);
        Assert.StartsWith("Unknown placeholder {nope}.", item.ToolTip, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Load_BadManifest_IsSkippedWithAToast()
    {
        Write("good", """{ "id": "good", "tools": [] }""");
        Write("bad", """{ "tools": [] }""");
        var tools = _harness.CreateTools();

        await tools.LoadAsync();

        Assert.Equal(["good"], tools.Extensions.Select(e => e.Id));
        var toast = Assert.Single(_harness.Toasts.Items);
        Assert.Equal(ToastKind.Warning, toast.Kind);
        Assert.StartsWith("Skipped an extension:", toast.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateSelection_Disconnected_IsNull() => Assert.Null(_harness.CreateTools().CreateSelection());

    [Fact]
    public async Task Load_RegistersOverridesAndBuildsBadges()
    {
        Write("jira", """
            { "id": "jira", "name": "Jira", "tools": [
                { "id": "submit", "label": "Submit with Jira", "exe": "x", "contexts": ["changelist"] } ],
              "overrides": { "changelist.submit": "submit" },
              "badges": [ { "pattern": "(?i)\\[jira:([A-Z]+-[0-9]+)\\]", "name": "$1",
                            "color": "#95b1cc", "url": "https://jira.example.com/browse/$1" } ] }
            """);
        var tools = _harness.CreateTools();
        await tools.LoadAsync();
        await ConnectAsync();
        var selection = tools.CreateSelection(9)!;

        var action = _harness.Overrides.TryGetOverride("changelist.submit", selection);
        var badge = Assert.Single(tools.CreateBadges("Fix [jira:ABC-123] login"));

        Assert.NotNull(action);
        Assert.Equal("submit", action.Tool.Id);
        Assert.Equal("ABC-123", badge.Text);
        Assert.Equal("https://jira.example.com/browse/ABC-123", badge.Url);
        Assert.True(badge.HasUrl);
    }

    [Fact]
    public async Task CreateSelection_CarriesTheSessionAndTheSelection()
    {
        var tools = _harness.CreateTools();
        await ConnectAsync();

        var selection = tools.CreateSelection(7, ["//stream/dev/a"], ["/ws/bob-dev/a"])!;

        Assert.Equal(("ssl:perforce:1666", "bob", FakeConnectionService.ExistingClient, "//stream/dev", "/ws/bob-dev", 7),
                     (selection.Port, selection.User, selection.Client, selection.Stream, selection.Root, selection.Changelist));
        Assert.Equal(["//stream/dev/a"], selection.DepotPaths);
        Assert.Equal(["/ws/bob-dev/a"], selection.LocalPaths);
    }

    [Fact]
    public async Task Run_NonZeroExit_ToastsAndShowOutputOpensTheLog()
    {
        var (exe, args) = OperatingSystem.IsWindows() ? ("cmd", "/c exit 4") : ("/bin/sh", "-c \\\"exit 4\\\"");
        Write("fail", $$"""{ "id": "fail", "tools": [ { "id": "f", "label": "Fail", "exe": "{{exe}}", "args": "{{args}}", "showOutput": true } ] }""");
        var tools = _harness.CreateTools();
        var outputRequests = 0;
        tools.OutputRequested += (_, _) => outputRequests++;
        await tools.LoadAsync();
        await ConnectAsync();
        var item = tools.Build(ToolMenuContext.Global, tools.CreateSelection()!)[1];

        await ((IAsyncRelayCommand)item.Command!).ExecuteAsync(null);

        Assert.Equal(1, outputRequests);
        var toast = Assert.Single(_harness.Toasts.Items);
        Assert.Equal("Fail exited with code 4; its output is in the log panel.", toast.Message);
        Assert.Contains(_harness.Log.Snapshot(), e => e.Text.StartsWith("Fail exited with code 4", StringComparison.Ordinal));
    }

    private Task ConnectAsync() => _harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);

    private void Write(string folder, string json)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_harness.Paths.ExtensionsDirectory, folder));
        File.WriteAllText(Path.Combine(directory.FullName, ExtensionLoader.ManifestFileName), json);
    }
}
