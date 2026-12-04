using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Workspace.Core;
using Workspace.Core.Backend;
using Workspace.Core.Services;
using Workspace.Core.Settings;
using Workspace.Core.Tests.Backend;

namespace Workspace.Core.Tests.Services;

public sealed class ContentServiceLocalTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WorkspaceTests", "content-local-" + Guid.NewGuid().ToString("N")[..12]);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task GetLocalBytes_AndWriteLocal_RoundTrip()
    {
        var service = CreateService();
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "file.txt");
        await File.WriteAllTextAsync(path, "before", TestContext.Current.CancellationToken);
        var bytes = Encoding.UTF8.GetBytes("after\r\nsecond");

        await service.WriteLocalAsync(path, bytes, TestContext.Current.CancellationToken);

        Assert.Equal(bytes, await service.GetLocalBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(path + ".workspace.tmp"));
    }

    private ContentService CreateService()
    {
        var options = new P4Options { P4Path = "p4" };
        var runner = new P4Runner(new TestOptionsMonitor<P4Options>(options), new RecordingCommandLog(), TimeProvider.System,
                                  NullLogger<P4Runner>.Instance);
        return new ContentService(runner, AppPaths.Create(_root));
    }
}
