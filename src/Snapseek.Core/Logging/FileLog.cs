using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Snapseek.Core.Logging;

/// <summary>
/// Local rotating log file. Writes happen on a background thread so callers (including the UI thread)
/// never wait for disk I/O. When the file exceeds <see cref="MaxFileBytes"/> it is renamed to
/// snapseek.1.log (older files shift up) and at most <see cref="MaxArchives"/> archives are kept.
/// </summary>
public sealed class FileLog : ILog, IDisposable
{
    private readonly BlockingCollection<string> _queue = new(new ConcurrentQueue<string>(), 10_000);
    private readonly Thread _writer;
    private readonly string _directory;
    private readonly LogLevel _minimumLevel;

    public FileLog(string directory, LogLevel minimumLevel = LogLevel.Info, long maxFileBytes = 1024 * 1024, int maxArchives = 4)
    {
        _directory = directory;
        _minimumLevel = minimumLevel;
        MaxFileBytes = maxFileBytes;
        MaxArchives = maxArchives;
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "Snapseek log writer", Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    public long MaxFileBytes { get; }

    public int MaxArchives { get; }

    public string CurrentFile => Path.Combine(_directory, "snapseek.log");

    public void Write(LogLevel level, string message, Exception? exception = null)
    {
        if (level < _minimumLevel || _queue.IsAddingCompleted)
        {
            return;
        }

        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(" [").Append(level.ToString().ToUpperInvariant()).Append("] ")
            .Append(message);
        if (exception is not null)
        {
            line.Append(Environment.NewLine).Append(exception);
        }

        // Never block the caller: drop the line if the queue is full.
        _queue.TryAdd(line.ToString());
    }

    /// <summary>Waits until queued lines are written (used by tests and on shutdown).</summary>
    public void Flush(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (_queue.Count > 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(5);
        }

        // Give the writer a moment to finish the line it dequeued last.
        Thread.Sleep(20);
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(TimeSpan.FromSeconds(2));
        _queue.Dispose();
    }

    private void WriteLoop()
    {
        foreach (var line in _queue.GetConsumingEnumerable())
        {
            try
            {
                Directory.CreateDirectory(_directory);
                RotateIfNeeded();
                File.AppendAllText(CurrentFile, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException ex)
            {
                // Logging must never crash the app; report to the debugger only.
                System.Diagnostics.Debug.WriteLine($"Snapseek log write failed: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                System.Diagnostics.Debug.WriteLine($"Snapseek log write denied: {ex.Message}");
            }
        }
    }

    private void RotateIfNeeded()
    {
        var current = new FileInfo(CurrentFile);
        if (!current.Exists || current.Length < MaxFileBytes)
        {
            return;
        }

        var oldest = ArchivePath(MaxArchives);
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        for (var i = MaxArchives - 1; i >= 1; i--)
        {
            var source = ArchivePath(i);
            if (File.Exists(source))
            {
                File.Move(source, ArchivePath(i + 1));
            }
        }

        File.Move(CurrentFile, ArchivePath(1));
    }

    private string ArchivePath(int number) => Path.Combine(_directory, $"snapseek.{number}.log");
}
