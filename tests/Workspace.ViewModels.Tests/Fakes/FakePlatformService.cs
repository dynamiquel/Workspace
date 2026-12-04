using Workspace.ViewModels.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakePlatformService : IPlatformService
{
    public List<string> Copied { get; } = [];

    public List<string> OpenedFolders { get; } = [];

    public List<string> Revealed { get; } = [];

    public List<string> OpenedUrls { get; } = [];

    public List<(string Path, int? Line)> OpenedInEditor { get; } = [];

    public Task CopyTextAsync(string text)
    {
        Copied.Add(text);
        return Task.CompletedTask;
    }

    public void RevealInFileManager(string localPath) => Revealed.Add(localPath);

    public void OpenFolder(string folder) => OpenedFolders.Add(folder);

    public void OpenUrl(string url) => OpenedUrls.Add(url);

    public void OpenInEditor(string localPath, int? line) => OpenedInEditor.Add((localPath, line));

    public List<(string Left, string Right)> OpenedInDiffTool { get; } = [];

    public void OpenInDiffTool(string leftPath, string rightPath) => OpenedInDiffTool.Add((leftPath, rightPath));
}
