using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Workspace.Core.Models;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Documents;

/// <summary>Submitted CL document: read-only header and file list; a file opens its revision diff.</summary>
public sealed partial class SubmittedChangelistDocumentViewModel : ViewModelBase, IDocumentViewModel
{
    private readonly IChangelistService _changelists;
    private readonly IOperationQueue _queue;
    private readonly DocumentsViewModel _documents;
    private readonly DocumentFactory _documentsFactory;
    private readonly IPlatformService _platform;
    private readonly IToastService _toasts;
    private readonly SessionViewModel _session;
    private readonly ILogger<SubmittedChangelistDocumentViewModel> _logger;
    private bool _disposed;

    public SubmittedChangelistDocumentViewModel(
        int change,
        IChangelistService changelists,
        IOperationQueue queue,
        DocumentsViewModel documents,
        DocumentFactory documentsFactory,
        IPlatformService platform,
        IToastService toasts,
        SessionViewModel session,
        ILogger<SubmittedChangelistDocumentViewModel> logger)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        Change = change;
        _changelists = changelists;
        _queue = queue;
        _documents = documents;
        _documentsFactory = documentsFactory;
        _platform = platform;
        _toasts = toasts;
        _session = session;
        _logger = logger;
        Key = $"cl:{change}";
        Title = $"Change {change.ToString(CultureInfo.InvariantCulture)}";
        Files.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(ShowEmpty));
        };
    }

    public string Key { get; }

    public string Title { get; }

    public int Change { get; }

    [ObservableProperty]
    public partial string? ToolTip { get; private set; }

    [ObservableProperty]
    public partial bool IsPreview { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description), nameof(UserText), nameof(ClientText), nameof(DateText), nameof(NumberText), nameof(ToolTip))]
    public partial SubmittedChangelist? Submitted { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    public ObservableCollection<SubmittedFileRowViewModel> Files { get; } = [];

    public bool HasFiles => Files.Count > 0;

    public bool ShowEmpty => !IsLoading && !HasError && Files.Count == 0;

    public string NumberText => Change.ToString(CultureInfo.InvariantCulture);

    public string Description => Submitted?.Summary.Description is { Length: > 0 } description
        ? description
        : "(no description)";

    public string UserText => Submitted?.Summary.User ?? "";

    public string ClientText => Submitted?.Summary.Client ?? "";

    public string DateText => Submitted is { } submitted
        ? submitted.Summary.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture)
        : "";

    public async Task LoadAsync(CancellationToken ct) => await LoadCoreAsync(ct);

    public Task RefreshAsync(CancellationToken ct) => LoadCoreAsync(ct);

    public void Dispose() => _disposed = true;

    [RelayCommand]
    private async Task CopyNumberAsync()
    {
        IsPreview = false;
        await _platform.CopyTextAsync(NumberText);
        _toasts.Show($"Copied {NumberText}", ToastKind.Success);
    }

    [RelayCommand]
    private void Close() => _documents.Close(this);

    /// <summary>Opens #rev-1 vs #rev; adds start from an empty left side and deletes end with an empty right side.</summary>
    public void OpenFile(SubmittedFileRowViewModel row, bool pin)
    {
        ArgumentNullException.ThrowIfNull(row);
        IsPreview = false;
        _documents.Open(
            _documentsFactory.CreateSubmittedFileDiff(row.DepotPath, row.FileName, row.Rev, row.Action, row.File.Type),
            pin);
    }

    private async Task LoadCoreAsync(CancellationToken ct)
    {
        if (_disposed || _session.Context is not { } ctx)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var submitted = await _queue.RunAsync($"Loading changelist {Change}", OperationLane.Read,
                op => _changelists.DescribeSubmittedAsync(ctx, Change, op.CancellationToken), ct);
            if (_disposed)
            {
                return;
            }

            Submitted = submitted;
            ToolTip = submitted.Summary.Description;
            Files.Clear();
            foreach (var file in submitted.Files)
            {
                Files.Add(new SubmittedFileRowViewModel(file));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (!_disposed)
            {
                ErrorMessage = e.Message;
                Log.LoadFailed(_logger, Change, e);
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(ShowEmpty));
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not load submitted changelist {Change}")]
        public static partial void LoadFailed(ILogger logger, int change, Exception exception);
    }
}
