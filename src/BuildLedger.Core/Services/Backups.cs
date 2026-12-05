using System.IO.Compression;
using BuildLedger.Core.Models;

namespace BuildLedger.Core;

public static class Backups
{
    /// <summary>Copies the SQLite database to Backups\ledger_yyyyMMdd-HHmmss.db and prunes old copies.</summary>
    public static string BackupDatabase(Ledger ledger, int keep)
    {
        var dir = ledger.Paths.BackupsDir;
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, $"ledger_{DateTime.Now:yyyyMMdd-HHmmss}.db");
        if (File.Exists(dest)) dest = Path.Combine(dir, $"ledger_{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
        ledger.Db.BackupTo(dest);
        Prune(dir, "ledger_*.db", keep);
        return dest;
    }

    /// <summary>Zips the database, settings and the whole vault into Backups\full_*.zip.</summary>
    public static string CreateFullBackup(Ledger ledger, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var dir = ledger.Paths.BackupsDir;
        Directory.CreateDirectory(dir);
        var zipPath = Path.Combine(dir, $"full_{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        var tempDb = Path.Combine(ledger.Paths.CacheDir, $"backup_{Guid.NewGuid():N}.db");
        ledger.Db.BackupTo(tempDb);
        try
        {
            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(tempDb, "Data/ledger.db", CompressionLevel.Optimal);
            if (File.Exists(ledger.Paths.SettingsPath))
                zip.CreateEntryFromFile(ledger.Paths.SettingsPath, "Data/settings.json", CompressionLevel.Optimal);

            var vault = ledger.VaultRoot;
            int n = 0;
            foreach (var file in Directory.EnumerateFiles(vault, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var rel = "Vault/" + Path.GetRelativePath(vault, file).Replace('\\', '/');
                var kind = AssetKinds.FromPath(file);
                var level = kind is AssetKinds.Image or AssetKinds.Video or AssetKinds.Audio
                    ? CompressionLevel.NoCompression
                    : CompressionLevel.Fastest;
                try { zip.CreateEntryFromFile(file, rel, level); }
                catch (IOException ex) { Log.Warn($"Backup skipped locked file {file}: {ex.Message}"); }
                if (++n % 25 == 0) progress?.Report($"{n} files…");
            }
            progress?.Report($"{n} files");
        }
        catch
        {
            try { File.Delete(zipPath); } catch { /* ignore */ }
            throw;
        }
        finally
        {
            try { File.Delete(tempDb); } catch { /* ignore */ }
        }
        return zipPath;
    }

    public static IReadOnlyList<FileInfo> List(AppPaths paths)
    {
        var dir = new DirectoryInfo(paths.BackupsDir);
        if (!dir.Exists) return [];
        return dir.GetFiles().Where(f => f.Name.StartsWith("ledger_") || f.Name.StartsWith("full_") || f.Name.StartsWith("premigration_"))
            .OrderByDescending(f => f.CreationTimeUtc).ToList();
    }

    static void Prune(string dir, string pattern, int keep)
    {
        foreach (var f in new DirectoryInfo(dir).GetFiles(pattern).OrderByDescending(f => f.CreationTimeUtc).Skip(Math.Max(1, keep)))
        {
            try { f.Delete(); }
            catch (IOException) { /* ignore */ }
        }
    }
}
