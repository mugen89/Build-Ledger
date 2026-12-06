using System.Text;
using BuildLedger.Core.Models;
using Dapper;

namespace BuildLedger.Core;

/// <summary>
/// Scrambles: global scratch piles for anything not sorted yet. The scraps pile (Vault\_Scrambles) takes images,
/// files and text snippets (kept as .md files); the prompts pile (Vault\_Prompt Snippets) keeps prompt snippets
/// at hand, as text files. Files dropped into those folders in Explorer are picked up by <see cref="RescanScraps"/>.
/// Scraps can be pulled out into entries, project files, boards and storyboards.
/// </summary>
public sealed partial class Ledger
{
    const string ScrapInsert = """
        INSERT INTO scraps (id, pile, file_rel, discard_rel, kind, caption, color, width, height, size_bytes, sort_order, uses, used_at, discarded_at, created_at, updated_at)
        VALUES (@Id, @Pile, @FileRel, @DiscardRel, @Kind, @Caption, @Color, @Width, @Height, @SizeBytes, @SortOrder, @Uses, @UsedAt, @DiscardedAt, @CreatedAt, @UpdatedAt)
        """;

    // Uses are only counted by MarkScrapUsed, so a copy of a scrap held by a view never writes back an old count.
    const string ScrapUpdate = """
        UPDATE scraps SET pile=@Pile, file_rel=@FileRel, discard_rel=@DiscardRel, kind=@Kind, caption=@Caption, color=@Color, width=@Width,
            height=@Height, size_bytes=@SizeBytes, sort_order=@SortOrder, discarded_at=@DiscardedAt, updated_at=@UpdatedAt
        WHERE id=@Id
        """;

    public string ScramblesDir => Full(Vault.Scrambles);
    public string PromptSnippetsDir => Full(Vault.PromptSnippets);

    /// <summary>The folder a pile keeps its files in.</summary>
    public string PileDir(string? pile) => ScrapPiles.Normalize(pile) == ScrapPiles.Prompts ? PromptSnippetsDir : ScramblesDir;

    public string ScrapPath(Scrap s) =>
        s.DiscardRel != null ? Full(s.DiscardRel) : Path.Combine(PileDir(s.Pile), Vault.Native(s.FileRel));

    /// <summary>Active scraps of a pile (null = of every pile), newest on top.</summary>
    public IReadOnlyList<Scrap> GetScraps(string? pile = null)
    {
        using var c = Open();
        return pile == null
            ? c.Query<Scrap>("SELECT * FROM scraps WHERE discarded_at IS NULL ORDER BY sort_order DESC, created_at DESC").ToList()
            : c.Query<Scrap>("SELECT * FROM scraps WHERE discarded_at IS NULL AND pile=@pile ORDER BY sort_order DESC, created_at DESC",
                new { pile = ScrapPiles.Normalize(pile) }).ToList();
    }

    public Scrap? GetScrap(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        using var c = Open();
        return c.QuerySingleOrDefault<Scrap>("SELECT * FROM scraps WHERE id=@id", new { id });
    }

    /// <summary>Active scraps of a pile (null = of every pile).</summary>
    public int CountScraps(string? pile = null)
    {
        using var c = Open();
        return pile == null
            ? (int)c.ExecuteScalar<long>("SELECT COUNT(*) FROM scraps WHERE discarded_at IS NULL")
            : (int)c.ExecuteScalar<long>("SELECT COUNT(*) FROM scraps WHERE discarded_at IS NULL AND pile=@pile", new { pile = ScrapPiles.Normalize(pile) });
    }

    static int NextScrapOrder(Microsoft.Data.Sqlite.SqliteConnection c) =>
        (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM scraps");

    /// <summary>Whether a file can go into a pile: the prompts pile takes text files only (.md, .txt).</summary>
    public static bool PileAccepts(string? pile, string path) =>
        ScrapPiles.Normalize(pile) != ScrapPiles.Prompts || Scraps.IsTextFile(path);

    /// <summary>
    /// Copies files (folders are expanded) into a pile's folder, or into one of its sections. Files a pile does not
    /// take (anything but text, for the prompts) are left out.
    /// </summary>
    public IReadOnlyList<Scrap> AddScrapFiles(IEnumerable<string> sourcePaths, string section = "", string pile = ScrapPiles.Scraps)
    {
        pile = ScrapPiles.Normalize(pile);
        var files = ExpandFiles(sourcePaths).Where(f => PileAccepts(pile, f)).ToList();
        var added = new List<Scrap>();
        if (files.Count == 0) return added;
        section = SectionName(section, pile);
        var dir = SectionDir(section, pile);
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
                    var s = NewScrap(Vault.JoinRel(section, name), dest, order++, pile);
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

    Scrap NewScrap(string fileRel, string fullPath, int order, string pile)
    {
        var now = Now();
        var s = new Scrap
        {
            Pile = ScrapPiles.Normalize(pile),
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

    /// <summary>
    /// Saves a text snippet as a Markdown file named after its first words, or after <paramref name="name"/>
    /// (in a section of the pile, if given).
    /// </summary>
    public Scrap AddScrapText(string text, string section = "", string pile = ScrapPiles.Scraps, string? name = null)
    {
        pile = ScrapPiles.Normalize(pile);
        text = (text ?? "").Replace("\r\n", "\n").Trim();
        section = SectionName(section, pile);
        var dir = SectionDir(section, pile);
        Directory.CreateDirectory(dir);
        var stem = string.IsNullOrWhiteSpace(name) ? TextScrapName(text) : name.Trim();
        var fileName = Vault.UniqueFileName(dir, Vault.SafeName(stem, 60) + ".md");
        var path = Path.Combine(dir, fileName);
        File.WriteAllText(path, text + "\n", Utf8NoBom);
        Scrap s;
        using (var c = Open())
        {
            s = NewScrap(Vault.JoinRel(section, fileName), path, NextScrapOrder(c), pile);
            c.Execute(ScrapInsert, s);
        }
        Raise(ChangeKind.Scraps, s.Id);
        return s;
    }

    /// <summary>The file name (without extension) a text snippet gets from its first words.</summary>
    public static string TextScrapName(string text)
    {
        var firstLine = (text ?? "").Replace("\r\n", "\n").Trim().Split('\n', 2)[0].Trim().TrimStart('#', '-', '*', '>', ' ');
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

    /// <summary>
    /// Counts a use of a snippet (copied, or put into a prompt) and returns the new count. Quiet: no change is
    /// raised, so the piles do not reload under the pointer; views update the item they show.
    /// </summary>
    public int MarkScrapUsed(string id)
    {
        using var c = Open();
        c.Execute("UPDATE scraps SET uses = uses + 1, used_at = @now WHERE id=@id", new { id, now = Now() });
        return (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(uses), 0) FROM scraps WHERE id=@id", new { id });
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
            var target = Path.Combine(PileDir(s.Pile), Vault.Native(s.FileRel));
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
    /// Registers files that were put into a pile's folder outside the app and forgets scraps whose file was deleted
    /// there (<paramref name="pile"/> null = both piles). The prompts pile only picks up text files.
    /// </summary>
    public RescanResult RescanScraps(string? pile = null)
    {
        if (pile != null) return RescanPile(ScrapPiles.Normalize(pile));
        var scraps = RescanPile(ScrapPiles.Scraps);
        var prompts = RescanPile(ScrapPiles.Prompts);
        return new RescanResult(scraps.Added + prompts.Added, scraps.Missing + prompts.Missing);
    }

    RescanResult RescanPile(string pile)
    {
        var dir = PileDir(pile);
        Directory.CreateDirectory(dir);
        var scraps = GetScraps(pile);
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
                .Where(f => !known.Contains(f) && !IsJunkFile(f) && PileAccepts(pile, f))
                .Where(f => !Vault.ToRel(dir, f).Split('/').Any(seg => seg.StartsWith('.')))
                .OrderBy(File.GetLastWriteTimeUtc)
                .ToList();
            foreach (var f in fresh)
            {
                try
                {
                    var s = NewScrap(Vault.ToRel(dir, f), f, order++, pile);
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

    /// <summary>
    /// Moves a text scrap to the other pile (scraps ↔ prompt snippets), into <paramref name="section"/> of that pile
    /// or out of any section; it lands on top. Only text goes to the prompts: returns false for anything else.
    /// </summary>
    public bool MoveScrapToPile(string id, string pile, string section = "")
    {
        pile = ScrapPiles.Normalize(pile);
        var s = GetScrap(id);
        if (s == null || s.IsDiscarded || !PileAccepts(pile, s.FileRel)) return false;
        if (s.Pile == pile)
        {
            MoveScrapToSection(id, section);
            return true;
        }
        section = SectionName(section, pile);
        var targetDir = SectionDir(section, pile);
        Directory.CreateDirectory(targetDir);
        var name = Vault.UniqueFileName(targetDir, s.FileName);
        Vault.MoveFile(ScrapPath(s), Path.Combine(targetDir, name));
        s.Pile = pile;
        s.FileRel = Vault.JoinRel(section, name);
        s.UpdatedAt = Now();
        using (var c = Open())
        {
            s.SortOrder = NextScrapOrder(c);
            c.Execute(ScrapUpdate, s);
        }
        Raise(ChangeKind.Scraps, id);
        return true;
    }

    // ------------------------------------------------------------------ sections

    /// <summary>Where the order of a pile's sections is kept (the meta table).</summary>
    static string SectionOrderKey(string pile) => pile == ScrapPiles.Prompts ? "prompt_sections" : "scramble_sections";

    /// <summary>The section a scrap is in: the first folder of its path ("" = not in a section).</summary>
    public static string ScrapSection(Scrap s)
    {
        int i = s.FileRel.IndexOf('/');
        return i < 0 ? "" : s.FileRel[..i];
    }

    /// <summary>The section's real folder name ("" when the pile has no such section).</summary>
    string SectionName(string? section, string pile)
    {
        if (string.IsNullOrWhiteSpace(section)) return "";
        return GetScrapSections(pile).FirstOrDefault(n => n.Equals(section.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";
    }

    string SectionDir(string section, string pile) => section.Length == 0 ? PileDir(pile) : Path.Combine(PileDir(pile), section);

    /// <summary>
    /// The sections of a pile: its folders, in the order they were put in (folders made in Explorer come last, by name).
    /// </summary>
    public IReadOnlyList<string> GetScrapSections(string pile = ScrapPiles.Scraps)
    {
        pile = ScrapPiles.Normalize(pile);
        var dir = PileDir(pile);
        if (!Directory.Exists(dir)) return [];
        var onDisk = Directory.EnumerateDirectories(dir)
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrEmpty(n) && !n!.StartsWith('.'))
            .Select(n => n!)
            .ToList();
        var result = new List<string>();
        foreach (var name in ReadSectionOrder(pile))
            if (onDisk.FirstOrDefault(d => d.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } real
                && !result.Contains(real, StringComparer.OrdinalIgnoreCase))
                result.Add(real);
        result.AddRange(onDisk.Where(d => !result.Contains(d, StringComparer.OrdinalIgnoreCase)).OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase));
        return result;
    }

    List<string> ReadSectionOrder(string pile)
    {
        using var c = Open();
        return Json.ReadOrNew<List<string>>(c.ExecuteScalar<string?>("SELECT value FROM meta WHERE key=@key", new { key = SectionOrderKey(pile) }));
    }

    void WriteSectionOrder(IEnumerable<string> names, string pile)
    {
        using var c = Open();
        c.Execute("INSERT OR REPLACE INTO meta (key, value) VALUES (@key, @value)", new { key = SectionOrderKey(pile), value = Json.Write(names.ToList()) });
    }

    static string CleanSectionName(string name)
    {
        var safe = Vault.SafeName((name ?? "").Trim(), 60).Trim().TrimStart('.', '_').Trim();
        return safe.Length == 0 ? "Section" : safe;
    }

    /// <summary>Makes a section (a folder of the pile); returns its name (made unique).</summary>
    public string AddScrapSection(string name, string pile = ScrapPiles.Scraps)
    {
        pile = ScrapPiles.Normalize(pile);
        var dir = PileDir(pile);
        Directory.CreateDirectory(dir);
        var unique = Vault.UniqueDirectoryName(dir, CleanSectionName(name));
        Directory.CreateDirectory(Path.Combine(dir, unique));
        var order = GetScrapSections(pile).Where(n => !n.Equals(unique, StringComparison.OrdinalIgnoreCase)).ToList();
        order.Add(unique);
        WriteSectionOrder(order, pile);
        Raise(ChangeKind.Scraps);
        return unique;
    }

    /// <summary>Renames a section: its folder and the paths of the scraps in it (also those in Discards, for a restore).</summary>
    public string RenameScrapSection(string name, string newName, string pile = ScrapPiles.Scraps)
    {
        pile = ScrapPiles.Normalize(pile);
        name = SectionName(name, pile);
        if (name.Length == 0) throw new InvalidOperationException("That section does not exist.");
        var dir = PileDir(pile);
        var from = Path.Combine(dir, name);
        var unique = Vault.UniqueDirectoryName(dir, CleanSectionName(newName), allowSameAs: from);
        if (unique == name) return name;
        var order = GetScrapSections(pile).Select(n => n.Equals(name, StringComparison.OrdinalIgnoreCase) ? unique : n).ToList();
        Vault.MoveDirectory(from, Path.Combine(dir, unique));
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            foreach (var s in c.Query<Scrap>("SELECT * FROM scraps WHERE pile=@pile", new { pile }, tx).Where(s => ScrapSection(s).Equals(name, StringComparison.OrdinalIgnoreCase)))
                c.Execute("UPDATE scraps SET file_rel=@rel WHERE id=@id", new { rel = unique + s.FileRel[name.Length..], id = s.Id }, tx);
            tx.Commit();
        }
        WriteSectionOrder(order, pile);
        Raise(ChangeKind.Scraps);
        return unique;
    }

    /// <summary>
    /// Removes a section: what is in it stays in the pile, out of any section (files that were only put into the
    /// folder in Explorer move too). Returns how many scraps were in it.
    /// </summary>
    public int DeleteScrapSection(string name, string pile = ScrapPiles.Scraps)
    {
        pile = ScrapPiles.Normalize(pile);
        name = SectionName(name, pile);
        if (name.Length == 0) return 0;
        var dir = PileDir(pile);
        var sectionDir = Path.Combine(dir, name);
        int moved = 0;
        using (var c = Open())
        {
            foreach (var s in c.Query<Scrap>("SELECT * FROM scraps WHERE pile=@pile", new { pile }).Where(s => ScrapSection(s).Equals(name, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                if (s.IsDiscarded)
                {
                    // Restored later, it comes back out of any section.
                    s.FileRel = Vault.LastSegment(s.FileRel);
                    c.Execute(ScrapUpdate, s);
                    continue;
                }
                var from = ScrapPath(s);
                var fileName = Vault.UniqueFileName(dir, s.FileName);
                try
                {
                    Vault.MoveFile(from, Path.Combine(dir, fileName));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"Scrambles: could not move {s.FileRel} out of its section: {ex.Message}");
                    continue;
                }
                s.FileRel = fileName;
                s.UpdatedAt = Now();
                c.Execute(ScrapUpdate, s);
                moved++;
            }
        }
        if (Directory.Exists(sectionDir))
        {
            foreach (var f in Directory.EnumerateFiles(sectionDir, "*", SearchOption.AllDirectories).ToList())
            {
                try { Vault.MoveFile(f, Path.Combine(dir, Vault.UniqueFileName(dir, Path.GetFileName(f)))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Scrambles: could not move {f}: {ex.Message}"); }
            }
            try
            {
                if (!Directory.EnumerateFiles(sectionDir, "*", SearchOption.AllDirectories).Any()) Directory.Delete(sectionDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Scrambles: could not remove the folder {name}: {ex.Message}"); }
        }
        WriteSectionOrder(GetScrapSections(pile).Where(n => !n.Equals(name, StringComparison.OrdinalIgnoreCase)), pile);
        Raise(ChangeKind.Scraps);
        return moved;
    }

    /// <summary>Moves a section up (negative) or down (positive) in the pile's list.</summary>
    public void MoveScrapSection(string name, int delta, string pile = ScrapPiles.Scraps)
    {
        pile = ScrapPiles.Normalize(pile);
        var order = GetScrapSections(pile).ToList();
        int i = order.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return;
        int j = Math.Clamp(i + delta, 0, order.Count - 1);
        if (i == j) return;
        var item = order[i];
        order.RemoveAt(i);
        order.Insert(j, item);
        WriteSectionOrder(order, pile);
        Raise(ChangeKind.Scraps);
    }

    /// <summary>Puts a scrap into a section of its pile ("" = out of any section): its file moves into that folder.</summary>
    public void MoveScrapToSection(string id, string section)
    {
        var s = GetScrap(id);
        if (s == null || s.IsDiscarded) return;
        section = SectionName(section, s.Pile);
        if (ScrapSection(s).Equals(section, StringComparison.OrdinalIgnoreCase)) return;
        var targetDir = SectionDir(section, s.Pile);
        Directory.CreateDirectory(targetDir);
        var name = Vault.UniqueFileName(targetDir, s.FileName);
        Vault.MoveFile(ScrapPath(s), Path.Combine(targetDir, name));
        s.FileRel = Vault.JoinRel(section, name);
        s.UpdatedAt = Now();
        using (var c = Open()) c.Execute(ScrapUpdate, s);
        Raise(ChangeKind.Scraps, id);
    }

    /// <summary>Renames a scrap's file (the extension stays); returns the new file name.</summary>
    public string RenameScrap(Scrap s, string newName)
    {
        if (s.IsDiscarded) throw new InvalidOperationException("Restore it before renaming it.");
        var path = ScrapPath(s);
        var dir = Path.GetDirectoryName(path)!;
        var ext = Path.GetExtension(path);
        var stem = newName.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? newName[..^ext.Length] : newName;
        var fileName = Vault.UniqueFileName(dir, Vault.SafeName(stem, 120) + ext, allowSameAs: path);
        if (string.Equals(fileName, Path.GetFileName(path), StringComparison.Ordinal)) return fileName;
        Vault.MoveFile(path, Path.Combine(dir, fileName));
        s.FileRel = Vault.ReplaceLastSegment(s.FileRel, fileName);
        s.UpdatedAt = Now();
        using (var c = Open()) c.Execute(ScrapUpdate, s);
        Raise(ChangeKind.Scraps, s.Id);
        return fileName;
    }

    /// <summary>Copies a file of an entry or project into the Scrambles pile.</summary>
    public Scrap? AssetToScrap(Asset a, string section = "")
    {
        var path = AssetPath(a);
        if (!File.Exists(path)) return null;
        var s = AddScrapFiles([path], section).FirstOrDefault();
        if (s != null && !string.IsNullOrWhiteSpace(a.Caption))
        {
            s.Caption = a.Caption;
            SaveScrap(s);
        }
        return s;
    }
}
