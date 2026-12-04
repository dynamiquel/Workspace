using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Cache;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Session;

/// <summary>
/// The current connection and workspace: fetched once per connect, read by every view.
/// Members are UI-thread only.
/// </summary>
public sealed partial class SessionViewModel(
    IConnectionService connection,
    IWorkspaceService workspaces,
    IOperationQueue queue,
    IChangeNotifier notifier,
    CacheDatabase cache,
    IOptionsMonitor<ConnectionsState> connections,
    ISettingsWriter settings,
    IDialogService dialogs,
    IToastService toasts,
    Func<ConnectionDialogViewModel> connectionDialog,
    ILogger<SessionViewModel> logger) : ViewModelBase
{
    private const string NotConnectedMessage = "Not connected to a Perforce server.";

    private CancellationTokenSource? _connectCts;
    private string? _requestedClient;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(IsConnecting), nameof(IsFailed), nameof(IsDisconnected), nameof(ShowBanner))]
    public partial SessionState State { get; private set; }

    /// <summary>The profile connected (or being connected) to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionLabel))]
    public partial ConnectionProfile? Profile { get; private set; }

    [ObservableProperty]
    public partial P4Context? Context { get; private set; }

    [ObservableProperty]
    public partial ServerInfo? Server { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClientLabel), nameof(StreamLabel), nameof(HasStream))]
    public partial ClientInfo? Client { get; private set; }

    [ObservableProperty]
    public partial ClientViewMapper? Mapper { get; private set; }

    /// <summary>Why the last connect failed, or why there is no connection.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; } = NotConnectedMessage;

    public bool IsReady => State == SessionState.Ready;

    public bool IsConnecting => State == SessionState.Connecting;

    public bool IsFailed => State == SessionState.Failed;

    public bool IsDisconnected => State == SessionState.Disconnected;

    public bool ShowBanner => State != SessionState.Ready;

    public string ConnectionLabel => Profile is { } p ? $"{p.User}@{p.Port}" : "Not connected";

    public string ClientLabel => Client?.Name ?? "No workspace";

    public string StreamLabel => Client?.Stream ?? "";

    public bool HasStream => Client?.Stream is not null;

    /// <summary>Raised on the UI thread after Context, Server, Client and Mapper change together.</summary>
    public event EventHandler? SessionChanged;

    /// <summary>Connects to the last used connection, or asks for one when none is saved.</summary>
    public Task StartAsync()
    {
        var state = connections.CurrentValue;
        var profile = state.Profiles.FirstOrDefault(p => p.Id == state.LastConnectionId);
        if (profile is null)
        {
            return ChangeConnectionAsync();
        }

        return ConnectAsync(profile, profile.LastClient);
    }

    /// <summary>Connects to <paramref name="profile"/> using <paramref name="client"/> (null: none).</summary>
    public Task SwitchAsync(ConnectionProfile profile, string? client) => ConnectAsync(profile, client);

    [RelayCommand]
    private Task RetryAsync() => Profile is { } profile ? ConnectAsync(profile, _requestedClient) : ChangeConnectionAsync();

    /// <summary>
    /// Re-reads the client spec and view (e.g. after a stream switch) without a new <c>info</c>, then raises
    /// <see cref="SessionChanged"/>. Does nothing when not ready.
    /// </summary>
    public async Task ReloadClientAsync()
    {
        if (State != SessionState.Ready || Context is not { Client: not null } ctx || Server is not { } server)
        {
            return;
        }

        var token = _connectCts?.Token ?? CancellationToken.None;
        var info = await queue.RunAsync($"Reloading workspace {ctx.Client}", OperationLane.Read,
                                        op => workspaces.GetClientAsync(ctx, op.CancellationToken), token);
        if (!ReferenceEquals(Context, ctx))
        {
            return;
        }

        Server = server with { ClientRoot = info.Root, ClientStream = info.Stream };
        Client = info;
        Mapper = new ClientViewMapper(info.Name, info.ViewLines, server.CaseSensitive);
        RaiseSessionChanged();
    }

    /// <summary>Edits the current connection (prefilled).</summary>
    [RelayCommand]
    private Task ChangeConnectionAsync() => ShowConnectionDialogAsync(Profile);

    [RelayCommand]
    private Task NewConnectionAsync() => ShowConnectionDialogAsync(null);

    private async Task ShowConnectionDialogAsync(ConnectionProfile? prefill)
    {
        var dialog = connectionDialog();
        dialog.Prefill(prefill);
        var profile = await dialogs.ShowAsync<ConnectionProfile>(dialog);
        if (profile is not null)
        {
            await ConnectAsync(profile, profile.LastClient);
        }
    }

    private async Task ConnectAsync(ConnectionProfile profile, string? client)
    {
        _connectCts?.Cancel();
        _connectCts?.Dispose();
        var cts = _connectCts = new CancellationTokenSource();
        _requestedClient = client;
        Profile = profile;
        State = SessionState.Connecting;
        Message = $"Connecting to {profile.Port}...";

        Snapshot snapshot;
        try
        {
            snapshot = await queue.RunAsync($"Connecting to {profile.Port}", OperationLane.Read,
                                            op => LoadAsync(profile, client, op.CancellationToken), cts.Token, showInUi: true);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            if (cts == _connectCts)
            {
                Fail(profile, e);
            }

            return;
        }

        if (cts != _connectCts)
        {
            return;
        }

        Apply(snapshot);
        if (client is not null && snapshot.Context.Client is null)
        {
            toasts.Show($"Workspace {client} was not found on {profile.Port}.", ToastKind.Warning);
        }

        await SaveLastUsedAsync(profile, snapshot.Context.Client);
    }

    private async Task<Snapshot> LoadAsync(ConnectionProfile profile, string? client, CancellationToken ct)
    {
        var ctx = await connection.NormalizeAsync(new P4Context(profile.Port, profile.User, client, profile.Charset), ct);
        var server = await connection.GetInfoAsync(ctx, ct);

        // info reports a client that does not exist as unknown; carry on without one.
        ctx = ctx with { Client = server.ClientName };
        if (ctx.Client is null)
        {
            return new Snapshot(ctx, server, null, null);
        }

        var info = await workspaces.GetClientAsync(ctx, ct);
        return new Snapshot(ctx, server, info, new ClientViewMapper(info.Name, info.ViewLines, server.CaseSensitive));
    }

    private void Apply(Snapshot snapshot)
    {
        cache.UseConnection(snapshot.Context.Port, snapshot.Context.User);
        Context = snapshot.Context;
        Server = snapshot.Server;
        Client = snapshot.Client;
        Mapper = snapshot.Mapper;
        Message = null;
        State = SessionState.Ready;
        RaiseSessionChanged();
    }

    private void Fail(ConnectionProfile profile, Exception e)
    {
        Log.ConnectFailed(logger, profile.Port, e);
        var hadSession = Context is not null;
        Context = null;
        Server = null;
        Client = null;
        Mapper = null;
        Message = e switch
        {
            P4Exception { Kind: P4ErrorKind.ConnectFailed } => $"Could not connect to {profile.Port}. {e.Message}",
            OperationCanceledException => $"Not connected to {profile.Port}: the login or trust prompt was cancelled.",
            _ => e.Message,
        };
        State = SessionState.Failed;
        if (hadSession)
        {
            RaiseSessionChanged();
        }
    }

    private void RaiseSessionChanged()
    {
        SessionChanged?.Invoke(this, EventArgs.Empty);
        notifier.Publish(new ChangeScope.Connection());
    }

    private async Task SaveLastUsedAsync(ConnectionProfile profile, string? client)
    {
        var updated = ConnectionsStateUpdate.Copy(profile);
        updated.LastClient = client;
        Profile = updated;

        var state = connections.CurrentValue;
        if (state.LastConnectionId == updated.Id && state.Profiles.Any(p => p.Id == updated.Id && p.LastClient == client))
        {
            return;
        }

        try
        {
            await settings.UpdateSectionAsync(ConnectionsState.SectionName, ConnectionsStateUpdate.WithProfile(state, updated),
                                              CoreJsonContext.Default.ConnectionsState, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.SaveFailed(logger, e);
        }
    }

    private sealed record Snapshot(P4Context Context, ServerInfo Server, ClientInfo? Client, ClientViewMapper? Mapper);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Connecting to {Port} failed")]
        public static partial void ConnectFailed(ILogger logger, string port, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the last used connection")]
        public static partial void SaveFailed(ILogger logger, Exception exception);
    }
}
