using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core.Backend;
using Workspace.Core.Diff;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Text;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// The diff document: have vs working for opened files, have vs shelf for shelved files, or two
/// revisions. The right side is writable only when it is the working file of an opened file; it is then an editable
/// buffer that <see cref="SaveAsync"/> writes back.
/// </summary>
public sealed partial class DiffDocumentViewModel : ViewModelBase, IDocumentViewModel, IUnsavedChangesDocument
{
    private readonly string _title;
    private readonly string? _depotPath;
    private readonly string? _localPath;
    private readonly string? _leftSpec;
    private readonly string? _rightSpec;
    private readonly bool _rightIsWorking;
    private readonly int? _change;
    private readonly bool _fileIsOpened;
    private readonly string? _serverType;
    private readonly string _leftTitle;
    private readonly string _rightTitle;
    private readonly SessionViewModel _session;
    private readonly IContentService _content;
    private readonly IChangelistService _changelists;
    private readonly IOperationQueue _queue;
    private readonly DocumentsViewModel _documents;
    private readonly IPlatformService _platform;
    private readonly IToastService _toasts;
    private readonly IDialogService _dialogs;
    private readonly IOptionsMonitor<P4Options> _options;
    private readonly ILogger<DiffDocumentViewModel> _logger;
    private CancellationToken _lifetime;
    private CancellationTokenSource? _loadCts;
    private byte[] _leftBytes = [];
    private byte[] _rightBytes = [];
    private bool _disposed;
    private bool _discardEdits;

    public DiffDocumentViewModel(
        string key,
        string title,
        string fileName,
        string? depotPath,
        string? localPath,
        string? leftSpec,
        string? rightSpec,
        bool rightIsWorking,
        int? change,
        bool fileIsOpened,
        string? serverType,
        string leftTitle,
        string rightTitle,
        SessionViewModel session,
        IContentService content,
        IChangelistService changelists,
        IDiffService diff,
        IOperationQueue queue,
        DocumentsViewModel documents,
        IPlatformService platform,
        IToastService toasts,
        IDialogService dialogs,
        IOptionsMonitor<P4Options> options,
        ILogger<DiffDocumentViewModel> logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        Key = key;
        _title = title;
        FileName = fileName;
        _depotPath = depotPath;
        _localPath = localPath;
        _leftSpec = leftSpec;
        _rightSpec = rightSpec;
        _rightIsWorking = rightIsWorking;
        _change = change;
        _fileIsOpened = fileIsOpened;
        _serverType = serverType;
        _leftTitle = leftTitle;
        _rightTitle = rightTitle;
        _session = session;
        _content = content;
        _changelists = changelists;
        _queue = queue;
        _documents = documents;
        _platform = platform;
        _toasts = toasts;
        _dialogs = dialogs;
        _options = options;
        _logger = logger;
        ToolTip = depotPath ?? localPath;

        Diff = new DiffViewModel(diff, options);
        Diff.SaveRequested += OnSaveRequested;
        Diff.PropertyChanged += OnDiffPropertyChanged;
    }

    public string Key { get; }

    /// <summary>The tab title; a leading dot marks unsaved edits.</summary>
    public string Title => Diff.IsDirty ? "\u25CF " + _title : _title;

    public bool HasUnsavedChanges => Diff.IsDirty && !_discardEdits && !_disposed;

    public string? ToolTip { get; }

    public string FileName { get; }

    [ObservableProperty]
    public partial bool IsPreview { get; set; }

    public DiffViewModel Diff { get; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    [ObservableProperty]
    public partial bool IsBinary { get; private set; }

    [ObservableProperty]
    public partial string BinarySummary { get; private set; } = "";

    public bool CanRevertFile => _fileIsOpened && _change is not null && _depotPath is not null;

    public bool HasLocalPath => _localPath is not null;

    public bool HasDepotPath => _depotPath is not null;

    public bool HasDiffTool => !string.IsNullOrWhiteSpace(_options.CurrentValue.DiffToolCommand);

    public async Task LoadAsync(CancellationToken ct)
    {
        _lifetime = ct;
        await LoadCoreAsync(ct);
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        if (HasUnsavedChanges
            && !await _dialogs.ConfirmAsync("Refresh", $"Discard your unsaved changes to {FileName} and reload it?",
                                            "Discard and reload", destructive: true))
        {
            return;
        }

        await LoadCoreAsync(ct);
    }

    public Task<bool> ConfirmCloseAsync() => _dialogs.ConfirmAsync(
        "Unsaved changes", $"{FileName} has unsaved changes. Close it and discard them?", "Discard", destructive: true);

    public void Dispose()
    {
        _disposed = true;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        Diff.SaveRequested -= OnSaveRequested;
        Diff.PropertyChanged -= OnDiffPropertyChanged;
    }

    private void OnDiffPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiffViewModel.IsDirty))
        {
            OnPropertyChanged(nameof(Title));
        }
    }

    [RelayCommand]
    private Task OpenInEditorAsync()
    {
        if (_localPath is { } localPath)
        {
            _platform.OpenInEditor(localPath, null);
        }

        return Task.CompletedTask;
    }

    /// <summary>Copies both loaded sides to temp files; a working-file right side opens in place so edits land.</summary>
    [RelayCommand(CanExecute = nameof(HasDiffTool))]
    private async Task OpenInDiffToolAsync()
    {
        try
        {
            var left = await _content.WriteTempCopyAsync(FileName, _leftBytes, _lifetime);
            var right = _rightIsWorking && _localPath is { } localPath
                ? localPath
                : await _content.WriteTempCopyAsync(FileName, _rightBytes, _lifetime);
            _platform.OpenInDiffTool(left, right);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowErrorAsync("Open in diff tool", e.Message);
        }
    }

    [RelayCommand]
    private async Task CopyDepotPathAsync()
    {
        if (_depotPath is not { } depotPath)
        {
            return;
        }

        await _platform.CopyTextAsync(depotPath);
        _toasts.Show($"Copied {depotPath}", ToastKind.Success);
    }

    [RelayCommand(CanExecute = nameof(CanRevertFile))]
    private Task RevertFileAsync() => RevertFileCoreAsync(unchangedOnly: false);

    [RelayCommand(CanExecute = nameof(CanRevertFile))]
    private Task RevertIfUnchangedAsync() => RevertFileCoreAsync(unchangedOnly: true);

    private async Task LoadCoreAsync(CancellationToken ct)
    {
        if (_disposed || _session.Context is not { } ctx)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = _loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var leftTask = LoadRevisionAsync(ctx, _leftSpec, "Reading the base revision", cts.Token);
            var rightTask = _rightIsWorking
                ? LoadLocalAsync(cts.Token)
                : LoadRevisionAsync(ctx, _rightSpec, "Reading the shelved revision", cts.Token);
            await Task.WhenAll(leftTask, rightTask);
            if (cts.IsCancellationRequested || !ReferenceEquals(_loadCts, cts))
            {
                return;
            }

            _leftBytes = await leftTask;
            _rightBytes = await rightTask;
            if (IsBinaryContent(_leftBytes, _rightBytes))
            {
                IsBinary = true;
                BinarySummary = $"Binary file. {Describe(_leftBytes)} vs {Describe(_rightBytes)}.";
                return;
            }

            IsBinary = false;
            await Diff.LoadAsync(
                FileName, _leftBytes, _rightBytes, _rightIsWorking && _fileIsOpened,
                _leftTitle, _rightTitle, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (!_disposed)
            {
                ErrorMessage = e.Message;
                Log.LoadFailed(_logger, Key, e);
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                _loadCts = null;
                IsLoading = false;
            }

            cts.Dispose();
        }
    }

    private Task<byte[]> LoadRevisionAsync(P4Context ctx, string? spec, string title, CancellationToken ct) =>
        spec is null
            ? Task.FromResult(Array.Empty<byte>())
            : _queue.RunAsync(title, OperationLane.Read,
                op => _content.GetRevisionBytesAsync(ctx, spec, op.CancellationToken), ct);

    private Task<byte[]> LoadLocalAsync(CancellationToken ct) =>
        _localPath is null
            ? Task.FromResult(Array.Empty<byte>())
            : _queue.RunAsync("Reading the working file", OperationLane.Read,
                op => _content.GetLocalBytesAsync(_localPath, op.CancellationToken), ct);

    private void OnSaveRequested(object? sender, EventArgs e) => _ = SaveGuardedAsync();

    private async Task SaveGuardedAsync()
    {
        try
        {
            await SaveAsync(_lifetime);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.SaveFailed(_logger, Key, e);
            await _dialogs.ShowErrorAsync("Save", e.Message);
        }
    }

    /// <summary>Reverts one hunk in the buffer and saves the working file.</summary>
    public async Task RevertHunkAsync(Hunk hunk, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(hunk);
        await Diff.RevertHunkAsync(hunk.Index);
        await SaveAsync(ct);
    }

    /// <summary>
    /// Writes the edited buffer over the working file after verifying the file did not change since it was read.
    /// Unchanged lines keep their own line endings and the file keeps its encoding.
    /// </summary>
    public async Task SaveAsync(CancellationToken ct)
    {
        if (!_rightIsWorking || !_fileIsOpened || !Diff.IsRightWritable || !Diff.IsDirty
            || _localPath is not { } localPath || _session.Context is not { } ctx)
        {
            return;
        }

        var (decoded, text) = await Task.Run(Diff.GetRightForSave, ct);
        var current = await _queue.RunAsync("Checking the working file", OperationLane.Read,
            op => _content.GetLocalBytesAsync(localPath, op.CancellationToken), ct);
        if (!current.AsSpan().SequenceEqual(_rightBytes))
        {
            await _dialogs.ShowErrorAsync("Save", "File changed on disk - refresh and try again.");
            return;
        }

        var bytes = TextFileCodec.Encode(decoded);
        await _queue.RunAsync("Saving the working file", OperationLane.Write,
            async op => { await _content.WriteLocalAsync(localPath, bytes, op.CancellationToken); return true; },
            ct, showInUi: true);

        _rightBytes = bytes;
        Diff.MarkSaved(decoded, text);
        if (Diff.Model is { Hunks.Count: 0 } && !Diff.IsDirty)
        {
            await OfferRevertUnchangedAsync(ctx, ct);
        }
    }

    private async Task OfferRevertUnchangedAsync(P4Context ctx, CancellationToken ct)
    {
        if (_change is not { } change || _depotPath is not { } depotPath
            || !await _dialogs.ConfirmAsync("Revert file",
                "The file now matches the have revision. Revert it (unchanged)?", "Revert"))
        {
            return;
        }

        await _queue.RunAsync("Reverting the unchanged file", OperationLane.Write,
            async op => { await _changelists.RevertAsync(ctx, change, [depotPath], true, op.CancellationToken); return true; },
            ct, showInUi: true);
        _toasts.Show("Reverted the unchanged file", ToastKind.Success);
        _discardEdits = true;
        _documents.Close(this);
    }

    private async Task RevertFileCoreAsync(bool unchangedOnly)
    {
        if (!CanRevertFile || _session.Context is not { } ctx || _change is not { } change
            || _depotPath is not { } depotPath)
        {
            return;
        }

        try
        {
            if (!await _dialogs.ConfirmAsync(unchangedOnly ? "Revert unchanged file" : "Revert file",
                    unchangedOnly
                        ? "Revert this file if it has no content changes?"
                        : "Discard the changes to this file? This cannot be undone.",
                    unchangedOnly ? "Revert unchanged" : "Revert", destructive: !unchangedOnly))
            {
                return;
            }

            await _queue.RunAsync(unchangedOnly ? "Reverting the unchanged file" : "Reverting the file",
                OperationLane.Write,
                async op => { await _changelists.RevertAsync(ctx, change, [depotPath], unchangedOnly, op.CancellationToken); return true; },
                _lifetime, showInUi: true);
            _toasts.Show("File reverted", ToastKind.Success);
            _discardEdits = true;
            _documents.Close(this);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.RevertFailed(_logger, Key, e);
            await _dialogs.ShowErrorAsync("Revert file", e.Message);
        }
    }

    private bool IsBinaryContent(byte[] left, byte[] right)
    {
        var type = _serverType ?? "";
        var plus = type.IndexOf('+', StringComparison.Ordinal);
        var baseType = (plus < 0 ? type : type[..plus]).ToLowerInvariant();
        return baseType is "binary" or "ubinary" or "apple" or "resource"
            || TextFileCodec.LooksBinary(left) || TextFileCodec.LooksBinary(right);
    }

    private static string Describe(byte[] bytes) =>
        bytes.Length.ToString(CultureInfo.InvariantCulture) + " bytes";

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Diff document {Key} failed to load")]
        public static partial void LoadFailed(ILogger logger, string key, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Diff document {Key} failed to revert")]
        public static partial void RevertFailed(ILogger logger, string key, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Diff document {Key} failed to save")]
        public static partial void SaveFailed(ILogger logger, string key, Exception exception);
    }
}
