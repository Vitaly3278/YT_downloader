using System.Text;

namespace YoutubeDownloader.Infrastructure.Logging;

/// <summary>Tiny dependency-free file logger. Never throws into application code.</summary>
public static class AppLog
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();
    private static string? _filePath;

    public static string? CurrentFile => _filePath;

    public static void Configure(string logsDirectory)
    {
        try
        {
            Directory.CreateDirectory(logsDirectory);
            _filePath = Path.Combine(logsDirectory, "app.log");
        }
        catch
        {
            _filePath = null;
        }
    }

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message) => Write("WARN", message, null);
    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        var path = _filePath;
        if (path is null)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                RotateIfNeeded(path);
                var builder = new StringBuilder();
                builder.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(" [").Append(level).Append("] ").Append(message);
                if (exception is not null)
                {
                    builder.AppendLine().Append(exception);
                }

                File.AppendAllText(path, builder.AppendLine().ToString(), new UTF8Encoding(false));
            }
        }
        catch
        {
            // Logging must never break a download.
        }
    }

    private static void RotateIfNeeded(string path)
    {
        if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
        {
            var old = path + ".old";
            if (File.Exists(old))
            {
                File.Delete(old);
            }

            File.Move(path, old);
        }
    }
}

