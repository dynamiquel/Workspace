using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>
/// Turns a <see cref="TextEditor"/> into one pane of an aligned diff/merge view: spacer rows, decorations, gutter,
/// and conversion between scroll offsets and the shared row space the panes scroll in.
/// </summary>
public sealed class AlignedEditor
{
    private readonly SpacerElementGenerator _generator = new();
    private readonly DecorationRenderer _renderer = new();
    private readonly GutterMargin _gutter = new();
    private IReadOnlyList<int> _builtSpacerLines = [];
    private bool _relayoutPending;

    public AlignedEditor(TextEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        Editor = editor;
        editor.ShowLineNumbers = false;
        editor.Options.EnableHyperlinks = false;
        editor.Options.EnableEmailHyperlinks = false;
        editor.Options.AllowScrollBelowDocument = false;
        editor.TextArea.LeftMargins.Insert(0, _gutter);
        TextView.ElementGenerators.Add(_generator);
        TextView.BackgroundRenderers.Add(_renderer);
        editor.TextArea.Caret.PositionChanged += (_, _) => _gutter.InvalidateVisual();
        editor.DocumentChanged += (_, _) => Relayout();
        TextView.AttachedToVisualTree += (_, _) => Relayout();
        editor.ContextMenu = BuildContextMenu(editor);
    }

    public TextEditor Editor { get; }

    public TextView TextView => Editor.TextArea.TextView;

    public EditorSide Side { get; private set; } = EditorSide.Empty;

    public double RowHeight => TextView.DefaultLineHeight;

    /// <summary>The shared-row position at the top of the viewport.</summary>
    public double TopRow => YToRow(TextView.VerticalOffset);

    /// <summary>How many rows fit in the viewport.</summary>
    public double ViewportRows => RowHeight > 0 ? TextView.Bounds.Height / RowHeight : 0;

    public int CurrentGroup
    {
        get => _renderer.CurrentGroup;
        set
        {
            if (_renderer.CurrentGroup != value)
            {
                _renderer.CurrentGroup = value;
                TextView.InvalidateLayer(KnownLayer.Background);
            }
        }
    }

    public void SetSide(EditorSide side)
    {
        ArgumentNullException.ThrowIfNull(side);
        Side = side;
        _generator.Layout = side.Layout;
        _renderer.Side = side;
        _gutter.Side = side;
        Relayout();
    }

    public void SetBrushes(ToneBrushes brushes)
    {
        ArgumentNullException.ThrowIfNull(brushes);
        _renderer.Brushes = brushes;
        _gutter.Brushes = brushes;
        TextView.InvalidateLayer(KnownLayer.Background);
        _gutter.InvalidateMeasure();
        _gutter.InvalidateVisual();
    }

    public void SetFont(FontFamily family, double size)
    {
        Editor.FontFamily = family;
        Editor.FontSize = size;
        _gutter.FontFamily = family;
        _gutter.FontSize = size;
        _gutter.InvalidateMeasure();
        Relayout();
    }

    /// <summary>Viewport-relative Y of a shared row.</summary>
    public double RowToViewY(double row) => RowToY(row) - TextView.VerticalOffset;

    /// <summary>Document Y (scroll space) of a shared row.</summary>
    public double RowToY(double row)
    {
        if (Editor.Document is not { LineCount: > 0 } document)
        {
            return 0;
        }

        var layout = Side.Layout;
        var line = Math.Min(layout.LineAtRow(row), document.LineCount - 1);
        var within = Math.Clamp(row - layout.BlockStartRow(line), 0, layout.BlockRows(line));
        return TextView.GetVisualTopByDocumentLine(line + 1) + within * RowHeight;
    }

    /// <summary>Shared row at a document Y (scroll space).</summary>
    public double YToRow(double y)
    {
        if (Editor.Document is not { LineCount: > 0 } || RowHeight <= 0)
        {
            return 0;
        }

        var documentLine = TextView.GetDocumentLineByVisualTop(Math.Max(0, y));
        if (documentLine is null)
        {
            return 0;
        }

        var line = documentLine.LineNumber - 1;
        var top = TextView.GetVisualTopByDocumentLine(documentLine.LineNumber);
        var layout = Side.Layout;
        var within = Math.Clamp((y - top) / RowHeight, 0, layout.BlockRows(line));
        return layout.BlockStartRow(line) + within;
    }

    public double HorizontalOffset => TextView.HorizontalOffset;

    /// <summary>Scrolls so <paramref name="row"/> is at the top of the viewport.</summary>
    public void ScrollToRow(double row) => ScrollTo(null, Math.Max(0, RowToY(Math.Max(0, row))));

    public void ScrollToHorizontalOffset(double offset) => ScrollTo(offset, null);

    // TextEditor.ScrollToVerticalOffset is a no-op in AvaloniaEdit 12.0.0, so drive the ScrollViewer directly.
    private void ScrollTo(double? x, double? y)
    {
        if (Editor.TextArea.FindAncestorOfType<ScrollViewer>() is { } viewer)
        {
            viewer.Offset = new Vector(x ?? viewer.Offset.X, y ?? viewer.Offset.Y);
        }
    }

    /// <summary>Document line (0-based) at a viewport point, or -1.</summary>
    public int LineAtViewY(double viewY)
    {
        var line = TextView.GetDocumentLineByVisualTop(Math.Max(0, viewY + TextView.VerticalOffset));
        return line is null ? -1 : line.LineNumber - 1;
    }

    /// <summary>Rebuilds the visual lines so the height tree knows every spacer line's real height (off screen too).</summary>
    public void Relayout()
    {
        TextView.Redraw();
        if (TopLevel.GetTopLevel(TextView) is null || Editor.Document is not { } document)
        {
            return;
        }

        if (_relayoutPending)
        {
            return;
        }

        _relayoutPending = true;
        try
        {
            foreach (var line in _builtSpacerLines.Concat(Side.Layout.SpacerLines).Distinct())
            {
                if (line >= 0 && line < document.LineCount)
                {
                    TextView.GetOrConstructVisualLine(document.GetLineByNumber(line + 1));
                }
            }

            _builtSpacerLines = Side.Layout.SpacerLines;
        }
        finally
        {
            _relayoutPending = false;
        }
    }

    /// <summary>Replaces the document's text with the smallest single edit, keeping undo history and the caret.</summary>
    public static void ApplyText(TextDocument document, string text)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(text);
        var current = document.Text;
        if (current == text)
        {
            return;
        }

        var prefix = 0;
        var max = Math.Min(current.Length, text.Length);
        while (prefix < max && current[prefix] == text[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < max - prefix && current[current.Length - 1 - suffix] == text[text.Length - 1 - suffix])
        {
            suffix++;
        }

        document.Replace(prefix, current.Length - prefix - suffix, text.Substring(prefix, text.Length - prefix - suffix));
    }

    private static ContextMenu BuildContextMenu(TextEditor editor)
    {
        var undo = new MenuItem { Header = "Undo", InputGesture = new KeyGesture(Key.Z, KeyModifiers.Control) };
        var redo = new MenuItem { Header = "Redo", InputGesture = new KeyGesture(Key.Y, KeyModifiers.Control) };
        var cut = new MenuItem { Header = "Cut", InputGesture = new KeyGesture(Key.X, KeyModifiers.Control) };
        var copy = new MenuItem { Header = "Copy", InputGesture = new KeyGesture(Key.C, KeyModifiers.Control) };
        var paste = new MenuItem { Header = "Paste", InputGesture = new KeyGesture(Key.V, KeyModifiers.Control) };
        var selectAll = new MenuItem { Header = "Select All", InputGesture = new KeyGesture(Key.A, KeyModifiers.Control) };
        var find = new MenuItem { Header = "Find", InputGesture = new KeyGesture(Key.F, KeyModifiers.Control) };
        undo.Click += (_, _) => editor.Undo();
        redo.Click += (_, _) => editor.Redo();
        cut.Click += (_, _) => editor.Cut();
        copy.Click += (_, _) => editor.Copy();
        paste.Click += (_, _) => editor.Paste();
        selectAll.Click += (_, _) => editor.SelectAll();
        find.Click += (_, _) => editor.SearchPanel?.Open();
        var menu = new ContextMenu { ItemsSource = new object[] { undo, redo, new Separator(), cut, copy, paste, new Separator(), selectAll, find } };
        menu.Opening += (_, _) =>
        {
            var readOnly = editor.IsReadOnly;
            var hasSelection = editor.SelectionLength > 0;
            undo.IsVisible = redo.IsVisible = cut.IsVisible = paste.IsVisible = !readOnly;
            undo.IsEnabled = editor.CanUndo;
            redo.IsEnabled = editor.CanRedo;
            cut.IsEnabled = hasSelection;
            copy.IsEnabled = hasSelection;
        };
        return menu;
    }
}
