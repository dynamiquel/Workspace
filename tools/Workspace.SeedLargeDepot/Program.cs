using System.Text;
using Workspace.TestServer;

// Seeds a large depot for performance testing. It starts a throwaway p4d, adds the standard seed,
// then adds --files files across --folders folders in one submit. With --keep-alive the server stays up
// and prints the connection details so the app can be pointed at it.

var files = ReadInt("--files", 50_000);
var folders = ReadInt("--folders", 2_000);
var keepAlive = args.Contains("--keep-alive", StringComparer.OrdinalIgnoreCase);
if (files <= 0 || folders <= 0 || files < folders)
{
    Console.Error.WriteLine("--files must be at least --folders and both must be positive.");
    return 2;
}

await using var server = await P4TestServer.StartAsync();
var seed = await SeedData.SeedStandardAsync(server);
// The standard seed leaves an unresolved file in the default changelist; clear it so the bulk submit succeeds.
await server.RunP4Async(["revert", "-c", "default", $"//{seed.DevClient}/..."]);
var started = DateTime.UtcNow;
var paths = WriteLocalFiles(seed.DevClientRoot, files, folders);

Console.WriteLine($"Wrote {paths.Count} local files in {DateTime.UtcNow - started}.");

const int BatchSize = 1_000;
for (var offset = 0; offset < paths.Count; offset += BatchSize)
{
    var batch = paths.Skip(offset).Take(BatchSize);
    var stdin = string.Join('\n', batch) + "\n";
    await server.RunP4Async(["-x", "-", "add"], stdin: stdin);
    Console.WriteLine($"Added {Math.Min(offset + BatchSize, paths.Count)}/{paths.Count}.");
}

var submitStarted = DateTime.UtcNow;
var submitted = await server.RunP4Async(["-ztag", "-Mj", "submit", "-d", "Large depot for the performance pass"]);
var change = submitted.Records.FirstOrDefault(record => record.ContainsKey("submittedChange"))?["submittedChange"] ?? "?";
Console.WriteLine($"Submitted @{change} in {DateTime.UtcNow - submitStarted}.");
Console.WriteLine($"P4PORT={server.Port}");
Console.WriteLine($"P4USER={server.User}");
Console.WriteLine($"P4CLIENT={seed.DevClient}");
Console.WriteLine($"CLIENT_ROOT={seed.DevClientRoot}");
Console.WriteLine($"SERVER_ROOT={server.ServerRoot}");

if (keepAlive)
{
    Console.WriteLine("Server is running. Press Ctrl+C to stop.");
    await Task.Delay(Timeout.Infinite);
}

return 0;

int ReadInt(string name, int fallback)
{
    var index = Array.FindIndex(args, arg => string.Equals(arg, name, StringComparison.OrdinalIgnoreCase));
    return index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out var value) ? value : fallback;
}

static List<string> WriteLocalFiles(string root, int files, int folders)
{
    var paths = new List<string>(files);
    var perFolder = (files + folders - 1) / folders;
    for (var i = 0; i < files; i++)
    {
        var folder = i % folders;
        var number = i / folders;
        var relative = $"Bulk/F{folder:D4}/F{number:D5}.cpp";
        var path = Path.Combine([root, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var content = new StringBuilder()
            .Append("// Large depot file ").Append(i).AppendLine()
            .Append("namespace Bulk { struct F").Append(i).Append(" { int Value = ").Append(i).Append("; }; }")
            .AppendLine();
        File.WriteAllText(path, content.ToString());
        paths.Add(path);
    }

    Console.WriteLine($"About {perFolder} files per folder.");
    return paths;
}
