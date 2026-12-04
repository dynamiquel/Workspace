using Workspace.Core.Backend;
using Workspace.Core.Commands;

namespace Workspace.Core.Services;

/// <summary>File bytes from the depot (<c>print -o</c>) and the working tree, plus the atomic write used by merge/revert.</summary>
public sealed class ContentService(IP4Runner runner, AppPaths paths) : IContentService
{
    public async Task<byte[]> GetRevisionBytesAsync(P4Context ctx, string fileSpec, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(fileSpec);

        Directory.CreateDirectory(paths.TempDirectory);
        var tempFile = Path.Combine(paths.TempDirectory, "print-" + Guid.NewGuid().ToString("N"));
        try
        {
            await runner.RunAsync(ctx, P4Commands.Print(fileSpec, tempFile), ct).ConfigureAwait(false);
            return await File.ReadAllBytesAsync(tempFile, ct).ConfigureAwait(false);
        }
        finally
        {
            TryDelete(tempFile);
        }
    }

    public Task<byte[]> GetLocalBytesAsync(string localPath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        return File.ReadAllBytesAsync(localPath, ct);
    }

    public async Task<string> WriteTempCopyAsync(string fileName, byte[] bytes, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(bytes);

        var folder = Path.Combine(paths.TempDirectory, "copy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Path.GetFileName(fileName));
        await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
        return path;
    }

    public async Task WriteLocalAsync(string localPath, byte[] bytes, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        ArgumentNullException.ThrowIfNull(bytes);

        var tempFile = localPath + ".workspace.tmp";
        try
        {
            await File.WriteAllBytesAsync(tempFile, bytes, ct).ConfigureAwait(false);
            File.Move(tempFile, localPath, overwrite: true);
        }
        finally
        {
            TryDelete(tempFile);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            // p4 can leave the print target read-only on Windows; clearing it makes the delete possible.
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next start's temp cleanup removes it.
        }
    }
}
