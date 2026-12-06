using BuildLedger.Core.Data;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core;

public enum ChangeKind { Projects, Entries, Entry, Assets, Tags, Stamps, Links, Discards, Board, Templates, Scraps, Story, Panels, Sections, All }

public sealed record LedgerChange(ChangeKind Kind, string? Id = null, string? ProjectId = null);

/// <summary>Reads image dimensions (implemented by the UI layer).</summary>
public interface IImageProbe
{
    (int Width, int Height)? Probe(string path);
}

/// <summary>
/// Domain facade over both databases: the SQLite file (structured data) and the Vault folder tree
/// (files + Markdown mirror). Every operation keeps the two in sync.
/// </summary>
public sealed partial class Ledger
{
    readonly Func<AppSettings> _settings;
    readonly object _projectCacheLock = new();
    Dictionary<string, Project>? _projectCache;

    public Ledger(AppPaths paths, Func<AppSettings>? settings = null, IImageProbe? probe = null)
    {
        Paths = paths;
        Db = new Database(paths.DbPath);
        _settings = settings ?? (() => new AppSettings());
        ImageProbe = probe;
    }

    public AppPaths Paths { get; }
    public Database Db { get; }

    /// <summary>What happened to the database schema when this ledger was opened (created, upgraded or nothing).</summary>
    public MigrationResult? LastMigration { get; private set; }
    public IImageProbe? ImageProbe { get; set; }
    public string VaultRoot => Paths.VaultDir;
    public AppSettings Settings => _settings();

    /// <summary>
    /// Deletes a path permanently (path, isDirectory). The UI sets this to send items to the
    /// Windows Recycle Bin; the default deletes immediately.
    /// </summary>
    public Action<string, bool>? DeletePathHandler { get; set; }

    public event EventHandler<LedgerChange>? Changed;

    internal void Raise(ChangeKind kind, string? id = null, string? projectId = null) =>
        Changed?.Invoke(this, new LedgerChange(kind, id, projectId));

    public void Initialize()
    {
        Paths.EnsureCreated();
        LastMigration = Db.Initialize(Paths.BackupsDir);
        Directory.CreateDirectory(Full(Vault.Inbox));
        Directory.CreateDirectory(Full(Vault.PromptLibrary));
        Directory.CreateDirectory(Full(Vault.Discards));
        Directory.CreateDirectory(Full(Vault.Scrambles));
        Directory.CreateDirectory(Full(Vault.PromptSnippets));
        SeedDefaults();
        PublishSections();
    }

    internal SqliteConnection Open() => Db.Open();

    internal static long Now() => Clock.NowMs();

    // ------------------------------------------------------------------ paths

    public string Full(string vaultRel) => Path.Combine(VaultRoot, Vault.Native(vaultRel));

    public string ProjectDir(Project p) => Full(p.DiscardRel ?? p.FolderRel);

    public string OwnerRootFor(Entry e, Project? p = null)
    {
        if (e.ProjectId != null)
        {
            p ??= GetProject(e.ProjectId);
            if (p != null) return ProjectDir(p);
        }
        return Full(e.Kind == EntryKinds.Prompt ? Vault.PromptLibrary : Vault.Inbox);
    }

    public string EntryDir(Entry e, Project? p = null) =>
        e.DiscardRel != null ? Full(e.DiscardRel) : Path.Combine(OwnerRootFor(e, p), Vault.Native(e.FolderRel));

    public string EntryMarkdownPath(Entry e, Project? p = null) =>
        Path.Combine(EntryDir(e, p), Vault.SafeName(e.Title) + ".md");

    public string OwnerDir(AssetOwner owner) =>
        owner.Entry != null ? EntryDir(owner.Entry) : owner.Project != null ? ProjectDir(owner.Project) : Full(Vault.Inbox);

    /// <summary>Folder that asset FileRel paths are relative to.</summary>
    public string AssetOwnerDir(Asset a)
    {
        if (a.EntryId != null && GetEntry(a.EntryId) is { } e) return EntryDir(e);
        if (a.ProjectId != null && GetProject(a.ProjectId) is { } p) return ProjectDir(p);
        return Full(Vault.Inbox);
    }

    public string AssetPath(Asset a, string? ownerDir = null)
    {
        if (a.DiscardRel != null) return Full(a.DiscardRel);
        ownerDir ??= AssetOwnerDir(a);
        return Path.Combine(ownerDir, Vault.Native(a.FileRel));
    }

    internal void DeletePath(string path, bool isDirectory)
    {
        try
        {
            if (isDirectory ? !Directory.Exists(path) : !File.Exists(path)) return;
            if (DeletePathHandler != null) { DeletePathHandler(path, isDirectory); return; }
            if (isDirectory) Directory.Delete(path, recursive: true);
            else File.Delete(path);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not delete {path}: {ex.Message}");
        }
    }

    /// <summary>Unique vault-relative destination inside _Discards for a discarded item.</summary>
    internal string NewDiscardRel(string label, bool isFile)
    {
        var discards = Full(Vault.Discards);
        Directory.CreateDirectory(discards);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var name = $"{stamp} {label}";
        name = isFile ? Vault.UniqueFileName(discards, name) : Vault.UniqueDirectoryName(discards, name);
        return Vault.JoinRel(Vault.Discards, name);
    }

    // --------------------------------------------------------------- projects

    void InvalidateProjects()
    {
        lock (_projectCacheLock) _projectCache = null;
    }

    Dictionary<string, Project> ProjectCache()
    {
        lock (_projectCacheLock)
        {
            if (_projectCache != null) return _projectCache;
            using var c = Open();
            _projectCache = c.Query<Project>("SELECT * FROM projects").ToDictionary(p => p.Id);
            return _projectCache;
        }
    }

    public Project? GetProject(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return ProjectCache().TryGetValue(id, out var p) ? p.Clone() : null;
    }

    public IReadOnlyList<Project> GetProjects(bool includeDiscarded = false) =>
        ProjectCache().Values
            .Where(p => includeDiscarded || !p.IsDiscarded)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.CreatedAt)
            .Select(p => p.Clone())
            .ToList();

    public Project CreateProject(string name, string? color = null, string? description = null, string? icon = null)
    {
        name = string.IsNullOrWhiteSpace(name) ? "New Project" : name.Trim();
        var folder = Vault.UniqueDirectoryName(VaultRoot, Vault.SafeName(name));
        Directory.CreateDirectory(Path.Combine(VaultRoot, folder));
        var now = Now();
        var p = new Project
        {
            Name = name,
            Description = description ?? "",
            Color = string.IsNullOrWhiteSpace(color) ? Palette.ForName(name) : color!,
            Icon = icon ?? "",
            FolderRel = folder,
            CreatedAt = now,
            UpdatedAt = now,
        };
        using (var c = Open())
        {
            p.SortOrder = (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM projects");
            c.Execute("""
                INSERT INTO projects (id, name, description, color, icon, cover_asset_id, folder_rel, discard_rel, sort_order, is_pinned, discarded_at, created_at, updated_at)
                VALUES (@Id, @Name, @Description, @Color, @Icon, @CoverAssetId, @FolderRel, @DiscardRel, @SortOrder, @IsPinned, @DiscardedAt, @CreatedAt, @UpdatedAt)
                """, p);
        }
        InvalidateProjects();
        WriteProjectMirror(p);
        Raise(ChangeKind.Projects, p.Id, p.Id);
        return p;
    }

    /// <summary>Saves project fields. A changed name also renames the project folder.</summary>
    public void SaveProject(Project p)
    {
        var old = GetProject(p.Id) ?? throw new InvalidOperationException("Project not found.");
        p.Name = string.IsNullOrWhiteSpace(p.Name) ? old.Name : p.Name.Trim();

        if (p.Name != old.Name && p.DiscardRel == null)
        {
            var oldDir = ProjectDir(old);
            var desired = Vault.SafeName(p.Name);
            if (!string.Equals(Vault.LastSegment(old.FolderRel), desired, StringComparison.Ordinal))
            {
                try
                {
                    var newName = Vault.UniqueDirectoryName(VaultRoot, desired, allowSameAs: oldDir);
                    Vault.MoveDirectory(oldDir, Path.Combine(VaultRoot, newName));
                    p.FolderRel = newName;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"Project folder rename failed: {ex.Message}");
                    p.FolderRel = old.FolderRel;
                }
            }
            var oldMirror = Path.Combine(ProjectDir(p), Vault.SafeName(old.Name) + ".md");
            if (!string.Equals(Vault.SafeName(old.Name), Vault.SafeName(p.Name), StringComparison.Ordinal))
                TryDeleteFile(oldMirror);
        }

        p.UpdatedAt = Now();
        using (var c = Open())
        {
            c.Execute("""
                UPDATE projects SET name=@Name, description=@Description, color=@Color, icon=@Icon, cover_asset_id=@CoverAssetId,
                    folder_rel=@FolderRel, discard_rel=@DiscardRel, sort_order=@SortOrder, is_pinned=@IsPinned,
                    discarded_at=@DiscardedAt, updated_at=@UpdatedAt
                WHERE id=@Id
                """, p);
        }
        InvalidateProjects();
        WriteProjectMirror(p);
        Raise(ChangeKind.Projects, p.Id, p.Id);
    }

    public void ReorderProjects(IReadOnlyList<string> orderedIds)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            for (int i = 0; i < orderedIds.Count; i++)
                c.Execute("UPDATE projects SET sort_order=@i WHERE id=@id", new { i, id = orderedIds[i] }, tx);
            tx.Commit();
        }
        InvalidateProjects();
        Raise(ChangeKind.Projects);
    }

    internal static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Could not delete {path}: {ex.Message}"); }
    }
}

/// <summary>Accent colors used for projects and tags.</summary>
public static class Palette
{
    public static readonly IReadOnlyList<string> Colors =
    [
        "#2FBF71", "#22D3EE", "#60A5FA", "#A78BFA", "#F472B6", "#FB7185",
        "#FBBF24", "#F97316", "#34D399", "#94A3B8", "#E879F9", "#2DD4BF",
        "#84CC16", "#EF4444", "#C084FC", "#38BDF8",
    ];

    public static string ForName(string name) =>
        Colors[(int)(TextUtil.StableHash(name.Trim().ToLowerInvariant()) % (uint)Colors.Count)];
}
