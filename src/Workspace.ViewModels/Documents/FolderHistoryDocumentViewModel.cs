using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Menus;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Documents;

/// <summary>Folder history: submitted changelists touching a folder, paged 50 at a time.</summary>
public sealed partial class FolderHistoryDocumentViewModel : ViewModelBase, IDocumentViewModel
{
    public const int PageSize = 50;

    private readonly string _clientDirPath;
    private readonly SessionViewModel _session;
    private readonly IHistoryService _history;
    private readonly IOperationQueue _queue;
    private readonly DocumentsViewModel _documents;
    private readonly IPlatformService _platform;
    private readonly IToastService _toasts;
    private readonly DocumentFactory _documentsFactory;
    private readonly ILogger<FolderHistoryDocumentViewModel> _logger;
    private bool _disposed;

    public FolderHistoryDocumentViewModel(
        string clientDirPath,
        string title,
        string? depotDirPath,
        SessionViewModel session,
        IHistoryService history,
        IOperationQueue queue,
        DocumentsViewModel documents,
        IPlatformService platform,
        IToastService toasts,
        DocumentFactory documentsFactory,
        ILogger<FolderHistoryDocumentViewModel> logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientDirPath);
        _clientDirPath = clientDirPath;
        _session = session;
        _history = history;
        _queue = queue;
        _documents = documents;
        _platform = platform;
        _toasts = toasts;
        _documentsFactory = documentsFactory;
        _logger = logger;

        Key = $"folder-history:{clientDirPath}";
        Title = $"History: {title}";
        ToolTip = depotDirPath ?? clientDirPath;
        History = new HistoryTableViewModel(LoadPageAsync, row => row.Change, PageSize,
                                            e => Log.HistoryFailed(_logger, e))
        {
            ContextMenuBuilder = BuildRowMenu,
        };
        History.RowActivated += OnRowActivated;
    }

    public string Key { get; }

    public string Title { get; }

    public string? ToolTip { get; }

    [ObservableProperty]
    public partial bool IsPreview { get; set; }

    public HistoryTableViewModel History { get; }

    public Task LoadAsync(CancellationToken ct) => History.LoadAsync(ct);

    public Task RefreshAsync(CancellationToken ct) => History.LoadAsync(ct);

    public void Dispose()
    {
        _disposed = true;
        History.RowActivated -= OnRowActivated;
        History.Dispose();
    }

    private async Task<IReadOnlyList<HistoryRow>> LoadPageAsync(int? beforeChange, CancellationToken ct)
    {
        if (_disposed || _session.Context is not { } ctx)
        {
            return [];
        }

        var changes = await _queue.RunAsync($"Reading history for {_clientDirPath}", OperationLane.Read,
            op => _history.GetFolderHistoryAsync(ctx, _clientDirPath, beforeChange, PageSize, op.CancellationToken), ct);
        return [.. changes.Select(ToRow)];
    }

    private static HistoryRow ToRow(ChangelistSummary change) =>
        new(change.Number, null, change.Time, change.User, "", change.Description);

    private void OnRowActivated(object? sender, HistoryRow row)
    {
        // Interacting with a preview document pins it.
        IsPreview = false;
        _documents.Open(_documentsFactory.CreateSubmittedChangelist(row.Change), pin: false);
    }

    private IReadOnlyList<MenuItemViewModel> BuildRowMenu(HistoryRow row) =>
    [
        new("Copy CL number", new AsyncRelayCommand(() => CopyChangeAsync(row.Change))),
    ];

    [RelayCommand]
    private async Task CopyChangeAsync(int change)
    {
        await _platform.CopyTextAsync(change.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _toasts.Show($"Copied {change}", ToastKind.Success);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Folder history failed to load")]
        public static partial void HistoryFailed(ILogger logger, Exception exception);
    }
}
