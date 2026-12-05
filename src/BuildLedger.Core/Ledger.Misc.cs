using System.Text;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;

namespace BuildLedger.Core;

public sealed partial class Ledger
{
    static readonly UTF8Encoding Utf8NoBom = new(false);

    // ------------------------------------------------------------------ revisions (draft history)

    public IReadOnlyList<Revision> GetRevisions(string entryId)
    {
        using var c = Open();
        return c.Query<Revision>("SELECT * FROM revisions WHERE entry_id=@entryId ORDER BY created_at DESC", new { entryId }).ToList();
    }

    public long? GetLastRevisionTime(string entryId)
    {
        using var c = Open();
        return c.ExecuteScalar<long?>("SELECT MAX(created_at) FROM revisions WHERE entry_id=@entryId", new { entryId });
    }

    public Revision CreateRevision(Entry e, IReadOnlyList<EntryField> fields, string note)
    {
        var r = new Revision
        {
            EntryId = e.Id,
            Title = e.Title,
            Summary = e.Summary,
            Body = e.Body,
            FieldsJson = Json.Write(fields.Select(f => new FieldDef(f.Label, f.IsMultiline, f.Value)).ToList()),
            PropsJson = e.PropsJson,
            Note = note,
            CreatedAt = Now(),
        };
        using var c = Open();
        c.Execute("""
            INSERT INTO revisions (id, entry_id, title, summary, body, fields_json, props_json, note, created_at)
            VALUES (@Id, @EntryId, @Title, @Summary, @Body, @FieldsJson, @PropsJson, @Note, @CreatedAt)
            """, r);
        // Keep the newest 300 revisions per entry.
        c.Execute("""
            DELETE FROM revisions WHERE entry_id=@EntryId AND id NOT IN
                (SELECT id FROM revisions WHERE entry_id=@EntryId ORDER BY created_at DESC LIMIT 300)
            """, new { r.EntryId });
        return r;
    }

    public void DeleteRevision(string id)
    {
        using var c = Open();
        c.Execute("DELETE FROM revisions WHERE id=@id", new { id });
    }

    public static IReadOnlyList<FieldDef> RevisionFields(Revision r) => Json.ReadOrNew<List<FieldDef>>(r.FieldsJson);

    // ------------------------------------------------------------------ field templates

    public IReadOnlyList<FieldTemplate> GetFieldTemplates(string kind)
    {
        var list = BuiltInTemplates.For(kind).ToList();
        using var c = Open();
        list.AddRange(c.Query<FieldTemplate>("SELECT * FROM field_templates WHERE kind=@kind ORDER BY sort_order, name", new { kind }));
        return list;
    }

    public FieldTemplate SaveFieldTemplate(string kind, string name, IEnumerable<FieldDef> fields)
    {
        var t = new FieldTemplate
        {
            Kind = kind,
            Name = string.IsNullOrWhiteSpace(name) ? "My template" : name.Trim(),
            FieldsJson = Json.Write(fields.Select(f => new FieldDef(f.Label, f.IsMultiline)).ToList()),
        };
        using (var c = Open())
        {
            t.SortOrder = (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM field_templates WHERE kind=@kind", new { kind });
            c.Execute("INSERT INTO field_templates (id, kind, name, fields_json, sort_order) VALUES (@Id, @Kind, @Name, @FieldsJson, @SortOrder)", t);
        }
        Raise(ChangeKind.Templates);
        return t;
    }

    public void DeleteFieldTemplate(string id)
    {
        using (var c = Open()) c.Execute("DELETE FROM field_templates WHERE id=@id", new { id });
        Raise(ChangeKind.Templates);
    }

    // ------------------------------------------------------------------ board

    public IReadOnlyDictionary<string, (double X, double Y)> GetBoardPositions(string projectId)
    {
        using var c = Open();
        return c.Query<BoardPosition>("SELECT * FROM board_positions WHERE project_id=@projectId", new { projectId })
            .ToDictionary(p => p.ItemId, p => (p.X, p.Y));
    }

    public void SaveBoardPositions(string projectId, IEnumerable<(string ItemId, double X, double Y)> positions)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var (itemId, x, y) in positions)
            c.Execute("""
                INSERT INTO board_positions (project_id, item_id, x, y) VALUES (@projectId, @itemId, @x, @y)
                ON CONFLICT(project_id, item_id) DO UPDATE SET x=excluded.x, y=excluded.y
                """, new { projectId, itemId, x, y }, tx);
        tx.Commit();
    }

    public IReadOnlyList<BoardNote> GetBoardNotes(string projectId)
    {
        using var c = Open();
        return c.Query<BoardNote>("SELECT * FROM board_notes WHERE project_id=@projectId ORDER BY created_at", new { projectId }).ToList();
    }

    public BoardNote CreateBoardNote(string projectId, double x, double y, string text = "", string color = "")
    {
        var now = Now();
        var n = new BoardNote { ProjectId = projectId, X = x, Y = y, Text = text, Color = color, CreatedAt = now, UpdatedAt = now };
        using (var c = Open())
            c.Execute("""
                INSERT INTO board_notes (id, project_id, text, color, x, y, width, created_at, updated_at)
                VALUES (@Id, @ProjectId, @Text, @Color, @X, @Y, @Width, @CreatedAt, @UpdatedAt)
                """, n);
        Raise(ChangeKind.Board, n.Id, projectId);
        return n;
    }

    public void UpdateBoardNote(BoardNote n)
    {
        n.UpdatedAt = Now();
        using var c = Open();
        c.Execute("UPDATE board_notes SET text=@Text, color=@Color, x=@X, y=@Y, width=@Width, updated_at=@UpdatedAt WHERE id=@Id", n);
    }

    public void DeleteBoardNote(string id)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            c.Execute("DELETE FROM connections WHERE from_id=@id OR to_id=@id", new { id }, tx);
            c.Execute("DELETE FROM board_positions WHERE item_id=@id", new { id }, tx);
            c.Execute("DELETE FROM board_notes WHERE id=@id", new { id }, tx);
            tx.Commit();
        }
        Raise(ChangeKind.Board, id);
    }

    // ------------------------------------------------------------------ search & stats

    public IReadOnlyList<SearchHit> Search(string query, int limit = 30)
    {
        var q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length == 0) return [];
        var hits = new List<SearchHit>();
        using var c = Open();

        foreach (var p in c.Query<Project>("""
                     SELECT * FROM projects WHERE discarded_at IS NULL AND instr(ulower(name), @q) > 0
                     ORDER BY sort_order LIMIT 8
                     """, new { q }))
            hits.Add(new SearchHit(ItemTypes.Project, p.Id, p.Name, "Project", null, p.Id, null));

        foreach (var e in c.Query<Entry>($"""
                     SELECT e.* FROM entries e
                     WHERE {ActiveEntries} AND (instr(e.title_key, @q) > 0 OR instr(ulower(e.summary), @q) > 0
                         OR instr(ulower(e.body), @q) > 0
                         OR EXISTS (SELECT 1 FROM entry_fields f WHERE f.entry_id = e.id AND instr(ulower(f.value), @q) > 0))
                     ORDER BY CASE WHEN substr(e.title_key, 1, length(@q)) = @q THEN 0
                                   WHEN instr(e.title_key, @q) > 0 THEN 1 ELSE 2 END,
                              e.updated_at DESC
                     LIMIT @limit
                     """, new { q, limit }))
        {
            string? snippet = null;
            if (!e.TitleKey.Contains(q, StringComparison.Ordinal))
            {
                var idx = e.Body.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal);
                if (idx >= 0) snippet = TextUtil.LineAround(e.Body, idx, 90);
                else if (e.Summary.Contains(q, StringComparison.OrdinalIgnoreCase)) snippet = TextUtil.Truncate(e.Summary, 90);
            }
            hits.Add(new SearchHit(ItemTypes.Entry, e.Id, e.Title,
                $"{LocationLabel(e)} · {EntryKinds.Get(e.Kind).Singular}", e.Kind, e.ProjectId, snippet));
        }

        foreach (var t in c.Query<Tag>("SELECT * FROM tags WHERE instr(name_key, @q) > 0 ORDER BY name_key LIMIT 6", new { q }))
            hits.Add(new SearchHit("tag", t.Id, "#" + t.Name, "Tag", null, null, null));

        return hits;
    }

    public LedgerStats GetStats()
    {
        using var c = Open();
        int Count(string sql) => (int)c.ExecuteScalar<long>(sql);
        return new LedgerStats(
            Projects: Count("SELECT COUNT(*) FROM projects WHERE discarded_at IS NULL"),
            Entries: Count($"SELECT COUNT(*) FROM entries e WHERE e.kind <> 'prompt' AND e.project_id IS NOT NULL AND {ActiveEntries}"),
            Prompts: Count($"SELECT COUNT(*) FROM entries e WHERE e.kind = 'prompt' AND {ActiveEntries}"),
            Assets: Count($"SELECT COUNT(*) FROM assets a WHERE a.discarded_at IS NULL AND (a.entry_id IS NULL OR EXISTS (SELECT 1 FROM entries e WHERE e.id = a.entry_id AND {ActiveEntries}))"),
            Images: Count($"SELECT COUNT(*) FROM assets a WHERE a.discarded_at IS NULL AND a.kind='image' AND (a.entry_id IS NULL OR EXISTS (SELECT 1 FROM entries e WHERE e.id = a.entry_id AND {ActiveEntries}))"),
            Tags: Count("SELECT COUNT(*) FROM tags"),
            Discards: CountDiscards(),
            Inbox: Count("SELECT COUNT(*) FROM entries WHERE project_id IS NULL AND kind <> 'prompt' AND discarded_at IS NULL"));
    }

    public IReadOnlyDictionary<string, int> GetKindCounts(string projectId)
    {
        using var c = Open();
        return c.Query<(string Kind, long N)>(
                "SELECT kind, COUNT(*) FROM entries WHERE project_id=@projectId AND discarded_at IS NULL GROUP BY kind", new { projectId })
            .ToDictionary(r => r.Kind, r => (int)r.N);
    }

    public IReadOnlyDictionary<string, int> GetStatusCounts(string projectId)
    {
        using var c = Open();
        return c.Query<(string Status, long N)>("""
                SELECT status, COUNT(*) FROM entries
                WHERE project_id=@projectId AND discarded_at IS NULL AND kind <> 'prompt' GROUP BY status
                """, new { projectId })
            .ToDictionary(r => r.Status, r => (int)r.N);
    }

    // ------------------------------------------------------------------ markdown mirror

    public void WriteMirror(Entry? e)
    {
        if (e == null || !Settings.WriteMarkdownMirror) return;
        try
        {
            var project = e.ProjectId != null ? GetProject(e.ProjectId) : null;
            var dir = EntryDir(e, project);
            Directory.CreateDirectory(dir);
            var parentTitle = e.ParentId != null ? GetEntry(e.ParentId)?.Title : null;
            var data = new MarkdownMirror.EntryData(e, project, GetFields(e.Id), GetTagsFor(e.Id), GetStamps(e.Id),
                GetAssets(AssetOwner.Of(e)), GetConnections(e.Id), parentTitle);
            File.WriteAllText(Path.Combine(dir, Vault.SafeName(e.Title) + ".md"), MarkdownMirror.RenderEntry(data), Utf8NoBom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Mirror write failed for {e.Title}: {ex.Message}");
        }
    }

    public void WriteProjectMirror(Project? p)
    {
        if (p == null || !Settings.WriteMarkdownMirror) return;
        try
        {
            var dir = ProjectDir(p);
            Directory.CreateDirectory(dir);
            var md = MarkdownMirror.RenderProject(p, GetProjectEntries(p.Id), GetTagsFor(p.Id));
            File.WriteAllText(Path.Combine(dir, Vault.SafeName(p.Name) + ".md"), md, Utf8NoBom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Project mirror write failed for {p.Name}: {ex.Message}");
        }
    }

    /// <summary>Rewrites every Markdown mirror file. Returns the number of files written.</summary>
    public int RebuildAllMirrors()
    {
        int n = 0;
        foreach (var p in GetProjects()) { WriteProjectMirror(p); n++; }
        foreach (var e in GetAllActiveEntries()) { WriteMirror(e); n++; }
        return n;
    }

    internal void TouchMirrorFor(string itemId, string itemType)
    {
        switch (itemType)
        {
            case ItemTypes.Entry: WriteMirror(GetEntry(itemId)); break;
            case ItemTypes.Project: WriteProjectMirror(GetProject(itemId)); break;
            case ItemTypes.Asset:
                if (GetAsset(itemId) is { EntryId: { } eid }) WriteMirror(GetEntry(eid));
                break;
        }
    }
}
