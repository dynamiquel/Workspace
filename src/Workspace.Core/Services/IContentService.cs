using Workspace.Core.Backend;

namespace Workspace.Core.Services;

public interface IContentService
{
    /// <param name="fileSpec">e.g. <c>//a/b#3</c>, <c>//a/b@=123</c>, <c>//a/b#have</c>.</param>
    Task<byte[]> GetRevisionBytesAsync(P4Context ctx, string fileSpec, CancellationToken ct);
    Task<byte[]> GetLocalBytesAsync(string localPath, CancellationToken ct);

    /// <summary>Atomic: temp file + replace.</summary>
    Task WriteLocalAsync(string localPath, byte[] bytes, CancellationToken ct);

    /// <summary>Writes a copy under the app's temp folder, keeping <paramref name="fileName"/> so tools pick the language.</summary>
    Task<string> WriteTempCopyAsync(string fileName, byte[] bytes, CancellationToken ct);
}
