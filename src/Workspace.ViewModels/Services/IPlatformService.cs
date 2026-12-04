namespace Workspace.ViewModels.Services;

public interface IPlatformService
{
    Task CopyTextAsync(string text);
    void RevealInFileManager(string localPath);

    /// <summary>Opens a folder in the file manager, creating it first when missing.</summary>
    void OpenFolder(string folder);
    void OpenUrl(string url);

    /// <summary>Uses the <c>P4:EditorCommand</c> template.</summary>
    void OpenInEditor(string localPath, int? line);

    /// <summary>Uses the <c>P4:DiffToolCommand</c> template.</summary>
    void OpenInDiffTool(string leftPath, string rightPath);
}
