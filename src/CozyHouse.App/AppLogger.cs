using System.IO;
using System.Text;

namespace CozyHouse.App;

/// <summary>
/// Lightweight thread-safe rotating file logger writing UTC and local timestamped
/// entries to %AppData%\CozyTaskbarHouse\data\logs\app.log.
/// </summary>
public static class AppLogger
{
    public const long MaxLogFileBytes = 512 * 1024;

    private static readonly object Sync = new();

    public static string GetDefaultLogPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "CozyTaskbarHouse", "data", "logs", "app.log");
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message) => Write("WARN", message, null);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            string logPath = GetDefaultLogPath();
            string? directory = Path.GetDirectoryName(logPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                return;
            }

            DateTimeOffset now = DateTimeOffset.Now;
            var builder = new StringBuilder(256);
            builder.Append('[')
                .Append(now.ToUniversalTime().ToString("O"))
                .Append(" | ")
                .Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                .Append("] [")
                .Append(level)
                .Append("] ")
                .Append(message);

            if (exception is not null)
            {
                builder.AppendLine();
                builder.Append(exception);
            }

            builder.AppendLine();
            string entry = builder.ToString();

            lock (Sync)
            {
                Directory.CreateDirectory(directory);
                RotateIfNeeded(logPath);
                File.AppendAllText(logPath, entry, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash the application.
        }
    }

    private static void RotateIfNeeded(string logPath)
    {
        var info = new FileInfo(logPath);
        if (!info.Exists || info.Length < MaxLogFileBytes)
        {
            return;
        }

        string backupPath = logPath + ".old";
        try
        {
            File.Move(logPath, backupPath, overwrite: true);
        }
        catch
        {
            try
            {
                File.WriteAllText(logPath, string.Empty, Encoding.UTF8);
            }
            catch
            {
                // Swallow IO errors during fallback truncation.
            }
        }
    }
}
