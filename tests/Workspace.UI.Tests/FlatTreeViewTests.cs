using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workspace.UI.Views.Controls;
using Workspace.ViewModels.Trees;

namespace Workspace.UI.Tests;

public sealed class FlatTreeViewTests
{
    private const int BigFolderSize = 100_000;

    [AvaloniaFact]
    public async Task HundredThousandChildren_ExpandAndRenderVirtualized()
    {
        var tree = CreateTree();
        var (window, list) = Show(tree);

        var watch = Stopwatch.StartNew();
        await tree.ExpandAsync(tree.Roots[0]);
        window.UpdateLayout();
        watch.Stop();

        Assert.Equal(BigFolderSize + 2, tree.Rows.Count);
        Assert.InRange(Realized(list).Count, 1, 100);
#if !DEBUG
        Assert.True(watch.ElapsedMilliseconds < 300, $"Expand and layout took {watch.ElapsedMilliseconds} ms");
#endif

        list.ScrollIntoView(tree.Rows[^1]);
        window.UpdateLayout();
        Assert.Contains(Realized(list), item => ReferenceEquals(item.DataContext, tree.Rows[^1]));
        Assert.NotNull(window.CaptureRenderedFrame());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Mouse_ChevronTogglesAndClickActivates()
    {
        var tree = CreateTree(size: 3);
        var activated = new List<(string, bool)>();
        tree.Activated += (_, e) => activated.Add((e.Node, e.Pin));
        var (window, list) = Show(tree);
        var big = Realized(list)[0];

        Click(window, big.GetVisualDescendants().OfType<Panel>().First(p => p.Classes.Contains("treeChevron")));
        await UntilAsync(() => tree.Rows.Count == 5);

        Click(window, Realized(list)[1].GetVisualDescendants().OfType<ContentControl>().First());
        Assert.Equal([("big/000000", false)], activated);
        Assert.Same(tree.Rows[1], tree.SelectedRow);

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal(("big/000000", true), activated[^1]);

        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        window.KeyRelease(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        window.KeyRelease(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Assert.Equal(2, tree.Rows.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task LoadError_ShowsTheErrorAndRetryLoadsAgain()
    {
        var loads = 0;
        var tree = new FlatTreeViewModel<string>((_, _) =>
        {
            Interlocked.Increment(ref loads);
            throw new IOException("The server went away.");
        }, _ => true);
        tree.SetRoots(["big"]);
        var (window, list) = Show(tree);

        await tree.ExpandAsync(tree.Roots[0]);
        window.UpdateLayout();

        var errorItem = Realized(list)[1];
        Assert.IsType<FlatTreeErrorRow>(errorItem.DataContext);
        var texts = errorItem.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("The server went away.", texts);
        Click(window, Assert.Single(errorItem.GetVisualDescendants().OfType<Button>()));
        await UntilAsync(() => Volatile.Read(ref loads) == 2);
        window.Close();
    }

    private static FlatTreeViewModel<string> CreateTree(int size = BigFolderSize)
    {
        IReadOnlyList<string> children = [.. Enumerable.Range(0, size).Select(i => $"big/{i:D6}")];
        var tree = new FlatTreeViewModel<string>((node, _) => Task.FromResult(node == "big" ? children : []),
                                                 node => node == "big", StringComparer.Ordinal);
        tree.SetRoots(["big", "small"]);
        return tree;
    }

    private static (Window Window, ListBox List) Show(FlatTreeViewModel tree)
    {
        var view = new FlatTreeView { DataContext = tree };
        var window = new Window { Width = 400, Height = 600, Content = view };
        window.Show();
        window.UpdateLayout();
        return (window, view.GetVisualDescendants().OfType<ListBox>().Single());
    }

    private static List<ListBoxItem> Realized(ListBox list) =>
        [.. list.GetRealizedContainers().OfType<ListBoxItem>().Where(i => i.IsVisible).OrderBy(i => list.IndexFromContainer(i))];

    private static void Click(Window window, Visual target)
    {
        var center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
        window.UpdateLayout();
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(deadline.ElapsedMilliseconds < 5000, "Timed out");
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
