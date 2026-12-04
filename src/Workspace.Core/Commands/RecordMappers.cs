using System.Globalization;
using System.Text.RegularExpressions;
using Workspace.Core.Backend;
using Workspace.Core.Mapping;
using Workspace.Core.Models;

namespace Workspace.Core.Commands;

/// <summary>Maps tagged p4 records to models.</summary>
public static partial class RecordMappers
{
    /// <summary>
    /// fstat record to <see cref="FileState"/>. fstat reports <c>clientFile</c> as a local path, so the
    /// <c>//client/...</c> form is rebuilt from <paramref name="clientRoot"/>.
    /// </summary>
    public static FileState ToFileState(P4Record record, string clientName, string clientRoot)
    {
        var (clientPath, localPath) = ClientFilePaths(record, clientName, clientRoot);

        var openAction = record.Get("action");
        var otherOpenedBy = record.GetIndexed("otherOpen").Select(group => group["otherOpen"]).ToList();

        return new FileState(
            DepotPath: record.Require("depotFile"),
            ClientPath: clientPath,
            LocalPath: localPath,
            HaveRev: record.GetInt("haveRev"),
            HeadRev: record.GetInt("headRev"),
            HeadAction: record.Get("headAction"),
            HeadType: record.Get("headType"),
            HeadChange: record.GetInt("headChange"),
            OpenAction: openAction,
            OpenChange: openAction is null ? null : ParseChange(record.Require("change")),
            OpenType: openAction is null ? null : record.Get("type"),
            NeedsResolve: record.Has("unresolved"),
            OurLock: record.Has("ourLock"),
            LockedByOther: record.Has("otherLock") || record.Has("otherLock0"),
            OtherOpenedBy: otherOpenedBy,
            // movedFile on a move/delete is the destination, not the source.
            MovedFrom: openAction == "move/add" ? record.Get("movedFile") : null);
    }

    /// <summary><c>changes</c> or <c>describe</c> record.</summary>
    public static ChangelistSummary ToChangelistSummary(P4Record record) => new(
        Number: ParseChange(record.Require("change")),
        User: record.Require("user"),
        Client: record.Require("client"),
        Time: record.GetTime("time") ?? DateTimeOffset.UnixEpoch,
        Description: (record.Get("desc") ?? "").Trim(),
        Status: record.Get("status") switch
        {
            "submitted" => ChangelistStatus.Submitted,
            "shelved" => ChangelistStatus.Shelved,
            _ => ChangelistStatus.Pending,
        },
        HasShelvedFiles: record.Has("shelved"));

    /// <summary>One filelog record (one file) to its revisions, newest first.</summary>
    public static IReadOnlyList<FileRevision> ToFileRevisions(P4Record record)
    {
        var depotPath = record.Require("depotFile");
        return record.GetIndexed("rev").Select(group => new FileRevision(
            DepotPath: depotPath,
            Rev: RequireInt(group, "rev"),
            Change: RequireInt(group, "change"),
            Action: group.GetValueOrDefault("action", ""),
            Type: group.GetValueOrDefault("type", ""),
            Time: ParseTime(group.GetValueOrDefault("time")),
            User: group.GetValueOrDefault("user", ""),
            Client: group.GetValueOrDefault("client", ""),
            Description: group.GetValueOrDefault("desc", "").Trim(),
            Digest: group.GetValueOrDefault("digest"),
            FileSize: ParseLong(group.GetValueOrDefault("fileSize")))).ToList();
    }

    /// <summary><c>describe -s</c> record of a submitted change.</summary>
    public static SubmittedChangelist ToSubmittedChangelist(P4Record record) => new(
        ToChangelistSummary(record),
        record.GetIndexed("depotFile").Select(group => new SubmittedFile(
            DepotPath: group["depotFile"],
            Rev: RequireInt(group, "rev"),
            Action: group.GetValueOrDefault("action", ""),
            Type: group.GetValueOrDefault("type", ""),
            Digest: group.GetValueOrDefault("digest"),
            FileSize: ParseLong(group.GetValueOrDefault("fileSize")))).ToList());

    /// <summary><c>describe -S -s</c> record of a pending change.</summary>
    public static IReadOnlyList<ShelvedFile> ToShelvedFiles(P4Record record) =>
        record.GetIndexed("depotFile").Select(group => new ShelvedFile(
            DepotPath: group["depotFile"],
            Action: group.GetValueOrDefault("action", ""),
            Type: group.GetValueOrDefault("type", ""),
            Digest: group.GetValueOrDefault("digest"),
            FileSize: ParseLong(group.GetValueOrDefault("fileSize")))).ToList();

    /// <summary><c>client -o</c> record (with <c>View0..N</c>) or a <c>clients</c> list record (no view).</summary>
    public static ClientInfo ToClientInfo(P4Record record) => new(
        Name: record.Get("Client") ?? record.Require("client"),
        Root: record.Require("Root"),
        Stream: record.Get("Stream"),
        Owner: record.Get("Owner") ?? "",
        Description: record.Get("Description")?.TrimEnd(),
        ViewLines: record.GetIndexed("View").Select(group => group["View"]).ToList(),
        LineEnd: record.Get("LineEnd") ?? "local",
        Host: NullIfEmpty(record.Get("Host")));

    public static ServerInfo ToServerInfo(P4Record record, string? fallbackServerAddress = null)
    {
        var clientName = record.Get("clientName");
        var known = clientName is not null && clientName != "*unknown*";
        return new ServerInfo(
            // Some proxy/replica setups omit serverAddress; the configured P4PORT is the useful fallback.
            ServerAddress: record.Get("serverAddress") ?? fallbackServerAddress ?? record.Get("peerAddress") ?? "",
            ServerVersion: record.Require("serverVersion"),
            Unicode: record.Get("unicode") == "enabled",
            CaseSensitive: record.Get("caseHandling") != "insensitive",
            ClientName: known ? clientName : null,
            ClientRoot: known ? record.Get("clientRoot") : null,
            ClientStream: known ? record.Get("clientStream") : null,
            UserName: record.Require("userName"))
        {
            ClientHost = NullIfEmpty(record.Get("clientHost")),
            // ssoAuth is present when an auth-check-sso trigger is configured; externalAuth covers OIDC/SAML.
            UsesSso = record.Has("ssoAuth") || record.Get("externalAuth") == "enabled",
        };
    }

    public static StreamInfo ToStreamInfo(P4Record record)
    {
        var parent = record.Get("Parent");
        return new StreamInfo(
            Path: record.Require("Stream"),
            Name: record.Get("Name") ?? P4Path.FileName(record.Require("Stream")),
            Type: record.Get("Type") ?? "",
            Parent: parent is null or "none" ? null : parent);
    }

    /// <summary><c>dirs</c> record (depot syntax) to a folder under <paramref name="clientDirPath"/>.</summary>
    public static DepotEntry ToFolderEntry(P4Record record, string clientDirPath)
    {
        var depotPath = record.Require("dir");
        var name = P4Path.FileName(depotPath);
        return new DepotEntry(DepotEntryKind.Folder, P4Path.Unescape(name), P4Path.Combine(clientDirPath, name), null)
        {
            DepotPath = depotPath,
        };
    }

    public static DepotEntry ToFileEntry(FileState state, string clientDirPath)
    {
        var clientPath = state.ClientPath ?? P4Path.Combine(clientDirPath, P4Path.FileName(state.DepotPath));
        return new DepotEntry(DepotEntryKind.File, P4Path.Unescape(P4Path.FileName(clientPath)), clientPath, state)
        {
            DepotPath = state.DepotPath,
        };
    }

    /// <summary><c>reconcile -n</c> record.</summary>
    public static ReconcileEntry ToReconcileEntry(P4Record record, string clientName, string clientRoot)
    {
        var (clientPath, localPath) = ClientFilePaths(record, clientName, clientRoot);

        return new ReconcileEntry(
            DepotPath: record.Require("depotFile"),
            ClientPath: clientPath,
            LocalPath: localPath,
            Action: record.Get("action") ?? "",
            Type: NullIfEmpty(record.Get("type")),
            WorkRev: record.GetInt("workRev"));
    }

    /// <summary>Change number from untagged <c>change -i</c> output (<c>Change 123 created.</c>).</summary>
    public static int ToCreatedChange(string rawText)
    {
        var match = CreatedChangeRegex().Match(rawText);
        return match.Success
            ? int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture)
            : throw new P4Exception(P4ErrorKind.ParseError, $"Unexpected 'change -i' output: {rawText.Trim()}");
    }

    /// <summary>"default" is 0.</summary>
    public static int ParseChange(string value) =>
        value == "default" ? 0
        : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var change) ? change
        : throw new P4Exception(P4ErrorKind.ParseError, $"Unexpected change number '{value}'.");

    private static int RequireInt(IReadOnlyDictionary<string, string> group, string key) =>
        group.TryGetValue(key, out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new P4Exception(P4ErrorKind.ParseError, $"p4 output is missing numeric field '{key}'.");

    private static long? ParseLong(string? text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static DateTimeOffset ParseTime(string? text) =>
        ParseLong(text) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : DateTimeOffset.UnixEpoch;

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    [GeneratedRegex(@"Change (\d+) created")]
    private static partial Regex CreatedChangeRegex();

    // clientFile is a //client path or, from fstat and reconcile, a local path to map back.
    private static (string? ClientPath, string? LocalPath) ClientFilePaths(P4Record record, string clientName, string clientRoot)
    {
        var clientFile = record.Get("clientFile");
        if (clientFile is null || clientFile.StartsWith("//", StringComparison.Ordinal))
        {
            return (clientFile, null);
        }

        return (ClientPaths.LocalToClient(clientFile, clientName, clientRoot), clientFile);
    }
}
