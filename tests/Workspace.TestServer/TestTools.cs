using System.Net;
using System.Net.Sockets;

namespace Workspace.TestServer;

/// <summary>Locates the p4d and p4 binaries used by integration tests.</summary>
public static class TestTools
{
    public const string P4dEnvironmentVariable = "WORKSPACE_P4D";
    public const string P4EnvironmentVariable = "WORKSPACE_P4";

    /// <summary>Null when both binaries were found; otherwise a skip message naming the env var to set.</summary>
    public static string? MissingBinariesReason { get; } = DescribeMissing();

    public static string? FindP4d() => Find(P4dEnvironmentVariable, "p4d");

    public static string? FindP4() => Find(P4EnvironmentVariable, "p4");

    /// <summary>A localhost port nothing listens on right now. Also handy as a "connection refused" target.</summary>
    public static int FindFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string? Find(string environmentVariable, string name)
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(environmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return File.Exists(fromEnvironment) ? fromEnvironment : null;
        }

        var fileName = OperatingSystem.IsWindows() ? name + ".exe" : name;
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory.Trim('"'), fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? DescribeMissing()
    {
        var missing = new List<string>();
        if (FindP4d() is null)
        {
            missing.Add($"p4d (set {P4dEnvironmentVariable} or put p4d on PATH)");
        }

        if (FindP4() is null)
        {
            missing.Add($"p4 (set {P4EnvironmentVariable} or put p4 on PATH)");
        }

        return missing.Count == 0 ? null : "Integration test skipped, missing " + string.Join(" and ", missing);
    }
}
