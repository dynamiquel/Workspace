using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.TextMate;
using Workspace.UI.Services;
using Workspace.UI.Views.Controls.DiffEditor;
using Workspace.ViewModels.Documents;
using TextMateInstallation = AvaloniaEdit.TextMate.TextMate.Installation;

namespace Workspace.UI.Views;

/// <summary>
/// Three-pane merge editor modelled on VS Code: incoming and current aligned on top with per-change accept actions,
/// the editable result below, all three scrolling together. Result edits flow back to the view model with each
/// change's line range tracked through text anchors.
/// </summary>
public partial class MergeDocumentView : UserControl
{
    private readonly AlignedEditor _theirs;
    private readonly AlignedEditor _yours;
    private readonly AlignedEditor _result;
    private readonly ChunkHeaderLayer _theirsHeaders;
    private readonly ChunkHeaderLayer _yoursHeaders;
    private readonly ChunkHeaderLayer _resultHeaders;
    private readonly HashSet<AlignedEditor> _programmaticScroll = [];
    private readonly List<TextAnchor> _anchors = [];
    private MergeDocumentViewModel? _model;
    private TextMateInstallation? _theirsTextMate;
    private TextMateInstallation? _yoursTextMate;
    private TextMateInstallation? _resultTextMate;
    private bool _applyingResult;
    private bool _pushPending;
    private bool _revealPending;

    public MergeDocumentView()
    {
        InitializeComponent();
        _theirs = new AlignedEditor(TheirsEditor);
        _yours = new AlignedEditor(YoursEditor);
        _result = new AlignedEditor(ResultEditor);
        _theirsHeaders = ChunkHeaderLayer.Install(_theirs, MergePane.Theirs);
        _yoursHeaders = ChunkHeaderLayer.Install(_yours, MergePane.Yours);
        _resultHeaders = ChunkHeaderLayer.Install(_result, MergePane.Result);
        foreach (var editor in new[] { _theirs, _yours, _result })
        {
            editor.TextView.ScrollOffsetChanged += (_, _) => OnScrolled(editor);
        }

        ResultEditor.TextChanged += OnResultEditorTextChanged;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        ActualThemeVariantChanged += (_, _) => ApplyBrushes();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _theirsTextMate ??= TheirsEditor.InstallTextMate(TextMateRegistry.Options);
        _yoursTextMate ??= YoursEditor.InstallTextMate(TextMateRegistry.Options);
        _resultTextMate ??= ResultEditor.InstallTextMate(TextMateRegistry.Options);
        ApplyBrushes();
        ApplyAll();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _theirsTextMate?.Dispose();
        _yoursTextMate?.Dispose();
        _resultTextMate?.Dispose();
        _theirsTextMate = null;
        _yoursTextMate = null;
        _resultTextMate = null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelPropertyChanged;
            _model.ChunkRevealRequested -= OnChunkRevealRequested;
        }

        _model = DataContext as MergeDocumentViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelPropertyChanged;
            _model.ChunkRevealRequested += OnChunkRevealRequested;
        }

        ApplyAll();
    }

    private void ApplyAll()
    {
        ApplyFont();
        ApplyGrammar();
        ApplySides();
        ApplyResult();
        ApplyPresentation();
        ApplyCurrentChunk();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MergeDocumentViewModel.TheirsText):
            case nameof(MergeDocumentViewModel.YoursText):
                ApplySides();
                break;
            case nameof(MergeDocumentViewModel.ResultText):
                ApplyResult();
                break;
            case nameof(MergeDocumentViewModel.Presentation):
                ApplyPresentation();
                break;
            case nameof(MergeDocumentViewModel.CurrentChunkIndex):
                ApplyCurrentChunk();
                break;
        }
    }

    private void ApplySides()
    {
        if (_model is null)
        {
            return;
        }

        var reloaded = false;
        if (TheirsEditor.Document.Text != _model.TheirsText)
        {
            TheirsEditor.Document = new TextDocument(_model.TheirsText);
            reloaded = true;
        }

        if (YoursEditor.Document.Text != _model.YoursText)
        {
            YoursEditor.Document = new TextDocument(_model.YoursText);
            reloaded = true;
        }

        if (reloaded)
        {
            _revealPending = true;
            _applyingResult = true;
            try
            {
                ResultEditor.Document = new TextDocument();
            }
            finally
            {
                _applyingResult = false;
            }
        }
    }

    private void ApplyResult()
    {
        if (_model is null)
        {
            return;
        }

        var text = _model.ResultText;
        var document = ResultEditor.Document;
        if (document.Text != text)
        {
            _applyingResult = true;
            try
            {
                if (document.TextLength == 0)
                {
                    ResultEditor.Document = document = new TextDocument(text);
                }
                else
                {
                    // Accept actions stay on the result's undo stack like typing.
                    AlignedEditor.ApplyText(document, text);
                }
            }
            finally
            {
                _applyingResult = false;
            }
        }

        Reanchor(document);
    }

    private void Reanchor(TextDocument document)
    {
        _anchors.Clear();
        if (_model is null)
        {
            return;
        }

        foreach (var start in _model.ResultChunkStarts)
        {
            var offset = start < document.LineCount ? document.GetLineByNumber(start + 1).Offset : document.TextLength;
            var anchor = document.CreateAnchor(offset);
            anchor.MovementType = AnchorMovementType.BeforeInsertion;
            anchor.SurviveDeletion = true;
            _anchors.Add(anchor);
        }
    }

    private void OnResultEditorTextChanged(object? sender, EventArgs e)
    {
        if (_applyingResult || _model is null || _pushPending)
        {
            return;
        }

        // Coalesce a burst of edits (typing, paste, undo groups) into one model update.
        _pushPending = true;
        Dispatcher.UIThread.Post(PushResult, DispatcherPriority.Background);
    }

    private void PushResult()
    {
        _pushPending = false;
        if (_model is null)
        {
            return;
        }

        var document = ResultEditor.Document;
        var starts = new int[_anchors.Count];
        for (var index = 0; index < starts.Length; index++)
        {
            var offset = Math.Clamp(_anchors[index].Offset, 0, document.TextLength);
            starts[index] = document.GetLineByOffset(offset).LineNumber - 1;
        }

        _model.ApplyResultEdit(document.Text, starts);
    }

    private void ApplyPresentation()
    {
        var presentation = _model?.Presentation ?? MergePresentation.Empty;
        var states = _model?.ChunkStates ?? [];
        _theirs.SetSide(presentation.Theirs);
        _yours.SetSide(presentation.Yours);
        _result.SetSide(presentation.Result);
        _theirsHeaders.SetChunks(presentation.TopBlocks, states);
        _yoursHeaders.SetChunks(presentation.TopBlocks, states);
        _resultHeaders.SetChunks(presentation.ResultBlocks, states);
        SyncFrom(_yours);
        if (_revealPending && presentation.TopBlocks.Count > 0)
        {
            _revealPending = false;
            if (_model?.CurrentChunkIndex is >= 0 and var index)
            {
                Dispatcher.UIThread.Post(() => Reveal(index), DispatcherPriority.Loaded);
            }
        }
    }

    private void ApplyCurrentChunk()
    {
        var index = _model?.CurrentChunkIndex ?? -1;
        foreach (var editor in new[] { _theirs, _yours, _result })
        {
            editor.CurrentGroup = index;
        }

        foreach (var layer in new[] { _theirsHeaders, _yoursHeaders, _resultHeaders })
        {
            layer.CurrentChunk = index;
            layer.InvalidateVisual();
        }
    }

    private void OnChunkRevealRequested(object? sender, int index) => Reveal(index);

    private void Reveal(int index)
    {
        if (_model?.Presentation is not { } presentation || index < 0 || index >= presentation.TopBlocks.Count)
        {
            return;
        }

        var block = presentation.TopBlocks[index];
        var top = _yours.TopRow;
        var visible = _yours.ViewportRows;
        if (block.Start < top || block.End > top + visible || visible <= 0)
        {
            ScrollProgrammatically(_yours, block.Start - 2);
            SyncFrom(_yours);
        }

        var resultBlock = presentation.ResultBlocks[index];
        var resultTop = _result.TopRow;
        if (resultBlock.Start < resultTop || resultBlock.End > resultTop + _result.ViewportRows)
        {
            ScrollProgrammatically(_result, resultBlock.Start - 2);
        }
    }

    private void OnScrolled(AlignedEditor editor)
    {
        if (_programmaticScroll.Contains(editor))
        {
            return;
        }

        SyncFrom(editor);
    }

    private void SyncFrom(AlignedEditor source)
    {
        if (_model?.Presentation is not { } presentation)
        {
            return;
        }

        var row = source.TopRow;
        if (ReferenceEquals(source, _result))
        {
            var topRow = MergePresentation.MapRow(row, presentation.ResultBlocks, presentation.TopBlocks);
            ScrollProgrammatically(_theirs, topRow);
            ScrollProgrammatically(_yours, topRow);
        }
        else
        {
            var other = ReferenceEquals(source, _theirs) ? _yours : _theirs;
            ScrollProgrammatically(other, row);
            if (Math.Abs(other.HorizontalOffset - source.HorizontalOffset) > 0.5)
            {
                other.ScrollToHorizontalOffset(source.HorizontalOffset);
            }

            ScrollProgrammatically(_result, MergePresentation.MapRow(row, presentation.TopBlocks, presentation.ResultBlocks));
        }
    }

    // Echo events from a pane we just moved are ignored: block mapping is not exactly invertible (a result block
    // can be shorter than its top block), so letting them through would make panes fight.
    private void ScrollProgrammatically(AlignedEditor editor, double row)
    {
        if (Math.Abs(editor.TopRow - row) < 0.01)
        {
            return;
        }

        if (_programmaticScroll.Add(editor))
        {
            Dispatcher.UIThread.Post(() => _programmaticScroll.Remove(editor), DispatcherPriority.Input);
        }

        editor.ScrollToRow(row);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is null)
        {
            return;
        }

        if (e.Key == Key.F7 || (e.Key == Key.F5 && e.KeyModifiers.HasFlag(KeyModifiers.Alt)))
        {
            (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? _model.PreviousConflictCommand : _model.NextConflictCommand).Execute(null);
            e.Handled = true;
        }
    }

    private void ApplyBrushes()
    {
        var brushes = ToneBrushes.Resolve(this);
        foreach (var editor in new[] { _theirs, _yours, _result })
        {
            editor.SetBrushes(brushes);
        }

        foreach (var layer in new[] { _theirsHeaders, _yoursHeaders, _resultHeaders })
        {
            layer.Brushes = brushes;
            layer.InvalidateVisual();
        }
    }

    private void ApplyFont()
    {
        if (_model is null)
        {
            return;
        }

        var family = string.IsNullOrWhiteSpace(_model.CustomFontFamily)
            ? this.TryFindResource("Workspace.Font.Mono", out var value) && value is FontFamily mono ? mono : new FontFamily("JetBrains Mono")
            : new FontFamily(_model.CustomFontFamily);
        var headerSize = this.TryFindResource("Workspace.FontSize.Small", out var small) && small is double size ? size : 12;
        foreach (var editor in new[] { _theirs, _yours, _result })
        {
            editor.SetFont(family, _model.FontSize);
        }

        foreach (var layer in new[] { _theirsHeaders, _yoursHeaders, _resultHeaders })
        {
            layer.FontSize = Math.Min(headerSize, _model.FontSize);
        }
    }

    private void ApplyGrammar()
    {
        var scope = TextMateRegistry.GetScope(_model?.LanguageId);
        _theirsTextMate?.SetGrammar(scope);
        _yoursTextMate?.SetGrammar(scope);
        _resultTextMate?.SetGrammar(scope);
    }
}
