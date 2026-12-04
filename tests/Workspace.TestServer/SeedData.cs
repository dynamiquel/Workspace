using System.Text;
using System.Text.RegularExpressions;

namespace Workspace.TestServer;

/// <summary>Creates the standard test depot: streams, clients, files and every file state the UI shows.</summary>
public static partial class SeedData
{
    private const string Depot = "demo";
    private const string MainStream = "//demo/Main";
    private const string DevStream = "//demo/Dev";
    private const string MainClient = "tester-main";
    private const string OtherUser = "other";
    private const string OtherClient = "other-dev";

    private const string HistoryFile = DevStream + "/Source/A.cpp";
    private const string HeaderFile = DevStream + "/Source/B.h";
    private const string OutdatedFile = DevStream + "/Source/Sub/C.cs";
    private const string ReadmeFile = DevStream + "/Docs/readme.txt";
    private const string CrlfFile = DevStream + "/Docs/crlf.txt";
    private const string BomFile = DevStream + "/Docs/bom.txt";
    private const string Utf16File = DevStream + "/Docs/utf16.txt";
    private const string OddNameFile = DevStream + "/Docs/odd%40name%231.txt";
    private const string BinaryFile = DevStream + "/Bin/data.bin";
    private const string SharedFile = MainStream + "/Shared/lib.txt";

    public static async Task<SeedInfo> SeedStandardAsync(P4TestServer server, CancellationToken ct = default)
    {
        var mainRoot = Path.Combine(server.RootDirectory, "ws-main");
        var otherRoot = Path.Combine(server.RootDirectory, "ws-other");

        await PipeSpecAsync(server, ["depot", "-t", "stream", "-o", Depot], ["depot", "-i"], ct: ct);
        await PipeSpecAsync(server, ["stream", "-t", "mainline", "-o", MainStream], ["stream", "-i"], ct: ct);
        await PipeSpecAsync(
            server,
            ["stream", "-t", "development", "-P", MainStream, "-o", DevStream],
            ["stream", "-i"],
            spec => StreamPathsRegex().Replace(
                spec,
                "Paths:\n\tshare ...\n\timport Shared/... " + MainStream + "/Shared/...\n\texclude Intermediate/...\n"),
            ct);

        await CreateClientAsync(server, server.User, MainClient, MainStream, mainRoot, ct);
        await CreateClientAsync(server, server.User, server.ClientName, DevStream, server.ClientRoot, ct);

        // Main: the file Dev imports.
        WriteText(mainRoot, "Shared/lib.txt", "shared lib\n");
        await server.RunP4Async(["add", Path.Combine(mainRoot, "Shared", "lib.txt")], client: MainClient, ct: ct);
        await SubmitAsync(server, "Add shared lib", MainClient, ct);

        // Dev: one submit with every kind of file.
        var root = server.ClientRoot;
        WriteText(root, "Source/A.cpp", "int a = 1;\n");
        WriteText(root, "Source/B.h", "#pragma once\n");
        WriteText(root, "Source/Sub/C.cs", "class C {}\n");
        WriteText(root, "Docs/readme.txt", "readme v1\n");
        WriteText(root, "Docs/crlf.txt", "line one\r\nline two\r\n");
        WriteBytes(root, "Docs/bom.txt", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("bom file\n")]);
        WriteBytes(root, "Docs/utf16.txt", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("utf16 file\n")]);
        WriteText(root, "Docs/odd@name#1.txt", "odd name\n");
        WriteBytes(root, "Bin/data.bin", [0x00, 0x01, 0x02, 0xFF, .. Encoding.ASCII.GetBytes("binary")]);

        await server.RunP4Async(["add", .. Local(root, "Source/A.cpp", "Source/B.h", "Source/Sub/C.cs", "Docs/readme.txt", "Docs/crlf.txt", "Docs/bom.txt")], ct: ct);
        await server.RunP4Async(["add", "-t", "binary", .. Local(root, "Bin/data.bin")], ct: ct);
        await server.RunP4Async(["add", "-t", "utf16", .. Local(root, "Docs/utf16.txt")], ct: ct);
        await server.RunP4Async(["add", "-f", .. Local(root, "Docs/odd@name#1.txt")], ct: ct);
        var initialChange = await SubmitAsync(server, "Initial Dev content", server.ClientName, ct);
        await server.RunP4Async(["sync", "-q"], ct: ct);

        var historyChanges = new List<int> { initialChange };
        for (var revision = 2; revision <= 3; revision++)
        {
            await EditAndWriteAsync(server, HistoryFile, $"int a = {revision};\n", ct);
            historyChanges.Add(await SubmitAsync(server, $"A.cpp revision {revision}", server.ClientName, ct));
        }

        // Outdated: head #2, have #1.
        await EditAndWriteAsync(server, OutdatedFile, "class C { int x; }\n", ct);
        await SubmitAsync(server, "C.cs revision 2", server.ClientName, ct);
        await server.RunP4Async(["sync", "-q", OutdatedFile + "#1"], ct: ct);

        // Unresolved: edited at #1, then synced to #2.
        await EditAndWriteAsync(server, ReadmeFile, "readme v2\n", ct);
        await SubmitAsync(server, "readme revision 2", server.ClientName, ct);
        await server.RunP4Async(["sync", "-q", ReadmeFile + "#1"], ct: ct);
        await EditAndWriteAsync(server, ReadmeFile, "readme local edit\n", ct);
        await server.RunP4Async(["sync", "-q", ReadmeFile], ct: ct);

        // Other user: opens the header and opens + locks the binary.
        await server.CreateUserAsync(OtherUser, ct);
        await CreateClientAsync(server, OtherUser, OtherClient, DevStream, otherRoot, ct);
        await server.RunP4Async(["sync", "-q"], user: OtherUser, client: OtherClient, ct: ct);
        await server.RunP4Async(["edit", HeaderFile, BinaryFile], user: OtherUser, client: OtherClient, ct: ct);
        await server.RunP4Async(["lock", BinaryFile], user: OtherUser, client: OtherClient, ct: ct);

        // Numbered pending changelist with a shelf.
        var pendingChange = await CreateChangeAsync(server, "Pending work\n\nSecond line of the description", ct);
        await server.RunP4Async(["edit", "-c", pendingChange.ToString(), HistoryFile, HeaderFile], ct: ct);
        WriteText(root, "Source/A.cpp", "int a = 99;\n");
        WriteText(root, "Source/B.h", "#pragma once // edited\n");
        await server.RunP4Async(["shelve", "-c", pendingChange.ToString()], ct: ct);

        return new SeedInfo
        {
            MainStream = MainStream,
            DevStream = DevStream,
            MainClient = MainClient,
            DevClient = server.ClientName,
            DevClientRoot = root,
            OtherUser = OtherUser,
            OtherClient = OtherClient,
            OtherClientRoot = otherRoot,
            InitialChange = initialChange,
            HistoryFile = HistoryFile,
            HistoryChanges = historyChanges,
            OutdatedFile = OutdatedFile,
            UnresolvedFile = ReadmeFile,
            PendingChange = pendingChange,
            PendingFiles = [HistoryFile, HeaderFile],
            OtherOpenedFile = HeaderFile,
            LockedFile = BinaryFile,
            BinaryFile = BinaryFile,
            CrlfFile = CrlfFile,
            Utf8BomFile = BomFile,
            Utf16File = Utf16File,
            OddNameFile = OddNameFile,
            SharedFile = SharedFile,
        };
    }

    private static async Task PipeSpecAsync(
        P4TestServer server,
        string[] output,
        string[] input,
        Func<string, string>? edit = null,
        CancellationToken ct = default)
    {
        var spec = (await server.RunP4Async(output, ct: ct)).Stdout;
        await server.RunP4Async(input, stdin: edit is null ? spec : edit(spec), ct: ct);
    }

    private static async Task CreateClientAsync(P4TestServer server, string user, string client, string stream, string root, CancellationToken ct)
    {
        Directory.CreateDirectory(root);
        var spec = (await server.RunP4Async(["client", "-S", stream, "-o", client], user: user, client: client, ct: ct)).Stdout;
        spec = ClientRootRegex().Replace(spec, "Root:\t" + root);
        await server.RunP4Async(["client", "-i"], stdin: spec, user: user, client: client, ct: ct);
    }

    private static async Task<int> CreateChangeAsync(P4TestServer server, string description, CancellationToken ct)
    {
        var body = string.Join("", description.Split('\n').Select(line => "\t" + line + "\n"));
        var spec = $"Change:\tnew\nClient:\t{server.ClientName}\nUser:\t{server.User}\nStatus:\tnew\nDescription:\n{body}";
        var output = (await server.RunP4Async(["change", "-i"], stdin: spec, ct: ct)).Stdout;
        var match = ChangeCreatedRegex().Match(output);
        return match.Success ? int.Parse(match.Groups[1].Value) : throw new InvalidOperationException("Unexpected change -i output: " + output);
    }

    private static async Task<int> SubmitAsync(P4TestServer server, string description, string client, CancellationToken ct)
    {
        var result = await server.RunP4Async(["-ztag", "-Mj", "submit", "-d", description], client: client, ct: ct);
        var submitted = result.Records.FirstOrDefault(r => r.ContainsKey("submittedChange"))
            ?? throw new InvalidOperationException("No submittedChange in: " + result);
        return int.Parse(submitted["submittedChange"]);
    }

    // Submitted files are read-only until opened.
    private static async Task EditAndWriteAsync(P4TestServer server, string depotFile, string content, CancellationToken ct)
    {
        await server.RunP4Async(["edit", depotFile], ct: ct);
        var relative = depotFile[(DevStream.Length + 1)..];
        WriteText(server.ClientRoot, relative, content);
    }

    private static string[] Local(string root, params string[] relativePaths) =>
        [.. relativePaths.Select(relative => Path.Combine([root, .. relative.Split('/')]))];

    private static void WriteText(string root, string relativePath, string content) =>
        WriteBytes(root, relativePath, Encoding.UTF8.GetBytes(content));

    private static void WriteBytes(string root, string relativePath, byte[] bytes)
    {
        var path = Path.Combine([root, .. relativePath.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    [GeneratedRegex(@"^Paths:\r?\n(\t[^\r\n]*\r?\n)+", RegexOptions.Multiline)]
    private static partial Regex StreamPathsRegex();

    [GeneratedRegex(@"^Root:[^\r\n]*", RegexOptions.Multiline)]
    private static partial Regex ClientRootRegex();

    [GeneratedRegex(@"Change (\d+) created")]
    private static partial Regex ChangeCreatedRegex();
}
