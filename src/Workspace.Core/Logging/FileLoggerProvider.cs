using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Workspace.Core.Logging;

/// <summary>
/// Writes <c>workspace-yyyyMMdd.log</c> in <see cref="AppPaths.LogsDirectory"/>, keeping the newest
/// <see cref="RetainedFiles"/>. Logging only queues the line; a background task writes it, so callers never block.
/// Filter levels with the <c>Logging:File</c> configuration section.
/// </summary>
[ProviderAlias("File")]
public sealed class FileLoggerProvider : ILoggerProvider
{
    public const int RetainedFiles = 7;
    private const string FilePrefix = "workspace-";
    private const string FileExtension = ".log";
    private const int QueueCapacity = 10_000;

    private readonly string _directory;
    private readonly TimeProvider _time;
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(
        new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Lock _fileLock = new();
    private readonly Task _writer;
    private StreamWriter? _file;
    private DateOnly _fileDate;
    private bool _disposed;

    public FileLoggerProvider(AppPaths paths, TimeProvider time)
        : this(paths.LogsDirectory, time)
    {
    }

    internal FileLoggerProvider(string directory, TimeProvider time)
    {
        _directory = directory;
        _time = time;
        _writer = Task.Run(WriteLoopAsync);
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    /// <summary>Writes whatever is still queued and closes the file. Never blocks on the background writer.</summary>
    public void Dispose()
    {
        _queue.Writer.TryComplete();
        lock (_fileLock)
        {
            if (_disposed)
            {
                return;
            }

            DrainQueue();
            _file?.Dispose();
            _file = null;
            _disposed = true;
        }
    }

    /// <summary>Completes once the background writer has stopped (after <see cref="Dispose"/>).</summary>
    internal Task Completion => _writer;

    private void Enqueue(string line) => _queue.Writer.TryWrite(line);

    private async Task WriteLoopAsync()
    {
        while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            lock (_fileLock)
            {
                if (_disposed)
                {
                    return;
                }

                DrainQueue();
            }
        }
    }

    // Caller holds _fileLock.
    private void DrainQueue()
    {
        var wrote = false;
        while (_queue.Reader.TryRead(out var line))
        {
            try
            {
                CurrentFile().Write(line);
                wrote = true;
            }
            catch (IOException)
            {
                // Logging must never take the app down; drop the line.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        if (wrote)
        {
            try
            {
                _file?.Flush();
            }
            catch (IOException)
            {
            }
        }
    }

    private StreamWriter CurrentFile()
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        if (_file is not null && today == _fileDate)
        {
            return _file;
        }

        _file?.Dispose();
        _file = null;
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, FilePrefix + today.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + FileExtension);
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _file = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _fileDate = today;
        DeleteOldFiles();
        return _file;
    }

    private void DeleteOldFiles()
    {
        var old = Directory.EnumerateFiles(_directory, FilePrefix + "*" + FileExtension)
            .OrderDescending(StringComparer.Ordinal)
            .Skip(RetainedFiles);
        foreach (var file in old)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Another instance may still have it open; try again on the next day change.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static string LevelText(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "???",
    };

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        // The logger factory applies the configured filters before calling this logger.
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var builder = new StringBuilder(128)
                .Append(provider._time.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                .Append(" [").Append(LevelText(logLevel)).Append("] ")
                .Append(category).Append(": ")
                .Append(formatter(state, exception))
                .Append('\n');
            if (exception is not null)
            {
                builder.Append(exception).Append('\n');
            }

            provider.Enqueue(builder.ToString());
        }
    }
}
