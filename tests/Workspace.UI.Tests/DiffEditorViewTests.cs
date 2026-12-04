using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Workspace.Core.Diff;
using Workspace.Core.Models;
using Workspace.Core.Settings;
using Workspace.Core.Text;
using Workspace.UI.Views;
using Workspace.UI.Views.Controls;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Pending;

namespace Workspace.UI.Tests;

public sealed class DiffEditorViewTests
{
    [AvaloniaFact]
    public async Task DiffView_SpacerRowsAlignMatchingLinesWithoutFillerText()
    {
        var model = await LoadAsync("a\nc\n", "a\nb1\nb2\nc\n", rightWritable: false);
        var (window, left, right) = Show(model);

        Assert.Equal("a\nc\n", left.Document.Text);
        var lineHeight = left.TextArea.TextView.DefaultLineHeight;
        var spacerLine = left.TextArea.TextView.GetOrConstructVisualLine(left.Document.GetLineByNumber(1));
        Assert.Equal(3 * lineHeight, spacerLine.Height, 0.5);
        Assert.Equal(
            right.TextArea.TextView.GetVisualTopByDocumentLine(4),
            left.TextArea.TextView.GetVisualTopByDocumentLine(2),
            0.5);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DiffView_ScrollingEitherSideKeepsTheOtherOnTheSameLine()
    {
        var leftLines = Enumerable.Range(1, 300).Select(index => $"line {index}").ToList();
        var rightLines = leftLines.Take(100).Concat(Enumerable.Range(1, 30).Select(index => $"added {index}")).Concat(leftLines.Skip(100)).ToList();
        var model = await LoadAsync(Join(leftLines), Join(rightLines), rightWritable: false);
        var (window, left, right) = Show(model, height: 400);

        ScrollTo(right, right.TextArea.TextView.GetVisualTopByDocumentLine(rightLines.IndexOf("line 150") + 1));
        Settle(window);
        Assert.Equal("line 150", TopLineText(right));
        Assert.Equal("line 150", TopLineText(left));
        Assert.Equal(right.ExtentHeight, left.ExtentHeight, 1);

        ScrollTo(left, left.TextArea.TextView.GetVisualTopByDocumentLine(leftLines.IndexOf("line 40") + 1));
        Settle(window);
        Assert.Equal("line 40", TopLineText(right));
        window.Close();
    }

    [AvaloniaFact]
    public async Task DiffView_EditableRightSide_RevertBlockIsUndoable()
    {
        var model = await LoadAsync("a\nb\nc\n", "a\nB\nc\n", rightWritable: true);
        var (window, _, right) = Show(model);
        Assert.False(right.IsReadOnly);

        await model.RevertHunkAsync(0);
        window.UpdateLayout();

        Assert.Equal("a\nb\nc\n", right.Document.Text);
        Assert.True(right.CanUndo);
        Assert.True(model.IsDirty);
        window.Close();
    }

    [AvaloniaFact]
    public void MergeView_TopPanesStayAlignedAfterAConflict()
    {
        var services = ((App)Application.Current!).Services;
        var row = new ChangelistFileRowViewModel(
            new FileState("//demo/Dev/Source/A.cpp", "//bob-dev/Source/A.cpp", "/ws/Source/A.cpp",
                1, 2, "edit", "text", 5, "edit", 9, "text", true, false, false, [], null),
            changelistHasShelf: false, fileIsShelved: false);
        var document = services.GetRequiredService<DocumentFactory>().CreateMerge(row);
        document.SetMerge(Decode("1\n2\n3\n4\n"), Decode("1\nT1\nT2\nT3\n3\n4\n"), Decode("1\nY\n3\n4\n"), "A.cpp#2", "A.cpp#1");
        var window = new Window { Content = new MergeDocumentView { DataContext = document }, Width = 1000, Height = 700 };
        window.Show();
        window.UpdateLayout();

        var editors = window.GetVisualDescendants().OfType<TextEditor>().ToList();
        var theirs = Assert.Single(editors, editor => editor.Document.Text.StartsWith("1\nT1", StringComparison.Ordinal));
        var yours = Assert.Single(editors, editor => editor.IsReadOnly && editor.Document.Text.StartsWith("1\nY", StringComparison.Ordinal));
        Assert.Equal(
            theirs.TextArea.TextView.GetVisualTopByDocumentLine(5),
            yours.TextArea.TextView.GetVisualTopByDocumentLine(3),
            0.5);

        document.Conflicts[0].ToggleYoursCommand.Execute(null);
        document.Conflicts[0].ToggleTheirsCommand.Execute(null);
        window.UpdateLayout();
        var result = Assert.Single(editors, editor => !editor.IsReadOnly);
        Assert.Equal("1\nY\nT1\nT2\nT3\n3\n4\n", result.Document.Text);
        window.Close();
        document.Dispose();
    }

    private static (Window Window, TextEditor Left, TextEditor Right) Show(DiffViewModel model, double height = 600)
    {
        var window = new Window { Content = new DiffView { DataContext = model }, Width = 1000, Height = height };
        window.Show();
        Settle(window);
        var editors = window.GetVisualDescendants().OfType<TextEditor>().ToList();
        Assert.Equal(2, editors.Count);
        var left = editors.Single(editor => editor.Name == "LeftEditor");
        var right = editors.Single(editor => editor.Name == "RightEditor");
        return (window, left, right);
    }

    private static void ScrollTo(TextEditor editor, double y)
    {
        var viewer = editor.TextArea.FindAncestorOfType<ScrollViewer>()!;
        viewer.Offset = new Vector(viewer.Offset.X, y);
    }

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static string TopLineText(TextEditor editor)
    {
        var view = editor.TextArea.TextView;
        var line = view.GetDocumentLineByVisualTop(view.VerticalOffset + 1)!;
        return editor.Document.GetText(line);
    }

    private static async Task<DiffViewModel> LoadAsync(string left, string right, bool rightWritable)
    {
        var services = ((App)Application.Current!).Services;
        var model = new DiffViewModel(services.GetRequiredService<IDiffService>(), services.GetRequiredService<IOptionsMonitor<P4Options>>());
        await model.LoadAsync(
            "a.txt", Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right), rightWritable, "Left", "Right",
            TestContext.Current.CancellationToken);
        return model;
    }

    private static string Join(IEnumerable<string> lines) => string.Concat(lines.Select(line => line + "\n"));

    private static DecodedText Decode(string text) => TextFileCodec.Decode(Encoding.UTF8.GetBytes(text));
}
