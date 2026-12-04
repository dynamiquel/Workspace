using Workspace.ViewModels.Documents;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class AlignedSideTests
{
    [Fact]
    public void Builder_PutsSpacersBelowThePreviousLineOrAboveTheFirst()
    {
        var builder = new AlignedSideBuilder();
        builder.AddFillerRow();
        builder.AddLine();
        builder.AddFillerRow();
        builder.AddFillerRow();
        builder.AddLine();

        var side = builder.Build(editorLineCount: 3);

        Assert.Equal(1, side.SpacerAbove(0));
        Assert.Equal(2, side.SpacerBelow(0));
        Assert.Equal(6, side.TotalRows);
        Assert.Equal(1, side.TextRow(0));
        Assert.Equal(4, side.TextRow(1));
        Assert.Equal([0], side.SpacerLines);
    }

    [Fact]
    public void LineAtRow_MapsSpacerRowsToTheirLine()
    {
        var side = new AlignedSide(3, new Dictionary<int, (int, int)> { [1] = (2, 1) });

        Assert.Equal(0, side.LineAtRow(0.5));
        Assert.Equal(1, side.LineAtRow(1));
        Assert.Equal(1, side.LineAtRow(4.9));
        Assert.Equal(2, side.LineAtRow(5));
        Assert.Equal(2, side.LineAtRow(100));
        Assert.Equal(4, side.BlockRows(1));
        Assert.Equal(3, side.TextRow(1));
    }

    [Fact]
    public void Builder_HeaderRowsGoAboveTheBlockAndPaddingBelow()
    {
        var builder = new AlignedSideBuilder();
        builder.AddBlock(lineCount: 2, headerRows: 0, totalRows: 2);
        builder.AddBlock(lineCount: 1, headerRows: 1, totalRows: 4);

        var side = builder.Build(editorLineCount: 4);

        Assert.Equal(1, side.SpacerAbove(2));
        Assert.Equal(2, side.SpacerBelow(2));
        Assert.Equal(7, side.TotalRows);
    }

    [Fact]
    public void MapRow_InterpolatesInsideMatchingBlocks()
    {
        RowSpan[] top = [new(0, 2), new(2, 4), new(6, 3)];
        RowSpan[] result = [new(0, 2), new(2, 1), new(3, 3)];

        Assert.Equal(1, MergePresentation.MapRow(1, top, result));
        Assert.Equal(2.5, MergePresentation.MapRow(4, top, result));
        Assert.Equal(4, MergePresentation.MapRow(7, top, result));
        Assert.Equal(8, MergePresentation.MapRow(11, top, result));
    }
}
