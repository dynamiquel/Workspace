using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Workspace.Core.Util;

/// <summary>Builds and starts the OS commands behind <c>IPlatformService</c> (editor, file manager).</summary>
public static class PlatformShell
{
    /// <summary>
    /// Splits a command template into tokens. Whitespace separates tokens; double quotes group (and are removed).
    /// Backslashes are literal, so Windows paths need no escaping.
    /// </summary>
    public static IReadOnlyList<string> SplitCommandLine(string commandLine)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;
        foreach (var c in commandLine)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }

        if (hasToken)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    /// <summary>
    /// Expands <c>{file}</c> and <c>{line}</c> (default 1) in an editor template such as <c>code -g "{file}:{line}"</c>.
    /// Expansion happens after splitting, so a path with spaces stays one argument.
    /// </summary>
    public static IReadOnlyList<string> ExpandEditorCommand(string template, string file, int? line)
    {
        ArgumentNullException.ThrowIfNull(file);
        var lineText = (line ?? 1).ToString(CultureInfo.InvariantCulture);
        var tokens = SplitCommandLine(template);
        if (tokens.Count == 0)
        {
            throw new ArgumentException("The editor command is empty.", nameof(template));
        }

        return [.. tokens.Select(t => t.Replace("{file}", file, StringComparison.Ordinal).Replace("{line}", lineText, StringComparison.Ordinal))];
    }

    /// <summary>Expands <c>{left}</c> and <c>{right}</c> in a diff tool template such as <c>meld {left} {right}</c>.</summary>
    public static IReadOnlyList<string> ExpandDiffCommand(string template, string left, string right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var tokens = SplitCommandLine(template);
        if (tokens.Count == 0)
        {
            throw new ArgumentException("The diff tool command is empty.", nameof(template));
        }

        return [.. tokens.Select(t => t.Replace("{left}", left, StringComparison.Ordinal).Replace("{right}", right, StringComparison.Ordinal))];
    }

    /// <summary>
    /// Start info for <paramref name="command"/> (executable first). On Windows a bare name is looked up on PATH
    /// with PATHEXT, and a <c>.cmd</c>/<c>.bat</c> shim (VS Code's <c>code</c>) runs through <c>cmd.exe</c>.
    /// </summary>
    public static ProcessStartInfo CreateStartInfo(IReadOnlyList<string> command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Count == 0)
        {
            throw new ArgumentException("The command is empty.", nameof(command));
        }

        var executable = command[0];
        var args = command.Skip(1).ToList();
        if (OperatingSystem.IsWindows())
        {
            executable = FindOnWindowsPath(executable) ?? executable;
            var extension = Path.GetExtension(executable);
            if (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase))
            {
                return new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
                {
                    Arguments = BuildCmdArguments(executable, args),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
            }
        }

        var startInfo = new ProcessStartInfo(executable) { UseShellExecute = false };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        return startInfo;
    }

    /// <summary>Opens the OS file manager on <paramref name="localPath"/> (selecting it where the OS can).</summary>
    public static ProcessStartInfo CreateRevealStartInfo(string localPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        if (OperatingSystem.IsWindows())
        {
            // explorer only accepts /select,"path" verbatim; ArgumentList would quote the whole token.
            return new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{localPath}\"", UseShellExecute = false };
        }

        if (OperatingSystem.IsMacOS())
        {
            return new ProcessStartInfo("open") { ArgumentList = { "-R", localPath }, UseShellExecute = false };
        }

        var folder = Directory.Exists(localPath) ? localPath : Path.GetDirectoryName(localPath) ?? localPath;
        return new ProcessStartInfo("xdg-open") { ArgumentList = { folder }, UseShellExecute = false };
    }

    /// <summary>Opens <paramref name="folder"/> itself (not its parent) in the file manager.</summary>
    public static ProcessStartInfo CreateOpenFolderStartInfo(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        var fileName = OperatingSystem.IsWindows() ? "explorer.exe" : OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        return new ProcessStartInfo(fileName) { ArgumentList = { folder }, UseShellExecute = false };
    }

    /// <summary>Starts a process without waiting for it or reading its output.</summary>
    /// <exception cref="InvalidOperationException">The executable could not be started.</exception>
    public static void StartDetached(ProcessStartInfo startInfo)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        try
        {
            using var process = Process.Start(startInfo);
        }
        catch (Win32Exception e)
        {
            throw new InvalidOperationException($"Could not start '{startInfo.FileName}': {e.Message}", e);
        }
    }

    /// <summary>
    /// <c>cmd.exe</c> arguments that run <paramref name="script"/> with every argument quoted, so <c>&amp;</c>, <c>|</c>
    /// or <c>^</c> in a file name stay literal. <c>/s</c> makes cmd strip only the outer quotes.
    /// </summary>
    internal static string BuildCmdArguments(string script, IReadOnlyList<string> args)
    {
        var builder = new StringBuilder("/d /s /c \"");
        builder.Append(Quote(script));
        foreach (var arg in args)
        {
            builder.Append(' ').Append(Quote(arg));
        }

        return builder.Append('"').ToString();

        static string Quote(string value) =>
            value.Contains('"', StringComparison.Ordinal)
                ? throw new ArgumentException($"An argument for a .cmd tool cannot contain a double quote: {value}", nameof(args))
                : "\"" + value + "\"";
    }

    private static string? FindOnWindowsPath(string executable)
    {
        if (Path.IsPathRooted(executable) || executable.Contains('\\', StringComparison.Ordinal) || executable.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }

        string[] extensions = Path.HasExtension(executable)
            ? [""]
            : (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries);
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var directory in directories)
        {
            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(directory.Trim('"'), executable + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
