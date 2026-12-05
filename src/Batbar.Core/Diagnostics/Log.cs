namespace Batbar.Core.Diagnostics;

/// <summary>
/// Minimal file logger: %AppData%\batbar\logs\batbar.log (rotated at 1 MB).
/// Logging must never break the app, so every failure here is swallowed.
/// </summary>
public static class Log
{
    private static readonly object Gate = new();
    private const long MaxBytes = 1024 * 1024;

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "batbar", "logs");

    public static string FilePath { get; } = Path.Combine(Folder, "batbar.log");

    /// <summary>Also echo log lines to the console (useful in console tools).</summary>
    public static bool EchoToConsole { get; set; }

    public static void Info(string message) => Write("INFO ", message);

    public static void Warn(string message) => Write("WARN ", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}";
        if (EchoToConsole) Console.Error.WriteLine(line);

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
        }
        catch
        {
            // never let logging crash the app
        }
    }
}
