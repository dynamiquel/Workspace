using System.ComponentModel;
using System.Diagnostics;
using Workspace.Core.Backend;
using Workspace.Core.Commands;
using Workspace.Core.Models;
using Workspace.Core.Util;

namespace Workspace.Core.Services;

/// <summary>
/// Resolve commands. Auto resolve accepts clean merges only; files with conflicts stay unresolved.
/// Manual merge is supported for content resolves only.
/// </summary>
public sealed class ResolveService(
    IP4Runner runner,
    IContentService content,
    IChangeNotifier notifier,
    AppPaths paths) : IResolveService
{
    public async Task<IReadOnlyList<string>> AutoResolveAsync(
        P4Context ctx, int? change, IReadOnlyList<string>? paths, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (change is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(change));
        }

        await runner.RunAsync(ctx, P4Commands.ResolveAuto(change, paths), ct).ConfigureAwait(false);
        Publish(paths);

        // The fstat after the resolve is what says whether the server merged the file or skipped it.
        var remaining = await QueryUnresolvedAsync(ctx, change, paths, ct).ConfigureAwait(false);
        return remaining;
    }

    public async Task<MergeInputs> GetMergeInputsAsync(P4Context ctx, string depotPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(depotPath);

        var result = await runner.RunAsync(ctx, P4Commands.ResolveInputs(depotPath), ct).ConfigureAwait(false);
        var record = result.Records.FirstOrDefault()
            ?? throw new P4Exception(P4ErrorKind.ParseError, $"'p4 fstat -Or {depotPath}' returned no record.");

        var resolveType = record.Get("resolveType0");
        if (resolveType != "content")
        {
            throw new P4Exception(P4ErrorKind.Generic,
                $"This is a {resolveType ?? "non-content"} resolve. Resolve it in P4V or with the p4 command line.");
        }

        var baseFile = record.Get("resolveBaseFile0") ?? depotPath;
        var baseRev = record.Get("resolveBaseRev0");
        var fromFile = record.Get("resolveFromFile0") ?? depotPath;
        var fromRev = record.Get("resolveEndFromRev0");
        if (baseRev is null || fromRev is null)
        {
            throw new P4Exception(P4ErrorKind.ParseError, "The merge inputs are incomplete; the file may no longer need resolve.");
        }

        var localPath = record.Get("clientFile") ?? record.Get("path")
            ?? throw new P4Exception(P4ErrorKind.ParseError, "fstat did not report the working file.");

        var baseSpec = $"{baseFile}#{baseRev}";
        var theirsSpec = $"{fromFile}#{fromRev}";
        var baseBytes = await content.GetRevisionBytesAsync(ctx, baseSpec, ct).ConfigureAwait(false);
        var theirsBytes = await content.GetRevisionBytesAsync(ctx, theirsSpec, ct).ConfigureAwait(false);
        var yoursBytes = await content.GetLocalBytesAsync(localPath, ct).ConfigureAwait(false);
        return new MergeInputs(depotPath, localPath, baseBytes, theirsBytes, yoursBytes, theirsSpec, baseSpec);
    }

    public async Task AcceptMergedAsync(
        P4Context ctx, string depotPath, string localPath, byte[] mergedBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentException.ThrowIfNullOrEmpty(depotPath);
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        ArgumentNullException.ThrowIfNull(mergedBytes);

        // resolve -ay takes the working file as it is now, so write first and then mark it resolved.
        await content.WriteLocalAsync(localPath, mergedBytes, ct).ConfigureAwait(false);
        await runner.RunAsync(ctx, P4Commands.ResolveYours([depotPath]), ct).ConfigureAwait(false);
        notifier.Publish(new ChangeScope.Pending());
        notifier.Publish(new ChangeScope.Files([depotPath]));
    }

    public async Task AcceptTheirsAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct)
    {
        RequireAny(paths);
        await runner.RunAsync(ctx, P4Commands.ResolveTheirs(paths), ct).ConfigureAwait(false);
        Publish(paths);
    }

    public async Task AcceptYoursAsync(P4Context ctx, IReadOnlyList<string> paths, CancellationToken ct)
    {
        RequireAny(paths);
        await runner.RunAsync(ctx, P4Commands.ResolveYours(paths), ct).ConfigureAwait(false);
        Publish(paths);
    }

    public async Task<byte[]?> RunExternalMergeToolAsync(
        MergeInputs inputs, string commandLine, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentException.ThrowIfNullOrEmpty(commandLine);

        Directory.CreateDirectory(paths.TempDirectory);
        var token = Guid.NewGuid().ToString("N");
        var baseFile = Path.Combine(paths.TempDirectory, $"merge-base-{token}");
        var theirsFile = Path.Combine(paths.TempDirectory, $"merge-theirs-{token}");
        var yoursFile = Path.Combine(paths.TempDirectory, $"merge-yours-{token}");
        try
        {
            await content.WriteLocalAsync(baseFile, inputs.Base, ct).ConfigureAwait(false);
            await content.WriteLocalAsync(theirsFile, inputs.Theirs, ct).ConfigureAwait(false);
            await content.WriteLocalAsync(yoursFile, inputs.Yours, ct).ConfigureAwait(false);

            var tokens = PlatformShell.SplitCommandLine(commandLine);
            if (tokens.Count == 0)
            {
                throw new InvalidOperationException("The merge tool command is empty.");
            }

            var startInfo = PlatformShell.CreateStartInfo([.. tokens.Select(argument => argument
                .Replace("{base}", baseFile, StringComparison.Ordinal)
                .Replace("{theirs}", theirsFile, StringComparison.Ordinal)
                .Replace("{yours}", yoursFile, StringComparison.Ordinal)
                .Replace("{merged}", inputs.LocalPath, StringComparison.Ordinal))]);
            startInfo.WorkingDirectory = Path.GetDirectoryName(inputs.LocalPath);

            int exitCode;
            using var process = new Process { StartInfo = startInfo };
            try
            {
                process.Start();
            }
            catch (Win32Exception e)
            {
                throw new P4Exception(P4ErrorKind.Generic, $"Could not start the merge tool: {e.Message}");
            }

            using var kill = ct.Register(static state => TryKill((Process)state!), process);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            exitCode = process.ExitCode;
            if (exitCode != 0)
            {
                throw new P4Exception(P4ErrorKind.Generic, $"The merge tool exited with code {exitCode}.");
            }

            var merged = await content.GetLocalBytesAsync(inputs.LocalPath, ct).ConfigureAwait(false);
            return merged.AsSpan().SequenceEqual(inputs.Yours) ? null : merged;
        }
        finally
        {
            TryDelete(baseFile);
            TryDelete(theirsFile);
            TryDelete(yoursFile);
        }
    }

    private async Task<IReadOnlyList<string>> QueryUnresolvedAsync(
        P4Context ctx, int? change, IReadOnlyList<string>? paths, CancellationToken ct)
    {
        P4Command command;
        if (paths is { Count: > 0 })
        {
            command = P4Commands.Fstat(paths);
        }
        else
        {
            var client = ctx.Client
                ?? throw new InvalidOperationException("Resolving a changelist needs a workspace.");
            command = change is { } number
                ? P4Commands.OpenedFilesInChange(client, number)
                : P4Commands.OpenedFiles(client);
        }

        var result = await runner.RunAsync(ctx, command, ct).ConfigureAwait(false);
        return result.Records
            .Where(record => record.Has("depotFile") && record.Has("unresolved"))
            .Select(record => record.Require("depotFile"))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private void Publish(IReadOnlyList<string>? paths)
    {
        notifier.Publish(new ChangeScope.Pending());
        if (paths is { Count: > 0 })
        {
            notifier.Publish(new ChangeScope.Files(paths));
        }
    }

    private static void RequireAny(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
