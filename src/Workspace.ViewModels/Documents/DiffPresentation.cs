using Workspace.Core.Diff;
using Workspace.Core.Text;

namespace Workspace.ViewModels.Documents;

/// <summary>A computed side-by-side diff ready to draw: both panes plus the aligned rows of every hunk.</summary>
public sealed class DiffPresentation
{
    private DiffPresentation(DiffModel model, EditorSide left, EditorSide right, IReadOnlyList<RowSpan> hunkRows)
    {
        Model = model;
        Left = left;
        Right = right;
        HunkRows = hunkRows;
        Added = model.Hunks.Sum(hunk => hunk.RightCount);
        Removed = model.Hunks.Sum(hunk => hunk.LeftCount);
    }

    public DiffModel Model { get; }

    public EditorSide Left { get; }

    public EditorSide Right { get; }

    /// <summary>Aligned rows of each hunk, indexed like <see cref="DiffModel.Hunks"/>.</summary>
    public IReadOnlyList<RowSpan> HunkRows { get; }

    public int TotalRows => Math.Max(Left.Layout.TotalRows, Right.Layout.TotalRows);

    public int Added { get; }

    public int Removed { get; }

    /// <summary>CPU-bound for large files; call off the UI thread.</summary>
    public static DiffPresentation Build(DiffModel model, DecodedText left, DecodedText right, InlineChanges inline)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        ArgumentNullException.ThrowIfNull(inline);

        var leftLines = TextEditMapper.EditorLineCount(left);
        var rightLines = TextEditMapper.EditorLineCount(right);
        var leftTones = new LineTone[leftLines];
        var rightTones = new LineTone[rightLines];
        var leftGroups = Filled(leftLines);
        var rightGroups = Filled(rightLines);
        var leftBuilder = new AlignedSideBuilder();
        var rightBuilder = new AlignedSideBuilder();
        var hunkRows = new RowSpan[model.Hunks.Count];

        for (var r = 0; r < model.Rows.Count; r++)
        {
            var row = model.Rows[r];
            Place(row.LeftLineNumber, row.HunkIndex, LineTone.Removed, leftBuilder, leftTones, leftGroups);
            Place(row.RightLineNumber, row.HunkIndex, LineTone.Inserted, rightBuilder, rightTones, rightGroups);
            if (row.HunkIndex is { } hunk && hunk < hunkRows.Length)
            {
                hunkRows[hunk] = hunkRows[hunk].Count == 0
                    ? new RowSpan(r, 1)
                    : hunkRows[hunk] with { Count = r - hunkRows[hunk].Start + 1 };
            }
        }

        return new DiffPresentation(
            model,
            new EditorSide(leftBuilder.Build(leftLines), leftTones, leftGroups, inline.Left),
            new EditorSide(rightBuilder.Build(rightLines), rightTones, rightGroups, inline.Right),
            hunkRows);
    }

    private static void Place(
        int? lineNumber, int? hunk, LineTone tone, AlignedSideBuilder builder, LineTone[] tones, int[] groups)
    {
        if (lineNumber is not { } number)
        {
            builder.AddFillerRow();
            return;
        }

        builder.AddLine();
        var line = number - 1;
        if (hunk is { } index && line < tones.Length)
        {
            tones[line] = tone;
            groups[line] = index;
        }
    }

    private static int[] Filled(int count)
    {
        var groups = new int[count];
        Array.Fill(groups, -1);
        return groups;
    }
}
