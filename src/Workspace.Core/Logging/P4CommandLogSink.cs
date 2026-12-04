using System.Globalization;
using System.Text;
using Workspace.Core.Backend;

namespace Workspace.Core.Logging;

/// <summary>
/// The log panel's source: the last <see cref="Capacity"/> p4 commands and tool output lines, oldest first.
/// Thread-safe; <see cref="Changed"/> is raised on the writing thread after every change, so readers must batch.
/// </summary>
public sealed class P4CommandLogSink(TimeProvider time, int capacity = P4CommandLogSink.DefaultCapacity) : IP4CommandLog
{
    public const int DefaultCapacity = 2000;
    private const int MaxErrorLength = 500;

    private readonly Lock _lock = new();
    private readonly P4LogEntry[] _ring = new P4LogEntry[capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity))];
    private readonly Dictionary<long, long> _running = [];
    private int _start;
    private int _count;
    private long _nextSequence;

    public event EventHandler? Changed;

    public int Capacity => _ring.Length;

    /// <summary>Bumped on every change, so a reader can skip a flush when nothing happened.</summary>
    public long Version { get; private set; }

    public void Started(long id, P4Context ctx, P4Command cmd)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(cmd);
        var text = FormatCommand(ctx, cmd);
        lock (_lock)
        {
            var entry = Append(P4LogEntryKind.Command, text);
            Replace(entry, entry with { CommandId = id });
            _running[id] = entry.Sequence;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Progress(long id, int records)
    {
        lock (_lock)
        {
            if (!_running.TryGetValue(id, out var sequence) || Find(sequence) is not { } entry
                || entry.Records == records)
            {
                return;
            }

            Replace(entry, entry with { Records = records });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Finished(long id, TimeSpan duration, int records, int exitCode, IReadOnlyList<P4Message> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        lock (_lock)
        {
            // Gone when it was evicted or cleared while running.
            if (!_running.Remove(id, out var sequence) || Find(sequence) is not { } entry)
            {
                return;
            }

            Replace(entry, entry with
            {
                Duration = duration,
                Records = records,
                ExitCode = exitCode,
                ErrorText = FormatErrors(errors),
            });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds a tool line. <paramref name="exitCode"/> marks a <see cref="P4LogEntryKind.ToolStatus"/> line as failed when above 0.</summary>
    public void Write(P4LogEntryKind kind, string text, int? exitCode = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_lock)
        {
            var entry = Append(kind, text);
            if (exitCode is not null)
            {
                Replace(entry, entry with { ExitCode = exitCode });
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<P4LogEntry> Snapshot()
    {
        lock (_lock)
        {
            var entries = new P4LogEntry[_count];
            for (var i = 0; i < _count; i++)
            {
                entries[i] = _ring[(_start + i) % _ring.Length];
            }

            return entries;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_ring);
            _start = 0;
            _count = 0;
            _running.Clear();
            Version++;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One line per command as the log panel shows it: <c>p4 -c client name args</c>.</summary>
    public static string FormatCommand(P4Context ctx, P4Command cmd)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(cmd);
        var builder = new StringBuilder("p4");
        if (cmd.UseClient && ctx.Client is not null)
        {
            builder.Append(" -c ").Append(Quote(ctx.Client));
        }

        if (cmd.Directory is not null)
        {
            builder.Append(" -d ").Append(Quote(cmd.Directory));
        }

        builder.Append(' ').Append(cmd.Name);
        foreach (var arg in cmd.Args)
        {
            builder.Append(' ').Append(Quote(arg));
        }

        if (cmd.FileArgsViaStdin is { Count: var files })
        {
            builder.Append(CultureInfo.InvariantCulture, $" ({files} {(files == 1 ? "path" : "paths")} via -x -)");
        }

        return builder.ToString();
    }

    private static string Quote(string arg) => arg.Length == 0 || arg.Contains(' ', StringComparison.Ordinal) ? $"\"{arg}\"" : arg;

    private static string? FormatErrors(IReadOnlyList<P4Message> errors)
    {
        if (errors.Count == 0)
        {
            return null;
        }

        var first = errors[0].Text.Trim();
        if (first.Length > MaxErrorLength)
        {
            first = first[..MaxErrorLength] + "...";
        }

        return errors.Count == 1 ? first : string.Create(CultureInfo.InvariantCulture, $"{first} (+{errors.Count - 1} more)");
    }

    private P4LogEntry Append(P4LogEntryKind kind, string text)
    {
        var entry = new P4LogEntry(_nextSequence++, time.GetUtcNow(), kind, text);
        if (_count == _ring.Length)
        {
            var evicted = _ring[_start];
            if (evicted.IsRunning)
            {
                _running.Remove(evicted.CommandId);
            }

            _ring[_start] = entry;
            _start = (_start + 1) % _ring.Length;
        }
        else
        {
            _ring[(_start + _count) % _ring.Length] = entry;
            _count++;
        }

        Version++;
        return entry;
    }

    private P4LogEntry? Find(long sequence)
    {
        if (_count == 0)
        {
            return null;
        }

        var first = _ring[_start].Sequence;
        var offset = sequence - first;
        return offset >= 0 && offset < _count ? _ring[(_start + (int)offset) % _ring.Length] : null;
    }

    private void Replace(P4LogEntry entry, P4LogEntry updated)
    {
        var offset = (int)(entry.Sequence - _ring[_start].Sequence);
        _ring[(_start + offset) % _ring.Length] = updated;
        Version++;
    }
}
