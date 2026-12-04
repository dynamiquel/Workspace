using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Tests.Fakes;
using Workspace.ViewModels.TopBar;

namespace Workspace.ViewModels.Tests.TopBar;

public sealed class TopBarViewModelTests : IDisposable
{
    private const string Main = "//stream/main";

    private readonly SessionHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task Pickers_FollowTheSession()
    {
        var topBar = _harness.CreateTopBar();
        Assert.False(topBar.Workspaces.IsEnabled);
        Assert.False(topBar.Streams.IsEnabled);
        Assert.Equal("Connect to a server first.", topBar.Streams.ToolTip);

        await ConnectAsync();

        Assert.True(topBar.Workspaces.IsEnabled);
        Assert.Equal(FakeConnectionService.ExistingClient, topBar.Workspaces.Label);
        Assert.True(topBar.Streams.IsEnabled);
        Assert.Equal("//stream/dev", topBar.Streams.Label);
    }

    [Fact]
    public async Task ClassicWorkspace_DisablesTheStreamPicker()
    {
        _harness.Workspaces.ClientStream = null;
        var topBar = _harness.CreateTopBar();

        await ConnectAsync();

        Assert.False(topBar.Streams.IsEnabled);
        Assert.Equal("No stream", topBar.Streams.Label);
        Assert.Equal("This workspace is not a stream workspace.", topBar.Streams.ToolTip);
    }

    [Fact]
    public async Task WorkspacePicker_ShowsTheCacheThenTheFreshList()
    {
        _harness.Workspaces.CachedClients = [Client("bob-dev")];
        _harness.Workspaces.Clients = [Client("bob-dev"), Client("bob-main", Main)];
        _harness.Workspaces.ListGate = new TaskCompletionSource();
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();

        var opening = topBar.Workspaces.OpenAsync();
        await Wait.UntilAsync(() => topBar.Workspaces.Visible.Count == 1);
        Assert.True(topBar.Workspaces.IsLoading);
        _harness.Workspaces.ListGate.SetResult();
        await opening;

        Assert.False(topBar.Workspaces.IsLoading);
        Assert.Equal(["bob-dev", "bob-main"], topBar.Workspaces.Visible.Select(i => i.Title));
        Assert.True(topBar.Workspaces.Visible[0].IsCurrent);
        Assert.Equal($"{Main} - /ws/bob-main", topBar.Workspaces.Visible[1].Detail);
    }

    [Fact]
    public async Task WorkspacePicker_HidesOtherMachinesUntilIncluded()
    {
        _harness.Workspaces.Clients =
        [
            Client("bob-dev", host: "OTHER-PC"),
            Client("bob-anywhere"),
            Client("bob-here", host: "bob-pc"),
            Client("bob-laptop", host: "BOB-LAPTOP"),
        ];
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();
        Assert.Equal(TopBarViewModel.IncludeRemoteWorkspacesText, topBar.Workspaces.OptionText);
        Assert.False(topBar.Workspaces.IsOptionChecked);

        await topBar.Workspaces.OpenAsync();

        // The current workspace stays even with another Host; the host check is case-insensitive.
        Assert.Equal(["bob-dev", "bob-anywhere", "bob-here"], topBar.Workspaces.Visible.Select(i => i.Title));
        topBar.Workspaces.IsOptionChecked = true;
        Assert.Equal(4, topBar.Workspaces.Visible.Count);
        Assert.Equal("//stream/dev - /ws/bob-laptop - host BOB-LAPTOP", topBar.Workspaces.Visible[3].Detail);
        Assert.True(Assert.Single(_harness.Settings.WritesOf<PickerState>(PickerState.SectionName)).IncludeRemoteWorkspaces);
    }

    [Fact]
    public async Task WorkspacePicker_IncludeRemote_RestoresTheSavedChoice()
    {
        _harness.Pickers.CurrentValue = new PickerState { IncludeRemoteWorkspaces = true };
        _harness.Workspaces.Clients = [Client("bob-dev"), Client("bob-laptop", host: "BOB-LAPTOP")];
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();

        await topBar.Workspaces.OpenAsync();

        Assert.True(topBar.Workspaces.IsOptionChecked);
        Assert.Equal(2, topBar.Workspaces.Visible.Count);
        Assert.Empty(_harness.Settings.WritesOf<PickerState>(PickerState.SectionName));
    }

    [Fact]
    public async Task WorkspacePicker_PickOther_SwitchesTheSession()
    {
        _harness.Workspaces.Clients = [Client("bob-dev"), Client("bob-main", Main)];
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();
        await topBar.Workspaces.OpenAsync();

        await topBar.Workspaces.PickAsync(topBar.Workspaces.Visible[0]);
        Assert.Equal(1, InfoCalls());

        await topBar.Workspaces.PickAsync(topBar.Workspaces.Visible[1]);

        // The fake server only knows bob-dev, so the session reports the requested workspace as missing.
        Assert.Equal(2, InfoCalls());
        Assert.Contains(_harness.Toasts.Items, t => t.Message.StartsWith("Workspace bob-main was not found", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StreamPicker_ConfirmedPick_SwitchesAndReloadsTheClientOnly()
    {
        _harness.Workspaces.Streams = [Stream("//stream/dev"), Stream(Main)];
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();
        _harness.Published.Clear();
        await topBar.Streams.OpenAsync();
        Assert.Equal("//stream", Assert.Single(_harness.Workspaces.StreamDepots));
        Assert.True(topBar.Streams.Visible[0].IsCurrent);

        await topBar.Streams.PickAsync(topBar.Streams.Visible[1]);

        Assert.Equal($"Switch workspace bob-dev to stream {Main}?", Assert.Single(_harness.Dialogs.Confirmations));
        Assert.Equal(Main, Assert.Single(_harness.Workspaces.Switches));
        Assert.Equal("/ws/bob-dev", Assert.Single(_harness.Workspaces.SwitchRoots));
        Assert.Equal(Main, _harness.Session.Client?.Stream);
        Assert.Equal(Main, _harness.Session.Server?.ClientStream);
        Assert.Equal(Main, topBar.Streams.Label);
        Assert.Equal(1, InfoCalls());
        Assert.Equal(2, _harness.Workspaces.ClientRequests.Count);
        Assert.Contains(_harness.Published, s => s is ChangeScope.Connection);
    }

    [Fact]
    public async Task StreamPicker_GroupsStreamsUnderTheirParents()
    {
        _harness.Workspaces.Streams =
        [
            Stream(Main),
            Stream("//stream/main/dev", parent: Main),
        ];
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();

        await topBar.Streams.OpenAsync();

        var main = Assert.Single(topBar.Streams.Visible);
        Assert.Equal(Main, main.Title);
        Assert.True(main.HasChildren);
        main.IsExpanded = true;
        Assert.Equal(["//stream/main", "//stream/main/dev"], topBar.Streams.Visible.Select(i => i.Title));
        Assert.Equal(1, topBar.Streams.Visible[1].Depth);
    }

    [Fact]
    public async Task StreamPicker_Declined_DoesNotSwitch()
    {
        _harness.Workspaces.Streams = [Stream(Main)];
        _harness.Dialogs.Confirm = false;
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();
        await topBar.Streams.OpenAsync();

        await topBar.Streams.PickAsync(null);

        Assert.Single(_harness.Dialogs.Confirmations);
        Assert.Empty(_harness.Workspaces.Switches);
    }

    [Fact]
    public async Task StreamPicker_SwitchRefused_ShowsTheServerMessage()
    {
        _harness.Workspaces.Streams = [Stream(Main)];
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();
        await topBar.Streams.OpenAsync();
        const string Refused = "Client bob-dev has files opened; use -r to reopen them, or revert or shelve them.";
        _harness.Workspaces.Failure = new P4Exception(P4ErrorKind.Generic, Refused);

        await topBar.Streams.PickAsync(topBar.Streams.Visible[0]);

        Assert.Equal(("Could not switch stream", Refused), Assert.Single(_harness.Dialogs.Errors));
        Assert.Equal("//stream/dev", _harness.Session.Client?.Stream);
        Assert.Single(_harness.Workspaces.ClientRequests);
    }

    [Fact]
    public async Task PickerLoadFailure_ShowsTheErrorInThePicker()
    {
        var topBar = _harness.CreateTopBar();
        await ConnectAsync();
        _harness.Workspaces.Failure = new P4Exception(P4ErrorKind.Generic, "Access denied.");

        await topBar.Workspaces.OpenAsync();

        Assert.Equal("Access denied.", topBar.Workspaces.Error);
        Assert.True(topBar.Workspaces.HasError);
        Assert.False(topBar.Workspaces.IsLoading);
        Assert.False(topBar.Workspaces.ShowEmpty);
    }

    [Fact]
    public void ToolsMenu_WithoutExtensions_OffersReloadAndTheFolder()
    {
        var topBar = _harness.CreateTopBar();

        Assert.Equal(["No tools installed", MenuItemViewModel.SeparatorHeader, "Reload extensions", "Open extensions folder"],
                     topBar.ToolItems.Select(i => i.Header));
        Assert.False(topBar.ToolItems[0].IsEnabled);

        topBar.ToolItems[3].Command!.Execute(null);

        Assert.Equal([_harness.Paths.ExtensionsDirectory], _harness.Platform.OpenedFolders);
    }

    [Fact]
    public async Task FindChangelist_CachedPending_OpensThePendingDocument()
    {
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var topBar = _harness.CreateTopBar(documents: documents);
        await ConnectAsync();
        _harness.Changelists.CachedPending =
        [
            new PendingChangelist(
                new ChangelistSummary(9, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Work", ChangelistStatus.Pending, false),
                1, 0, false, false),
        ];
        _harness.Dialogs.Respond = dialog => dialog is FindChangelistDialogViewModel ? 9 : null;

        await topBar.FindChangelistCommand.ExecuteAsync(null);

        var document = Assert.IsType<PendingChangelistDocumentViewModel>(Assert.Single(documents.Documents));
        Assert.Equal("cl:9", document.Key);
        documents.Dispose();
    }

    [Fact]
    public async Task FindChangelist_NotCached_OpensTheSubmittedDocument()
    {
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var topBar = _harness.CreateTopBar(documents: documents);
        await ConnectAsync();
        _harness.Changelists.CachedPending = [];
        _harness.Dialogs.Respond = dialog => dialog is FindChangelistDialogViewModel ? 123 : null;

        await topBar.FindChangelistCommand.ExecuteAsync(null);

        var document = Assert.IsType<SubmittedChangelistDocumentViewModel>(Assert.Single(documents.Documents));
        Assert.Equal("cl:123", document.Key);
        documents.Dispose();
    }

    [Fact]
    public async Task HamburgerCommands_OpenSettingsShortcutsAndAbout()
    {
        var topBar = _harness.CreateTopBar();
        _harness.Dialogs.Respond = _ => false;

        await topBar.OpenSettingsCommand.ExecuteAsync(null);
        await topBar.ShowKeyboardShortcutsCommand.ExecuteAsync(null);
        await topBar.OpenAboutCommand.ExecuteAsync(null);

        Assert.Collection(_harness.Dialogs.Shown,
            dialog => Assert.IsType<SettingsDialogViewModel>(dialog),
            dialog => Assert.IsType<KeyboardShortcutsDialogViewModel>(dialog),
            dialog => Assert.IsType<AboutDialogViewModel>(dialog));
    }

    [Fact]
    public async Task Refresh_RefreshesTheActiveDocument()
    {
        var documents = new DocumentsViewModel(NullLogger<DocumentsViewModel>.Instance);
        var document = new FakeDocument("file://a");
        documents.Open(document, pin: true);
        var topBar = _harness.CreateTopBar(documents: documents);

        await topBar.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(1, document.Refreshes);
        documents.Dispose();
    }

    private int InfoCalls() => _harness.Connection.Calls.Count(c => c == "info");

    private Task ConnectAsync() => _harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);

    private static ClientInfo Client(string name, string stream = "//stream/dev", string? host = null) =>
        new(name, "/ws/" + name, stream, "bob", null, [], "local", host);

    private static StreamInfo Stream(string path, string? parent = null) =>
        new(path, path[(path.LastIndexOf('/') + 1)..], "development", parent);
}
