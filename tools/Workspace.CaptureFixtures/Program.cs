using System.Text;
using System.Text.RegularExpressions;
using Workspace.TestServer;

// Records real p4 output from a seeded test server into tests/Fixtures.
// Each capture writes <name>.jsonl (tagged stdout) or <name>.txt (untagged stdout) plus <name>.meta.txt.
// Read-only captures run first; captures that change server state run last, in dependency order.

const string Fields = "depotFile,clientFile,path,haveRev,headRev,headAction,headType,headChange,action,change,type,unresolved,ourLock,otherOpen,otherLock,movedFile";

var outputDirectory = Path.Combine(FindRepoRoot(), "tests", "Fixtures");
Directory.CreateDirectory(outputDirectory);
foreach (var old in Directory.EnumerateFiles(outputDirectory))
{
    File.Delete(old);
}

await using (var server = await P4TestServer.StartAsync())
{
    var seed = await SeedData.SeedStandardAsync(server);
    var client = seed.DevClient;
    var pending = seed.PendingChange.ToString();
    var scratch = Path.Combine(server.RootDirectory, "print");
    Directory.CreateDirectory(scratch);

    async Task<P4CliResult> Capture(string name, string[] args, bool tagged = true, string? stdin = null,
        string? user = null, string? clientName = null, string? port = null, string? printedFile = null)
    {
        string[] fullArgs = tagged ? ["-ztag", "-Mj", .. args] : args;
        var result = await server.RunP4Async(fullArgs, stdin, user, clientName, check: false, port: port);
        Write(outputDirectory, name, tagged, result, printedFile);
        return result;
    }

    // Section 1: messages, errors, exit codes.
    await Capture("info", ["info"]);
    await Capture("error_no_such_file", ["fstat", "//demo/Dev/nope.txt"]);
    await Capture("error_no_such_file_untagged", ["fstat", "//demo/Dev/nope.txt"], tagged: false);
    await Capture("error_mixed_record_and_warning", ["fstat", "-T", "depotFile", seed.HistoryFile, "//demo/Dev/nope.txt"]);
    await Capture("error_not_in_client_view", ["files", "//nodepot/..."]);
    await Capture("error_bad_command_usage", ["changes", "-m", "notanumber"]);
    var refusedPort = $"localhost:{TestTools.FindFreePort()}";
    await Capture("connect_failed", ["info"], port: refusedPort);
    await Capture("connect_failed_untagged", ["info"], tagged: false, port: refusedPort);
    await Capture("x_stdin_file_args", ["-x", "-", "fstat", "-T", "depotFile"], stdin: seed.HistoryFile + "\n" + seed.OutdatedFile + "\n");

    // Section 2: login and tickets.
    await Capture("login_s", ["login", "-s"]);
    await Capture("tickets", ["tickets"]);

    // Section 3: workspaces and streams.
    await Capture("clients_user", ["clients", "-u", server.User]);
    await Capture("client_o", ["client", "-o"]);
    await Capture("streams", ["streams", "//demo/..."]);

    // Section 4: browsing.
    await Capture("dirs_client_root", ["dirs", $"//{client}/*"]);
    await Capture("dirs_client_sub", ["dirs", $"//{client}/Source/*"]);
    await Capture("dirs_depot_root", ["dirs", "//demo/Dev/*"]);
    await Capture("fstat_dir_source", ["fstat", "-T", Fields, $"//{client}/Source/*"]);
    await Capture("fstat_dir_docs", ["fstat", "-T", Fields, $"//{client}/Docs/*"]);
    await Capture("fstat_dir_bin", ["fstat", "-T", Fields, $"//{client}/Bin/*"]);
    await Capture("fstat_otheropen_all_fields", ["fstat", seed.OtherOpenedFile, seed.LockedFile]);
    await Capture("fstat_dir_source_full", ["fstat", $"//{client}/Source/*"]);
    await Capture("fstat_dir_sub_full", ["fstat", $"//{client}/Source/Sub/*"]);
    await Capture("fstat_otheropen_indexed_t", ["fstat", "-T", "depotFile,otherOpen,otherOpen0,otherOpen1,otherLock,otherLock0", seed.OtherOpenedFile, seed.LockedFile]);
    await Capture("fstat_odd_name", ["fstat", "-T", Fields, seed.OddNameFile]);
    await Capture("where", ["where", $"//{client}/Source/A.cpp", $"//{client}/Intermediate/x.obj", $"//{client}/Shared/lib.txt"]);

    // Section 5: history and content.
    await Capture("filelog", ["filelog", "-l", "-t", "-m", "2", seed.HistoryFile]);
    await Capture("filelog_page_range", ["filelog", "-l", "-t", "-m", "2", seed.HistoryFile + "#1,#1"]);
    await Capture("filelog_s", ["filelog", "-s", "-l", "-t", seed.HistoryFile]);
    var newest = seed.HistoryChanges[^1];
    await Capture("changes_folder", ["changes", "-l", "-s", "submitted", "-m", "2", $"//{client}/Source/..."]);
    await Capture("changes_folder_page_le", ["changes", "-l", "-s", "submitted", "-m", "2", $"//{client}/Source/...@<={newest - 1}"]);
    await Capture("changes_folder_page_range", ["changes", "-l", "-s", "submitted", "-m", "2", $"//{client}/Source/...@1,@{newest - 1}"]);
    foreach (var (name, file) in new[] { ("print_crlf", seed.CrlfFile), ("print_bom", seed.Utf8BomFile), ("print_utf16", seed.Utf16File), ("print_binary", seed.BinaryFile) })
    {
        var target = Path.Combine(scratch, name);
        await Capture(name, ["print", "-q", "-o", target, file + "#head"], tagged: false, printedFile: target);
    }

    var shelvedTarget = Path.Combine(scratch, "print_shelved");
    await Capture("print_shelved", ["print", "-q", "-o", shelvedTarget, $"{seed.HistoryFile}@={pending}"], tagged: false, printedFile: shelvedTarget);

    // Section 6: changelists (read-only).
    await Capture("changes_pending_client", ["changes", "-s", "pending", "-l", "-c", client]);
    await Capture("changes_pending_user", ["changes", "-s", "pending", "-l", "-u", server.User]);
    await Capture("fstat_opened", ["fstat", "-Ro", "-T", Fields, $"//{client}/..."]);
    await Capture("fstat_opened_full", ["fstat", "-Ro", $"//{client}/..."]);
    await Capture("describe_shelved", ["describe", "-S", "-s", pending]);
    await Capture("describe_submitted", ["describe", "-s", seed.InitialChange.ToString()]);
    await Capture("change_o_untagged", ["change", "-o", pending], tagged: false);
    await Capture("change_o_tagged", ["change", "-o", pending]);

    // Section 8 and 9 (read-only).
    await Capture("changes_head", ["changes", "-m1", "-s", "submitted", $"//{client}/..."]);
    await Capture("changes_have", ["changes", "-m1", "-s", "submitted", $"//{client}/...#have"]);
    await Capture("fstat_or_unresolved", ["fstat", "-Or", seed.UnresolvedFile]);
    await Capture("resolve_n", ["resolve", "-n"]);
    await Capture("property_code_review_unset", ["property", "-l", "-n", "P4.Swarm.URL"]);
    await Capture("diff_sa", ["diff", "-sa", $"//{client}/..."]);

    // From here on, captures change state.
    await Capture("switch_with_opened_files", ["switch", seed.MainStream]);
    var stream = (await server.RunP4Async(["-ztag", "-Mj", "client", "-o"])).Records.Single()["Stream"];
    if (stream != seed.DevStream)
    {
        throw new InvalidOperationException($"switch moved the client to {stream}; the remaining captures assume {seed.DevStream}.");
    }

    await Capture("resolve_am_conflict", ["resolve", "-am", seed.UnresolvedFile]);
    await Capture("submit_shelved_fails", ["submit", "-c", pending]);
    await Capture("submit_unresolved_fails", ["submit", "-d", "Should fail"]);

    var spec = $"Change:\tnew\nClient:\t{client}\nUser:\t{server.User}\nStatus:\tnew\nDescription:\n\tCaptured change\n\t\n\tSecond paragraph\n";
    var created = await Capture("change_i_untagged", ["change", "-i"], tagged: false, stdin: spec);
    var change = Regex.Match(created.Stdout, @"Change (\d+) created").Groups[1].Value;
    await Capture("change_i_tagged", ["change", "-i"], stdin: spec.Replace("Captured change", "Tagged capture"));

    await Capture("edit", ["edit", "-c", change, seed.Utf8BomFile]);
    File.WriteAllBytes(seed.DevLocalPath(seed.Utf8BomFile), [0xEF, 0xBB, 0xBF, .. "bom file edited\n"u8]);
    await Capture("add_file", ["add", "-c", change, WriteNew(seed, "Docs/new.txt", "new file\n")]);
    await Capture("edit_for_move", ["edit", "-c", change, seed.Utf16File]);
    await Capture("move", ["move", "-c", change, seed.Utf16File, seed.DevStream + "/Docs/utf16-moved.txt"]);
    await Capture("delete", ["delete", "-c", change, seed.OddNameFile]);
    await Capture("reopen", ["reopen", "-c", "default", seed.DevStream + "/Docs/new.txt"]);
    await Capture("reopen_back", ["reopen", "-c", change, seed.DevStream + "/Docs/new.txt"]);
    await Capture("opened_change", ["opened", "-c", change]);

    var crlfLocal = seed.DevLocalPath(seed.CrlfFile);
    File.SetAttributes(crlfLocal, FileAttributes.Normal);
    File.WriteAllText(crlfLocal, "changed without checkout\r\n");
    await Capture("diff_se", ["diff", "-se", $"//{client}/..."]);
    await Capture("reconcile_preview", ["reconcile", "-n", "-e", "-a", "-d", "-c", change, $"//{client}/Docs/..."]);

    await Capture("submit_ok", ["submit", "-c", change]);
    await Capture("sync_paths", ["sync", seed.OutdatedFile + "#head"]);
    await Capture("sync_paths_up_to_date", ["sync", seed.OutdatedFile + "#head"]);

    var syncClient = "capture-sync";
    var syncRoot = Path.Combine(server.RootDirectory, "ws-sync");
    Directory.CreateDirectory(syncRoot);
    var clientSpec = (await server.RunP4Async(["client", "-S", seed.DevStream, "-o", syncClient], client: syncClient)).Stdout;
    await server.RunP4Async(["client", "-i"], stdin: Regex.Replace(clientSpec, @"(?m)^Root:[^\r\n]*", "Root:\t" + syncRoot), client: syncClient);
    var head = (await server.RunP4Async(["-ztag", "-Mj", "changes", "-m1", "-s", "submitted", $"//{syncClient}/..."], client: syncClient)).Records.Single()["change"];
    await Capture("sync_full", ["sync", $"//{syncClient}/...@{head}"], clientName: syncClient);
    await Capture("sync_full_up_to_date", ["sync", $"//{syncClient}/...@{head}"], clientName: syncClient);

    await Capture("shelve_replace_all", ["shelve", "-r", "-c", pending]);
    await Capture("shelve_delete", ["shelve", "-d", "-c", pending]);
    await Capture("revert_unchanged", ["revert", "-a", "-c", pending, $"//{client}/..."]);
    await Capture("revert_change", ["revert", "-c", pending, $"//{client}/..."]);
    await Capture("change_d", ["change", "-d", pending]);
    await Capture("property_code_review_set", ["property", "-a", "-n", "P4.Swarm.URL", "-v", "https://codereview.example.com/"]);
    await Capture("property_code_review", ["property", "-l", "-n", "P4.Swarm.URL"]);

    // Login required: log the second user out so the main user stays usable.
    await Capture("logout", ["logout"], user: seed.OtherUser, clientName: seed.OtherClient);
    await Capture("login_required", ["changes", "-m1"], user: seed.OtherUser, clientName: seed.OtherClient);
    await Capture("login_required_untagged", ["changes", "-m1"], tagged: false, user: seed.OtherUser, clientName: seed.OtherClient);
    await Capture("login_s_logged_out", ["login", "-s"], user: seed.OtherUser, clientName: seed.OtherClient);
}

await using (var ssl = await P4TestServer.StartAsync(ssl: true))
{
    async Task CaptureSsl(string name, string[] args, bool tagged = true)
    {
        string[] fullArgs = tagged ? ["-ztag", "-Mj", .. args] : args;
        Write(outputDirectory, name, tagged, await ssl.RunP4Async(fullArgs, check: false));
    }

    await CaptureSsl("trust_l", ["trust", "-l"]);
    await ssl.RunP4Async(["trust", "-d"]);
    await CaptureSsl("trust_required", ["info"]);
    await CaptureSsl("trust_required_untagged", ["info"], tagged: false);
}

Console.WriteLine($"Fixtures written to {outputDirectory}");

static string WriteNew(SeedInfo seed, string relativePath, string content)
{
    var path = Path.Combine([seed.DevClientRoot, .. relativePath.Split('/')]);
    File.WriteAllText(path, content);
    return path;
}

static void Write(string directory, string name, bool tagged, P4CliResult result, string? printedFile = null)
{
    File.WriteAllText(Path.Combine(directory, name + (tagged ? ".jsonl" : ".txt")), result.Stdout);

    var meta = new StringBuilder()
        .Append("command: ").AppendLine(result.CommandLine)
        .Append("exit: ").AppendLine(result.ExitCode.ToString())
        .AppendLine("stderr:")
        .Append(result.Stderr);
    if (printedFile is not null && File.Exists(printedFile))
    {
        meta.AppendLine("printed file bytes (escaped):").AppendLine(Escape(File.ReadAllBytes(printedFile)));
    }

    File.WriteAllText(Path.Combine(directory, name + ".meta.txt"), meta.ToString());
    Console.WriteLine($"{name,-34} exit {result.ExitCode}");
}

static string Escape(byte[] bytes)
{
    var text = new StringBuilder();
    foreach (var b in bytes)
    {
        text.Append(b switch
        {
            (byte)'\r' => "\\r",
            (byte)'\n' => "\\n",
            >= 0x20 and < 0x7F => ((char)b).ToString(),
            _ => $"\\x{b:X2}",
        });
    }

    return text.ToString();
}

static string FindRepoRoot()
{
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
    {
        if (File.Exists(Path.Combine(directory.FullName, "Workspace.slnx")))
        {
            return directory.FullName;
        }
    }

    throw new InvalidOperationException("Workspace.slnx not found above " + AppContext.BaseDirectory);
}
