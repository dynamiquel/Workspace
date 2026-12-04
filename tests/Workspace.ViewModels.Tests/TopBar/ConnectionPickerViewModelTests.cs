using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Tests.Fakes;
using Workspace.ViewModels.TopBar;

namespace Workspace.ViewModels.Tests.TopBar;

public sealed class ConnectionPickerViewModelTests
{
    private static readonly ConnectionProfile Other = new() { Id = "p2", Port = "ssl:edge:1666", User = "bob", LastClient = "bob-edge" };

    [Fact]
    public async Task Items_ListSavedConnectionsWithTheCurrentOneChecked()
    {
        using var harness = new SessionHarness(new ConnectionsState { Profiles = [SessionHarness.Profile(), Other], LastConnectionId = "p1" });
        var picker = harness.CreateConnectionPicker();
        await harness.Session.StartAsync();

        Assert.Equal(["bob@ssl:edge:1666", "bob@ssl:perforce:1666", "-", "New connection...", "Manage..."],
                     picker.Items.Select(i => i.Header));
        Assert.Equal([false, true], picker.Items.Take(2).Select(i => i.IsChecked));
        Assert.Equal("Workspace bob-edge", picker.Items[0].ToolTip);
    }

    [Fact]
    public async Task PickOther_SwitchesToItsLastWorkspace()
    {
        using var harness = new SessionHarness(new ConnectionsState { Profiles = [SessionHarness.Profile(), Other], LastConnectionId = "p1" });
        var picker = harness.CreateConnectionPicker();
        await harness.Session.StartAsync();

        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)picker.Items[0].Command!).ExecuteAsync(null);

        Assert.Equal("p2", harness.Session.Profile?.Id);
        Assert.True(picker.Items[0].IsChecked);
    }

    [Fact]
    public async Task NewConnection_OpensAnEmptyDialog()
    {
        using var harness = new SessionHarness(SessionHarness.Saved(SessionHarness.Profile()));
        await harness.Session.StartAsync();
        var picker = harness.CreateConnectionPicker();

        picker.Items.Single(i => i.Header == "New connection...").Command!.Execute(null);

        var dialog = Assert.IsType<ConnectionDialogViewModel>(Assert.Single(harness.Dialogs.Shown));
        Assert.Equal("", dialog.Port);
    }

    [Fact]
    public async Task Manage_RemovesOnlyConnectionsNotInUse()
    {
        using var harness = new SessionHarness(new ConnectionsState { Profiles = [SessionHarness.Profile(), Other], LastConnectionId = "p1" });
        await harness.Session.StartAsync();
        harness.Settings.Writes.Clear();
        var dialog = new ManageConnectionsDialogViewModel(harness.Connections, harness.Settings, harness.Session,
                                                          NullLogger<ManageConnectionsDialogViewModel>.Instance);

        var current = dialog.Connections.Single(c => c.IsCurrent);
        Assert.False(current.CanRemove);
        await dialog.RemoveCommand.ExecuteAsync(current);
        Assert.Empty(harness.Settings.Writes);

        await dialog.RemoveCommand.ExecuteAsync(dialog.Connections.Single(c => !c.IsCurrent));

        var saved = Assert.Single(harness.Settings.WritesOf<ConnectionsState>(ConnectionsState.SectionName));
        Assert.Equal(["p1"], saved.Profiles.Select(p => p.Id));
        Assert.Equal("p1", saved.LastConnectionId);
        Assert.Single(dialog.Connections);
        Assert.False(dialog.IsEmpty);
    }
}
