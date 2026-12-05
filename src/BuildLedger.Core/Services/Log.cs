using System.Text;

namespace BuildLedger.Core;

/// <summary>Tiny thread-safe file logger (Data\Logs\buildledger.log, rotated at 2 MB).</summary>
public static class Log
{
    static readonly object Sync = new();
    static string? _file;

    public static void Init(string logsDir)
    {
        try
        {
            Directory.CreateDirectory(logsDir);
            _file = Path.Combine(logsDir, "buildledger.log");
            var fi = new FileInfo(_file);
            if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                File.Move(_file, Path.Combine(logsDir, "buildledger.old.log"), overwrite: true);
        }
        catch
        {
            _file = null;
        }
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex == null ? message : $"{message}{Environment.NewLine}{ex}");

    static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
        System.Diagnostics.Debug.Write(line);
        if (_file == null) return;
        lock (Sync)
        {
            try { File.AppendAllText(_file, line, Encoding.UTF8); }
            catch { /* logging must never throw */ }
        }
    }
}
