using Workspace.Core.Backend;
using Workspace.Core.Services;

namespace Workspace.ViewModels.Tests.Fakes;

internal sealed class FakeContentService : IContentService
{
    public Func<P4Context, string, CancellationToken, Task<byte[]>>? Revision { get; set; }

    public Func<string, CancellationToken, Task<byte[]>>? Local { get; set; }

    public List<(string Spec, CancellationToken Token)> RevisionCalls { get; } = [];

    public List<string> LocalCalls { get; } = [];

    public List<(string Path, byte[] Bytes)> Writes { get; } = [];

    public Task<byte[]> GetRevisionBytesAsync(P4Context ctx, string fileSpec, CancellationToken ct)
    {
        RevisionCalls.Add((fileSpec, ct));
        return Revision is { } load ? load(ctx, fileSpec, ct) : Task.FromResult(Array.Empty<byte>());
    }

    public Task<byte[]> GetLocalBytesAsync(string localPath, CancellationToken ct)
    {
        LocalCalls.Add(localPath);
        return Local is { } load ? load(localPath, ct) : Task.FromResult(Array.Empty<byte>());
    }

    public Task WriteLocalAsync(string localPath, byte[] bytes, CancellationToken ct)
    {
        Writes.Add((localPath, bytes));
        return Task.CompletedTask;
    }

    public List<(string FileName, byte[] Bytes)> TempCopies { get; } = [];

    public Task<string> WriteTempCopyAsync(string fileName, byte[] bytes, CancellationToken ct)
    {
        TempCopies.Add((fileName, bytes));
        return Task.FromResult($"/tmp/copy-{TempCopies.Count}/{fileName}");
    }
}
