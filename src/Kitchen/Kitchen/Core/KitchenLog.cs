using System.Text;

namespace Kitchen.Core;

/// <summary>
/// Lightweight, Native AOT-safe diagnostic &amp; crash logger writing to <c>%LOCALAPPDATA%\Kitchen\logs\kitchen.log</c>.
/// </summary>
public static class KitchenLog
{
    private static readonly Lock Gate = new();
    private const long MaxBytes = 2 * 1024 * 1024;

    public static string LogDirectory
    {
        get
        {
            string? custom = Environment.GetEnvironmentVariable("KITCHEN_LOG_DIR");
            if (!string.IsNullOrWhiteSpace(custom))
                return custom;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
                local = Path.GetTempPath();
            return Path.Combine(local, "Kitchen", "logs");
        }
    }

    public static string LogFilePath => Path.Combine(LogDirectory, "kitchen.log");

    public static void Info(string area, string message) => Write("INFO", area, message, null);

    public static void Warn(string area, string message) => Write("WARN", area, message, null);

    public static void Error(string area, string message, Exception? ex = null) => Write("ERROR", area, message, ex);

    private static void Write(string level, string area, string message, Exception? ex)
    {
        try
        {
            string dir = LogDirectory;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "kitchen.log");

            var sb = new StringBuilder(160);
            sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
            sb.Append(" [").Append(level).Append("] [").Append(area).Append("] ");
            sb.AppendLine(message);
            if (ex is not null)
                sb.AppendLine(ex.ToString());

            lock (Gate)
            {
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    string prev = Path.Combine(dir, "kitchen.prev.log");
                    try
                    {
                        if (File.Exists(prev))
                            File.Delete(prev);
                        File.Move(path, prev);
                    }
                    catch
                    {
                        // Ignore rotation errors.
                    }
                }

                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash the application.
        }
    }
}
