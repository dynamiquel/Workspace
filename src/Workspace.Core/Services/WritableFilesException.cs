namespace Workspace.Core.Services;

/// <summary>
/// A sync could not update files that are writable but not opened (p4's "Can't clobber writable file").
/// The UI offers a force sync for these local paths, like P4V's Replace Writable Files dialog.
/// </summary>
public sealed class WritableFilesException : Exception
{
    public WritableFilesException(IReadOnlyList<string> localPaths)
        : base($"{localPaths.Count} writable {(localPaths.Count == 1 ? "file" : "files")} cannot be updated.")
    {
        LocalPaths = localPaths;
    }

    public IReadOnlyList<string> LocalPaths { get; }
}
