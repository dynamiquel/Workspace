using Workspace.Core.Diff;

namespace Workspace.ViewModels.Documents;

/// <summary>What one aligned editor pane shows: spacer layout, line tints, change groups and word highlights.</summary>
public sealed class EditorSide
{
    private static readonly IReadOnlyList<InlineSpan> NoSpans = [];
    private readonly LineTone[] _tones;
    private readonly int[] _groups;
    private readonly Dictionary<int, List<InlineSpan>> _inline = [];

    public EditorSide(AlignedSide layout, LineTone[] tones, int[] groups, IEnumerable<InlineRange>? inline = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(tones);
        ArgumentNullException.ThrowIfNull(groups);
        Layout = layout;
        _tones = tones;
        _groups = groups;
        foreach (var range in inline ?? [])
        {
            if (!_inline.TryGetValue(range.Line, out var spans))
            {
                _inline[range.Line] = spans = [];
            }

            spans.Add(new InlineSpan(range.Start, range.Length));
        }
    }

    public static EditorSide Empty { get; } = new(AlignedSide.Empty, [], []);

    public AlignedSide Layout { get; }

    public LineTone ToneAt(int line) => line >= 0 && line < _tones.Length ? _tones[line] : LineTone.None;

    /// <summary>Hunk or merge chunk index the line belongs to, or -1.</summary>
    public int GroupAt(int line) => line >= 0 && line < _groups.Length ? _groups[line] : -1;

    public IReadOnlyList<InlineSpan> InlineAt(int line) => _inline.TryGetValue(line, out var spans) ? spans : NoSpans;
}
