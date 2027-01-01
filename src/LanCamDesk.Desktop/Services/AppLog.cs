using System.Diagnostics;
using System.Text;

namespace LanCamDesk.Desktop.Services;

/// <summary>
/// Minimal file logger. Every line passes through <see cref="LogRedactor"/>.
/// Logs live in %LOCALAPPDATA%\LanCamDesk\logs (never inside the repository).
/// </summary>
public static class AppLog
{
    private const long MaxFileBytes = 1024 * 1024;
    private static readonly object Gate = new();

    public static LogRedactor Redactor { get; } = new();

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanCamDesk", "logs");

    public static string LogFilePath => Path.Combine(LogDirectory, "lancamdesk.log");

    public static void Debug(string message) => Write("DEBUG", message, null);
    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        var text = new StringBuilder()
            .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
            .Append(" [").Append(level).Append("] ")
            .Append(message);
        if (ex is not null) text.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);

        var line = Redactor.Redact(text.ToString());
        System.Diagnostics.Debug.WriteLine(line);

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                var file = new FileInfo(LogFilePath);
                if (file.Exists && file.Length > MaxFileBytes)
                {
                    File.Copy(file.FullName, file.FullName + ".1", overwrite: true);
                    File.Delete(file.FullName);
                }
                File.AppendAllText(LogFilePath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine("LanCamDesk: failed to write log file: " + writeError.Message);
        }
    }
}
