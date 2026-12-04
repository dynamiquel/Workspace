using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// File document: paged history above, read-only code below. The local file or the head revision is
/// shown first; selecting a history row loads that revision. A newer click cancels the previous load, so the last
/// click always wins.
/// </summary>
public sealed partial class FileDocumentViewModel : ViewModelBase, IDocumentViewModel
{
    public const int PageSize = 50;
    public const double DefaultHistoryRatio = 0.35;
    private const double MinHistoryRatio = 0.15;
    private const double MaxHistoryRatio = 0.85;
    private static readonly TimeSpan RatioSaveDelay = TimeSpan.FromMilliseconds(500);

    private readonly string _fileName;
    private readonly string? _clientPath;
    private readonly string? _depotPath;
    private readonly string? _localPath;
    private readonly string? _serverType;
    private readonly bool _fromWorkspace;
    private readonly int? _openChange;
    private readonly SessionViewModel _session;
    private readonly IHistoryService _historyService;
    private readonly IContentService _contentService;
    private readonly IOperationQueue _queue;
    private readonly DocumentsViewModel _documents;
    private readonly IPlatformService _platform;
    private readonly IToastService _toasts;
    private readonly IOptionsMonitor<UiState> _uiState;
    private readonly ISettingsWriter _settings;
    private readonly TimeProvider _time;
    private readonly DocumentFactory _documentsFactory;
    private readonly ILogger<FileDocumentViewModel> _logger;
    private CancellationToken _lifetime;
    private CancellationTokenSource? _contentCts;
    private CancellationTokenSource? _ratioSaveCts;
    private bool _currentIsLocal;
    private bool _suppressRatioSave;
    private bool _disposed;

    public FileDocumentViewModel(
        string key,
        string fileName,
        string? clientPath,
        string? depotPath,
        string? localPath,
        string? serverType,
        bool fromWorkspace,
        int? openChange,
        SessionViewModel session,
        IHistoryService history,
        IContentService content,
        IOperationQueue queue,
        DocumentsViewModel documents,
        IPlatformService platform,
        IToastService toasts,
        IOptionsMonitor<UiState> uiState,
        IOptionsMonitor<P4Options> p4Options,
        ISettingsWriter settings,
        TimeProvider time,
        DocumentFactory documentsFactory,
        ILogger<FileDocumentViewModel> logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        Key = key;
        Title = fileName;
        _fileName = fileName;
        _clientPath = clientPath;
        _depotPath = depotPath;
        _localPath = localPath;
        _serverType = serverType;
        _fromWorkspace = fromWorkspace;
        _openChange = openChange;
        _session = session;
        _historyService = history;
        _contentService = content;
        _queue = queue;
        _documents = documents;
        _platform = platform;
        _toasts = toasts;
        _uiState = uiState;
        _settings = settings;
        _time = time;
        _documentsFactory = documentsFactory;
        _logger = logger;
        ToolTip = depotPath ?? clientPath ?? localPath;

        Code = new CodeViewModel(p4Options, fileName);
        History = new HistoryTableViewModel(LoadPageAsync, row => row.Rev, PageSize,
                                            e => Log.HistoryFailed(_logger, e))
        {
            ContextMenuBuilder = BuildRowMenu,
        };
        History.RowActivated += OnRowActivated;

        _suppressRatioSave = true;
        HistoryRatio = Math.Clamp(uiState.CurrentValue.FileDocumentHistoryRatio ?? DefaultHistoryRatio,
                                  MinHistoryRatio, MaxHistoryRatio);
        _suppressRatioSave = false;
    }

    public string Key { get; }

    public string Title { get; }

    public string? ToolTip { get; }

    /// <summary>The workspace path, used by the explorer to select the open file in both trees.</summary>
    public string? ClientPath => _clientPath;

    public string? DepotPath => _depotPath;

    public string? LocalPath => _localPath;

    [ObservableProperty]
    public partial bool IsPreview { get; set; }

    public CodeViewModel Code { get; }

    public HistoryTableViewModel History { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRevision))]
    [NotifyCanExecuteChangedFor(nameof(DiffPreviousCommand), nameof(DiffWorkspaceCommand))]
    public partial HistoryRow? SelectedRevision { get; private set; }

    public bool HasSelectedRevision => SelectedRevision is not null;

    public bool HasDepotPath => _depotPath is not null;

    public bool HasLocalPath => _localPath is not null;

    [ObservableProperty]
    public partial string ContentLabel { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsContentLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContentError))]
    public partial string? ContentError { get; private set; }

    public bool HasContentError => ContentError is not null;

    /// <summary>History height as a fraction of the document height; persisted in UiState.</summary>
    [ObservableProperty]
    public partial double HistoryRatio { get; set; } = DefaultHistoryRatio;

    partial void OnHistoryRatioChanged(double value)
    {
        var clamped = Math.Clamp(value, MinHistoryRatio, MaxHistoryRatio);
        if (Math.Abs(clamped - value) > 0.0001)
        {
            HistoryRatio = clamped;
            return;
        }

        if (!_suppressRatioSave)
        {
            ScheduleRatioSave();
        }
    }

    public async Task LoadAsync(CancellationToken ct)
    {
        _lifetime = ct;
        await Task.WhenAll(History.LoadAsync(ct), LoadInitialContentAsync(ct));
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        _lifetime = ct;
        await Task.WhenAll(History.LoadAsync(ct), RefreshContentAsync(ct));
    }

    public void Dispose()
    {
        _disposed = true;
        _contentCts?.Cancel();
        _ratioSaveCts?.Cancel();
        _ratioSaveCts?.Dispose();
        History.RowActivated -= OnRowActivated;
        History.Dispose();
    }

    /// <summary>Loads the revision clicked in the history table; safe to call again before the previous load ends.</summary>
    public async Task SelectRevisionAsync(HistoryRow row)
    {
        if (row.Rev is not { } rev)
        {
            return;
        }

        SelectedRevision = row;
        await LoadRevisionCoreAsync(row, rev);
    }

    [RelayCommand]
    private Task OpenInEditorAsync()
    {
        IsPreview = false;
        if (_localPath is { } localPath)
        {
            _platform.OpenInEditor(localPath, null);
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task CopyDepotPathAsync()
    {
        IsPreview = false;
        if (_depotPath is not { } depotPath)
        {
            return;
        }

        await _platform.CopyTextAsync(depotPath);
        _toasts.Show($"Copied {depotPath}", ToastKind.Success);
    }

    [RelayCommand(CanExecute = nameof(CanDiffPrevious))]
    private Task DiffPreviousAsync()
    {
        if (_depotPath is { } depotPath && SelectedRevision?.Rev is { } rev)
        {
            IsPreview = false;
            _documents.Open(_documentsFactory.CreateRevisionDiff(depotPath, _fileName, rev, _serverType), pin: false);
        }

        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanDiffWorkspace))]
    private Task DiffWorkspaceAsync()
    {
        if (_depotPath is { } depotPath && _localPath is { } localPath && SelectedRevision?.Rev is { } rev)
        {
            IsPreview = false;
            _documents.Open(
                _documentsFactory.CreateWorkspaceDiff(depotPath, _fileName, rev, localPath, _serverType, _openChange),
                pin: false);
        }

        return Task.CompletedTask;
    }

    private bool CanDiffPrevious() => _depotPath is not null && SelectedRevision?.Rev is > 1;

    private bool CanDiffWorkspace() => _depotPath is not null && _localPath is not null && SelectedRevision?.Rev is not null;

    private async Task LoadInitialContentAsync(CancellationToken ct)
    {
        if (_fromWorkspace && _localPath is { } localPath)
        {
            if (await TryLoadLocalAsync(localPath, ct))
            {
                return;
            }
        }

        if (_depotPath is { } depotPath)
        {
            await LoadRevisionCoreAsync(null, null, depotPath + "#head", "Head revision", ct);
            return;
        }

        ContentLabel = "No content";
        ContentError = "This file is not in the depot and has no local copy to show.";
    }

    private async Task RefreshContentAsync(CancellationToken ct)
    {
        if (SelectedRevision is { Rev: { } rev } row)
        {
            await LoadRevisionCoreAsync(row, rev, null, null, ct);
            return;
        }

        if (_depotPath is null)
        {
            await LoadInitialContentAsync(ct);
            return;
        }

        if (_currentIsLocal && _localPath is { } localPath && await TryLoadLocalAsync(localPath, ct))
        {
            return;
        }

        await LoadRevisionCoreAsync(null, null, _depotPath + "#head", "Head revision", ct);
    }

    private async Task<bool> TryLoadLocalAsync(string localPath, CancellationToken ct)
    {
        var cts = BeginContentLoad();
        try
        {
            var bytes = await _queue.RunAsync($"Reading {_fileName}", OperationLane.Read,
                op => _contentService.GetLocalBytesAsync(localPath, op.CancellationToken), cts.Token);
            if (!IsCurrent(cts))
            {
                return true;
            }

            ContentLabel = "Local file";
            await Code.SetContentAsync(_fileName, bytes, _serverType, null, cts.Token);
            if (!IsCurrent(cts))
            {
                return true;
            }

            _currentIsLocal = true;
            ContentError = null;
            return true;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or IOException)
        {
            Log.LocalReadFailed(_logger, localPath, e);
            return false;
        }
        catch (Exception e)
        {
            if (IsCurrent(cts))
            {
                ContentError = e.Message;
                Log.ContentFailed(_logger, localPath, e);
            }

            return true;
        }
        finally
        {
            FinishContentLoad(cts);
        }
    }

    private async Task LoadRevisionCoreAsync(
        HistoryRow? row, int? revision, string? explicitSpec = null, string? label = null, CancellationToken ct = default)
    {
        if (_disposed || (explicitSpec is null && (_depotPath is null || revision is null)))
        {
            return;
        }

        var token = ct == default ? _lifetime : ct;
        var cts = BeginContentLoad(token);
        var spec = explicitSpec ?? $"{_depotPath}#{revision}";
        var revisionLabel = label ?? $"Revision #{revision}";
        try
        {
            var bytes = await _queue.RunAsync($"Loading {_fileName} #{revision}", OperationLane.Read,
                op => _contentService.GetRevisionBytesAsync(RequireContext(), spec, op.CancellationToken), cts.Token);
            if (!IsCurrent(cts))
            {
                return;
            }

            ContentLabel = revisionLabel;
            await Code.SetContentAsync(_fileName, bytes, row?.Type ?? _serverType, row?.Digest, cts.Token);
            if (!IsCurrent(cts))
            {
                return;
            }

            _currentIsLocal = false;
            ContentError = null;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (IsCurrent(cts))
            {
                ContentError = e.Message;
                Log.ContentFailed(_logger, spec, e);
            }
        }
        finally
        {
            FinishContentLoad(cts);
        }
    }

    private async Task<IReadOnlyList<HistoryRow>> LoadPageAsync(int? beforeRev, CancellationToken ct)
    {
        if (_disposed || _depotPath is not { } depotPath || _session.Context is not { } ctx)
        {
            return [];
        }

        var revisions = await _queue.RunAsync($"Reading history for {_fileName}", OperationLane.Read,
            op => _historyService.GetFileHistoryAsync(ctx, depotPath, beforeRev, PageSize, op.CancellationToken), ct);
        return
        [
            .. revisions.Select(revision => new HistoryRow(
                revision.Change, revision.Rev, revision.Time, revision.User, revision.Action,
                revision.Description, revision.Type, revision.Digest, revision.FileSize)),
        ];
    }

    private void OnRowActivated(object? sender, HistoryRow row)
    {
        // Selecting a revision is interaction, so a preview tab survives the load.
        IsPreview = false;
        _ = SelectRevisionAsync(row);
    }

    private IReadOnlyList<MenuItemViewModel> BuildRowMenu(HistoryRow row) =>
    [
        new("Copy CL number", new AsyncRelayCommand(() => CopyChangeAsync(row.Change))),
    ];

    [RelayCommand]
    private async Task CopyChangeAsync(int change)
    {
        await _platform.CopyTextAsync(change.ToString(CultureInfo.InvariantCulture));
        _toasts.Show($"Copied {change}", ToastKind.Success);
    }

    private CancellationTokenSource BeginContentLoad(CancellationToken lifetime = default)
    {
        _contentCts?.Cancel();
        var token = lifetime == default ? _lifetime : lifetime;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        _contentCts = cts;
        IsContentLoading = true;
        ContentError = null;
        return cts;
    }

    private bool IsCurrent(CancellationTokenSource cts) => !_disposed && ReferenceEquals(_contentCts, cts);

    private void FinishContentLoad(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_contentCts, cts))
        {
            _contentCts = null;
            IsContentLoading = false;
        }

        cts.Dispose();
    }

    private P4Context RequireContext() =>
        _session.Context ?? throw new InvalidOperationException("Not connected to a Perforce server.");

    private void ScheduleRatioSave()
    {
        _ratioSaveCts?.Cancel();
        _ratioSaveCts?.Dispose();
        var cts = _ratioSaveCts = new CancellationTokenSource();
        _ = SaveRatioAfterDelayAsync(cts);
    }

    private async Task SaveRatioAfterDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(RatioSaveDelay, _time, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cts != _ratioSaveCts || _disposed)
        {
            return;
        }

        var current = _uiState.CurrentValue;
        var state = new UiState
        {
            WindowX = current.WindowX,
            WindowY = current.WindowY,
            WindowWidth = current.WindowWidth,
            WindowHeight = current.WindowHeight,
            WindowMaximized = current.WindowMaximized,
            SidePanelWidth = current.SidePanelWidth,
            SidePanelCollapsed = current.SidePanelCollapsed,
            LogPanelHeight = current.LogPanelHeight,
            LogPanelVisible = current.LogPanelVisible,
            ActiveActivity = current.ActiveActivity,
            ExplorerMode = current.ExplorerMode,
            ShowLocalOnlyFiles = current.ShowLocalOnlyFiles,
            FileDocumentHistoryRatio = HistoryRatio,
            PinnedDocumentKeys = [.. current.PinnedDocumentKeys],
        };

        try
        {
            await _settings.UpdateSectionAsync(UiState.SectionName, state, CoreJsonContext.Default.UiState, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.SaveRatioFailed(_logger, e);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "File history failed to load")]
        public static partial void HistoryFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not load content for {Path}")]
        public static partial void ContentFailed(ILogger logger, string path, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read local file {Path}; showing the depot revision")]
        public static partial void LocalReadFailed(ILogger logger, string path, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the file document split")]
        public static partial void SaveRatioFailed(ILogger logger, Exception exception);
    }
}
