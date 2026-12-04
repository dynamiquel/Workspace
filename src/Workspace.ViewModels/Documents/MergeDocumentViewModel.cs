using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workspace.Core.Diff;
using Workspace.Core.Operations;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Text;
using Workspace.ViewModels.Services;
using Workspace.ViewModels.Session;

namespace Workspace.ViewModels.Documents;

/// <summary>
/// Manual merge document, modelled on the VS Code merge editor: incoming (theirs) and current (yours)
/// side by side with per-change accept actions, and an editable result below. Accept writes the result over the
/// working file and runs <c>p4 resolve -ay</c>.
/// </summary>
public sealed partial class MergeDocumentViewModel : ViewModelBase, IDocumentViewModel, IUnsavedChangesDocument
{
    private readonly SessionViewModel _session;
    private readonly IResolveService _resolve;
    private readonly IOperationQueue _queue;
    private readonly DocumentsViewModel _documents;
    private readonly IToastService _toasts;
    private readonly IDialogService _dialogs;
    private readonly IOptionsMonitor<P4Options> _options;
    private readonly ILogger<MergeDocumentViewModel> _logger;
    private readonly string _fileName;
    private readonly string _depotPath;
    private readonly string? _localPath;
    private readonly string? _serverType;
    private CancellationToken _lifetime;
    private MergeInputs? _inputs;
    private DecodedText? _yours;
    private IReadOnlyList<MergeChunk> _chunks = [];
    private MergeChunkViewModel?[] _states = [];
    private List<IReadOnlyList<string>> _content = [];
    private int[] _starts = [];
    private int _theirsEditorLines = 1;
    private int _yoursEditorLines = 1;
    private string _resultText = "";
    private bool _touched;
    private bool _closing;
    private bool _disposed;

    public MergeDocumentViewModel(
        string fileName,
        string depotPath,
        string? localPath,
        string? serverType,
        SessionViewModel session,
        IResolveService resolve,
        IOperationQueue queue,
        DocumentsViewModel documents,
        IToastService toasts,
        IDialogService dialogs,
        IOptionsMonitor<P4Options> options,
        ILogger<MergeDocumentViewModel> logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentException.ThrowIfNullOrEmpty(depotPath);
        _fileName = fileName;
        _depotPath = depotPath;
        _localPath = localPath;
        _serverType = serverType;
        _session = session;
        _resolve = resolve;
        _queue = queue;
        _documents = documents;
        _toasts = toasts;
        _dialogs = dialogs;
        _options = options;
        _logger = logger;
        Key = $"merge:{depotPath}";
        Title = $"Merge: {fileName}";
        ToolTip = depotPath;
        LanguageId = CodeViewModel.GetLanguageId(fileName);
    }

    /// <summary>Raised with a chunk index when navigation wants that change scrolled into view.</summary>
    public event EventHandler<int>? ChunkRevealRequested;

    public string Key { get; }

    public string Title { get; }

    public string? ToolTip { get; }

    [ObservableProperty]
    public partial bool IsPreview { get; set; }

    public string LanguageId { get; }

    public string? CustomFontFamily => _options.CurrentValue.CodeFontFamily;

    public double FontSize => _options.CurrentValue.CodeFontSize > 0 ? _options.CurrentValue.CodeFontSize : 13;

    [ObservableProperty]
    public partial string TheirsTitle { get; private set; } = "Incoming";

    [ObservableProperty]
    public partial string YoursTitle { get; private set; } = "Current";

    [ObservableProperty]
    public partial string BaseTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string TheirsText { get; private set; } = "";

    [ObservableProperty]
    public partial string YoursText { get; private set; } = "";

    [ObservableProperty]
    public partial MergePresentation Presentation { get; private set; } = MergePresentation.Empty;

    /// <summary>Every change, in file order; <see cref="Conflicts"/> is the subset that needs a decision.</summary>
    public ObservableCollection<MergeChunkViewModel> Changes { get; } = [];

    public ObservableCollection<MergeChunkViewModel> Conflicts { get; } = [];

    /// <summary>Per chunk, its choice, or null for unchanged text.</summary>
    public IReadOnlyList<MergeChunkViewModel?> ChunkStates => _states;

    /// <summary>First result line (0-based) of each chunk, in step with <see cref="ResultText"/>.</summary>
    public IReadOnlyList<int> ResultChunkStarts => _starts;

    public bool HasConflicts => Conflicts.Count > 0;

    public bool HasUnresolvedConflicts => UnresolvedCount > 0;

    public int UnresolvedCount => Conflicts.Count(conflict => conflict.IsUndecided);

    public string ConflictSummary => (Conflicts.Count, UnresolvedCount) switch
    {
        (0, _) when Changes.Count == 0 => "No changes",
        (0, _) => Changes.Count == 1 ? "1 change, no conflicts" : $"{Changes.Count} changes, no conflicts",
        (var total, 0) => total == 1 ? "Conflict resolved" : $"All {total} conflicts resolved",
        (var total, var left) => $"{left} of {total} conflicts remaining",
    };

    [ObservableProperty]
    public partial int CurrentChunkIndex { get; private set; } = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial bool IsRunningTool { get; private set; }

    /// <summary>The merged text (LF). Setting it replaces the whole result as if the user had typed it.</summary>
    public string ResultText
    {
        get => _resultText;
        set => ReplaceResult(value ?? "");
    }

    public bool HasMarkers => _resultText.Contains("<<<<<<<", StringComparison.Ordinal);

    public bool CanUseExternalTool => !string.IsNullOrWhiteSpace(_options.CurrentValue.MergeToolCommand);

    public bool HasUnsavedChanges => _touched && !_closing;

    public async Task LoadAsync(CancellationToken ct)
    {
        _lifetime = ct;
        if (_session.Context is not { } ctx)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var inputs = await _queue.RunAsync($"Reading merge inputs for {_fileName}", OperationLane.Read,
                op => _resolve.GetMergeInputsAsync(ctx, _depotPath, op.CancellationToken), ct);
            if (_disposed)
            {
                return;
            }

            var isBinary = IsBinaryType(_serverType)
                || TextFileCodec.LooksBinary(inputs.Base)
                || TextFileCodec.LooksBinary(inputs.Theirs)
                || TextFileCodec.LooksBinary(inputs.Yours);
            if (isBinary)
            {
                ErrorMessage = "Binary files cannot be merged manually. Use Accept theirs or Accept yours.";
                return;
            }

            var computed = await Task.Run(() =>
            {
                var @base = TextFileCodec.Decode(inputs.Base);
                var theirs = TextFileCodec.Decode(inputs.Theirs);
                var yours = TextFileCodec.Decode(inputs.Yours);
                return (Theirs: theirs, Yours: yours, Merge: ThreeWayMerge.Merge(@base, theirs, yours));
            }, ct);
            if (_disposed)
            {
                return;
            }

            _inputs = inputs;
            Initialize(computed.Theirs, computed.Yours, computed.Merge, inputs.TheirsSpec, inputs.BaseSpec);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (!_disposed)
            {
                ErrorMessage = e.Message;
                Log.LoadFailed(_logger, _depotPath, e);
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Merges already-decoded text synchronously (no Perforce inputs, so Accept stays a no-op).</summary>
    public void SetMerge(DecodedText @base, DecodedText theirs, DecodedText yours, string theirsSpec, string baseSpec)
    {
        ArgumentNullException.ThrowIfNull(@base);
        ArgumentNullException.ThrowIfNull(theirs);
        ArgumentNullException.ThrowIfNull(yours);
        ErrorMessage = null;
        Initialize(theirs, yours, ThreeWayMerge.Merge(@base, theirs, yours), theirsSpec, baseSpec);
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        if (HasUnsavedChanges && !await _dialogs.ConfirmAsync(
                "Reload merge", "Reloading discards the choices and edits made in this merge.", "Reload", destructive: true))
        {
            return;
        }

        await LoadAsync(ct);
    }

    public Task<bool> ConfirmCloseAsync() => _dialogs.ConfirmAsync(
        "Unresolved merge",
        $"Close the merge for {_fileName}? The choices and edits made here are not saved until you accept the merge.",
        "Discard",
        destructive: true);

    public void Dispose()
    {
        _disposed = true;
    }

    /// <summary>Called by the result editor after the user edits it; <paramref name="chunkStarts"/> tracks each chunk's first line.</summary>
    public void ApplyResultEdit(string text, IReadOnlyList<int> chunkStarts)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(chunkStarts);
        if (_chunks.Count == 0)
        {
            SetResult(text, raise: true);
            return;
        }

        var lines = ContentLines(text);
        var starts = new int[_chunks.Count];
        for (var index = 0; index < starts.Length; index++)
        {
            var start = index == 0 ? 0 : index < chunkStarts.Count ? chunkStarts[index] : lines.Count;
            starts[index] = Math.Clamp(start, index == 0 ? 0 : starts[index - 1], lines.Count);
        }

        for (var index = 0; index < starts.Length; index++)
        {
            var end = index + 1 < starts.Length ? starts[index + 1] : lines.Count;
            var actual = lines.GetRange(starts[index], end - starts[index]);
            if (_states[index] is { IsManual: false } state && !actual.SequenceEqual(_content[index]))
            {
                state.MarkManual();
            }

            _content[index] = actual;
        }

        _starts = starts;
        _touched = true;
        SetResult(text, raise: true);
        RebuildPresentation();
        RaiseStatus();
    }

    internal void OnChunkChoiceChanged(MergeChunkViewModel chunk)
    {
        _touched = true;
        _content[chunk.ChunkIndex] = chunk.ComputeLines();
        CurrentChunkIndex = chunk.ChunkIndex;
        RebuildResult();
    }

    [RelayCommand(CanExecute = nameof(CanAccept))]
    private async Task AcceptAsync()
    {
        if (!CanAccept() || _disposed || _session.Context is not { } ctx || _localPath is not { } localPath
            || _inputs is null)
        {
            return;
        }

        try
        {
            var bytes = EncodeResult();
            await _queue.RunAsync("Accepting the merge", OperationLane.Write,
                async op => { await _resolve.AcceptMergedAsync(ctx, _depotPath, localPath, bytes, op.CancellationToken); return true; },
                _lifetime, showInUi: true);
            _toasts.Show("Merge accepted", ToastKind.Success);
            _closing = true;
            _documents.Close(this);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
            Log.AcceptFailed(_logger, _depotPath, e);
        }
    }

    private bool CanAccept() => !IsLoading && !IsRunningTool && !HasError && !HasUnresolvedConflicts && !HasMarkers;

    [RelayCommand]
    private void NextConflict() => Navigate(+1);

    [RelayCommand]
    private void PreviousConflict() => Navigate(-1);

    [RelayCommand]
    private void AcceptAllTheirs() => ChooseAll(theirs: true);

    [RelayCommand]
    private void AcceptAllYours() => ChooseAll(theirs: false);

    [RelayCommand(CanExecute = nameof(CanUseExternalTool))]
    private async Task OpenExternalToolAsync()
    {
        if (_inputs is null || _disposed)
        {
            return;
        }

        var command = _options.CurrentValue.MergeToolCommand;
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        IsRunningTool = true;
        ErrorMessage = null;
        try
        {
            var merged = await _queue.RunAsync("Running the merge tool", OperationLane.Background,
                op => _resolve.RunExternalMergeToolAsync(_inputs, command, op.CancellationToken),
                _lifetime, showInUi: true);
            if (merged is not null && !_disposed)
            {
                ReplaceResult(TextEditMapper.ToEditorText(TextFileCodec.Decode(merged)));
                _toasts.Show("Loaded the merge tool result", ToastKind.Info);
            }
            else
            {
                _toasts.Show("The merge tool did not change the working file", ToastKind.Info);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
            Log.ToolFailed(_logger, _depotPath, e);
        }
        finally
        {
            IsRunningTool = false;
        }
    }

    private void Initialize(DecodedText theirs, DecodedText yours, MergeResult merge, string theirsSpec, string baseSpec)
    {
        _yours = yours;
        TheirsTitle = $"Incoming (theirs) - {theirsSpec}";
        YoursTitle = "Current (yours) - workspace";
        BaseTitle = $"Base: {baseSpec}";
        _chunks = merge.Chunks;
        _states = new MergeChunkViewModel?[_chunks.Count];
        _content = new List<IReadOnlyList<string>>(_chunks.Count);
        Changes.Clear();
        Conflicts.Clear();
        for (var index = 0; index < _chunks.Count; index++)
        {
            var chunk = _chunks[index];
            if (chunk.Kind != MergeChunkKind.Unchanged)
            {
                var state = new MergeChunkViewModel(this, index, chunk.Kind == MergeChunkKind.Conflict ? Conflicts.Count : -1, chunk);
                _states[index] = state;
                Changes.Add(state);
                if (state.IsConflict)
                {
                    Conflicts.Add(state);
                }
            }

            _content.Add(_states[index]?.ComputeLines() ?? chunk.Lines);
        }

        _theirsEditorLines = TextEditMapper.EditorLineCount(theirs);
        _yoursEditorLines = TextEditMapper.EditorLineCount(yours);
        TheirsText = TextEditMapper.ToEditorText(theirs);
        YoursText = TextEditMapper.ToEditorText(yours);
        _touched = false;
        CurrentChunkIndex = -1;
        RebuildResult();
        if (Conflicts.FirstOrDefault() is { } first)
        {
            CurrentChunkIndex = first.ChunkIndex;
        }
    }

    private void RebuildResult()
    {
        var builder = new StringBuilder();
        var starts = new int[_chunks.Count];
        var line = 0;
        for (var index = 0; index < _chunks.Count; index++)
        {
            starts[index] = line;
            foreach (var text in _content[index])
            {
                builder.Append(text).Append('\n');
                line++;
            }
        }

        _starts = starts;
        SetResult(builder.ToString(), raise: true);
        RebuildPresentation();
        RaiseStatus();
    }

    private void ReplaceResult(string text)
    {
        if (text == _resultText)
        {
            return;
        }

        // Whole-result replacement: the view re-anchors chunks through its own diff; until then mark every change edited.
        foreach (var state in Changes)
        {
            state.MarkManual();
        }

        _touched = true;
        var lines = ContentLines(text);
        for (var index = 0; index < _starts.Length; index++)
        {
            _starts[index] = Math.Min(_starts[index], lines.Count);
        }

        SetResult(text, raise: true);
        RebuildPresentation();
        RaiseStatus();
    }

    private void SetResult(string text, bool raise)
    {
        _resultText = text;
        ErrorMessage = null;
        if (raise)
        {
            OnPropertyChanged(nameof(ResultText));
            OnPropertyChanged(nameof(HasMarkers));
            AcceptCommand.NotifyCanExecuteChanged();
        }
    }

    private void RebuildPresentation()
    {
        var lines = ContentLines(_resultText).Count;
        var counts = new int[_chunks.Count];
        for (var index = 0; index < counts.Length; index++)
        {
            var end = index + 1 < counts.Length ? _starts[index + 1] : lines;
            counts[index] = Math.Max(0, end - _starts[index]);
        }

        Presentation = MergePresentation.Build(_chunks, _states, counts, _theirsEditorLines, _yoursEditorLines, EditorLineCount(_resultText));
    }

    private void RaiseStatus()
    {
        OnPropertyChanged(nameof(HasConflicts));
        OnPropertyChanged(nameof(UnresolvedCount));
        OnPropertyChanged(nameof(HasUnresolvedConflicts));
        OnPropertyChanged(nameof(ConflictSummary));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        AcceptCommand.NotifyCanExecuteChanged();
    }

    private void ChooseAll(bool theirs)
    {
        if (Conflicts.Count == 0)
        {
            return;
        }

        foreach (var conflict in Conflicts)
        {
            conflict.Set(theirs, !theirs, theirsFirst: true);
            _content[conflict.ChunkIndex] = conflict.ComputeLines();
        }

        _touched = true;
        RebuildResult();
    }

    private void Navigate(int direction)
    {
        var targets = Conflicts.Count > 0 ? Conflicts : Changes;
        if (targets.Count == 0)
        {
            return;
        }

        var position = -1;
        for (var index = 0; index < targets.Count; index++)
        {
            if (targets[index].ChunkIndex == CurrentChunkIndex)
            {
                position = index;
                break;
            }
        }

        position = position < 0
            ? direction > 0 ? 0 : targets.Count - 1
            : (position + direction + targets.Count) % targets.Count;
        CurrentChunkIndex = targets[position].ChunkIndex;
        ChunkRevealRequested?.Invoke(this, CurrentChunkIndex);
    }

    private byte[] EncodeResult()
    {
        var newline = _yours?.DominantNewline ?? (OperatingSystem.IsWindows() ? "\r\n" : "\n");
        var decoded = TextFileCodec.Decode(Encoding.UTF8.GetBytes(_resultText));
        var lines = decoded.Lines
            .Select(line => line with { Terminator = line.Terminator.Length == 0 ? "" : newline })
            .ToList();
        if (lines.Count > 0 && _yours is { Lines.Count: > 0 } yours && yours.Lines[^1].Terminator.Length == 0)
        {
            // The working file had no final newline; keep it that way.
            lines[^1] = lines[^1] with { Terminator = "" };
        }

        return TextFileCodec.Encode(new DecodedText(lines, _yours?.Encoding ?? TextEncodingKind.Utf8, newline));
    }

    /// <summary>Lines of an editor text; a trailing line break does not start another line.</summary>
    private static List<string> ContentLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if (c is '\n' or '\r')
            {
                lines.Add(text[start..index]);
                if (c == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                start = index + 1;
            }
        }

        if (start < text.Length)
        {
            lines.Add(text[start..]);
        }

        return lines;
    }

    private static int EditorLineCount(string text)
    {
        var lines = ContentLines(text).Count;
        return text.Length == 0 || text[^1] is '\n' or '\r' ? lines + 1 : lines;
    }

    private static bool IsBinaryType(string? serverType)
    {
        if (serverType is null)
        {
            return false;
        }

        var plus = serverType.IndexOf('+', StringComparison.Ordinal);
        var baseType = (plus < 0 ? serverType : serverType[..plus]).ToLowerInvariant();
        return baseType is "binary" or "ubinary" or "apple" or "resource";
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not load merge inputs for {Path}")]
        public static partial void LoadFailed(ILogger logger, string path, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not accept the merge for {Path}")]
        public static partial void AcceptFailed(ILogger logger, string path, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The external merge tool failed for {Path}")]
        public static partial void ToolFailed(ILogger logger, string path, Exception exception);
    }
}
