using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Workspace.Core.Models;
using Workspace.ViewModels.Documents;

namespace Workspace.UI.Tests;

/// <summary>Every document type resolves its registered view and renders. Content is covered by the ViewModel tests.</summary>
public sealed class DocumentViewSmokeTests
{
    public static TheoryData<string> DocumentKinds => ["folder", "file", "pending", "submitted", "diff", "merge"];

    [AvaloniaTheory]
    [MemberData(nameof(DocumentKinds))]
    public void Document_RendersItsRegisteredView(string kind)
    {
        var factory = ((App)Application.Current!).Services.GetRequiredService<DocumentFactory>();
        using IDocumentViewModel document = kind switch
        {
            "folder" => factory.CreateFolderHistory("//bob-dev/Source", "Source", "//demo/Dev/Source"),
            "file" => factory.CreateFile("file://demo/Dev/Source/A.cpp", "A.cpp", "//bob-dev/Source/A.cpp",
                                         "//demo/Dev/Source/A.cpp", "/ws/Source/A.cpp", "text", fromWorkspace: true),
            "pending" => factory.CreatePendingChangelist(new PendingChangelist(
                new ChangelistSummary(9, "bob", "bob-dev", DateTimeOffset.UnixEpoch, "Work", ChangelistStatus.Pending, true),
                1, 1, false, false)),
            "submitted" => factory.CreateSubmittedChangelist(9),
            "diff" => factory.CreateRevisionDiff("//demo/Dev/Source/A.cpp", "A.cpp", 3, "text"),
            _ => factory.CreateMerge(new ChangelistFileRowViewModel(
                new FileState("//demo/Dev/Source/A.cpp", "//bob-dev/Source/A.cpp", "/ws/Source/A.cpp",
                              1, 2, "edit", "text", 5, "edit", 9, "text", true, false, false, [], null),
                changelistHasShelf: false, fileIsShelved: false)),
        };
        var window = new Window { Content = document, Width = 1000, Height = 700 };

        window.Show();
        window.UpdateLayout();

        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
                              t => t.Text?.StartsWith("No view registered", StringComparison.Ordinal) == true);
        Assert.NotNull(window.CaptureRenderedFrame());
        window.Close();
    }
}
