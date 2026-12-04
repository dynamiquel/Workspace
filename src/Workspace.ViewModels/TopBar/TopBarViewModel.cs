using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Extensions;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.Shell;

namespace Workspace.ViewModels.TopBar;

/// <summary>
/// Connection, workspace and stream pickers, Refresh, Get Latest and the Tools menu. Lists load when a
/// picker opens: cache first, then one fresh p4 call. UI-thread only.
/// </summary>
public sealed partial class TopBarViewModel : ViewModelBase, IDisposable
{
    public const string GetLatestToolTip = "Sync the workspace to the head changelist";
    public const string IncludeRemoteWorkspacesText = "Include remote workspaces";

    private readonly IWorkspaceService _workspaces;
    private readonly IChangelistService _changelists;
    private readonly IOperationQueue _queue;
    private readonly IDialogService _dialogs;
    private readonly DocumentsViewModel _documents;
    private readonly DocumentFactory _documentsFactory;
    private readonly ToolMenuBuilder _tools;
    private readonly SyncActions _sync;
    private readonly IPlatformService _platform;
    private readonly IOptionsMonitor<PickerState> _pickerState;
    private readonly ISettingsWriter _settings;
    private readonly Func<SettingsDialogViewModel> _settingsDialog;
    private readonly ILogger<TopBarViewModel> _logger;

    public TopBarViewModel(
        SessionViewModel session,
        ConnectionPickerViewModel connections,
        IWorkspaceService workspaces,
        IChangelistService changelists,
        IOperationQueue queue,
        IDialogService dialogs,
        DocumentsViewModel documents,
        DocumentFactory documentsFactory,
        ToolMenuBuilder tools,
        SyncActions sync,
        IPlatformService platform,
        IOptionsMonitor<PickerState> pickerState,
        ISettingsWriter settings,
        Func<SettingsDialogViewModel> settingsDialog,
        ILogger<TopBarViewModel> logger)
    {
        Session = session;
        Connections = connections;
        _workspaces = workspaces;
        _changelists = changelists;
        _queue = queue;
        _dialogs = dialogs;
        _documents = documents;
        _documentsFactory = documentsFactory;
        _tools = tools;
        _sync = sync;
        _platform = platform;
        _pickerState = pickerState;
        _settings = settings;
        _settingsDialog = settingsDialog;
        _logger = logger;
        Workspaces = new PickerViewModel("Filter workspaces", LoadWorkspacesAsync, PickWorkspaceAsync)
        {
            OptionText = IncludeRemoteWorkspacesText,
            IsOptionChecked = pickerState.CurrentValue.IncludeRemoteWorkspaces,
        };
        Workspaces.PropertyChanged += OnWorkspacesPropertyChanged;
        Streams = new PickerViewModel("Filter streams", LoadStreamsAsync, PickStreamAsync);

        session.PropertyChanged += OnSessionPropertyChanged;
        session.SessionChanged += OnSessionChanged;
        tools.ExtensionsChanged += OnExtensionsChanged;
        UpdatePickers();
        RebuildTools();
    }

    public SessionViewModel Session { get; }

    public ConnectionPickerViewModel Connections { get; }

    public PickerViewModel Workspaces { get; }

    public PickerViewModel Streams { get; }

    /// <summary>The global Tools menu: extension tools, then reload and open-folder entries.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<MenuItemViewModel> ToolItems { get; private set; } = [];

    public void Dispose()
    {
        Session.PropertyChanged -= OnSessionPropertyChanged;
        Session.SessionChanged -= OnSessionChanged;
        _tools.ExtensionsChanged -= OnExtensionsChanged;
        Workspaces.PropertyChanged -= OnWorkspacesPropertyChanged;
    }

    /// <summary>Refreshes the active document (side panels join as they arrive).</summary>
    [RelayCommand]
    private Task RefreshAsync() => _documents.RefreshActiveAsync();

    [RelayCommand]
    private Task GetLatestAsync() => _sync.GetLatestAsync();

    /// <summary>Ctrl+G: open a pending or submitted changelist by number.</summary>
    [RelayCommand]
    private async Task FindChangelistAsync()
    {
        var change = await _dialogs.ShowAsync<int>(new FindChangelistDialogViewModel());
        if (change <= 0 || Session.Context is not { } ctx)
        {
            return;
        }

        try
        {
            var pending = await _queue.RunAsync("Finding changelist", OperationLane.Read,
                op => _changelists.GetCachedPendingAsync(ctx, allMyClients: false, op.CancellationToken));
            if (pending?.FirstOrDefault(item => item.Summary.Number == change) is { } match)
            {
                _documents.Open(_documentsFactory.CreatePendingChangelist(match), pin: false);
            }
            else
            {
                _documents.Open(_documentsFactory.CreateSubmittedChangelist(change), pin: false);
            }
        }
        catch (Exception e)
        {
            Log.FindFailed(_logger, change, e);
            await _dialogs.ShowErrorAsync("Find changelist", e.Message);
        }
    }

    [RelayCommand]
    private async Task OpenSettingsAsync() => await _dialogs.ShowAsync<bool>(_settingsDialog());

    [RelayCommand]
    private async Task ShowKeyboardShortcutsAsync() =>
        await _dialogs.ShowAsync<bool>(new KeyboardShortcutsDialogViewModel());

    [RelayCommand]
    private async Task OpenAboutAsync() => await _dialogs.ShowAsync<bool>(new AboutDialogViewModel(_platform));

    [RelayCommand]
    private Task ReloadExtensionsAsync() => _tools.LoadAsync();

    [RelayCommand]
    private void OpenExtensionsFolder() => _platform.OpenFolder(_tools.ExtensionsDirectory);

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SessionViewModel.State) or nameof(SessionViewModel.Client))
        {
            UpdatePickers();
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        UpdatePickers();
        RebuildTools();
    }

    private void OnExtensionsChanged(object? sender, EventArgs e) => RebuildTools();

    private async void OnWorkspacesPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PickerViewModel.IsOptionChecked))
        {
            return;
        }

        var state = new PickerState { IncludeRemoteWorkspaces = Workspaces.IsOptionChecked };
        try
        {
            await _settings.UpdateSectionAsync(PickerState.SectionName, state, CoreJsonContext.Default.PickerState, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.SaveFailed(_logger, ex);
        }
    }

    private void UpdatePickers()
    {
        var ready = Session.IsReady;
        Workspaces.Label = Session.ClientLabel;
        Workspaces.IsEnabled = ready;
        Workspaces.ToolTip = ready ? "Switch workspace" : "Connect to a server first.";

        Streams.Label = Session.HasStream ? Session.StreamLabel : "No stream";
        Streams.IsEnabled = ready && Session.HasStream;
        Streams.ToolTip = !ready ? "Connect to a server first."
            : Session.Client is null ? "Pick a workspace first."
            : !Session.HasStream ? "This workspace is not a stream workspace."
            : "Switch this workspace to another stream";
    }

    private void RebuildTools()
    {
        var items = new List<MenuItemViewModel>();
        if (_tools.CreateSelection() is { } selection)
        {
            items.AddRange(_tools.BuildTree(ToolMenuContext.Global, selection));
        }

        if (items.Count == 0)
        {
            items.Add(MenuItemViewModel.Caption(_tools.Extensions.Count == 0 ? "No tools installed" : "No tools for this connection"));
        }

        items.Add(MenuItemViewModel.Separator());
        items.Add(new MenuItemViewModel("Reload extensions", ReloadExtensionsCommand));
        items.Add(new MenuItemViewModel("Open extensions folder", OpenExtensionsFolderCommand, _tools.ExtensionsDirectory));
        ToolItems = items;
    }

    private async Task LoadWorkspacesAsync(PickerViewModel picker, CancellationToken ct)
    {
        if (Session.Context is not { } ctx)
        {
            picker.SetItems([]);
            return;
        }

        var cached = await _queue.RunAsync("Reading cached workspaces", OperationLane.Read,
                                           op => _workspaces.GetCachedClientsAsync(ctx, op.CancellationToken), ct);
        if (cached is not null)
        {
            picker.SetItems(ToItems(cached));
        }

        try
        {
            var fresh = await _queue.RunAsync("Loading workspaces", OperationLane.Read,
                                              op => _workspaces.GetMyClientsAsync(ctx, op.CancellationToken), ct);
            picker.SetItems(ToItems(fresh));
        }
        catch (P4Exception e)
        {
            Log.LoadFailed(_logger, "workspaces", e);
            picker.Error = e.Message;
        }
    }

    private async Task LoadStreamsAsync(PickerViewModel picker, CancellationToken ct)
    {
        if (Session.Context is not { } ctx || WorkspaceService.StreamDepot(Session.Client?.Stream) is not { } depot)
        {
            picker.SetItems([]);
            return;
        }

        var cached = await _queue.RunAsync("Reading cached streams", OperationLane.Read,
                                           op => _workspaces.GetCachedStreamsAsync(ctx, depot, op.CancellationToken), ct);
        if (cached is not null)
        {
            picker.SetItems(ToItems(cached));
        }

        try
        {
            var fresh = await _queue.RunAsync($"Loading streams of {depot}", OperationLane.Read,
                                              op => _workspaces.GetStreamsAsync(ctx, depot, op.CancellationToken), ct);
            picker.SetItems(ToItems(fresh));
        }
        catch (P4Exception e)
        {
            Log.LoadFailed(_logger, "streams", e);
            picker.Error = e.Message;
        }
    }

    private List<PickerItemViewModel> ToItems(IReadOnlyList<ClientInfo> clients)
    {
        var localHost = Session.Server?.ClientHost ?? Environment.MachineName;
        return [.. clients.Select(c =>
        {
            var current = string.Equals(c.Name, Session.Client?.Name, StringComparison.Ordinal);
            var remote = IsRemote(c, localHost);
            var detail = c.Stream is { } stream ? $"{stream} - {c.Root}" : c.Root;
            return new PickerItemViewModel(c.Name, remote ? $"{detail} - host {c.Host}" : detail, c, current)
            {
                IsOptional = remote && !current,
            };
        })];
    }

    /// <summary>A Host locks the workspace to that machine; an empty Host works anywhere. p4 compares case-insensitively.</summary>
    public static bool IsRemote(ClientInfo client, string localHost) =>
        client.Host is { Length: > 0 } host && !string.Equals(host, localHost, StringComparison.OrdinalIgnoreCase);

    private List<PickerItemViewModel> ToItems(IReadOnlyList<StreamInfo> streams)
    {
        var nodes = streams
            .OrderBy(stream => stream.Path, StringComparer.Ordinal)
            .Select(stream => new PickerItemViewModel(
                stream.Path,
                stream.Type,
                stream,
                string.Equals(stream.Path, Session.Client?.Stream, StringComparison.Ordinal)))
            .ToList();
        var byPath = nodes.ToDictionary(node => ((StreamInfo)node.Value).Path, StringComparer.Ordinal);
        var roots = new List<PickerItemViewModel>();
        foreach (var node in nodes)
        {
            var parent = ((StreamInfo)node.Value).Parent;
            if (parent is not null && byPath.TryGetValue(parent, out var parentNode)
                && !ReferenceEquals(parentNode, node))
            {
                parentNode.AddChild(node);
            }
            else
            {
                roots.Add(node);
            }
        }

        return roots;
    }

    private async Task PickWorkspaceAsync(PickerItemViewModel item)
    {
        if (item.IsCurrent || item.Value is not ClientInfo client || Session.Profile is not { } profile)
        {
            return;
        }

        await Session.SwitchAsync(profile, client.Name);
    }

    private async Task PickStreamAsync(PickerItemViewModel item)
    {
        if (item.IsCurrent || item.Value is not StreamInfo stream || Session.Context is not { Client: { } client } ctx
            || Session.Client?.Root is not { } root)
        {
            return;
        }

        if (!await _dialogs.ConfirmAsync("Switch stream", $"Switch workspace {client} to stream {stream.Path}?", "Switch"))
        {
            return;
        }

        try
        {
            await _queue.RunAsync($"Switching {client} to {stream.Path}", OperationLane.Write, async op =>
            {
                await _workspaces.SwitchStreamAsync(ctx, stream.Path, root, op.CancellationToken);
                return true;
            }, showInUi: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e) when (e is P4Exception or InvalidOperationException)
        {
            Log.SwitchFailed(_logger, stream.Path, e);
            await _dialogs.ShowErrorAsync("Could not switch stream", e.Message);
            return;
        }

        try
        {
            await Session.ReloadClientAsync();
        }
        catch (P4Exception e)
        {
            Log.SwitchFailed(_logger, stream.Path, e);
            await _dialogs.ShowErrorAsync("Switched, but could not reload the workspace", e.Message);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Finding changelist {Change} failed")]
        public static partial void FindFailed(ILogger logger, int change, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Loading {What} failed")]
        public static partial void LoadFailed(ILogger logger, string what, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Switching to stream {Stream} failed")]
        public static partial void SwitchFailed(ILogger logger, string stream, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Saving the picker options failed")]
        public static partial void SaveFailed(ILogger logger, Exception exception);
    }
}
