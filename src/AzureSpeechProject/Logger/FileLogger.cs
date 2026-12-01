using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Channels;
using AzureSpeechProject.Constants;

namespace AzureSpeechProject.Logger;

/// <summary>
/// Appends log lines to a daily file (<c>azure_speech_yyyyMMdd.log</c>). <see cref="Log"/> only enqueues, so callers
/// on the UI thread or Speech SDK callbacks never wait for disk I/O; a single background task drains the queue.
/// </summary>
internal sealed class FileLogger : ILogger, IDisposable
{
#if DEBUG
    private const LogLevel DefaultMinimumLevel = LogLevel.Debug;
#else
    private const LogLevel DefaultMinimumLevel = LogLevel.Info;
#endif

    private static readonly TimeSpan FlushTimeoutOnDispose = TimeSpan.FromSeconds(3);

    private readonly Channel<LogEntry> _channel = Channel.CreateUnbounded<LogEntry>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private readonly string _directory;
    private readonly TimeProvider _timeProvider;
    private readonly LogLevel _minimumLevel;
    private readonly Task _writerTask;
    private int _disposed;

    public FileLogger()
        : this(PathConstants.LocalLogsDirectory, TimeProvider.System, DefaultMinimumLevel)
    {
    }

    /// <summary>Writes to <paramref name="directory"/> with an injectable clock (used by tests).</summary>
    internal FileLogger(string directory, TimeProvider timeProvider, LogLevel minimumLevel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _directory = directory;
        _timeProvider = timeProvider;
        _minimumLevel = minimumLevel;
        _writerTask = Task.Run(WriteLoopAsync);
    }

    public void Log(LogLevel level, string message)
    {
        if (level < _minimumLevel || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _channel.Writer.TryWrite(new LogEntry(_timeProvider.GetLocalNow(), level, message));
    }

    private async Task WriteLoopAsync()
    {
        var reader = _channel.Reader;
        var batch = new StringBuilder();

        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            string? currentFile = null;

            while (reader.TryRead(out var entry))
            {
                var file = GetFilePath(entry.Timestamp);
                if (currentFile is not null && file != currentFile)
                {
                    await AppendAsync(currentFile, batch).ConfigureAwait(false);
                    batch.Clear();
                }

                currentFile = file;
                batch.Append(Format(entry)).Append(Environment.NewLine);
            }

            if (currentFile is not null)
            {
                await AppendAsync(currentFile, batch).ConfigureAwait(false);
                batch.Clear();
            }
        }
    }

    private string GetFilePath(DateTimeOffset timestamp) =>
        Path.Combine(_directory,
            $"azure_speech_{timestamp.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");

    private static string Format(LogEntry entry)
    {
        var level = entry.Level switch
        {
            LogLevel.Debug => "DBG",
            LogLevel.Info => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            _ => "???"
        };

        return $"[{entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}] [{level}] {entry.Message}";
    }

    private async Task AppendAsync(string path, StringBuilder text)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            await File.AppendAllTextAsync(path, text.ToString()).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            Trace.WriteLine($"FileLogger could not write to {path}: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Trace.WriteLine($"FileLogger has no access to {path}: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _channel.Writer.TryComplete();

        // Justification: Dispose runs once, when the DI container is torn down at process exit. A bounded wait is the
        // only way to flush queued lines before the process ends; there is no UI or SynchronizationContext to deadlock.
        if (!_writerTask.Wait(FlushTimeoutOnDispose))
        {
            Trace.WriteLine("FileLogger did not finish flushing before shutdown.");
        }
    }
}
