using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Workspace.Core.Backend;
using Workspace.Core.Models;
using Workspace.Core.Text;

namespace Workspace.Core.Services;

/// <summary>
/// Compares the working copy of every opened file with its shelved revision. Text and binary files
/// use the shelf digest when the format allows it; other types are printed and decoded, then compared as text.
/// </summary>
public sealed partial class ShelfMatchService(IContentService content, ILogger<ShelfMatchService> logger) : IShelfMatchService
{
    private const int MaxConcurrency = 4;

    public async Task<IReadOnlyDictionary<string, ShelfMatch>> ComputeAsync(
        P4Context ctx, ChangelistFiles cl, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(cl);

        var opened = cl.Opened
            .Where(file => file.OpenAction is not null)
            .GroupBy(file => file.DepotPath, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var shelved = cl.Shelved
            .GroupBy(file => file.DepotPath, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var results = new ConcurrentDictionary<string, ShelfMatch>(StringComparer.Ordinal);
        var tasks = new List<Task>(shelved.Count);
        using var gate = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);

        foreach (var file in shelved.Values)
        {
            results[file.DepotPath] = ShelfMatch.Checking;
            tasks.Add(ComputeOneAsync(ctx, cl, opened, file, results, gate, ct));
        }

        foreach (var path in opened.Keys)
        {
            if (!shelved.ContainsKey(path))
            {
                results[path] = ShelfMatch.NotShelved;
            }
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return results;
    }

    private async Task ComputeOneAsync(
        P4Context ctx,
        ChangelistFiles cl,
        IReadOnlyDictionary<string, FileState> opened,
        ShelvedFile shelved,
        ConcurrentDictionary<string, ShelfMatch> results,
        SemaphoreSlim gate,
        CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            results[shelved.DepotPath] = opened.TryGetValue(shelved.DepotPath, out var state)
                ? await CompareAsync(ctx, cl.Summary.Number, state, shelved, ct).ConfigureAwait(false)
                : ShelfMatch.NotOpened;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            Log.CompareFailed(logger, shelved.DepotPath, e);
            results[shelved.DepotPath] = ShelfMatch.Unknown;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<ShelfMatch> CompareAsync(
        P4Context ctx, int change, FileState opened, ShelvedFile shelved, CancellationToken ct)
    {
        var shelfDelete = IsDelete(shelved.Action);
        var openedDelete = IsDelete(opened.OpenAction);
        if (shelfDelete)
        {
            return openedDelete ? ShelfMatch.Matches : ShelfMatch.Differs;
        }

        if (openedDelete)
        {
            return ShelfMatch.Differs;
        }

        if (opened.LocalPath is not { } localPath)
        {
            return ShelfMatch.Unknown;
        }

        var type = BaseType(shelved.Type);
        var hasModifiers = shelved.Type.Contains('+', StringComparison.Ordinal);
        if (shelved.Digest is { } digest && !hasModifiers && type is "text" or "binary")
        {
            var local = await content.GetLocalBytesAsync(localPath, ct).ConfigureAwait(false);
            var hashed = type == "text" ? new[] { WithoutCrlf(local), local } : [local];
            return hashed.Any(bytes => string.Equals(
                       Convert.ToHexString(MD5.HashData(bytes)), digest, StringComparison.OrdinalIgnoreCase))
                ? ShelfMatch.Matches
                : ShelfMatch.Differs;
        }

        // Keyword-expanded and translated types need the server's cleaned text, so print both sides and decode.
        var localBytes = await content.GetLocalBytesAsync(localPath, ct).ConfigureAwait(false);
        var shelfBytes = await content.GetRevisionBytesAsync(ctx, $"{shelved.DepotPath}@={change}", ct)
            .ConfigureAwait(false);
        if (type is "binary" or "apple" or "resource" || TextFileCodec.LooksBinary(localBytes) || TextFileCodec.LooksBinary(shelfBytes))
        {
            return localBytes.AsSpan().SequenceEqual(shelfBytes) ? ShelfMatch.Matches : ShelfMatch.Differs;
        }

        var localText = TextFileCodec.Decode(localBytes).JoinedLf;
        var shelfText = TextFileCodec.Decode(shelfBytes).JoinedLf;
        return string.Equals(localText, shelfText, StringComparison.Ordinal) ? ShelfMatch.Matches : ShelfMatch.Differs;
    }

    private static bool IsDelete(string? action) => action is "delete" or "move/delete";

    private static string BaseType(string type)
    {
        var plus = type.IndexOf('+', StringComparison.Ordinal);
        return (plus < 0 ? type : type[..plus]).ToLowerInvariant();
    }

    private static byte[] WithoutCrlf(byte[] bytes)
    {
        if (!bytes.AsSpan().Contains((byte)'\r'))
        {
            return bytes;
        }

        var result = new List<byte>(bytes.Length);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == '\r' && i + 1 < bytes.Length && bytes[i + 1] == '\n')
            {
                continue;
            }

            result.Add(bytes[i]);
        }

        return [.. result];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not compare shelved file {Path} with the working copy")]
        public static partial void CompareFailed(ILogger logger, string path, Exception exception);
    }
}
