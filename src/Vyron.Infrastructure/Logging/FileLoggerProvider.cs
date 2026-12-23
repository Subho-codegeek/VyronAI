using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Vyron.Infrastructure.Logging;

/// <summary>
/// Lightweight structured file logger: JSON lines, daily files with size-based rollover and retention.
/// Writes happen on a single background task so logging never blocks callers.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly Channel<string> _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(4096)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
    });
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private readonly Task _writer;
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public FileLoggerProvider(string directory, LogLevel minimumLevel = LogLevel.Information, int retentionDays = 7, int maxFileSizeMb = 10)
    {
        _directory = directory;
        MinimumLevel = minimumLevel;
        RetentionDays = retentionDays;
        MaxFileSizeBytes = maxFileSizeMb * 1024L * 1024L;
        Directory.CreateDirectory(directory);
        ApplyRetention();
        _writer = Task.Run(WriteLoopAsync);
    }

    public LogLevel MinimumLevel { get; set; }
    public int RetentionDays { get; set; }
    public long MaxFileSizeBytes { get; set; }

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, name => new FileLogger(name, this));

    internal void Enqueue(string line) => _channel.Writer.TryWrite(line);

    public void ApplyRetention()
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-Math.Max(1, RetentionDays));
            foreach (var file in Directory.EnumerateFiles(_directory, "vyron-*.log"))
            {
                if (File.GetLastWriteTime(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task WriteLoopAsync()
    {
        StreamWriter? writer = null;
        string? currentPath = null;
        try
        {
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_channel.Reader.TryRead(out var line))
                {
                    var path = ResolvePath();
                    if (path != currentPath || writer is null)
                    {
                        writer?.Dispose();
                        writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false));
                        currentPath = path;
                    }
                    await writer.WriteLineAsync(line).ConfigureAwait(false);
                }
                if (writer is not null)
                {
                    await writer.FlushAsync().ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take down the application.
        }
        finally
        {
            writer?.Dispose();
        }
    }

    private string ResolvePath()
    {
        var day = DateTime.Now.ToString("yyyyMMdd");
        var index = 0;
        while (true)
        {
            var path = Path.Combine(_directory, index == 0 ? $"vyron-{day}.log" : $"vyron-{day}.{index}.log");
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < MaxFileSizeBytes)
            {
                return path;
            }
            index++;
        }
    }

    internal static string Serialize(string category, LogLevel level, EventId eventId, string message, Exception? exception, IReadOnlyList<KeyValuePair<string, object?>>? state)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, WriterOptions))
        {
            json.WriteStartObject();
            json.WriteString("ts", DateTimeOffset.Now.ToString("O"));
            json.WriteString("level", level.ToString());
            json.WriteString("category", category);
            if (eventId.Id != 0)
            {
                json.WriteNumber("eventId", eventId.Id);
            }
            json.WriteString("message", message);
            if (state is not null)
            {
                foreach (var (key, value) in state)
                {
                    if (key == "{OriginalFormat}" || string.IsNullOrEmpty(key))
                    {
                        continue;
                    }
                    switch (value)
                    {
                        case null:
                            json.WriteNull(key);
                            break;
                        case int or long or double or float or decimal or short or byte:
                            json.WriteNumber(key, Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture));
                            break;
                        case bool b:
                            json.WriteBoolean(key, b);
                            break;
                        default:
                            json.WriteString(key, value.ToString());
                            break;
                    }
                }
            }
            if (exception is not null)
            {
                json.WriteString("exception", exception.ToString());
            }
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public void Dispose()
    {
        _channel.Writer.TryComplete();
        try
        {
            _writer.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
    }

    private sealed class FileLogger(string category, FileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= provider.MinimumLevel;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }
            var message = formatter(state, exception);
            provider.Enqueue(Serialize(category, logLevel, eventId, message, exception, state as IReadOnlyList<KeyValuePair<string, object?>>));
        }
    }
}
