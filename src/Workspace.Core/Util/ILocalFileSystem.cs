namespace Workspace.Core.Util;

/// <summary>One folder's local entries, off the UI thread. Lets the workspace tree be tested without a disk.</summary>
public interface ILocalFileSystem
{
    /// <summary>Immediate subfolders; empty when the folder does not exist.</summary>
    IReadOnlyList<string> EnumerateDirectories(string path);

    /// <summary>Immediate files; empty when the folder does not exist.</summary>
    IReadOnlyList<string> EnumerateFiles(string path);

    bool FileExists(string path);
}
