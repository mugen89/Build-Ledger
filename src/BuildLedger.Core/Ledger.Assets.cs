using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core;

public sealed partial class Ledger
{
    internal const string AssetInsert = """
        INSERT INTO assets (id, entry_id, project_id, file_rel, discard_rel, original_name, kind, collection, caption, notes,
            width, height, size_bytes, parent_asset_id, sort_order, discarded_at, created_at, updated_at)
        VALUES (@Id, @EntryId, @ProjectId, @FileRel, @DiscardRel, @OriginalName, @Kind, @Collection, @Caption, @Notes,
            @Width, @Height, @SizeBytes, @ParentAssetId, @SortOrder, @DiscardedAt, @CreatedAt, @UpdatedAt)
        """;

    const string AssetUpdate = """
        UPDATE assets SET entry_id=@EntryId, project_id=@ProjectId, file_rel=@FileRel, discard_rel=@DiscardRel,
            original_name=@OriginalName, kind=@Kind, collection=@Collection, caption=@Caption, notes=@Notes,
            width=@Width, height=@Height, size_bytes=@SizeBytes, parent_asset_id=@ParentAssetId, sort_order=@SortOrder,
            discarded_at=@DiscardedAt, updated_at=@UpdatedAt
        WHERE id=@Id
        """;

    // ------------------------------------------------------------------ queries

    public Asset? GetAsset(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        using var c = Open();
        return c.QuerySingleOrDefault<Asset>("SELECT * FROM assets WHERE id=@id", new { id });
    }

    public IReadOnlyList<Asset> GetAssets(AssetOwner owner, bool includeDiscarded = false)
    {
        using var c = Open();
        var inc = includeDiscarded ? 1 : 0;
        if (owner.Entry != null)
            return c.Query<Asset>("""
                SELECT * FROM assets WHERE entry_id=@id AND (@inc=1 OR discarded_at IS NULL)
                ORDER BY sort_order, created_at
                """, new { id = owner.Entry.Id, inc }).ToList();
        if (owner.Project != null)
            return c.Query<Asset>("""
                SELECT * FROM assets WHERE project_id=@id AND entry_id IS NULL AND (@inc=1 OR discarded_at IS NULL)
                ORDER BY sort_order, created_at
                """, new { id = owner.Project.Id, inc }).ToList();
        return [];
    }

    public AssetOwner OwnerOf(Asset a) =>
        a.EntryId != null ? new AssetOwner(GetEntry(a.EntryId), null) : new AssetOwner(null, GetProject(a.ProjectId));

    public IReadOnlyDictionary<string, int> CountAssets(IEnumerable<string> entryIds)
    {
        var ids = entryIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<string, int>();
        using var c = Open();
        return c.Query<(string Id, long N)>("""
                SELECT entry_id, COUNT(*) FROM assets WHERE discarded_at IS NULL AND entry_id IN @ids GROUP BY entry_id
                """, new { ids })
            .ToDictionary(r => r.Id, r => (int)r.N);
    }

    /// <summary>Full paths of cover images for the given entries (entries without a cover are skipped).</summary>
    public IReadOnlyDictionary<string, string> GetCoverPaths(IEnumerable<Entry> entries)
    {
        var withCover = entries.Where(e => e.CoverAssetId != null).ToList();
        var result = new Dictionary<string, string>();
        if (withCover.Count == 0) return result;
        using var c = Open();
        var assets = c.Query<Asset>("SELECT * FROM assets WHERE id IN @ids AND discarded_at IS NULL",
            new { ids = withCover.Select(e => e.CoverAssetId!).Distinct().ToList() }).ToDictionary(a => a.Id);
        foreach (var e in withCover)
            if (assets.TryGetValue(e.CoverAssetId!, out var a))
                result[e.Id] = Path.Combine(EntryDir(e), Vault.Native(a.FileRel));
        return result;
    }

    public string? GetProjectCoverPath(Project p)
    {
        if (p.CoverAssetId == null) return null;
        var a = GetAsset(p.CoverAssetId);
        return a == null || a.IsDiscarded ? null : AssetPath(a);
    }

    /// <summary>
    /// Every active file of a project — the files of its entries and the project files — with full paths,
    /// newest first. Used by the board tray.
    /// </summary>
    public IReadOnlyList<(Asset Asset, string Path)> GetProjectFiles(string projectId)
    {
        List<Asset> assets;
        using (var c = Open())
            assets = c.Query<Asset>($"""
                SELECT a.* FROM assets a LEFT JOIN entries e ON e.id = a.entry_id
                WHERE a.discarded_at IS NULL
                  AND ((a.entry_id IS NULL AND a.project_id=@projectId) OR (e.project_id=@projectId AND {ActiveEntries}))
                ORDER BY a.created_at DESC
                """, new { projectId }).ToList();
        var entries = GetEntries(assets.Where(a => a.EntryId != null).Select(a => a.EntryId!)).ToDictionary(e => e.Id);
        var project = GetProject(projectId);
        var projectDir = project != null ? ProjectDir(project) : null;
        var result = new List<(Asset, string)>();
        foreach (var a in assets)
        {
            if (a.EntryId != null)
            {
                if (entries.TryGetValue(a.EntryId, out var e)) result.Add((a, Path.Combine(EntryDir(e), Vault.Native(a.FileRel))));
            }
            else if (projectDir != null) result.Add((a, Path.Combine(projectDir, Vault.Native(a.FileRel))));
        }
        return result;
    }

    /// <summary>Most recently imported images (with their full paths) across all active entries.</summary>
    public IReadOnlyList<(Asset Asset, string Path)> GetRecentImages(int count, string? projectId = null)
    {
        using var c = Open();
        var assets = c.Query<Asset>($"""
            SELECT a.* FROM assets a JOIN entries e ON e.id = a.entry_id
            WHERE a.discarded_at IS NULL AND a.kind='image' AND {ActiveEntries}
              AND (@projectId IS NULL OR e.project_id=@projectId)
            ORDER BY a.created_at DESC LIMIT @count
            """, new { count, projectId }).ToList();
        var entries = GetEntries(assets.Select(a => a.EntryId!)).ToDictionary(e => e.Id);
        return assets
            .Where(a => entries.ContainsKey(a.EntryId!))
            .Select(a => (a, Path.Combine(EntryDir(entries[a.EntryId!]), Vault.Native(a.FileRel))))
            .ToList();
    }

    static int NextAssetSortOrder(SqliteConnection c, AssetOwner owner) =>
        owner.Entry != null
            ? (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM assets WHERE entry_id=@id", new { id = owner.Entry.Id })
            : (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM assets WHERE project_id=@id AND entry_id IS NULL", new { id = owner.Project!.Id });

    // ------------------------------------------------------------------ import

    /// <summary>
    /// Copies files (folders are expanded) into the owner's folder, inside a collection sub folder,
    /// renaming them with the import name pattern from settings.
    /// </summary>
    public IReadOnlyList<Asset> ImportFiles(AssetOwner owner, IEnumerable<string> sourcePaths, string? collection = null,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        var files = ExpandFiles(sourcePaths).ToList();
        var result = new List<Asset>();
        if (files.Count == 0) return result;

        var ownerDir = OwnerDir(owner);
        Directory.CreateDirectory(ownerDir);
        var project = owner.Project ?? (owner.Entry?.ProjectId != null ? GetProject(owner.Entry.ProjectId) : null);
        int existing = GetAssets(owner).Count;

        for (int i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                result.Add(RegisterFile(owner, ownerDir, files[i], collection, copy: true, counter: existing + i + 1, project));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Import failed for {files[i]}: {ex.Message}");
            }
            progress?.Report((i + 1, files.Count));
        }

        AfterAssetsChanged(owner, result.FirstOrDefault(a => a.IsImage));
        return result;
    }

    void AfterAssetsChanged(AssetOwner owner, Asset? coverCandidate)
    {
        if (owner.Entry != null)
        {
            var e = GetEntry(owner.Entry.Id);
            if (e != null)
            {
                if (coverCandidate != null && (e.CoverAssetId == null || GetAsset(e.CoverAssetId) is null or { IsDiscarded: true }))
                {
                    SetEntryCover(e.Id, coverCandidate.Id);
                    e.CoverAssetId = coverCandidate.Id;
                    owner.Entry.CoverAssetId = coverCandidate.Id;
                }
                WriteMirror(e);
            }
            Raise(ChangeKind.Assets, owner.Entry.Id, owner.Entry.ProjectId);
        }
        else if (owner.Project != null)
        {
            Raise(ChangeKind.Assets, owner.Project.Id, owner.Project.Id);
        }
    }

    static IEnumerable<string> ExpandFiles(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                    if (!IsJunkFile(f)) yield return f;
            }
            else if (File.Exists(p) && !IsJunkFile(p))
            {
                yield return p;
            }
        }
    }

    static bool IsJunkFile(string path)
    {
        var n = Path.GetFileName(path);
        return n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
            || n.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)
            || n.Equals(".DS_Store", StringComparison.Ordinal)
            || n.StartsWith("~$", StringComparison.Ordinal);
    }

    /// <summary>Places a file into the owner folder and inserts its asset row.</summary>
    Asset RegisterFile(AssetOwner owner, string ownerDir, string sourcePath, string? collection, bool copy, int counter,
        Project? project, string? fileNameOverride = null, string? parentAssetId = null, string? relDirOverride = null)
    {
        var assetKind = AssetKinds.FromPath(fileNameOverride ?? sourcePath);
        var coll = string.IsNullOrWhiteSpace(collection) ? AssetKinds.DefaultCollection(owner.Entry?.Kind, assetKind) : collection.Trim();
        var baseRel = owner.Entry == null ? Vault.ProjectFiles : "";
        // Collections are folder paths and may be nested ("Scenes/Tavern fight").
        var relDir = relDirOverride ?? Vault.JoinRel(baseRel, Vault.SafeFolderPath(coll));
        var targetDir = Path.Combine(ownerDir, Vault.Native(relDir));
        Directory.CreateDirectory(targetDir);

        var ext = Path.GetExtension(fileNameOverride ?? sourcePath).ToLowerInvariant();
        string fileName;
        if (fileNameOverride != null)
        {
            fileName = Vault.SafeName(Path.GetFileNameWithoutExtension(fileNameOverride), 120) + ext;
        }
        else
        {
            var ctx = new TokenContext
            {
                User = Settings.UserName,
                Project = project?.Name ?? "",
                Entry = owner.Entry?.Title ?? project?.Name ?? "",
                Kind = owner.Entry != null ? EntryKinds.Get(owner.Entry.Kind).Singular : "Project",
                Original = Path.GetFileNameWithoutExtension(sourcePath),
                Collection = coll,
                Counter = counter,
                DateFormat = "yyyy-MM-dd",
                TimeFormat = "HH-mm-ss",
            };
            var stem = TokenFormatter.Format(Settings.ImportNamePattern, ctx);
            fileName = Vault.SafeName(string.IsNullOrWhiteSpace(stem) ? ctx.Original : stem, 120) + ext;
        }
        fileName = Vault.UniqueFileName(targetDir, fileName);
        var dest = Path.Combine(targetDir, fileName);
        if (copy) File.Copy(sourcePath, dest);
        else Vault.MoveFile(sourcePath, dest);

        var now = Now();
        var a = new Asset
        {
            EntryId = owner.Entry?.Id,
            ProjectId = owner.Entry == null ? owner.Project?.Id : null,
            FileRel = Vault.JoinRel(relDir, fileName),
            OriginalName = Path.GetFileName(fileNameOverride ?? sourcePath),
            Kind = assetKind,
            SizeBytes = new FileInfo(dest).Length,
            ParentAssetId = parentAssetId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        a.Collection = a.Folder.Length > 0 ? a.Folder : "Unsorted";
        if (assetKind == AssetKinds.Image) ProbeDimensions(a, dest);

        using var c = Open();
        a.SortOrder = NextAssetSortOrder(c, owner);
        c.Execute(AssetInsert, a);
        return a;
    }

    void ProbeDimensions(Asset a, string path)
    {
        try
        {
            if (ImageProbe?.Probe(path) is { } dims)
            {
                a.Width = dims.Width;
                a.Height = dims.Height;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Image probe failed for {path}: {ex.Message}");
        }
    }

    /// <summary>Adds an edited copy of an image right after the original ("Save as copy").</summary>
    public Asset AddDerivedFile(Asset original, string tempFilePath, string desiredFileName)
    {
        var owner = OwnerOf(original);
        var ownerDir = OwnerDir(owner);
        var project = owner.Project ?? (owner.Entry?.ProjectId != null ? GetProject(owner.Entry.ProjectId) : null);
        var relDir = Path.GetDirectoryName(Vault.Native(original.FileRel))?.Replace('\\', '/') ?? "";
        var a = RegisterFile(owner, ownerDir, tempFilePath, original.Collection, copy: false, counter: 0, project,
            fileNameOverride: desiredFileName, parentAssetId: original.Id, relDirOverride: relDir);
        a.Caption = original.Caption;

        using (var c = Open())
        {
            c.Execute("""
                UPDATE assets SET sort_order = sort_order + 1
                WHERE ((@EntryId IS NOT NULL AND entry_id=@EntryId) OR (@EntryId IS NULL AND project_id=@ProjectId AND entry_id IS NULL))
                  AND sort_order > @SortOrder AND id <> @NewId
                """, new { original.EntryId, original.ProjectId, original.SortOrder, NewId = a.Id });
        }
        a.SortOrder = original.SortOrder + 1;
        UpdateAssetRow(a);
        foreach (var tag in GetTagsFor(original.Id)) LinkTag(a.Id, ItemTypes.Asset, tag.Id);
        AfterAssetsChanged(owner, null);
        return a;
    }

    /// <summary>
    /// Replaces an image with an edited version. The original goes to Discards (restorable) and the
    /// new file takes its name, place, caption and tags.
    /// </summary>
    public Asset ReplaceWithEdited(Asset original, string tempFilePath)
    {
        var owner = OwnerOf(original);
        var ownerDir = OwnerDir(owner);
        var project = owner.Project ?? (owner.Entry?.ProjectId != null ? GetProject(owner.Entry.ProjectId) : null);
        bool wasEntryCover = owner.Entry?.CoverAssetId == original.Id;
        bool wasProjectCover = project?.CoverAssetId == original.Id;
        var tags = GetTagsFor(original.Id);
        var relDir = Path.GetDirectoryName(Vault.Native(original.FileRel))?.Replace('\\', '/') ?? "";
        var desired = Path.GetFileNameWithoutExtension(original.FileName) + Path.GetExtension(tempFilePath);

        DiscardAsset(original.Id, raise: false);

        var a = RegisterFile(owner, ownerDir, tempFilePath, original.Collection, copy: false, counter: 0, project,
            fileNameOverride: desired, parentAssetId: original.Id, relDirOverride: relDir);
        a.Caption = original.Caption;
        a.Notes = original.Notes;
        a.SortOrder = original.SortOrder;
        UpdateAssetRow(a);
        foreach (var tag in tags) LinkTag(a.Id, ItemTypes.Asset, tag.Id);
        if (wasEntryCover && owner.Entry != null) SetEntryCover(owner.Entry.Id, a.Id);
        if (wasProjectCover && project != null) SetProjectCover(project.Id, a.Id);
        AfterAssetsChanged(owner, null);
        Raise(ChangeKind.Discards);
        return a;
    }

    // ------------------------------------------------------------------ updates

    void UpdateAssetRow(Asset a)
    {
        a.UpdatedAt = Now();
        using var c = Open();
        c.Execute(AssetUpdate, a);
    }

    /// <summary>Saves caption / notes / metadata of an asset.</summary>
    public void SaveAsset(Asset a)
    {
        UpdateAssetRow(a);
        Raise(ChangeKind.Assets, a.EntryId ?? a.ProjectId);
    }

    public void SetProjectCover(string projectId, string? assetId)
    {
        using (var c = Open())
            c.Execute("UPDATE projects SET cover_asset_id=@assetId WHERE id=@projectId", new { projectId, assetId });
        InvalidateProjects();
        Raise(ChangeKind.Projects, projectId, projectId);
    }

    public void ReorderAssets(IReadOnlyList<string> orderedIds)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            for (int i = 0; i < orderedIds.Count; i++)
                c.Execute("UPDATE assets SET sort_order=@i WHERE id=@id", new { i, id = orderedIds[i] }, tx);
            tx.Commit();
        }
        Raise(ChangeKind.Assets);
    }

    /// <summary>Renames the file on disk (extension kept). Returns the new file name.</summary>
    public string RenameAssetFile(Asset a, string newName)
    {
        if (a.IsDiscarded) throw new InvalidOperationException("Restore the file before renaming it.");
        var path = AssetPath(a);
        var dir = Path.GetDirectoryName(path)!;
        var ext = Path.GetExtension(path);
        var stem = newName.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? newName[..^ext.Length] : newName;
        var fileName = Vault.UniqueFileName(dir, Vault.SafeName(stem, 120) + ext, allowSameAs: path);
        if (string.Equals(fileName, Path.GetFileName(path), StringComparison.Ordinal)) return fileName;
        Vault.MoveFile(path, Path.Combine(dir, fileName));
        var oldRel = a.FileRel;
        a.FileRel = Vault.ReplaceLastSegment(a.FileRel, fileName);
        UpdateAssetRow(a);
        RewriteFileReferences(a, oldRel);
        TouchOwnerMirror(a);
        Raise(ChangeKind.Assets, a.EntryId ?? a.ProjectId);
        return fileName;
    }

    /// <summary>After a rename, the owner entry's notes keep showing the picture: its embeds and links follow the new name.</summary>
    void RewriteFileReferences(Asset a, string oldRel)
    {
        if (a.EntryId == null || GetEntry(a.EntryId) is not { IsDiscarded: false } e) return;
        var body = WikiLinks.RenameFile(e.Body, oldRel, a.FileRel, out int replaced);
        if (replaced == 0) return;
        e.Body = body;
        try { SaveEntry(e); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Rename: could not update the notes of {e.Title}: {ex.Message}");
        }
    }

    /// <summary>Renames a file using a token pattern such as "{entry}_{date}_{n:00}".</summary>
    public string RenameAssetWithPattern(Asset a, string pattern, int counter = 1)
    {
        var ctx = BuildTokenContext(a.Id, ItemTypes.Asset, counter);
        var ctx2 = new TokenContext
        {
            Now = ctx.Now, User = ctx.User, Project = ctx.Project, Entry = ctx.Entry, Kind = ctx.Kind, File = ctx.File,
            Original = Path.GetFileNameWithoutExtension(a.OriginalName), Collection = ctx.Collection, Counter = counter,
            DateFormat = "yyyy-MM-dd", TimeFormat = "HH-mm-ss",
        };
        var name = TokenFormatter.Format(pattern, ctx2);
        return RenameAssetFile(a, string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(a.FileName) : name);
    }

    public void MoveAssetToCollection(Asset a, string collection)
    {
        if (string.IsNullOrWhiteSpace(collection)) return;
        MoveAssetToFolder(a, collection);
    }

    /// <summary>Moves a file into a folder of its owner ("" = the top level; nested paths are fine).</summary>
    public void MoveAssetToFolder(Asset a, string? folder)
    {
        if (a.IsDiscarded) return;
        var target = Vault.SafeFolderPath(folder);
        if (string.Equals(a.Folder, target, StringComparison.Ordinal)) return;
        var ownerDir = AssetOwnerDir(a);
        var path = AssetPath(a, ownerDir);
        var baseRel = a.EntryId == null ? Vault.ProjectFiles : "";
        var targetDir = Path.Combine(ownerDir, Vault.Native(Vault.JoinRel(baseRel, target)));
        Directory.CreateDirectory(targetDir);
        var fileName = Vault.UniqueFileName(targetDir, Path.GetFileName(path), allowSameAs: path);
        Vault.MoveFile(path, Path.Combine(targetDir, fileName));
        // Folders stay even when they become empty: they are the user's structure.
        a.FileRel = Vault.JoinRel(baseRel, target, fileName);
        a.Collection = target.Length > 0 ? target : "Unsorted";
        UpdateAssetRow(a);
        TouchOwnerMirror(a);
        Raise(ChangeKind.Assets, a.EntryId ?? a.ProjectId);
    }

    public void MoveAssetToEntry(Asset a, Entry target)
    {
        if (a.IsDiscarded) throw new InvalidOperationException("Restore the file before moving it.");
        if (a.EntryId == target.Id) return;
        var oldOwner = OwnerOf(a);
        var path = AssetPath(a);
        var targetOwner = AssetOwner.Of(target);
        // The file keeps its folder ("Scenes/Tavern") inside the new entry.
        var folder = a.Folder.Length > 0 ? a.Folder : "Files";
        var targetDir = Path.Combine(EntryDir(target), Vault.Native(folder));
        Directory.CreateDirectory(targetDir);
        var fileName = Vault.UniqueFileName(targetDir, Path.GetFileName(path));
        Vault.MoveFile(path, Path.Combine(targetDir, fileName));

        a.EntryId = target.Id;
        a.ProjectId = null;
        a.FileRel = Vault.JoinRel(folder, fileName);
        a.Collection = folder;
        using (var c = Open()) a.SortOrder = NextAssetSortOrder(c, targetOwner);
        UpdateAssetRow(a);

        if (oldOwner.Entry != null && oldOwner.Entry.CoverAssetId == a.Id)
        {
            SetEntryCover(oldOwner.Entry.Id, FirstImage(AssetOwner.Of(oldOwner.Entry))?.Id);
            WriteMirror(GetEntry(oldOwner.Entry.Id));
        }
        if (oldOwner.Project != null && oldOwner.Project.CoverAssetId == a.Id)
            SetProjectCover(oldOwner.Project.Id, null);
        AfterAssetsChanged(targetOwner, a.IsImage ? a : null);
        if (oldOwner.Entry != null) Raise(ChangeKind.Assets, oldOwner.Entry.Id, oldOwner.Entry.ProjectId);
    }

    Asset? FirstImage(AssetOwner owner) => GetAssets(owner).FirstOrDefault(x => x.IsImage);

    /// <summary>
    /// Registers files that were added to the owner folder outside the app (e.g. saved by an AI tool)
    /// and counts tracked files that are missing on disk.
    /// </summary>
    public RescanResult RescanFolder(AssetOwner owner)
    {
        var ownerDir = OwnerDir(owner);
        var scanRoot = owner.Entry != null ? ownerDir : Path.Combine(ownerDir, Vault.ProjectFiles);
        var assets = GetAssets(owner);
        int missing = assets.Count(a => !File.Exists(AssetPath(a, ownerDir)));
        if (!Directory.Exists(scanRoot)) return new RescanResult(0, missing);

        var known = new HashSet<string>(assets.Select(a => Path.GetFullPath(AssetPath(a, ownerDir))), StringComparer.OrdinalIgnoreCase);
        var added = new List<Asset>();
        using var c = Open();
        int order = NextAssetSortOrder(c, owner);

        foreach (var file in Directory.EnumerateFiles(scanRoot, "*", SearchOption.AllDirectories))
        {
            var full = Path.GetFullPath(file);
            if (known.Contains(full) || IsJunkFile(full)) continue;
            var relToScan = Path.GetRelativePath(scanRoot, full);
            var segments = relToScan.Split(Path.DirectorySeparatorChar);
            if (segments.Any(s => s.StartsWith('.'))) continue;
            // Markdown files at the root of an entry folder are mirrors, not assets.
            if (owner.Entry != null && segments.Length == 1 && full.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;

            var fi = new FileInfo(full);
            var now = Now();
            var a = new Asset
            {
                EntryId = owner.Entry?.Id,
                ProjectId = owner.Entry == null ? owner.Project?.Id : null,
                FileRel = Vault.ToRel(ownerDir, full),
                OriginalName = fi.Name,
                Kind = AssetKinds.FromPath(full),
                Collection = segments.Length > 1 ? string.Join('/', segments[..^1]) : "Unsorted",
                SizeBytes = fi.Length,
                SortOrder = order++,
                CreatedAt = now,
                UpdatedAt = now,
            };
            if (a.IsImage) ProbeDimensions(a, full);
            c.Execute(AssetInsert, a);
            added.Add(a);
        }

        if (added.Count > 0) AfterAssetsChanged(owner, added.FirstOrDefault(a => a.IsImage));
        return new RescanResult(added.Count, missing);
    }

    void TouchOwnerMirror(Asset a)
    {
        if (a.EntryId != null) WriteMirror(GetEntry(a.EntryId));
    }
}
