using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Settings;
using Workspace.ViewModels.Dialogs;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.TopBar;

/// <summary>Lists saved connections and removes them from settings.json. Result is true when closed.</summary>
public sealed partial class ManageConnectionsDialogViewModel : DialogViewModel<bool>
{
    private readonly ISettingsWriter _settings;
    private readonly ILogger<ManageConnectionsDialogViewModel> _logger;
    private ConnectionsState _state;

    public ManageConnectionsDialogViewModel(
        IOptionsMonitor<ConnectionsState> connections,
        ISettingsWriter settings,
        SessionViewModel session,
        ILogger<ManageConnectionsDialogViewModel> logger)
    {
        _settings = settings;
        _logger = logger;
        _state = connections.CurrentValue;
        var currentId = session.Profile?.Id;
        Connections = new ObservableCollection<SavedConnectionViewModel>(
            _state.Profiles.OrderBy(p => p.Port, StringComparer.OrdinalIgnoreCase)
                           .ThenBy(p => p.User, StringComparer.OrdinalIgnoreCase)
                           .Select(p => new SavedConnectionViewModel(p, p.Id == currentId)));
    }

    public override string Title => "Saved connections";

    public ObservableCollection<SavedConnectionViewModel> Connections { get; }

    public bool IsEmpty => Connections.Count == 0;

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [RelayCommand]
    private async Task RemoveAsync(SavedConnectionViewModel? row)
    {
        if (row is null || !row.CanRemove)
        {
            return;
        }

        var updated = ConnectionsStateUpdate.WithoutProfile(_state, row.Profile.Id);
        try
        {
            await _settings.UpdateSectionAsync(ConnectionsState.SectionName, updated, CoreJsonContext.Default.ConnectionsState,
                                               CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.SaveFailed(_logger, e);
            Error = $"Could not save settings: {e.Message}";
            return;
        }

        _state = updated;
        Error = null;
        Connections.Remove(row);
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private void Done() => Close(true);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove a saved connection")]
        public static partial void SaveFailed(ILogger logger, Exception exception);
    }
}
