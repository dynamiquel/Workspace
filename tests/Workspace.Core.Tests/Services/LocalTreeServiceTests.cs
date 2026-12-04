using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.Core.Services;
using Workspace.Core.Util;

namespace Workspace.Core.Tests.Services;

public sealed class LocalTreeServiceTests
{
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\ws\dev" : "/ws/dev";
    private static readonly ClientViewMapper Mapper = new(
        "c",
        ["//d/... //c/...", "-//d/Intermediate/... //c/Intermediate/..."],
        caseSensitive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Local(params string[] parts) => Path.Combine([Root, .. parts]);

    private readonly FakeFileSystem _files = new()
    {
        Directories =
        {
            [Root] = [Local("Source"), Local("Intermediate")],
            [Local("Source")] = [],
            [Local("Intermediate")] = [],
        },
        Files =
        {
            [Root] = [Local("Local.txt")],
            [Local("Source")] = [Local("Source", "A.cpp"), Local("Source", "LocalOnly.txt")],
            [Local("Intermediate")] = [Local("Intermediate", "x.obj")],
        },
    };

    private readonly FakeStatus _status = new();

    [Fact]
    public async Task ListChildren_HidesExcludedFoldersAndLocalOnlyFilesByDefault()
    {
        var service = new LocalTreeService(_status, _files);

        var root = await service.ListChildrenAsync(Context(), "//c", Root, Mapper, showLocalOnly: false, Ct);
        var source = await service.ListChildrenAsync(Context(), "//c/Source", Root, Mapper, showLocalOnly: false, Ct);

        Assert.Equal(["Source"], root.Select(entry => entry.Name));
        Assert.Equal(["A.cpp", "NotSynced.cpp"], source.Select(entry => entry.Name));
        Assert.NotNull(source.Single(entry => entry.Name == "NotSynced.cpp").State);
        Assert.False(source.Single(entry => entry.Name == "NotSynced.cpp").State!.IsSynced);
        Assert.DoesNotContain(source, entry => entry.Name == "LocalOnly.txt");
        Assert.DoesNotContain(root.Concat(source), entry => entry.Name == "Intermediate");
    }

    [Fact]
    public async Task ListChildren_ShowLocalOnly_AddsDiskFilesAndKeepsTheDepotStateForTheRest()
    {
        var service = new LocalTreeService(_status, _files);

        var source = await service.ListChildrenAsync(Context(), "//c/Source", Root, Mapper, showLocalOnly: true, Ct);

        var localOnly = Assert.Single(source, entry => entry.Name == "LocalOnly.txt");
        Assert.Null(localOnly.State);
        Assert.Equal("//c/Source/LocalOnly.txt", localOnly.ClientPath);
        Assert.NotNull(Assert.Single(source, entry => entry.Name == "A.cpp").State);
    }

    private static P4Context Context() => new("ssl:perforce:1666", "bob", "c", null);

    private sealed class FakeFileSystem : ILocalFileSystem
    {
        public Dictionary<string, List<string>> Directories { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, List<string>> Files { get; } = new(StringComparer.Ordinal);

        public IReadOnlyList<string> EnumerateDirectories(string path) =>
            Directories.TryGetValue(path, out var dirs) ? dirs : [];

        public IReadOnlyList<string> EnumerateFiles(string path) =>
            Files.TryGetValue(path, out var files) ? files : [];

        public bool FileExists(string path) => Files.Values.Any(files => files.Contains(path));
    }

    private sealed class FakeStatus : IFileStatusService
    {
        public Task<IReadOnlyList<DepotEntry>> ListDepotChildrenAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FileState>> FstatAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FileState>> FstatDirAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
            FstatDirAsync(ctx, clientDirPath, "", ct);

        public Task<IReadOnlyList<DepotEntry>> ListDepotChildrenAsync(
            P4Context ctx, string clientDirPath, string clientRoot, ClientViewMapper mapper, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FileState>> FstatAsync(
            P4Context ctx, IReadOnlyList<string> paths, string clientRoot, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FileState>> FstatDirAsync(
            P4Context ctx, string clientDirPath, string clientRoot, CancellationToken ct) =>
            Task.FromResult(clientDirPath == "//c/Source" ? (IReadOnlyList<FileState>)States : []);

        public Task<IReadOnlyList<DepotEntry>?> GetCachedDepotChildrenAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FileState>?> GetCachedFstatDirAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
            throw new NotSupportedException();

        private static readonly FileState[] States =
        [
            State("A.cpp", 1, "add", null),
            State("NotSynced.cpp", null, "add", null),
            State("Deleted.cpp", 1, "delete", null),
        ];

        private static FileState State(string name, int? have, string headAction, string? openAction) =>
            new($"//d/Source/{name}", $"//c/Source/{name}", Local("Source", name), have, 1, headAction, "text", 1,
                openAction, openAction is null ? null : 0, "text", false, false, false, [], null);
    }
}
