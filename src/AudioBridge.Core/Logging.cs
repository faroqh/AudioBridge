using System.Text;

namespace AudioBridge.Core;

public enum LogLevel
{
    Debug = 0,
    Info = 1,
    Warn = 2,
    Error = 3,
}

/// <summary>Minimal structured logger abstraction. Implemented by <see cref="FileLogger"/> and <see cref="NullLogger"/>.</summary>
public interface ILogger
{
    void Debug(string message);
    void Info(string message);
    void Warn(string message);
    void Error(string message);
    void Error(string message, Exception exception);

    /// <summary>Creates a child logger tagged with a different source name.</summary>
    ILogger For(string source);
}

/// <summary>Logger that discards everything; used when logging is disabled in settings.</summary>
public sealed class NullLogger : ILogger
{
    public static readonly NullLogger Instance = new();
    public void Debug(string message) { }
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message) { }
    public void Error(string message, Exception exception) { }
    public ILogger For(string source) => this;
}

/// <summary>
/// Bounded, structured file logger writing to %LocalAppData%\AudioBridge\logs\AudioBridge.log.
/// Rotates at 2 MB and keeps at most 4 files (hard cap ~10 MB). Logging never throws:
/// every IO error is swallowed so the app cannot crash because of diagnostics.
/// </summary>
public sealed class FileLogger : ILogger
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private const int MaxBackupFiles = 4;

    private readonly string _directory;
    private readonly string _source;
    private readonly LogLevel _minLevel;
    private readonly object _sync = new();

    public FileLogger(string source, string? directory = null, LogLevel minLevel = LogLevel.Info)
    {
        _source = source;
        _minLevel = minLevel;
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AudioBridge", "logs");
        try
        {
            Directory.CreateDirectory(_directory);
        }
        catch
        {
            // If we cannot create the directory, writes will fail silently per-line.
        }
    }

    /// <summary>Creates a child logger that tags its lines with a different source name.</summary>
    public ILogger For(string source) => new FileLogger(source, _directory, _minLevel);

    public void Debug(string message) => Write(LogLevel.Debug, message, null);
    public void Info(string message) => Write(LogLevel.Info, message, null);
    public void Warn(string message) => Write(LogLevel.Warn, message, null);
    public void Error(string message) => Write(LogLevel.Error, message, null);
    public void Error(string message, Exception exception) => Write(LogLevel.Error, message, exception);

    private void Write(LogLevel level, string message, Exception? exception)
    {
        if (level < _minLevel) return;

        var line = new StringBuilder();
        line.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
        line.Append(" [").Append(LevelTag(level)).Append("] [").Append(_source).Append("] ").AppendLine(message);
        if (exception is not null)
            line.Append(exception).AppendLine();

        lock (_sync)
        {
            try
            {
                var path = Path.Combine(_directory, "AudioBridge.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length >= MaxBytes)
                    Rotate(path);
                File.AppendAllText(path, line.ToString());
            }
            catch
            {
                // Diagnostics must never take the application down.
            }
        }
    }

    private static void Rotate(string path)
    {
        try
        {
            var oldest = path + "." + MaxBackupFiles;
            if (File.Exists(oldest)) File.Delete(oldest);
            for (var i = MaxBackupFiles - 1; i >= 1; i--)
            {
                var src = $"{path}.{i}";
                if (File.Exists(src)) File.Move(src, $"{path}.{i + 1}", overwrite: true);
            }

            if (File.Exists(path)) File.Move(path, path + ".1", overwrite: true);
        }
        catch
        {
            // Rotation is best-effort.
        }
    }

    /// <summary>Returns the last <paramref name="maxLines"/> lines of the log for diagnostics.</summary>
    public static string Tail(string? directory = null, int maxLines = 200)
    {
        try
        {
            directory ??= Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AudioBridge", "logs");
            var path = Path.Combine(directory, "AudioBridge.log");
            if (!File.Exists(path)) return "(no log file)";

            var lines = new Queue<string>();
            foreach (var line in File.ReadLines(path))
            {
                lines.Enqueue(line);
                if (lines.Count > maxLines) lines.Dequeue();
            }

            return string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            return $"(log unavailable: {ex.Message})";
        }
    }

    private static string LevelTag(LogLevel level) => level switch
    {
        LogLevel.Debug => "DBG",
        LogLevel.Info => "INF",
        LogLevel.Warn => "WRN",
        LogLevel.Error => "ERR",
        _ => "???",
    };
}