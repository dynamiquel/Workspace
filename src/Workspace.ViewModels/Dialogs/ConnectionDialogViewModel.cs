using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Dialogs;

/// <summary>Server and user for a connection. Save stores the profile; the result is the saved profile.</summary>
public sealed partial class ConnectionDialogViewModel(
    IConnectionService connection,
    IOperationQueue queue,
    IOptionsMonitor<ConnectionsState> connections,
    ISettingsWriter settings) : DialogViewModel<ConnectionProfile>
{
    public override string Title => "Perforce connection";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestCommand), nameof(SaveCommand))]
    public partial string Port { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestCommand), nameof(SaveCommand))]
    public partial string User { get; set; } = "";

    /// <summary>Outcome of the last Test click (or a save failure).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial bool StatusIsError { get; set; }

    public bool HasStatus => StatusMessage is not null;

    /// <summary>Starts from an existing profile, e.g. the current connection.</summary>
    public void Prefill(ConnectionProfile? profile)
    {
        if (profile is not null)
        {
            Port = profile.Port;
            User = profile.User;
        }
    }

    // One info per click; the command disables itself while it runs.
    [RelayCommand(CanExecute = nameof(HasInput))]
    private async Task TestAsync(CancellationToken ct)
    {
        var ctx = new P4Context(Port.Trim(), User.Trim(), null, null);
        SetStatus("Connecting...", isError: false);
        try
        {
            var info = await queue.RunAsync($"Testing {ctx.Port}", OperationLane.Read, op => connection.GetInfoAsync(ctx, op.CancellationToken), ct);
            SetStatus($"Connected to {info.ServerAddress}, server {info.ServerVersion}.", isError: false);
        }
        catch (P4Exception e)
        {
            SetStatus(e.Message, isError: true);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Test cancelled.", isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(HasInput))]
    private async Task SaveAsync()
    {
        var port = Port.Trim();
        var user = User.Trim();
        var state = connections.CurrentValue;
        var existing = ConnectionsStateUpdate.FindByPortAndUser(state, port, user);
        var profile = new ConnectionProfile
        {
            Id = existing?.Id ?? Guid.NewGuid().ToString("N"),
            Port = port,
            User = user,
            LastClient = existing?.LastClient,
            Charset = existing?.Charset,
        };

        try
        {
            await settings.UpdateSectionAsync(ConnectionsState.SectionName, ConnectionsStateUpdate.WithProfile(state, profile),
                                              CoreJsonContext.Default.ConnectionsState, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not save the connection: {e.Message}", isError: true);
            return;
        }

        Close(profile);
    }

    [RelayCommand]
    private void Cancel() => Close(null);

    private bool HasInput() => !string.IsNullOrWhiteSpace(Port) && !string.IsNullOrWhiteSpace(User);

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        StatusIsError = isError;
    }
}
