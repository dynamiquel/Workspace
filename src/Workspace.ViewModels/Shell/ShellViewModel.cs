using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Settings;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Explorer;
using Workspace.ViewModels.Extensions;
using Workspace.ViewModels.Logging;
using Workspace.ViewModels.Pending;
using Workspace.ViewModels.Session;
using Workspace.ViewModels.Submitted;
using Workspace.ViewModels.Toasts;
using Workspace.ViewModels.TopBar;

namespace Workspace.ViewModels.Shell;

/// <summary>Main window: top bar, activity bar, side panel, documents, log panel and status bar. UI-thread only.</summary>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    public const double DefaultSidePanelWidth = 300;
    public const double MinSidePanelWidth = 160;
    public const double DefaultLogPanelHeight = 200;
    public const double MinLogPanelHeight = 80;

    internal static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> LayoutProperties =
    [
        nameof(ActiveActivity), nameof(SidePanelCollapsed), nameof(SidePanelWidth), nameof(LogPanelVisible), nameof(LogPanelHeight),
    ];

    private readonly IOptionsMonitor<UiState> _uiState;
    private readonly ISettingsWriter _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<ShellViewModel> _logger;
    private readonly ToolMenuBuilder _tools;
    private CancellationTokenSource? _pendingSave;
    private bool _restored;

    public ShellViewModel(
        DocumentsViewModel documents,
        TopBarViewModel topBar,
        StatusBarViewModel statusBar,
        LogViewModel log,
        ExplorerViewModel explorer,
        PendingPanelViewModel pendingPanel,
        SubmittedPanelViewModel submittedPanel,
        ToolMenuBuilder tools,
        SessionViewModel session,
        ToastsViewModel toasts,
        IOptionsMonitor<UiState> uiState,
        ISettingsWriter settings,
        TimeProvider time,
        ILogger<ShellViewModel> logger)
    {
        Documents = documents;
        TopBar = topBar;
        StatusBar = statusBar;
        Log = log;
        Explorer = explorer;
        PendingPanel = pendingPanel;
        SubmittedPanel = submittedPanel;
        _tools = tools;
        Session = session;
        Toasts = toasts;
        _uiState = uiState;
        _settings = settings;
        _time = time;
        _logger = logger;

        var state = uiState.CurrentValue;
        ActiveActivity = ParseActivity(state.ActiveActivity);
        SidePanelCollapsed = state.SidePanelCollapsed;
        SidePanelWidth = state.SidePanelWidth is { } width && width >= MinSidePanelWidth ? width : DefaultSidePanelWidth;
        LogPanelVisible = state.LogPanelVisible;
        LogPanelHeight = state.LogPanelHeight is { } height && height >= MinLogPanelHeight ? height : DefaultLogPanelHeight;
        if (state is { WindowWidth: > 0, WindowHeight: > 0 })
        {
            WindowBounds = new WindowBounds(state.WindowX, state.WindowY, state.WindowWidth.Value, state.WindowHeight.Value, state.WindowMaximized);
        }

        tools.OutputRequested += OnToolOutputRequested;
        explorer.PropertyChanged += OnExplorerPropertyChanged;
        _restored = true;
    }

    public string Title => "Workspace";

    public DocumentsViewModel Documents { get; }

    public TopBarViewModel TopBar { get; }

    public StatusBarViewModel StatusBar { get; }

    public LogViewModel Log { get; }

    public ExplorerViewModel Explorer { get; }

    public SessionViewModel Session { get; }

    public ToastsViewModel Toasts { get; }

    public PendingPanelViewModel PendingPanel { get; }

    public SubmittedPanelViewModel SubmittedPanel { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExplorerActive), nameof(IsDepotActive), nameof(IsWorkspaceActive),
                               nameof(IsPendingActive), nameof(IsSubmittedActive))]
    public partial ShellActivity ActiveActivity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExplorerActive), nameof(IsDepotActive), nameof(IsWorkspaceActive),
                               nameof(IsPendingActive), nameof(IsSubmittedActive))]
    public partial bool SidePanelCollapsed { get; set; }

    [ObservableProperty]
    public partial double SidePanelWidth { get; set; }

    [ObservableProperty]
    public partial bool LogPanelVisible { get; set; }

    [ObservableProperty]
    public partial double LogPanelHeight { get; set; }

    /// <summary>Saved placement; the window reports changes through <see cref="UpdateWindowBounds"/>.</summary>
    public WindowBounds? WindowBounds { get; private set; }

    public bool IsExplorerActive => IsShowing(ShellActivity.Depot) || IsShowing(ShellActivity.Workspace);

    public bool IsDepotActive => IsShowing(ShellActivity.Depot);

    public bool IsWorkspaceActive => IsShowing(ShellActivity.Workspace);

    public bool IsPendingActive => IsShowing(ShellActivity.Pending);

    public bool IsSubmittedActive => IsShowing(ShellActivity.Submitted);

    /// <summary>Loads extensions alongside the first connect, then the explorer's first tree level.</summary>
    public async Task StartAsync()
    {
        await Task.WhenAll(_tools.LoadAsync(), Session.StartAsync());
        await SyncExplorerModeAsync();
        await Explorer.LoadAsync();
        await PendingPanel.StartAsync();
        await SubmittedPanel.StartAsync();
        await StatusBar.RefreshAsync();
    }

    /// <summary>Activity bar click: clicking the visible activity collapses the side panel.</summary>
    [RelayCommand]
    private void SelectActivity(ShellActivity activity)
    {
        if (IsShowing(activity))
        {
            SidePanelCollapsed = true;
            return;
        }

        ShowActivity(activity);
    }

    /// <summary>Keyboard shortcut: always shows the activity.</summary>
    [RelayCommand]
    private void ShowActivity(ShellActivity activity)
    {
        ActiveActivity = activity;
        SidePanelCollapsed = false;
    }

    [RelayCommand]
    private void ToggleLogPanel() => LogPanelVisible = !LogPanelVisible;

    [RelayCommand]
    private Task RefreshAsync() => TopBar.RefreshCommand.ExecuteAsync(null);

    /// <summary>Records placement without a write; it is saved with the rest of the layout on close.</summary>
    public void UpdateWindowBounds(WindowBounds bounds) => WindowBounds = bounds;

    /// <summary>Writes the layout now, replacing any pending debounced write.</summary>
    public async Task SaveLayoutAsync()
    {
        CancelPendingSave();
        await WriteLayoutAsync();
    }

    public void Dispose()
    {
        CancelPendingSave();
        _tools.OutputRequested -= OnToolOutputRequested;
        Explorer.PropertyChanged -= OnExplorerPropertyChanged;
        Explorer.Dispose();
        PendingPanel.Dispose();
        SubmittedPanel.Dispose();
        TopBar.Dispose();
        StatusBar.Dispose();
        Log.Dispose();
        Documents.Dispose();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_restored && e.PropertyName is { } name && LayoutProperties.Contains(name))
        {
            ScheduleSave();
        }
    }

    private void OnToolOutputRequested(object? sender, EventArgs e) => LogPanelVisible = true;

    private void OnExplorerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.Mode) && _restored)
        {
            ActiveActivity = Explorer.Mode == ExplorerMode.Workspace ? ShellActivity.Workspace : ShellActivity.Depot;
        }

        if (_restored && e.PropertyName is nameof(ExplorerViewModel.Mode) or nameof(ExplorerViewModel.ShowLocalOnlyFiles))
        {
            ScheduleSave();
        }
    }

    partial void OnActiveActivityChanged(ShellActivity value)
    {
        if (value is ShellActivity.Depot or ShellActivity.Workspace)
        {
            _ = SetExplorerModeAsync(value == ShellActivity.Workspace ? ExplorerMode.Workspace : ExplorerMode.Depot);
        }
    }

    private async Task SetExplorerModeAsync(ExplorerMode mode)
    {
        if (Explorer.Mode != mode)
        {
            await Explorer.SetModeCommand.ExecuteAsync(mode);
        }
    }

    private Task SyncExplorerModeAsync() => ActiveActivity switch
    {
        ShellActivity.Depot => SetExplorerModeAsync(ExplorerMode.Depot),
        ShellActivity.Workspace => SetExplorerModeAsync(ExplorerMode.Workspace),
        _ => Task.CompletedTask,
    };

    private static ShellActivity ParseActivity(string? value) =>
        // Older settings stored one Explorer activity; it opens the depot view now.
        value is not null && Enum.TryParse<ShellActivity>(value, ignoreCase: true, out var activity)
            ? activity
            : ShellActivity.Depot;

    private bool IsShowing(ShellActivity activity) => ActiveActivity == activity && !SidePanelCollapsed;

    private void ScheduleSave()
    {
        CancelPendingSave();
        var cts = _pendingSave = new CancellationTokenSource();
        _ = SaveAfterDelayAsync(cts.Token);
    }

    private async Task SaveAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(SaveDelay, _time, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await WriteLayoutAsync();
    }

    private void CancelPendingSave()
    {
        _pendingSave?.Cancel();
        _pendingSave?.Dispose();
        _pendingSave = null;
    }

    private async Task WriteLayoutAsync()
    {
        var current = _uiState.CurrentValue;
        var state = new UiState
        {
            WindowX = WindowBounds?.X ?? current.WindowX,
            WindowY = WindowBounds?.Y ?? current.WindowY,
            WindowWidth = WindowBounds?.Width ?? current.WindowWidth,
            WindowHeight = WindowBounds?.Height ?? current.WindowHeight,
            WindowMaximized = WindowBounds?.Maximized ?? current.WindowMaximized,
            SidePanelWidth = SidePanelWidth,
            SidePanelCollapsed = SidePanelCollapsed,
            LogPanelHeight = LogPanelHeight,
            LogPanelVisible = LogPanelVisible,
            ActiveActivity = ActiveActivity.ToString(),
            ExplorerMode = Explorer.Mode.ToString(),
            ShowLocalOnlyFiles = Explorer.ShowLocalOnlyFiles,
            FileDocumentHistoryRatio = current.FileDocumentHistoryRatio,
            PinnedDocumentKeys = [.. current.PinnedDocumentKeys],
        };

        try
        {
            await _settings.UpdateSectionAsync(UiState.SectionName, state, CoreJsonContext.Default.UiState, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShellLog.SaveFailed(_logger, e);
        }
    }

    private static partial class ShellLog
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the window layout")]
        public static partial void SaveFailed(ILogger logger, Exception exception);
    }
}
