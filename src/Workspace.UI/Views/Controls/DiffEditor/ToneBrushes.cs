using Avalonia.Controls;
using Avalonia.Media;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Views.Controls.DiffEditor;

/// <summary>Theme brushes for diff and merge decorations, re-resolved when the theme changes.</summary>
public sealed class ToneBrushes
{
    private readonly Dictionary<LineTone, (IBrush Line, IBrush Strong, IBrush Marker)> _tones = [];

    private ToneBrushes()
    {
    }

    public static ToneBrushes Empty { get; } = new();

    public IBrush Hatch { get; private init; } = Brushes.Transparent;

    public IBrush Accent { get; private init; } = Brushes.Transparent;

    public IBrush LineNumber { get; private init; } = Brushes.Gray;

    public IBrush LineNumberCurrent { get; private init; } = Brushes.Gray;

    public IBrush Header { get; private init; } = Brushes.Transparent;

    public IBrush HeaderText { get; private init; } = Brushes.Gray;

    public IBrush Link { get; private init; } = Brushes.DodgerBlue;

    public IBrush EditorBackground { get; private init; } = Brushes.Transparent;

    public FontFamily UiFont { get; private init; } = FontFamily.Default;

    public FontFamily IconFont { get; private init; } = FontFamily.Default;

    public static ToneBrushes Resolve(Control host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var brushes = new ToneBrushes
        {
            Hatch = Find(host, "Workspace.Diff.Hatch"),
            Accent = Find(host, "Workspace.Diff.CurrentHunk"),
            LineNumber = Find(host, "SemiColorText3", Brushes.Gray),
            LineNumberCurrent = Find(host, "SemiColorText1", Brushes.Gray),
            Header = Find(host, "Workspace.Merge.Header"),
            HeaderText = Find(host, "SemiColorText2", Brushes.Gray),
            Link = Find(host, "SemiColorPrimary", Brushes.DodgerBlue),
            EditorBackground = Find(host, "Workspace.Surface.Editor"),
            UiFont = host.TryFindResource("Workspace.Font.Sans", out var sans) && sans is FontFamily ui ? ui : FontFamily.Default,
            IconFont = host.TryFindResource("Workspace.Font.Icons", out var icons) && icons is FontFamily icon ? icon : FontFamily.Default,
        };
        brushes.Add(host, LineTone.Removed, "Workspace.Diff.Deleted", "Workspace.Diff.DeletedStrong", "Workspace.Diff.DeletedGutter");
        brushes.Add(host, LineTone.Inserted, "Workspace.Diff.Inserted", "Workspace.Diff.InsertedStrong", "Workspace.Diff.InsertedGutter");
        brushes.Add(host, LineTone.Incoming, "Workspace.Merge.Incoming", "Workspace.Merge.Incoming", "Workspace.Merge.IncomingStrong");
        brushes.Add(host, LineTone.Current, "Workspace.Merge.Current", "Workspace.Merge.Current", "Workspace.Merge.CurrentStrong");
        brushes.Add(host, LineTone.Conflict, "Workspace.Merge.Conflict", "Workspace.Merge.Conflict", "Workspace.Merge.ConflictStrong");
        brushes.Add(host, LineTone.Resolved, "Workspace.Merge.Resolved", "Workspace.Merge.Resolved", "Workspace.Merge.ResolvedStrong");
        return brushes;
    }

    /// <summary>Whole-line tint, or null for untinted lines.</summary>
    public IBrush? Line(LineTone tone) => _tones.TryGetValue(tone, out var entry) ? entry.Line : null;

    /// <summary>Word-level highlight.</summary>
    public IBrush? Strong(LineTone tone) => _tones.TryGetValue(tone, out var entry) ? entry.Strong : null;

    /// <summary>Opaque colour for gutter markers, the overview ruler and status labels.</summary>
    public IBrush? Marker(LineTone tone) => _tones.TryGetValue(tone, out var entry) ? entry.Marker : null;

    private void Add(Control host, LineTone tone, string line, string strong, string marker) =>
        _tones[tone] = (Find(host, line), Find(host, strong), Find(host, marker));

    private static IBrush Find(Control host, string key, IBrush? fallback = null) =>
        host.TryFindResource(key, host.ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback ?? Brushes.Transparent;
}
