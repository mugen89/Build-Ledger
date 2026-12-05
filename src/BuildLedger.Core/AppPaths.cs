namespace BuildLedger.Core;

/// <summary>
/// All storage locations, relative to the application folder so the whole install is portable:
/// <code>
/// BuildLedger.exe
/// Data\ledger.db        (standard database: SQLite)
/// Data\settings.json
/// Vault\...             (folder database: human readable folders + Markdown)
/// Backups\...
/// </code>
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string root, bool isFallback = false)
    {
        Root = Path.GetFullPath(root);
        IsFallback = isFallback;
    }

    public string Root { get; }

    /// <summary>True when the exe folder was not writable and data lives in %LOCALAPPDATA% instead.</summary>
    public bool IsFallback { get; }

    public string DataDir => Path.Combine(Root, "Data");
    public string DbPath => Path.Combine(DataDir, "ledger.db");
    public string SettingsPath => Path.Combine(DataDir, "settings.json");
    public string ThemesDir => Path.Combine(DataDir, "Themes");
    public string CacheDir => Path.Combine(DataDir, "Cache");
    public string ThumbsDir => Path.Combine(CacheDir, "Thumbs");
    public string IncomingDir => Path.Combine(CacheDir, "Incoming");
    public string LogsDir => Path.Combine(DataDir, "Logs");
    public string VaultDir => Path.Combine(Root, "Vault");
    public string BackupsDir => Path.Combine(Root, "Backups");

    public void EnsureCreated()
    {
        foreach (var dir in new[] { DataDir, ThemesDir, CacheDir, ThumbsDir, IncomingDir, LogsDir, VaultDir, BackupsDir })
            Directory.CreateDirectory(dir);
    }

    /// <summary>
    /// Resolves the portable root: the folder that contains the executable. Falls back to
    /// %LOCALAPPDATA%\BuildLedger when that folder is read-only (e.g. Program Files).
    /// </summary>
    public static AppPaths ResolvePortable(string? overrideRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideRoot))
        {
            var custom = new AppPaths(overrideRoot);
            custom.EnsureCreated();
            return custom;
        }

        var exeDir = AppContext.BaseDirectory;
        if (IsWritable(exeDir))
        {
            var portable = new AppPaths(exeDir);
            portable.EnsureCreated();
            return portable;
        }

        var fallback = new AppPaths(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuildLedger"), isFallback: true);
        fallback.EnsureCreated();
        return fallback;
    }

    static bool IsWritable(string dir)
    {
        try
        {
            var data = Path.Combine(dir, "Data");
            Directory.CreateDirectory(data);
            var probe = Path.Combine(data, $".probe_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
