using System.Text;
using BuildLedger.Core.Models;
using Dapper;

namespace BuildLedger.Core;

/// <summary>
/// Scrambles: one global scratch pile (Vault\_Scrambles) for anything not sorted yet: images, files and
/// text snippets (kept as .md files). Files dropped into the folder in Explorer are picked up by
/// <see cref="RescanScraps"/>. Scraps can be pulled out into entries, project files, boards and storyboards.
/// </summary>
public sealed partial class Ledger
{
    const string ScrapInsert = """
        INSERT INTO scraps (id, file_rel, discard_rel, kind, caption, color, width, height, size_bytes, sort_order, discarded_at, created_at, updated_at)
        VALUES (@Id, @FileRel, @DiscardRel, @Kind, @Caption, @Color, @Width, @Height, @SizeBytes, @SortOrder, @DiscardedAt, @CreatedAt, @UpdatedAt)
        """;

    const string ScrapUpdate = """
        UPDATE scraps SET file_rel=@FileRel, discard_rel=@DiscardRel, kind=@Kind, caption=@Caption, color=@Color, width=@Width,
            height=@Height, size_bytes=@SizeBytes, sort_order=@SortOrder, discarded_at=@DiscardedAt, updated_at=@UpdatedAt
        WHERE id=@Id
        """;

    public string ScramblesDir => Full(Vault.Scrambles);

    public string ScrapPath(Scrap s) =>
        s.DiscardRel != null ? Full(s.DiscardRel) : Path.Combine(ScramblesDir, Vault.Native(s.FileRel));

    /// <summary>Active scraps, newest on top.</summary>
    public IReadOnlyList<Scrap> GetScraps()
    {
        using var c = Open();
        return c.Query<Scrap>("SELECT * FROM scraps WHERE discarded_at IS NULL ORDER BY sort_order DESC, created_at DESC").ToList();
    }

    public Scrap? GetScrap(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        using var c = Open();
        return c.QuerySingleOrDefault<Scrap>("SELECT * FROM scraps WHERE id=@id", new { id });
    }

    public int CountScraps()
    {
        using var c = Open();
        return (int)c.ExecuteScalar<long>("SELECT COUNT(*) FROM scraps WHERE discarded_at IS NULL");
    }

    static int NextScrapOrder(Microsoft.Data.Sqlite.SqliteConnection c) =>
        (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM scraps");

    /// <summary>Copies files (folders are expanded) into the Scrambles folder.</summary>
    public IReadOnlyList<Scrap> AddScrapFiles(IEnumerable<string> sourcePaths)
    {
        var files = ExpandFiles(sourcePaths).ToList();
        var added = new List<Scrap>();
        if (files.Count == 0) return added;
        var dir = ScramblesDir;
        Directory.CreateDirectory(dir);
        using (var c = Open())
        {
            int order = NextScrapOrder(c);
            foreach (var src in files)
            {
                try
                {
                    var name = Vault.UniqueFileName(dir, Vault.SafeName(Path.GetFileNameWithoutExtension(src), 120) + Path.GetExtension(src).ToLowerInvariant());
                    var dest = Path.Combine(dir, name);
                    File.Copy(src, dest);
                    var s = NewScrap(name, dest, order++);
                    c.Execute(ScrapInsert, s);
                    added.Add(s);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"Scrambles: could not add {src}: {ex.Message}");
                }
            }
        }
        if (added.Count > 0) Raise(ChangeKind.Scraps);
        return added;
    }

    Scrap NewScrap(string fileRel, string fullPath, int order)
    {
        var now = Now();
        var s = new Scrap
        {
            FileRel = fileRel,
            Kind = AssetKinds.FromPath(fullPath),
            SizeBytes = new FileInfo(fullPath).Length,
            SortOrder = order,
            CreatedAt = now,
            UpdatedAt = now,
        };
        if (s.IsImage)
        {
            try
            {
                if (ImageProbe?.Probe(fullPath) is { } dims) { s.Width = dims.Width; s.Height = dims.Height; }
            }
            catch (Exception ex) { Log.Warn($"Image probe failed for {fullPath}: {ex.Message}"); }
        }
        return s;
    }

    /// <summary>Saves a text snippet as a Markdown file named after its first words.</summary>
    public Scrap AddScrapText(string text)
    {
        text = (text ?? "").Replace("\r\n", "\n").Trim();
        var dir = ScramblesDir;
        Directory.CreateDirectory(dir);
        var name = Vault.UniqueFileName(dir, Vault.SafeName(TextScrapName(text), 60) + ".md");
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, text + "\n", Utf8NoBom);
        Scrap s;
        using (var c = Open())
        {
            s = NewScrap(name, path, NextScrapOrder(c));
            c.Execute(ScrapInsert, s);
        }
        Raise(ChangeKind.Scraps, s.Id);
        return s;
    }

    static string TextScrapName(string text)
    {
        var firstLine = text.Split('\n', 2)[0].Trim().TrimStart('#', '-', '*', '>', ' ');
        var words = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(7);
        var name = string.Join(' ', words);
        if (name.Length > 48) name = name[..48].TrimEnd();
        return name.Length == 0 ? $"Note {DateTime.Now:yyyy-MM-dd HHmm}" : name;
    }

    public string ReadScrapText(Scrap s, int maxChars = 100_000)
    {
        try
        {
            var path = ScrapPath(s);
            if (!File.Exists(path)) return "";
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[maxChars];
            int n = reader.ReadBlock(buffer, 0, maxChars);
            return new string(buffer, 0, n).Replace("\r\n", "\n").TrimEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Scrambles: could not read {s.FileRel}: {ex.Message}");
            return "";
        }
    }

    public void SaveScrapText(Scrap s, string text)
    {
        var path = ScrapPath(s);
        File.WriteAllText(path, (text ?? "").Replace("\r\n", "\n").TrimEnd() + "\n", Utf8NoBom);
        s.SizeBytes = new FileInfo(path).Length;
        s.UpdatedAt = Now();
        using (var c = Open()) c.Execute(ScrapUpdate, s);
        Raise(ChangeKind.Scraps, s.Id);
    }

    /// <summary>Saves caption and color.</summary>
    public void SaveScrap(Scrap s)
    {
        s.UpdatedAt = Now();
        using (var c = Open()) c.Execute(ScrapUpdate, s);
        Raise(ChangeKind.Scraps, s.Id);
    }

    /// <summary>New order, first id on top.</summary>
    public void ReorderScraps(IReadOnlyList<string> topFirst)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            for (int i = 0; i < topFirst.Count; i++)
                c.Execute("UPDATE scraps SET sort_order=@order WHERE id=@id", new { order = topFirst.Count - i, id = topFirst[i] }, tx);
            tx.Commit();
        }
        Raise(ChangeKind.Scraps);
    }

    public void DiscardScrap(string id)
    {
        var s = GetScrap(id);
        if (s == null || s.IsDiscarded) return;
        var path = ScrapPath(s);
        string? rel = NewDiscardRel(s.FileName, isFile: true);
        try
        {
            if (File.Exists(path)) Vault.MoveFile(path, Full(rel));
            else rel = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Discard: scrap kept in place ({ex.Message})");
            rel = null;
        }
        s.DiscardRel = rel;
        s.DiscardedAt = Now();
        using (var c = Open()) c.Execute(ScrapUpdate, s);
        Raise(ChangeKind.Scraps, id);
        Raise(ChangeKind.Discards);
    }

    public Scrap? RestoreScrap(string id)
    {
        var s = GetScrap(id);
        if (s == null || !s.IsDiscarded) return s;
        if (s.DiscardRel != null)
        {
            var target = Path.Combine(ScramblesDir, Vault.Native(s.FileRel));
            var dir = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(dir);
            var name = Vault.UniqueFileName(dir, Path.GetFileName(target));
            Vault.MoveFile(Full(s.DiscardRel), Path.Combine(dir, name));
            s.FileRel = Vault.ReplaceLastSegment(s.FileRel, name);
        }
        s.DiscardRel = null;
        s.DiscardedAt = null;
        using (var c = Open())
        {
            s.SortOrder = NextScrapOrder(c);
            c.Execute(ScrapUpdate, s);
        }
        Raise(ChangeKind.Scraps, id);
        Raise(ChangeKind.Discards);
        return s;
    }

    public void DeleteScrapPermanently(string id)
    {
        var s = GetScrap(id);
        if (s == null) return;
        var path = ScrapPath(s);
        using (var c = Open()) c.Execute("DELETE FROM scraps WHERE id=@id", new { id });
        DeletePath(path, isDirectory: false);
        Raise(ChangeKind.Scraps, id);
        Raise(ChangeKind.Discards);
    }

    /// <summary>Takes a scrap off the pile after it was copied somewhere else (file deleted, no discard).</summary>
    public void RemoveUsedScrap(string id)
    {
        var s = GetScrap(id);
        if (s == null) return;
        var path = ScrapPath(s);
        using (var c = Open()) c.Execute("DELETE FROM scraps WHERE id=@id", new { id });
        TryDeleteFile(path);
        Raise(ChangeKind.Scraps, id);
    }

    /// <summary>
    /// Registers files that were put into the Scrambles folder outside the app and forgets scraps whose
    /// file was deleted there. Returns (added, removed).
    /// </summary>
    public RescanResult RescanScraps()
    {
        var dir = ScramblesDir;
        Directory.CreateDirectory(dir);
        var scraps = GetScraps();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int removed = 0, added = 0;
        using (var c = Open())
        {
            foreach (var s in scraps)
            {
                var full = Path.GetFullPath(ScrapPath(s));
                if (File.Exists(full)) { known.Add(full); continue; }
                c.Execute("DELETE FROM scraps WHERE id=@Id", s);
                removed++;
            }
            int order = NextScrapOrder(c);
            var fresh = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Select(Path.GetFullPath)
                .Where(f => !known.Contains(f) && !IsJunkFile(f))
                .Where(f => !Vault.ToRel(dir, f).Split('/').Any(seg => seg.StartsWith('.')))
                .OrderBy(File.GetLastWriteTimeUtc)
                .ToList();
            foreach (var f in fresh)
            {
                try
                {
                    var s = NewScrap(Vault.ToRel(dir, f), f, order++);
                    s.CreatedAt = s.UpdatedAt = new DateTimeOffset(File.GetLastWriteTimeUtc(f)).ToUnixTimeMilliseconds();
                    c.Execute(ScrapInsert, s);
                    added++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"Scrambles: could not register {f}: {ex.Message}");
                }
            }
        }
        if (added > 0 || removed > 0) Raise(ChangeKind.Scraps);
        return new RescanResult(added, removed);
    }

    /// <summary>
    /// Copies a scrap into an entry's or a project's files (into <paramref name="folder"/>, or the default folder).
    /// With <paramref name="move"/> the scrap leaves the pile once the copy exists.
    /// </summary>
    public Asset? ScrapToAsset(Scrap s, AssetOwner owner, string? folder = null, bool move = false)
    {
        var path = ScrapPath(s);
        if (!File.Exists(path)) throw new FileNotFoundException("The scrap's file is missing.", path);
        var asset = ImportFiles(owner, [path], folder).FirstOrDefault();
        if (asset != null && !string.IsNullOrWhiteSpace(s.Caption))
        {
            asset.Caption = s.Caption;
            SaveAsset(asset);
        }
        if (asset != null && move) RemoveUsedScrap(s.Id);
        return asset;
    }

    /// <summary>Copies a file of an entry or project into the Scrambles pile.</summary>
    public Scrap? AssetToScrap(Asset a)
    {
        var path = AssetPath(a);
        if (!File.Exists(path)) return null;
        var s = AddScrapFiles([path]).FirstOrDefault();
        if (s != null && !string.IsNullOrWhiteSpace(a.Caption))
        {
            s.Caption = a.Caption;
            SaveScrap(s);
        }
        return s;
    }
}
