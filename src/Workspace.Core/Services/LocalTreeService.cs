using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Mapping;
using Workspace.Core.Models;
using Workspace.Core.Util;

namespace Workspace.Core.Services;

/// <summary>
/// Lists one workspace folder: local folders and files the view maps, merged with the depot's direct
/// files. Never recurses; one disk scan and one fstat per expand. Run from a background thread.
/// </summary>
public sealed class LocalTreeService(IFileStatusService status, ILocalFileSystem files) : ILocalTreeService
{
    public async Task<IReadOnlyList<DepotEntry>> ListChildrenAsync(
        P4Context ctx, string clientDirPath, string clientRoot, ClientViewMapper mapper, bool showLocalOnly, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(clientDirPath);
        ArgumentException.ThrowIfNullOrEmpty(clientRoot);
        ArgumentNullException.ThrowIfNull(mapper);

        var localDir = mapper.ClientToLocal(clientDirPath, clientRoot);
        var localDirs = localDir is null ? [] : files.EnumerateDirectories(localDir);
        var localFiles = localDir is null ? [] : files.EnumerateFiles(localDir);
        var states = await status.FstatDirAsync(ctx, clientDirPath, clientRoot, ct).ConfigureAwait(false);

        var entries = new List<DepotEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in localDirs)
        {
            var clientPath = mapper.LocalToClient(directory, clientRoot);
            if (clientPath is not null && mapper.IsClientDirRelevant(clientPath) && seen.Add(clientPath))
            {
                entries.Add(new DepotEntry(DepotEntryKind.Folder, Path.GetFileName(directory), clientPath, null)
                {
                    DepotPath = mapper.ClientToDepotDir(clientPath),
                });
            }
        }

        foreach (var state in states)
        {
            if (state.ClientPath is not { } clientPath || IsHiddenAtHead(state) || !seen.Add(clientPath))
            {
                continue;
            }

            entries.Add(RecordMappers.ToFileEntry(state, clientDirPath));
        }

        // Local-only files come last: they have no depot path or have revision.
        foreach (var file in localFiles)
        {
            var clientPath = mapper.LocalToClient(file, clientRoot);
            if (clientPath is null || !mapper.IsClientFileMapped(clientPath) || !seen.Add(clientPath))
            {
                continue;
            }

            if (showLocalOnly)
            {
                entries.Add(new DepotEntry(DepotEntryKind.File, Path.GetFileName(file), clientPath, null)
                {
                    DepotPath = mapper.ClientToDepot(clientPath),
                });
            }
        }

        entries.Sort(static (left, right) =>
        {
            if (left.Kind != right.Kind)
            {
                return left.Kind == DepotEntryKind.Folder ? -1 : 1;
            }

            var byName = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            return byName != 0 ? byName : StringComparer.Ordinal.Compare(left.Name, right.Name);
        });
        return entries;
    }

    public Task<IReadOnlyList<FileState>?> GetCachedFstatAsync(P4Context ctx, string clientDirPath, CancellationToken ct) =>
        status.GetCachedFstatDirAsync(ctx, clientDirPath, ct);

    private static bool IsHiddenAtHead(FileState state) =>
        !state.IsOpened && state.HeadAction is "delete" or "move/delete";
}
