using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core.Backend;
using Workspace.Core.Operations;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Dialogs;

public sealed class ConnectionDialogViewModelTests
{
    private readonly FakeConnectionService _connection = new();
    private readonly RecordingSettingsWriter _settings = new();

    [Fact]
    public async Task Save_NewConnection_StoresProfileAndMakesItLast()
    {
        var other = new ConnectionProfile { Id = "other", Port = "perforce:1666", User = "alice" };
        var dialog = Create(new ConnectionsState { Profiles = [other], LastConnectionId = "other" });
        dialog.Port = "  ssl:perforce:1666 ";
        dialog.User = "bob";

        await dialog.SaveCommand.ExecuteAsync(null);

        var profile = Assert.IsType<ConnectionProfile>(dialog.Result);
        Assert.Equal("ssl:perforce:1666", profile.Port);
        Assert.Equal("bob", profile.User);
        Assert.NotEmpty(profile.Id);
        Assert.True(dialog.IsClosed);
        var saved = Assert.Single(_settings.WritesOf<ConnectionsState>(ConnectionsState.SectionName));
        Assert.Equal(profile.Id, saved.LastConnectionId);
        Assert.Equal(["other", profile.Id], saved.Profiles.Select(p => p.Id));
    }

    [Fact]
    public async Task Save_KnownPortAndUser_ReusesProfile()
    {
        var existing = new ConnectionProfile { Id = "p1", Port = "SSL:Perforce:1666", User = "bob", LastClient = "bob-dev" };
        var dialog = Create(new ConnectionsState { Profiles = [existing] });
        dialog.Port = "ssl:perforce:1666";
        dialog.User = "bob";

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Equal("p1", dialog.Result?.Id);
        Assert.Equal("bob-dev", dialog.Result?.LastClient);
        Assert.Single(Assert.Single(_settings.WritesOf<ConnectionsState>(ConnectionsState.SectionName)).Profiles);
    }

    [Fact]
    public async Task Test_RunsOneInfoAndReportsTheServer()
    {
        var dialog = Create(new ConnectionsState());
        dialog.Port = "ssl:perforce:1666";
        dialog.User = "bob";

        await dialog.TestCommand.ExecuteAsync(null);

        Assert.Equal(["info"], _connection.Calls);
        Assert.False(dialog.StatusIsError);
        Assert.Contains("Connected to ssl:perforce:1666", dialog.StatusMessage, StringComparison.Ordinal);
        Assert.False(dialog.IsClosed);
    }

    [Fact]
    public async Task Test_Failure_ShowsTheError()
    {
        _connection.Failure = new P4Exception(P4ErrorKind.ConnectFailed, "Connect to server failed; check $P4PORT.");
        var dialog = Create(new ConnectionsState());
        dialog.Port = "perforce:1666";
        dialog.User = "bob";

        await dialog.TestCommand.ExecuteAsync(null);

        Assert.True(dialog.StatusIsError);
        Assert.Equal("Connect to server failed; check $P4PORT.", dialog.StatusMessage);
    }

    [Fact]
    public void Commands_NeedPortAndUser()
    {
        var dialog = Create(new ConnectionsState());
        dialog.Port = "perforce:1666";

        Assert.False(dialog.TestCommand.CanExecute(null));
        Assert.False(dialog.SaveCommand.CanExecute(null));

        dialog.User = "bob";
        Assert.True(dialog.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void Dismiss_LeavesNoResult()
    {
        var dialog = Create(new ConnectionsState());

        dialog.Dismiss();

        Assert.True(dialog.IsClosed);
        Assert.Null(dialog.Result);
    }

    private ConnectionDialogViewModel Create(ConnectionsState state) =>
        new(_connection, new OperationQueue(TimeProvider.System, NullLogger<OperationQueue>.Instance),
            new TestOptionsMonitor<ConnectionsState>(state), _settings);
}
