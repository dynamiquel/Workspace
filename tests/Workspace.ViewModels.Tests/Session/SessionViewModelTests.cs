using Workspace.Core.Backend;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Session;

public sealed class SessionViewModelTests
{
    [Fact]
    public async Task StartAsync_LastConnection_LoadsSessionWithOneInfo()
    {
        using var harness = new SessionHarness(SessionHarness.Saved(SessionHarness.Profile()));
        var session = harness.Session;
        var changed = 0;
        session.SessionChanged += (_, _) => changed++;

        await session.StartAsync();

        Assert.Equal(SessionState.Ready, session.State);
        Assert.True(session.IsReady);
        Assert.Equal(new P4Context("ssl:perforce:1666", "bob", FakeConnectionService.ExistingClient, null), session.Context);
        Assert.Equal(FakeConnectionService.ExistingClient, session.Client?.Name);
        Assert.Equal("//stream/dev", session.StreamLabel);
        Assert.NotNull(session.Server);
        Assert.NotNull(session.Mapper);
        Assert.Equal(["normalize", "info"], harness.Connection.Calls);
        Assert.Single(harness.Workspaces.ClientRequests);
        Assert.Equal(1, changed);
        Assert.IsType<ChangeScope.Connection>(Assert.Single(harness.Published));
        Assert.Empty(harness.Settings.Writes);
        Assert.Empty(harness.Dialogs.Shown);
    }

    [Fact]
    public async Task StartAsync_UnicodeServer_UsesUtf8Charset()
    {
        using var harness = new SessionHarness(SessionHarness.Saved(SessionHarness.Profile()));
        harness.Connection.Unicode = true;

        await harness.Session.StartAsync();

        Assert.Equal("utf8", harness.Session.Context?.Charset);
    }

    [Fact]
    public async Task StartAsync_NoSavedConnection_AsksForOneAndConnects()
    {
        using var harness = new SessionHarness();
        harness.Dialogs.Respond = _ => SessionHarness.Profile();

        await harness.Session.StartAsync();

        Assert.IsType<ConnectionDialogViewModel>(Assert.Single(harness.Dialogs.Shown));
        Assert.Equal(SessionState.Ready, harness.Session.State);
    }

    [Fact]
    public async Task StartAsync_ConnectionDialogCancelled_StaysDisconnected()
    {
        using var harness = new SessionHarness();

        await harness.Session.StartAsync();

        Assert.Equal(SessionState.Disconnected, harness.Session.State);
        Assert.True(harness.Session.ShowBanner);
        Assert.NotNull(harness.Session.Message);
        Assert.Empty(harness.Connection.Calls);
        Assert.Equal("Not connected", harness.Session.ConnectionLabel);
    }

    [Fact]
    public async Task ConnectFailed_ShowsErrorAndWaitsForRetry()
    {
        using var harness = new SessionHarness(SessionHarness.Saved(SessionHarness.Profile()));
        harness.Connection.Failure = new P4Exception(P4ErrorKind.ConnectFailed, "TCP connect to perforce:1666 failed.");

        await harness.Session.StartAsync();

        Assert.Equal(SessionState.Failed, harness.Session.State);
        Assert.Contains("Could not connect to ssl:perforce:1666", harness.Session.Message, StringComparison.Ordinal);
        Assert.Null(harness.Session.Context);
        Assert.Single(harness.Connection.Calls);

        harness.Connection.Failure = null;
        await harness.Session.RetryCommand.ExecuteAsync(null);

        Assert.Equal(SessionState.Ready, harness.Session.State);
    }

    [Fact]
    public async Task LoginCancelled_ShowsFailedWithRetry()
    {
        using var harness = new SessionHarness(SessionHarness.Saved(SessionHarness.Profile()));
        harness.Connection.Failure = new OperationCanceledException("Login was cancelled.");

        await harness.Session.StartAsync();

        Assert.Equal(SessionState.Failed, harness.Session.State);
        Assert.Contains("cancelled", harness.Session.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingWorkspace_ConnectsWithoutOneAndWarns()
    {
        using var harness = new SessionHarness(SessionHarness.Saved(SessionHarness.Profile(lastClient: "gone")));

        await harness.Session.StartAsync();

        Assert.Equal(SessionState.Ready, harness.Session.State);
        Assert.Null(harness.Session.Context?.Client);
        Assert.Null(harness.Session.Client);
        Assert.Empty(harness.Workspaces.ClientRequests);
        Assert.Equal(ToastKind.Warning, Assert.Single(harness.Toasts.Items).Kind);
        var saved = Assert.Single(harness.Settings.WritesOf<ConnectionsState>(ConnectionsState.SectionName));
        Assert.Null(Assert.Single(saved.Profiles).LastClient);
    }

    [Fact]
    public async Task SwitchAsync_OtherWorkspace_RemembersIt()
    {
        using var harness = new SessionHarness(SessionHarness.Saved(SessionHarness.Profile(lastClient: null)));
        await harness.Session.StartAsync();

        await harness.Session.SwitchAsync(SessionHarness.Profile(lastClient: null), FakeConnectionService.ExistingClient);

        Assert.Equal(FakeConnectionService.ExistingClient, harness.Session.Client?.Name);
        var saved = Assert.Single(harness.Settings.WritesOf<ConnectionsState>(ConnectionsState.SectionName));
        Assert.Equal("p1", saved.LastConnectionId);
        Assert.Equal(FakeConnectionService.ExistingClient, Assert.Single(saved.Profiles).LastClient);
        Assert.Equal(2, harness.Published.Count);
    }
}
