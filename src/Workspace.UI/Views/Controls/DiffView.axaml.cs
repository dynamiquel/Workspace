using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.TextMate;
using Workspace.UI.Services;
using Workspace.UI.Views.Controls.DiffEditor;
using Workspace.ViewModels.Documents;
using TextMateInstallation = AvaloniaEdit.TextMate.TextMate.Installation;

namespace Workspace.UI.Views.Controls;

/// <summary>
/// Side-by-side diff modelled on VS Code: both panes hold the real file text (so copy, search and editing work),
/// spacer rows keep them aligned, scrolling is locked in row space, and an editable right side can revert changes
/// block by block and be saved.
/// </summary>
public partial class DiffView : UserControl
{
    private readonly AlignedEditor _left;
    private readonly AlignedEditor _right;
    private DiffViewModel? _model;
    private TextMateInstallation? _leftTextMate;
    private TextMateInstallation? _rightTextMate;
    private ToneBrushes _brushes = ToneBrushes.Empty;
    private int _appliedLoadVersion = -1;
    private bool _revealPending;
    private bool _syncing;
    private bool _updatingRight;

    public DiffView()
    {
        InitializeComponent();
        _left = new AlignedEditor(LeftEditor);
        _right = new AlignedEditor(RightEditor);
        _left.TextView.ScrollOffsetChanged += (_, _) => Sync(_left, _right);
        _right.TextView.ScrollOffsetChanged += (_, _) => Sync(_right, _left);
        _right.TextView.SizeChanged += (_, _) => UpdateRulerViewport();
        RightEditor.TextChanged += OnRightTextChanged;
        LeftEditor.AddHandler(PointerPressedEvent, OnEditorPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        RightEditor.AddHandler(PointerPressedEvent, OnEditorPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        Strip.RowToViewY = row => _left.RowToViewY(row);
        Strip.RevertRequested += (_, index) => _ = _model?.RevertHunkAsync(index);
        Strip.HunkSelected += (_, index) => _model?.GoToHunk(index);
        Ruler.RowRequested += (_, row) => _right.ScrollToRow(row);
        ActualThemeVariantChanged += (_, _) => ApplyBrushes();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _leftTextMate ??= LeftEditor.InstallTextMate(TextMateRegistry.Options);
        _rightTextMate ??= RightEditor.InstallTextMate(TextMateRegistry.Options);
        ApplyBrushes();
        ApplyAll();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _leftTextMate?.Dispose();
        _rightTextMate?.Dispose();
        _leftTextMate = null;
        _rightTextMate = null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelPropertyChanged;
            _model.HunkRevealRequested -= OnHunkRevealRequested;
        }

        _model = DataContext as DiffViewModel;
        _appliedLoadVersion = -1;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelPropertyChanged;
            _model.HunkRevealRequested += OnHunkRevealRequested;
        }

        ApplyAll();
    }

    private void ApplyAll()
    {
        ApplyFont();
        ApplyGrammar();
        ApplyTexts();
        ApplyPresentation();
        ApplyCurrentHunk();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DiffViewModel.LoadVersion):
            case nameof(DiffViewModel.LeftText):
            case nameof(DiffViewModel.RightText):
            case nameof(DiffViewModel.IsRightWritable):
                ApplyTexts();
                break;
            case nameof(DiffViewModel.Presentation):
                ApplyPresentation();
                break;
            case nameof(DiffViewModel.CurrentHunkIndex):
                ApplyCurrentHunk();
                break;
            case nameof(DiffViewModel.LanguageId):
                ApplyGrammar();
                break;
        }
    }

    private void ApplyTexts()
    {
        if (_model is null)
        {
            return;
        }

        RightEditor.IsReadOnly = !_model.IsRightWritable;
        Strip.CanRevert = _model.IsRightWritable;
        Strip.InvalidateVisual();
        var reload = _model.LoadVersion != _appliedLoadVersion;
        if (reload)
        {
            _appliedLoadVersion = _model.LoadVersion;
            _revealPending = true;
        }

        if (LeftEditor.Document.Text != _model.LeftText)
        {
            LeftEditor.Document = new TextDocument(_model.LeftText);
        }

        var text = _model.RightText;
        if (RightEditor.Document.Text == text)
        {
            return;
        }

        _updatingRight = true;
        try
        {
            if (reload || RightEditor.Document.TextLength == 0)
            {
                RightEditor.Document = new TextDocument(text);
            }
            else
            {
                // Edits from the model (revert block) stay on the undo stack like typing does.
                AlignedEditor.ApplyText(RightEditor.Document, text);
            }
        }
        finally
        {
            _updatingRight = false;
        }
    }

    private void ApplyPresentation()
    {
        var presentation = _model?.Presentation;
        _left.SetSide(presentation?.Left ?? EditorSide.Empty);
        _right.SetSide(presentation?.Right ?? EditorSide.Empty);
        Strip.RowHeight = _left.RowHeight;
        Strip.SetHunks(presentation?.HunkRows ?? []);
        Ruler.SetMarks(BuildRulerMarks(presentation), Math.Max(_left.Side.Layout.TotalRows, _right.Side.Layout.TotalRows));
        Sync(_right, _left, force: true);
        UpdateRulerViewport();
        if (_revealPending && presentation is not null)
        {
            _revealPending = false;
            if (_model?.CurrentHunkIndex is { } index)
            {
                Dispatcher.UIThread.Post(() => Reveal(index, moveCaret: false), DispatcherPriority.Loaded);
            }
        }
    }

    private List<RulerMark> BuildRulerMarks(DiffPresentation? presentation)
    {
        var marks = new List<RulerMark>();
        if (presentation is null)
        {
            return marks;
        }

        AddMarks(marks, presentation.Left, LineTone.Removed, 0);
        AddMarks(marks, presentation.Right, LineTone.Inserted, 1);
        return marks;
    }

    private void AddMarks(List<RulerMark> marks, EditorSide side, LineTone tone, int lane)
    {
        if (_brushes.Marker(tone) is not { } brush)
        {
            return;
        }

        var start = -1;
        var end = -1;
        for (var line = 0; line < side.Layout.LineCount; line++)
        {
            if (side.ToneAt(line) != tone)
            {
                continue;
            }

            var row = side.Layout.TextRow(line);
            if (row != end)
            {
                if (start >= 0)
                {
                    marks.Add(new RulerMark(start, end - start, brush, lane));
                }

                start = row;
            }

            end = row + 1;
        }

        if (start >= 0)
        {
            marks.Add(new RulerMark(start, end - start, brush, lane));
        }
    }

    private void ApplyCurrentHunk()
    {
        var index = _model?.CurrentHunkIndex ?? -1;
        _left.CurrentGroup = index;
        _right.CurrentGroup = index;
        Strip.CurrentHunk = index;
        Strip.InvalidateVisual();
    }

    private void OnHunkRevealRequested(object? sender, int index) => Reveal(index, moveCaret: true);

    private void Reveal(int index, bool moveCaret)
    {
        if (_model?.Presentation is not { } presentation || index < 0 || index >= presentation.HunkRows.Count)
        {
            return;
        }

        var rows = presentation.HunkRows[index];
        var top = _right.TopRow;
        var visible = _right.ViewportRows;
        if (rows.Start < top || rows.End > top + visible || visible <= 0)
        {
            _right.ScrollToRow(rows.Start - Math.Min(3, Math.Max(0, (visible - rows.Count) / 2)));
        }

        if (moveCaret)
        {
            var editor = _model.IsRightWritable ? _right : _left;
            var line = Math.Min(editor.Side.Layout.LineAtRow(rows.Start), editor.Editor.Document.LineCount - 1);
            editor.Editor.TextArea.Caret.Offset = editor.Editor.Document.GetLineByNumber(line + 1).Offset;
        }
    }

    private void Sync(AlignedEditor source, AlignedEditor target, bool force = false)
    {
        if (_syncing && !force)
        {
            return;
        }

        _syncing = true;
        try
        {
            var row = source.TopRow;
            if (force || Math.Abs(target.TopRow - row) > 0.01)
            {
                target.ScrollToRow(row);
            }

            if (Math.Abs(target.HorizontalOffset - source.HorizontalOffset) > 0.5)
            {
                target.ScrollToHorizontalOffset(source.HorizontalOffset);
            }
        }
        finally
        {
            _syncing = false;
        }

        Strip.InvalidateVisual();
        UpdateRulerViewport();
    }

    private void UpdateRulerViewport() => Ruler.SetViewport(_right.TopRow, _right.ViewportRows);

    private void OnRightTextChanged(object? sender, EventArgs e)
    {
        if (_updatingRight || _model is not { IsRightWritable: true })
        {
            return;
        }

        _ = _model.UpdateRightTextAsync(RightEditor.Document.Text);
    }

    private void OnEditorPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextEditor editor || _model is null)
        {
            return;
        }

        var aligned = ReferenceEquals(editor, LeftEditor) ? _left : _right;
        var line = aligned.LineAtViewY(e.GetPosition(aligned.TextView).Y);
        if (line >= 0)
        {
            _model.SelectHunkAtLine(ReferenceEquals(aligned, _left), line);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is null)
        {
            return;
        }

        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.Key == Key.F7 || (e.Key == Key.F5 && e.KeyModifiers.HasFlag(KeyModifiers.Alt)))
        {
            (shift ? _model.PreviousHunkCommand : _model.NextHunkCommand).Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control && _model.SaveCommand.CanExecute(null))
        {
            _model.SaveCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void ApplyBrushes()
    {
        _brushes = ToneBrushes.Resolve(this);
        _left.SetBrushes(_brushes);
        _right.SetBrushes(_brushes);
        Strip.Brushes = _brushes;
        Strip.InvalidateVisual();
        Ruler.ViewportBrush = this.TryFindResource("Workspace.Merge.Header", ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : null;
        Ruler.SetMarks(BuildRulerMarks(_model?.Presentation), Math.Max(_left.Side.Layout.TotalRows, _right.Side.Layout.TotalRows));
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
        _left.SetFont(family, _model.FontSize);
        _right.SetFont(family, _model.FontSize);
        Strip.RowHeight = _left.RowHeight;
    }

    private void ApplyGrammar()
    {
        var scope = TextMateRegistry.GetScope(_model?.LanguageId);
        _leftTextMate?.SetGrammar(scope);
        _rightTextMate?.SetGrammar(scope);
    }
}
