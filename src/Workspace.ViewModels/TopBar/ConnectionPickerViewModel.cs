using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.TopBar;

/// <summary>
/// The connection menu (top bar and status bar): saved connections with the current one checked, then
/// "New connection..." and "Manage...". UI-thread only.
/// </summary>
public sealed partial class ConnectionPickerViewModel : ViewModelBase, IDisposable
{
    private readonly SessionViewModel _session;
    private readonly IOptionsMonitor<ConnectionsState> _connections;
    private readonly IUiDispatcher _dispatcher;
    private readonly IDialogService _dialogs;
    private readonly Func<ManageConnectionsDialogViewModel> _manageDialog;
    private readonly IDisposable? _subscription;

    public ConnectionPickerViewModel(
        SessionViewModel session,
        IOptionsMonitor<ConnectionsState> connections,
        IUiDispatcher dispatcher,
        IDialogService dialogs,
        Func<ManageConnectionsDialogViewModel> manageDialog)
    {
        _session = session;
        _connections = connections;
        _dispatcher = dispatcher;
        _dialogs = dialogs;
        _manageDialog = manageDialog;
        _subscription = connections.OnChange(_ => dispatcher.Post(Rebuild));
        session.PropertyChanged += OnSessionPropertyChanged;
        Rebuild();
    }

    public SessionViewModel Session => _session;

    [ObservableProperty]
    public partial IReadOnlyList<MenuItemViewModel> Items { get; private set; } = [];

    public void Dispose()
    {
        _subscription?.Dispose();
        _session.PropertyChanged -= OnSessionPropertyChanged;
    }

    [RelayCommand]
    private async Task ManageAsync()
    {
        await _dialogs.ShowAsync<bool>(_manageDialog());
        Rebuild();
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SessionViewModel.Profile) or nameof(SessionViewModel.State))
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        var currentId = _session.Profile?.Id;
        var items = new List<MenuItemViewModel>();
        foreach (var profile in _connections.CurrentValue.Profiles.OrderBy(p => p.Port, StringComparer.OrdinalIgnoreCase)
                                                                   .ThenBy(p => p.User, StringComparer.OrdinalIgnoreCase))
        {
            var selected = ConnectionsStateUpdate.Copy(profile);
            items.Add(new MenuItemViewModel($"{profile.User}@{profile.Port}", new AsyncRelayCommand(() => SelectAsync(selected)),
                                            profile.LastClient is { } client ? $"Workspace {client}" : null,
                                            isChecked: profile.Id == currentId));
        }

        if (items.Count > 0)
        {
            items.Add(MenuItemViewModel.Separator());
        }

        items.Add(new MenuItemViewModel("New connection...", _session.NewConnectionCommand));
        items.Add(new MenuItemViewModel("Manage...", ManageCommand, isEnabled: _connections.CurrentValue.Profiles.Count > 0));
        Items = items;
    }

    private Task SelectAsync(ConnectionProfile profile)
    {
        if (profile.Id == _session.Profile?.Id && (_session.IsReady || _session.IsConnecting))
        {
            return Task.CompletedTask;
        }

        return _session.SwitchAsync(profile, profile.LastClient);
    }
}
