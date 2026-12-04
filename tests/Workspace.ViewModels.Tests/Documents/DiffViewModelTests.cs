using System.Text;
using Workspace.Core.Diff;
using Workspace.Core.Settings;
using Workspace.Core.Text;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class DiffViewModelTests
{
    [Fact]
    public void SetDiff_BuildsRealTextsAndStartsWithFirstHunk()
    {
        var model = Create();

        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nb\nc\n"), Decode("a\nB\nc\nd\n"), rightWritable: true);

        Assert.True(model.HasDiff);
        Assert.Equal(2, model.HunkCount);
        Assert.Equal(0, model.CurrentHunkIndex);
        Assert.Equal("a\nb\nc\n", model.LeftText);
        Assert.Equal("a\nB\nc\nd\n", model.RightText);
        Assert.True(model.CanRevertHunk);
        Assert.False(model.IsDirty);
        Assert.Equal("1 of 2 changes", model.HunkText);
        Assert.Equal("+2 -1", model.StatsText);
    }

    [Fact]
    public void SetDiff_AlignsBothSidesWithSpacerRows()
    {
        var model = Create();

        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nc\n"), Decode("a\nb1\nb2\nc\n"), rightWritable: false);

        var presentation = model.Presentation!;
        Assert.Equal(presentation.Left.Layout.TotalRows, presentation.Right.Layout.TotalRows);
        Assert.Equal(2, presentation.Left.Layout.SpacerBelow(0));
        Assert.Equal(presentation.Left.Layout.TextRow(1), presentation.Right.Layout.TextRow(3));
        Assert.Equal(LineTone.Inserted, presentation.Right.ToneAt(1));
        Assert.Equal(LineTone.None, presentation.Left.ToneAt(0));
    }

    [Fact]
    public void SetDiff_ChangedLine_HasWordHighlights()
    {
        var model = Create();

        model.SetDiff("a.cpp", "Have", "Working", Decode("int value = 1;\n"), Decode("int value = 42;\n"), rightWritable: false);

        var right = Assert.Single(model.Presentation!.Right.InlineAt(0));
        Assert.Equal("int value = ".Length, right.Start);
        Assert.Equal(2, right.Length);
        Assert.Equal(LineTone.Removed, model.Presentation.Left.ToneAt(0));
    }

    [Fact]
    public void NextAndPreviousHunk_WrapAroundAndRequestReveal()
    {
        var model = Create();
        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nb\nc\n"), Decode("A\nb\nC\n"), rightWritable: false);
        var revealed = new List<int>();
        model.HunkRevealRequested += (_, index) => revealed.Add(index);

        model.NextHunkCommand.Execute(null);
        Assert.Equal(1, model.CurrentHunkIndex);
        model.NextHunkCommand.Execute(null);
        Assert.Equal(0, model.CurrentHunkIndex);
        model.PreviousHunkCommand.Execute(null);
        Assert.Equal(1, model.CurrentHunkIndex);
        Assert.Equal([1, 0, 1], revealed);
    }

    [Fact]
    public void SelectHunkAtLine_OnlySelectsChangedLines()
    {
        var model = Create();
        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nb\nc\n"), Decode("a\nB\nc\nd\n"), rightWritable: true);

        Assert.True(model.SelectHunkAtLine(leftSide: false, line: 3));
        Assert.Equal(1, model.CurrentHunkIndex);
        Assert.False(model.SelectHunkAtLine(leftSide: false, line: 0));
        Assert.Equal(1, model.CurrentHunkIndex);
        Assert.True(model.SelectHunkAtLine(leftSide: true, line: 1));
        Assert.Equal(0, model.CurrentHunkIndex);
    }

    [Fact]
    public async Task RevertHunk_ChangesTheBufferOnlyWhenWritable()
    {
        var model = Create();
        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nb\n"), Decode("a\nB\n"), rightWritable: false);

        Assert.False(model.CanRevertHunk);
        await model.RevertHunkAsync(0);
        Assert.Equal("a\nB\n", model.RightText);

        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nb\nc\n"), Decode("a\nB\nc\nd\n"), rightWritable: true);
        await model.RevertHunkAsync(0);

        Assert.Equal("a\nb\nc\nd\n", model.RightText);
        Assert.True(model.IsDirty);
        Assert.True(model.SaveCommand.CanExecute(null));
        Assert.Equal(1, model.HunkCount);
    }

    [Fact]
    public async Task UpdateRightText_RecomputesAndSaveKeepsTerminators()
    {
        var model = Create();
        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nb\n"), Decode("a\r\nb\r\n"), rightWritable: true);
        Assert.False(model.HasDiff);

        await model.UpdateRightTextAsync("a\nb\nnew\n", immediate: true);

        Assert.True(model.IsDirty);
        Assert.Equal(1, model.HunkCount);
        var (decoded, text) = model.GetRightForSave();
        Assert.Equal("a\r\nb\r\nnew\r\n", Encoding.UTF8.GetString(TextFileCodec.Encode(decoded)));

        model.MarkSaved(decoded, text);
        Assert.False(model.IsDirty);
    }

    [Fact]
    public void IgnoreWhitespace_HidesIndentationOnlyChanges()
    {
        var model = Create();
        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nb\n"), Decode("a\n    b\n"), rightWritable: false);
        Assert.True(model.HasDiff);

        model.IgnoreWhitespace = true;
        model.SetDiff("a.cpp", "Have", "Working", Decode("a\nb\n"), Decode("a\n    b\n"), rightWritable: false);

        Assert.False(model.HasDiff);
    }

    [Fact]
    public void SetDiff_NoChanges_HasNoCurrentHunk()
    {
        var model = Create();

        model.SetDiff("a.cpp", "Have", "Working", Decode("same\n"), Decode("same\n"), rightWritable: true);

        Assert.False(model.HasDiff);
        Assert.Empty(model.Model!.Hunks);
        Assert.Null(model.CurrentHunkIndex);
        Assert.False(model.CanRevertHunk);
        Assert.Equal("No changes", model.HunkText);
    }

    private static DiffViewModel Create() => new(new DiffService(), new TestOptionsMonitor<P4Options>(new P4Options()));

    private static DecodedText Decode(string text) => TextFileCodec.Decode(Encoding.UTF8.GetBytes(text));
}
