using System.Text;
using Workspace.Core.Diff;
using Workspace.Core.Text;

namespace Workspace.Core.Tests.Diff;

public sealed class ThreeWayMergeTests
{
    [Fact]
    public void Merge_NonOverlappingChanges_AppliesBothSides()
    {
        var result = ThreeWayMerge.Merge(Text("a\nb\nc\n"), Text("a\nB\nc\n"), Text("a\nb\nC\n"));

        Assert.False(result.HasConflicts);
        Assert.Equal(["a", "B", "C"], ResultLines(result));
    }

    [Fact]
    public void Merge_OverlappingDifferentChanges_IsAConflict()
    {
        var result = ThreeWayMerge.Merge(Text("a\nb\nc\n"), Text("a\nX\nc\n"), Text("a\nY\nc\n"));

        Assert.True(result.HasConflicts);
        var conflict = Assert.Single(result.Chunks, chunk => chunk.Kind == MergeChunkKind.Conflict);
        Assert.Equal(["X"], conflict.TheirsLines);
        Assert.Equal(["Y"], conflict.YoursLines);
        Assert.Equal(["b"], conflict.BaseLines);
    }

    [Fact]
    public void Merge_EveryChunk_CarriesItsBaseLines()
    {
        var result = ThreeWayMerge.Merge(Text("a\nb\nc\nd\n"), Text("a\nB\nc\nd\n"), Text("a\nb\nc\nD\n"));

        Assert.All(result.Chunks, chunk => Assert.NotNull(chunk.BaseLines));
        Assert.Equal(["b"], Assert.Single(result.Chunks, chunk => chunk.Kind == MergeChunkKind.TheirsOnly).BaseLines);
        Assert.Equal(["d"], Assert.Single(result.Chunks, chunk => chunk.Kind == MergeChunkKind.YoursOnly).BaseLines);
    }

    [Fact]
    public void Merge_IdenticalChanges_IsMergedOnce()
    {
        var result = ThreeWayMerge.Merge(Text("a\nb\nc\n"), Text("a\nX\nc\n"), Text("a\nX\nc\n"));

        Assert.False(result.HasConflicts);
        var both = Assert.Single(result.Chunks, chunk => chunk.Kind == MergeChunkKind.Both);
        Assert.Equal(["X"], both.Lines);
        Assert.Equal(["a", "X", "c"], ResultLines(result));
    }

    [Fact]
    public void Merge_InsertionsAtTheSamePoint_Conflict()
    {
        var result = ThreeWayMerge.Merge(Text("a\nb\n"), Text("a\nX\nb\n"), Text("a\nY\nb\n"));

        Assert.True(result.HasConflicts);
    }

    [Fact]
    public void Merge_DeletionOnOneSide_DeletesTheLine()
    {
        var result = ThreeWayMerge.Merge(Text("a\nb\nc\n"), Text("a\nc\n"), Text("a\nb\nc\n"));

        Assert.False(result.HasConflicts);
        Assert.Equal(["a", "c"], ResultLines(result));
    }

    [Fact]
    public void LinesWithMarkers_UnresolvedConflict_HasMarkers()
    {
        var result = ThreeWayMerge.Merge(Text("a\nb\nc\n"), Text("a\nX\nc\n"), Text("a\nY\nc\n"));

        var lines = ThreeWayMerge.LinesWithMarkers(result);

        Assert.Equal(["a", "<<<<<<< YOURS", "Y", "=======", "X", ">>>>>>> THEIRS", "c"], lines);
    }

    private static List<string> ResultLines(MergeResult result) =>
        [.. result.Chunks.SelectMany(chunk => chunk.Kind == MergeChunkKind.Conflict
            ? chunk.YoursLines ?? []
            : chunk.Lines)];

    private static DecodedText Text(string text) => TextFileCodec.Decode(Encoding.UTF8.GetBytes(text));
}
