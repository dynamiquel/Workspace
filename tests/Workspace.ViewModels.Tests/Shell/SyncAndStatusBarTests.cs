using System.Globalization;
using Workspace.Core.Models;
using Workspace.ViewModels.Shell;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Shell;

public sealed class SyncAndStatusBarTests
{
    [Fact]
    public async Task GetLatest_FindsHeadThenSyncsAndToasts()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var actions = harness.CreateSyncActions();
        harness.Sync.HeadChange = 123;

        var synced = await actions.GetLatestAsync(TestContext.Current.CancellationToken);

        Assert.True(synced);
        Assert.Equal([123], harness.Sync.SyncedChanges);
        Assert.Contains("Synced @123", harness.Toasts.Items.Select(item => item.Message));
    }

    [Fact]
    public async Task GetLatest_WritableFiles_AsksThenForceSyncs()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var actions = harness.CreateSyncActions();
        harness.Sync.HeadChange = 123;
        harness.Sync.WritableOnFirstSync = ["D:/ws/a.uasset", "D:/ws/b.wem"];

        var synced = await actions.GetLatestAsync(TestContext.Current.CancellationToken);

        Assert.True(synced);
        Assert.Contains("2 writable files", Assert.Single(harness.Dialogs.Confirmations), StringComparison.Ordinal);
        Assert.Equal(["D:/ws/a.uasset", "D:/ws/b.wem"], harness.Sync.ForcedWritablePaths);
        Assert.Equal([123], harness.Sync.SyncedChanges);
        Assert.Contains("Synced @123", harness.Toasts.Items.Select(item => item.Message));
    }

    [Fact]
    public async Task GetLatest_WritableFilesDeclined_DoesNotForceSync()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var actions = harness.CreateSyncActions();
        harness.Sync.HeadChange = 123;
        harness.Sync.WritableOnFirstSync = ["D:/ws/a.uasset"];
        harness.Dialogs.Confirm = false;

        Assert.False(await actions.GetLatestAsync(TestContext.Current.CancellationToken));

        Assert.Single(harness.Dialogs.Confirmations);
        Assert.Empty(harness.Sync.ForcedWritablePaths);
        Assert.Empty(harness.Sync.SyncedChanges);
        Assert.DoesNotContain(harness.Toasts.Items, item => item.Message.StartsWith("Synced", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetLatest_NoSubmittedChanges_ShowsAnError()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var actions = harness.CreateSyncActions();
        harness.Sync.HeadChange = 0;

        Assert.False(await actions.GetLatestAsync(TestContext.Current.CancellationToken));

        Assert.Single(harness.Dialogs.Errors);
        Assert.Empty(harness.Sync.SyncedChanges);
    }

    [Fact]
    public async Task StatusBar_RecordedSync_ShowsChangeAndLocalTime()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        var time = new DateTimeOffset(2026, 12, 3, 9, 30, 0, TimeSpan.Zero);
        harness.Sync.LastFull = new SyncRecord("bob-dev", 42, time);
        using var status = harness.CreateStatusBar();

        await status.RefreshAsync(TestContext.Current.CancellationToken);

        var expected = time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
        Assert.Equal($"Synced @42 {expected}", status.SyncedText);
    }

    [Fact]
    public async Task StatusBar_NoRecord_UsesTheApproximateHaveChange()
    {
        using var harness = new SessionHarness();
        await harness.Session.SwitchAsync(SessionHarness.Profile(), FakeConnectionService.ExistingClient);
        harness.Sync.LastFull = null;
        harness.Sync.ApproxHave = 88;
        using var status = harness.CreateStatusBar();

        await status.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Synced: unknown (approx @88)", status.SyncedText);
    }

    [Fact]
    public async Task StatusBar_Disconnected_ShowsUnknown()
    {
        using var harness = new SessionHarness();
        using var status = harness.CreateStatusBar();

        await status.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Synced: unknown", status.SyncedText);
    }
}
