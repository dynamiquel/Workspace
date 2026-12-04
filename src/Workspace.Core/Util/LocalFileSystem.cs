namespace Workspace.Core.Util;

/// <summary>The real disk. Call from the thread pool; enumeration can block on a slow volume.</summary>
public sealed class LocalFileSystem : ILocalFileSystem
{
    public IReadOnlyList<string> EnumerateDirectories(string path) =>
        Directory.Exists(path) ? Directory.EnumerateDirectories(path).ToList() : [];

    public IReadOnlyList<string> EnumerateFiles(string path) =>
        Directory.Exists(path) ? Directory.EnumerateFiles(path).ToList() : [];

    public bool FileExists(string path) => File.Exists(path);
}
