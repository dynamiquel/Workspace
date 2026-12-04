using System.Globalization;
using System.Runtime.CompilerServices;
using Workspace.Core.Backend;

namespace Workspace.Core.Commands;

/// <summary>
/// Builds the <see cref="P4Command"/> for every p4 command the app runs. Paths are passed through as given
/// (already escaped depot or client syntax); file lists go via <c>-x -</c> so they cannot overflow the command line.
/// </summary>
public static class P4Commands
{
    // Info, login, trust

    public static P4Command Info() => new("info", []);

    public static P4Command LoginStatus() => new("login", ["-s"]) { UseClient = false };

    public static P4Command Login(string password) =>
        new("login", []) { Tagged = false, StdinText = password + "\n", UseClient = false };

    /// <summary>SSO login: P4LOGINSSO/browser does the work, so no password is written to stdin.</summary>
    public static P4Command LoginSso() =>
        new("login", []) { Tagged = false, UseClient = false };

    public static P4Command Logout() => new("logout", []) { UseClient = false };

    public static P4Command TrustList() => new("trust", ["-l"]) { UseClient = false };

    /// <summary>Shows the server's fingerprint and refuses to trust it (Info message; exit 1 when unknown).</summary>
    public static P4Command TrustPreview() => new("trust", ["-n"]) { UseClient = false };

    public static P4Command TrustAccept() => new("trust", ["-y", "-f"]) { UseClient = false };

    // Workspaces and streams

    public static P4Command Clients(string user) => new("clients", ["-u", user]) { UseClient = false };

    public static P4Command ClientSpec() => new("client", ["-o"]);

    public static P4Command Streams(string streamDepot) => new("streams", [streamDepot.TrimEnd('/') + "/..."]);

    /// <param name="clientRoot">Where switch syncs from; p4 resolves its sync paths against the current folder.</param>
    public static P4Command Switch(string streamPath, string? clientRoot = null) => new("switch", [streamPath]) { Directory = clientRoot };

    // Browsing. FileState queries omit -T: it drops otherOpen0..N.

    public static P4Command Dirs(string clientDirPath) => new("dirs", [Children(clientDirPath)]);

    public static P4Command FstatDir(string clientDirPath) => new("fstat", [Children(clientDirPath)]);

    public static P4Command Fstat(IReadOnlyList<string> paths) => new("fstat", []) { FileArgsViaStdin = Required(paths) };

    public static P4Command Where(IReadOnlyList<string> paths) => new("where", []) { FileArgsViaStdin = Required(paths) };

    // History and content

    /// <param name="beforeRev">Next page: only revisions older than this one.</param>
    public static P4Command FileLog(string path, int? beforeRev, int max)
    {
        if (beforeRev is <= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(beforeRev), beforeRev, "No revisions before #1.");
        }

        var spec = beforeRev is { } rev ? $"{path}#1,#{rev - 1}" : path;
        return new("filelog", ["-l", "-t", "-m", Number(max), spec]);
    }

    /// <param name="beforeChange">Next page: only changes older than this one.</param>
    public static P4Command FolderHistory(string clientDirPath, int? beforeChange, int max) =>
        new("changes", ["-l", "-s", "submitted", "-m", Number(max), Before(clientDirPath.TrimEnd('/') + "/...", beforeChange)]);

    public static P4Command Print(string fileSpec, string outputFile) =>
        new("print", ["-q", "-o", outputFile, fileSpec]) { Tagged = false };

    // Changelists

    public static P4Command PendingChanges(string client) => new("changes", ["-s", "pending", "-l", "-c", client]);

    public static P4Command PendingChangesForUser(string user) =>
        new("changes", ["-s", "pending", "-l", "-u", user]) { UseClient = false };

    public static P4Command OpenedFiles(string client) => new("fstat", ["-Ro", $"//{client}/..."]);

    /// <summary>Opened files in one changelist only. Use <see cref="OpenedFiles"/> for the default changelist.</summary>
    public static P4Command OpenedFilesInChange(string client, int change) =>
        new("fstat", ["-Ro", "-e", ChangeArg(change), $"//{client}/..."]);

    public static P4Command DescribeShelved(IReadOnlyList<int> changes) =>
        new("describe", ["-S", "-s", .. changes.Select(Number)]);

    public static P4Command SubmittedChanges(string client, string? user, int? beforeChange, int max)
    {
        List<string> args = ["-s", "submitted", "-l", "-m", Number(max)];
        if (user is not null)
        {
            args.AddRange(["-u", user]);
        }

        args.Add(Before($"//{client}/...", beforeChange));
        return new("changes", args);
    }

    public static P4Command DescribeSubmitted(int change) => new("describe", ["-s", Number(change)]);

    public static P4Command ChangeSpecOut(int change) => new("change", ["-o", Number(change)]) { Tagged = false };

    /// <summary>Must be untagged. Parse the result with <see cref="RecordMappers.ToCreatedChange"/>.</summary>
    public static P4Command ChangeSpecIn(string spec) => new("change", ["-i"]) { Tagged = false, StdinText = spec };

    public static P4Command DeleteChange(int change) => new("change", ["-d", Number(change)]);

    public static P4Command Reopen(int intoChange, IReadOnlyList<string> paths) =>
        new("reopen", ["-c", ChangeArg(intoChange)]) { FileArgsViaStdin = Required(paths) };

    /// <param name="paths">Files, or <c>//client/...</c> for everything in the change.</param>
    public static P4Command Revert(int change, IReadOnlyList<string> paths, bool unchangedOnly) =>
        new("revert", unchangedOnly ? ["-a", "-c", ChangeArg(change)] : ["-c", ChangeArg(change)]) { FileArgsViaStdin = Required(paths) };

    /// <summary>Reverts the given files wherever they are opened.</summary>
    public static P4Command RevertFiles(IReadOnlyList<string> paths) =>
        new("revert", []) { FileArgsViaStdin = Required(paths) };

    /// <summary>Replaces the whole shelf with the currently opened files.</summary>
    public static P4Command ShelveReplaceAll(int change) => new("shelve", ["-r", "-c", Number(change)]);

    public static P4Command ShelveFiles(int change, IReadOnlyList<string> paths) =>
        new("shelve", ["-f", "-c", Number(change)]) { FileArgsViaStdin = Required(paths) };

    /// <param name="paths">Null deletes the whole shelf.</param>
    public static P4Command DeleteShelf(int change, IReadOnlyList<string>? paths) =>
        new("shelve", ["-d", "-c", Number(change)]) { FileArgsViaStdin = NullIfEmpty(paths) };

    public static P4Command Unshelve(int fromChange, int intoChange, IReadOnlyList<string>? paths) =>
        new("unshelve", ["-s", Number(fromChange), "-c", ChangeArg(intoChange)]) { FileArgsViaStdin = NullIfEmpty(paths) };

    public static P4Command Submit(int change) => new("submit", ["-c", Number(change)]);

    // File operations

    public static P4Command Edit(int change, IReadOnlyList<string> paths) =>
        new("edit", ["-c", ChangeArg(change)]) { FileArgsViaStdin = Required(paths) };

    /// <param name="force">Allows wildcard characters in names; only after the user confirms.</param>
    public static P4Command Add(int change, IReadOnlyList<string> localPaths, bool force = false) =>
        new("add", force ? ["-f", "-c", ChangeArg(change)] : ["-c", ChangeArg(change)]) { FileArgsViaStdin = Required(localPaths) };

    public static P4Command Delete(int change, IReadOnlyList<string> paths) =>
        new("delete", ["-c", ChangeArg(change)]) { FileArgsViaStdin = Required(paths) };

    /// <summary>The source must already be opened for edit.</summary>
    public static P4Command Move(int change, string fromPath, string toPath) =>
        new("move", ["-c", ChangeArg(change), fromPath, toPath]);

    public static P4Command SyncPaths(IReadOnlyList<string> fileSpecs, bool force = false) =>
        new("sync", force ? ["-f"] : []) { FileArgsViaStdin = Required(fileSpecs) };

    public static P4Command Reconcile(int change, string clientDirPath, bool preview)
    {
        List<string> args = preview ? ["-n"] : [];
        args.AddRange(["-e", "-a", "-d", "-c", ChangeArg(change), clientDirPath.TrimEnd('/') + "/..."]);
        return new("reconcile", args);
    }

    /// <summary>Reconciles only the given files.</summary>
    public static P4Command ReconcileFiles(int change, IReadOnlyList<string> paths) =>
        new("reconcile", ["-e", "-a", "-d", "-c", ChangeArg(change)]) { FileArgsViaStdin = Required(paths) };

    /// <summary>Opened files whose content differs from the have revision.</summary>
    public static P4Command DiffOpenedChanged(IReadOnlyList<string> paths) =>
        new("diff", ["-sa"]) { FileArgsViaStdin = Required(paths) };

    /// <summary>Unopened files whose content differs from the have revision.</summary>
    public static P4Command DiffUnopenedChanged(IReadOnlyList<string> paths) =>
        new("diff", ["-se"]) { FileArgsViaStdin = Required(paths) };

    // Workspace sync

    public static P4Command HeadChange(string client) => new("changes", ["-m1", "-s", "submitted", $"//{client}/..."]);

    public static P4Command ApproxHaveChange(string client) =>
        new("changes", ["-m1", "-s", "submitted", $"//{client}/...#have"]);

    /// <param name="parallelThreads">Passed as <c>--parallel</c> only when above 1.</param>
    public static P4Command SyncWorkspace(string client, int change, int parallelThreads)
    {
        List<string> args = parallelThreads > 1 ? [$"--parallel=threads={Number(parallelThreads)}"] : [];
        args.Add($"//{client}/...@{Number(change)}");
        return new("sync", args) { Priority = P4Priority.Background };
    }

    // Resolve

    /// <param name="change">Null resolves every change.</param>
    /// <param name="paths">Null resolves every file.</param>
    public static P4Command ResolveAuto(int? change, IReadOnlyList<string>? paths) =>
        new("resolve", change is { } cl ? ["-am", "-c", ChangeArg(cl)] : ["-am"]) { FileArgsViaStdin = NullIfEmpty(paths) };

    public static P4Command ResolveTheirs(IReadOnlyList<string> paths) => new("resolve", ["-at"]) { FileArgsViaStdin = Required(paths) };

    public static P4Command ResolveYours(IReadOnlyList<string> paths) => new("resolve", ["-ay"]) { FileArgsViaStdin = Required(paths) };

    public static P4Command ResolveInputs(string path) => new("fstat", ["-Or", path]);

    // P4 Code Review

    /// <summary>The property P4 Code Review still publishes under its former name, P4.Swarm.URL.</summary>
    public static P4Command CodeReviewUrl() => new("property", ["-l", "-n", "P4.Swarm.URL"]) { UseClient = false };

    /// <summary>Plain text even when tagged, so run untagged and parse RawText.</summary>
    public static P4Command Tickets() => new("tickets", []) { Tagged = false, UseClient = false };

    private static string Children(string clientDirPath) => clientDirPath.TrimEnd('/') + "/*";

    private static string Before(string path, int? beforeChange) =>
        beforeChange is { } change ? $"{path}@<={Number(change - 1)}" : path;

    private static string ChangeArg(int change) => change == 0 ? "default" : Number(change);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // An empty -x - list would run the command with no file arguments, i.e. on the whole workspace.
    private static IReadOnlyList<string> Required(IReadOnlyList<string> paths, [CallerArgumentExpression(nameof(paths))] string? name = null) =>
        paths.Count > 0 ? paths : throw new ArgumentException("At least one path is required.", name);

    private static IReadOnlyList<string>? NullIfEmpty(IReadOnlyList<string>? paths) => paths is { Count: > 0 } ? paths : null;
}
