using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core;

public sealed partial class Ledger
{
    const string EntryColumns =
        "id, project_id, parent_id, kind, title, title_key, summary, body, status, rating, color, cover_asset_id, props_json, folder_rel, discard_rel, sort_order, is_pinned, discarded_at, created_at, updated_at";

    const string EntryValues =
        "@Id, @ProjectId, @ParentId, @Kind, @Title, @TitleKey, @Summary, @Body, @Status, @Rating, @Color, @CoverAssetId, @PropsJson, @FolderRel, @DiscardRel, @SortOrder, @IsPinned, @DiscardedAt, @CreatedAt, @UpdatedAt";

    const string EntryUpdate = """
        UPDATE entries SET project_id=@ProjectId, parent_id=@ParentId, kind=@Kind, title=@Title, title_key=@TitleKey,
            summary=@Summary, body=@Body, status=@Status, rating=@Rating, color=@Color, cover_asset_id=@CoverAssetId,
            props_json=@PropsJson, folder_rel=@FolderRel, discard_rel=@DiscardRel, sort_order=@SortOrder,
            is_pinned=@IsPinned, discarded_at=@DiscardedAt, updated_at=@UpdatedAt
        WHERE id=@Id
        """;

    /// <summary>SQL filter (alias e) for entries that are not discarded and whose project is not discarded.</summary>
    internal const string ActiveEntries =
        "e.discarded_at IS NULL AND (e.project_id IS NULL OR EXISTS (SELECT 1 FROM projects px WHERE px.id = e.project_id AND px.discarded_at IS NULL))";

    // ------------------------------------------------------------------ queries

    public Entry? GetEntry(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        using var c = Open();
        return c.QuerySingleOrDefault<Entry>("SELECT * FROM entries WHERE id=@id", new { id });
    }

    public IReadOnlyList<Entry> GetEntries(IEnumerable<string> ids)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        using var c = Open();
        return c.Query<Entry>("SELECT * FROM entries WHERE id IN @list", new { list }).ToList();
    }

    public IReadOnlyList<Entry> GetProjectEntries(string projectId, string? kind = null, bool includeDiscarded = false)
    {
        using var c = Open();
        return c.Query<Entry>("""
            SELECT * FROM entries
            WHERE project_id=@projectId AND (@kind IS NULL OR kind=@kind) AND (@inc=1 OR discarded_at IS NULL)
            ORDER BY sort_order, created_at
            """, new { projectId, kind, inc = includeDiscarded ? 1 : 0 }).ToList();
    }

    /// <summary>Loose entries that are not in a project (prompts excluded), newest first.</summary>
    public IReadOnlyList<Entry> GetInbox()
    {
        using var c = Open();
        return c.Query<Entry>("""
            SELECT * FROM entries
            WHERE project_id IS NULL AND kind <> 'prompt' AND discarded_at IS NULL
            ORDER BY created_at DESC
            """).ToList();
    }

    /// <summary>All active prompts (library prompts and project prompts).</summary>
    public IReadOnlyList<Entry> GetAllPrompts()
    {
        using var c = Open();
        return c.Query<Entry>($"SELECT e.* FROM entries e WHERE e.kind='prompt' AND {ActiveEntries} ORDER BY e.updated_at DESC").ToList();
    }

    public IReadOnlyList<Entry> GetChildEntries(string parentId, string? kind = null)
    {
        using var c = Open();
        return c.Query<Entry>("""
            SELECT * FROM entries
            WHERE parent_id=@parentId AND (@kind IS NULL OR kind=@kind) AND discarded_at IS NULL
            ORDER BY sort_order, created_at
            """, new { parentId, kind }).ToList();
    }

    public IReadOnlyList<Entry> GetRecentEntries(int count, string? projectId = null, bool includePrompts = true)
    {
        using var c = Open();
        return c.Query<Entry>($"""
            SELECT e.* FROM entries e
            WHERE {ActiveEntries} AND (@projectId IS NULL OR e.project_id=@projectId) AND (@prompts=1 OR e.kind <> 'prompt')
            ORDER BY e.updated_at DESC LIMIT @count
            """, new { projectId, count, prompts = includePrompts ? 1 : 0 }).ToList();
    }

    public IReadOnlyList<Entry> GetPinnedEntries(string? projectId = null)
    {
        using var c = Open();
        return c.Query<Entry>($"""
            SELECT e.* FROM entries e
            WHERE {ActiveEntries} AND e.is_pinned=1 AND (@projectId IS NULL OR e.project_id=@projectId)
            ORDER BY e.updated_at DESC
            """, new { projectId }).ToList();
    }

    public IReadOnlyList<Entry> GetAllActiveEntries()
    {
        using var c = Open();
        return c.Query<Entry>($"SELECT e.* FROM entries e WHERE {ActiveEntries} ORDER BY e.title_key").ToList();
    }

    /// <summary>"Project name" / "Inbox" / "Prompt Library" for display.</summary>
    public string LocationLabel(Entry e) =>
        e.ProjectId != null ? GetProject(e.ProjectId)?.Name ?? "Unknown project" : e.IsPrompt ? "Prompt Library" : "Inbox";

    // ------------------------------------------------------------------ create

    public Entry CreateEntry(string? projectId, string kind, string? title, string? parentId = null,
        string? body = null, IEnumerable<FieldDef>? fields = null, bool applyDefaultTemplate = true)
    {
        kind = EntryKinds.FitFor(kind, projectId);
        var info = EntryKinds.Get(kind);
        var project = projectId != null ? GetProject(projectId) ?? throw new InvalidOperationException("Project not found.") : null;
        var now = Now();
        var e = new Entry
        {
            ProjectId = project?.Id,
            ParentId = parentId,
            Kind = kind,
            Title = string.IsNullOrWhiteSpace(title) ? $"New {info.Singular}" : title.Trim(),
            Body = body ?? "",
            Status = Statuses.Idea,
            CreatedAt = now,
            UpdatedAt = now,
        };
        e.FolderRel = AllocateEntryFolder(e, project);

        var defs = (fields ?? (applyDefaultTemplate ? BuiltInTemplates.DefaultFields(kind) : [])).ToList();
        var rows = defs.Select((f, i) => new EntryField
        {
            EntryId = e.Id, Label = f.Label, Value = f.Value ?? "", IsMultiline = f.IsMultiline, SortOrder = i,
        }).ToList();

        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            e.SortOrder = NextEntrySortOrder(c, tx, e.ProjectId, kind);
            c.Execute($"INSERT INTO entries ({EntryColumns}) VALUES ({EntryValues})", e, tx);
            InsertFields(c, tx, rows);
            tx.Commit();
        }

        ReindexLinks(e, rows);
        WriteMirror(e);
        WriteProjectMirror(project);
        Raise(ChangeKind.Entries, e.Id, e.ProjectId);
        return e;
    }

    /// <summary>Creates the folder of a new entry and returns its owner-relative path.</summary>
    string AllocateEntryFolder(Entry e, Project? project)
    {
        var ownerRoot = OwnerRootFor(e, project);
        var sectionRel = project != null ? EntryKinds.Get(e.Kind).Folder : "";
        var parentDir = Path.Combine(ownerRoot, Vault.Native(sectionRel));
        Directory.CreateDirectory(parentDir);
        var name = Vault.UniqueDirectoryName(parentDir, Vault.SafeName(e.Title));
        Directory.CreateDirectory(Path.Combine(parentDir, name));
        return Vault.JoinRel(sectionRel, name);
    }

    static int NextEntrySortOrder(SqliteConnection c, SqliteTransaction? tx, string? projectId, string kind) =>
        (int)c.ExecuteScalar<long>("""
            SELECT COALESCE(MAX(sort_order), -1) + 1 FROM entries
            WHERE ((@projectId IS NULL AND project_id IS NULL) OR project_id=@projectId) AND kind=@kind
            """, new { projectId, kind }, tx);

    static void InsertFields(SqliteConnection c, SqliteTransaction tx, IEnumerable<EntryField> fields)
    {
        foreach (var f in fields)
            c.Execute("""
                INSERT INTO entry_fields (id, entry_id, label, value, is_multiline, sort_order)
                VALUES (@Id, @EntryId, @Label, @Value, @IsMultiline, @SortOrder)
                """, f, tx);
    }

    // ------------------------------------------------------------------ fields

    public IReadOnlyList<EntryField> GetFields(string entryId)
    {
        using var c = Open();
        return c.Query<EntryField>("SELECT * FROM entry_fields WHERE entry_id=@entryId ORDER BY sort_order", new { entryId }).ToList();
    }

    // ------------------------------------------------------------------ save / rename

    /// <summary>
    /// Saves an entry. When the title changed, the entry folder and Markdown file are renamed and
    /// [[links]] in other entries are rewritten to the new title. Passing <paramref name="fields"/>
    /// replaces all bio fields.
    /// </summary>
    public RenameResult SaveEntry(Entry e, IReadOnlyList<EntryField>? fields = null, bool touch = true)
    {
        var stored = GetEntry(e.Id) ?? throw new InvalidOperationException("Entry not found.");
        e.Title = string.IsNullOrWhiteSpace(e.Title) ? stored.Title : e.Title.Trim();

        List<Entry>? linkSources = null;
        bool renameFailed = false;
        var titleChanged = !string.Equals(stored.Title, e.Title, StringComparison.Ordinal);
        if (titleChanged)
        {
            linkSources = SourcesLinkingTo(stored);
            renameFailed = !MoveFolderForTitle(e, stored.Title);
            // Self links are rewritten in place so the caller sees the change.
            e.Body = WikiLinks.RenameTarget(e.Body, stored.Title, e.Title, out _);
            e.Summary = WikiLinks.RenameTarget(e.Summary, stored.Title, e.Title, out _);
            if (fields != null)
                foreach (var f in fields) f.Value = WikiLinks.RenameTarget(f.Value, stored.Title, e.Title, out _);
            else
            {
                var current = GetFields(e.Id).ToList();
                bool any = false;
                foreach (var f in current)
                {
                    var v = WikiLinks.RenameTarget(f.Value, stored.Title, e.Title, out var n);
                    if (n > 0) { f.Value = v; any = true; }
                }
                if (any) fields = current;
            }
        }

        PersistEntry(e, fields, touch);

        int updated = 0;
        if (linkSources != null)
        {
            updated = RewriteLinks(linkSources, e.Id, stored.Title, e.Title);
            // Sticky notes, story cards and storyboard panels can hold [[links]] too.
            updated += RewriteLinksOutsideEntries(e.ProjectId, stored.Title, e.Title);
            WriteProjectMirror(e.ProjectId != null ? GetProject(e.ProjectId) : null);
        }
        return new RenameResult(updated, renameFailed);
    }

    public RenameResult RenameEntry(Entry e, string newTitle)
    {
        e.Title = newTitle;
        return SaveEntry(e);
    }

    void PersistEntry(Entry e, IReadOnlyList<EntryField>? fields, bool touch)
    {
        if (touch) e.UpdatedAt = Now();
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            c.Execute(EntryUpdate, e, tx);
            if (fields != null)
            {
                c.Execute("DELETE FROM entry_fields WHERE entry_id=@Id", new { e.Id }, tx);
                for (int i = 0; i < fields.Count; i++)
                {
                    fields[i].EntryId = e.Id;
                    fields[i].SortOrder = i;
                }
                InsertFields(c, tx, fields);
            }
            tx.Commit();
        }
        ReindexLinks(e, fields ?? GetFields(e.Id));
        WriteMirror(e);
        Raise(ChangeKind.Entry, e.Id, e.ProjectId);
    }

    /// <summary>Renames the entry folder after a title change. Returns false when the folder was locked.</summary>
    bool MoveFolderForTitle(Entry e, string oldTitle)
    {
        if (e.DiscardRel != null) return true;
        bool ok = true;
        var dir = EntryDir(e);
        var parent = Path.GetDirectoryName(dir)!;
        var desired = Vault.SafeName(e.Title);
        if (!string.Equals(Path.GetFileName(dir), desired, StringComparison.Ordinal))
        {
            try
            {
                var newName = Vault.UniqueDirectoryName(parent, desired, allowSameAs: dir);
                Vault.MoveDirectory(dir, Path.Combine(parent, newName));
                e.FolderRel = Vault.ReplaceLastSegment(e.FolderRel, newName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Entry folder rename failed ({e.Title}): {ex.Message}");
                ok = false;
            }
        }
        if (!string.Equals(Vault.SafeName(oldTitle), desired, StringComparison.Ordinal))
            TryDeleteFile(Path.Combine(EntryDir(e), Vault.SafeName(oldTitle) + ".md"));
        return ok;
    }

    int RewriteLinks(IEnumerable<Entry> sources, string renamedId, string oldTitle, string newTitle)
    {
        int count = 0;
        foreach (var s in sources)
        {
            if (s.Id == renamedId) continue;
            var fresh = GetEntry(s.Id);
            if (fresh == null) continue;
            var fields = GetFields(fresh.Id).ToList();
            int n = 0;
            fresh.Body = WikiLinks.RenameTarget(fresh.Body, oldTitle, newTitle, out var a); n += a;
            fresh.Summary = WikiLinks.RenameTarget(fresh.Summary, oldTitle, newTitle, out var b); n += b;
            foreach (var f in fields)
            {
                f.Value = WikiLinks.RenameTarget(f.Value, oldTitle, newTitle, out var x);
                n += x;
            }
            if (n == 0) continue;
            PersistEntry(fresh, fields, touch: false);
            count++;
        }
        return count;
    }

    // ------------------------------------------------------------------ small updates

    public void SetEntryCover(string entryId, string? assetId)
    {
        using (var c = Open())
            c.Execute("UPDATE entries SET cover_asset_id=@assetId WHERE id=@entryId", new { entryId, assetId });
        Raise(ChangeKind.Entry, entryId);
    }

    public void SetEntryPinned(string entryId, bool pinned)
    {
        using (var c = Open())
            c.Execute("UPDATE entries SET is_pinned=@pinned WHERE id=@entryId", new { entryId, pinned });
        WriteMirror(GetEntry(entryId));
        Raise(ChangeKind.Entry, entryId);
    }

    public void SetEntryStatus(string entryId, string status)
    {
        using (var c = Open())
            c.Execute("UPDATE entries SET status=@status, updated_at=@now WHERE id=@entryId", new { entryId, status, now = Now() });
        WriteMirror(GetEntry(entryId));
        Raise(ChangeKind.Entry, entryId);
    }

    public void ReorderEntries(IReadOnlyList<string> orderedIds)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            for (int i = 0; i < orderedIds.Count; i++)
                c.Execute("UPDATE entries SET sort_order=@i WHERE id=@id", new { i, id = orderedIds[i] }, tx);
            tx.Commit();
        }
        Raise(ChangeKind.Entries);
    }

    /// <summary>Records one use of a prompt (copy to clipboard).</summary>
    public void MarkPromptUsed(string entryId)
    {
        var e = GetEntry(entryId);
        if (e == null) return;
        var props = Json.ReadOrNew<PromptProps>(e.PropsJson);
        props.Uses++;
        props.LastUsedAt = Now();
        e.PropsJson = Json.Write(props);
        using (var c = Open())
            c.Execute("UPDATE entries SET props_json=@PropsJson WHERE id=@Id", e);
        Raise(ChangeKind.Entry, entryId);
    }

    // ------------------------------------------------------------------ duplicate / move

    public Entry DuplicateEntry(string id, bool includeFiles = true)
    {
        var src = GetEntry(id) ?? throw new InvalidOperationException("Entry not found.");
        var fields = GetFields(id);
        var copy = CreateEntry(src.ProjectId, src.Kind, src.Title + " (copy)", src.ParentId, src.Body,
            fields.Select(f => new FieldDef(f.Label, f.IsMultiline, f.Value)), applyDefaultTemplate: false);
        copy.Summary = src.Summary;
        copy.Status = src.Status;
        copy.Rating = src.Rating;
        copy.Color = src.Color;
        copy.PropsJson = src.PropsJson;

        using (var c = Open())
        {
            c.Execute("""
                UPDATE entries SET sort_order = sort_order + 1
                WHERE ((@ProjectId IS NULL AND project_id IS NULL) OR project_id=@ProjectId) AND kind=@Kind
                  AND sort_order > @SortOrder AND id <> @CopyId
                """, new { src.ProjectId, src.Kind, src.SortOrder, CopyId = copy.Id });
        }
        copy.SortOrder = src.SortOrder + 1;

        foreach (var tag in GetTagsFor(id))
            LinkTag(copy.Id, ItemTypes.Entry, tag.Id);

        if (includeFiles)
        {
            var srcDir = EntryDir(src);
            var dstDir = EntryDir(copy);
            foreach (var a in GetAssets(AssetOwner.Of(src)))
            {
                var from = Path.Combine(srcDir, Vault.Native(a.FileRel));
                if (!File.Exists(from)) continue;
                var to = Path.Combine(dstDir, Vault.Native(a.FileRel));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                try { File.Copy(from, to, overwrite: false); }
                catch (IOException ex) { Log.Warn($"Duplicate: could not copy {from}: {ex.Message}"); continue; }
                var na = a.Clone();
                na.Id = Ids.New();
                na.EntryId = copy.Id;
                na.CreatedAt = na.UpdatedAt = Now();
                using (var c = Open()) c.Execute(AssetInsert, na);
                if (src.CoverAssetId == a.Id) copy.CoverAssetId = na.Id;
            }
        }

        PersistEntry(copy, null, touch: true);
        WriteProjectMirror(copy.ProjectId != null ? GetProject(copy.ProjectId) : null);
        Raise(ChangeKind.Entries, copy.Id, copy.ProjectId);
        return copy;
    }

    /// <summary>Moves an entry to another project (or the inbox when null) and/or another kind.</summary>
    public void MoveEntry(Entry e, string? targetProjectId, string targetKind)
    {
        if (e.IsDiscarded) throw new InvalidOperationException("Restore the entry before moving it.");
        if (!EntryKinds.IsValid(targetKind)) targetKind = e.Kind;
        // A project's own section does not travel to another project: the entry becomes a note there.
        targetKind = EntryKinds.FitFor(targetKind, targetProjectId);
        var target = targetProjectId != null ? GetProject(targetProjectId) ?? throw new InvalidOperationException("Project not found.") : null;
        var oldProjectId = e.ProjectId;
        var oldDir = EntryDir(e);

        var probe = e.Clone();
        probe.ProjectId = target?.Id;
        probe.Kind = targetKind;
        var ownerRoot = OwnerRootFor(probe, target);
        var sectionRel = target != null ? EntryKinds.Get(targetKind).Folder : "";
        var parentDir = Path.Combine(ownerRoot, Vault.Native(sectionRel));
        Directory.CreateDirectory(parentDir);
        var name = Vault.UniqueDirectoryName(parentDir, Vault.SafeName(e.Title), allowSameAs: oldDir);
        Vault.MoveDirectory(oldDir, Path.Combine(parentDir, name));

        e.ProjectId = target?.Id;
        e.Kind = targetKind;
        e.FolderRel = Vault.JoinRel(sectionRel, name);
        using (var c = Open())
        {
            e.SortOrder = NextEntrySortOrder(c, null, e.ProjectId, e.Kind);
            if (oldProjectId != e.ProjectId)
                c.Execute("DELETE FROM board_items WHERE item_id=@Id", new { e.Id });
        }
        PersistEntry(e, null, touch: true);
        WriteProjectMirror(oldProjectId != null ? GetProject(oldProjectId) : null);
        if (oldProjectId != e.ProjectId) WriteProjectMirror(target);
        Raise(ChangeKind.Entries, e.Id, e.ProjectId);
    }
}
