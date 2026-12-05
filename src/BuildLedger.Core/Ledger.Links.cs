using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;

namespace BuildLedger.Core;

public sealed partial class Ledger
{
    // ------------------------------------------------------------------ [[wiki links]]

    void ReindexLinks(Entry e, IReadOnlyList<EntryField> fields)
    {
        var texts = new List<string?> { e.Summary, e.Body };
        texts.AddRange(fields.Select(f => f.Value));
        var targets = WikiLinks.Targets(texts.ToArray());
        using var c = Open();
        using var tx = c.BeginTransaction();
        c.Execute("DELETE FROM links WHERE source_id=@Id", new { e.Id }, tx);
        foreach (var (key, text) in targets)
            c.Execute("INSERT OR IGNORE INTO links (source_id, target_key, target_text) VALUES (@Id, @key, @text)",
                new { e.Id, key, text }, tx);
        tx.Commit();
    }

    /// <summary>
    /// Resolution rule for a title: an entry in the same project wins, then any project, then
    /// loose (inbox / library) entries; oldest first on ties.
    /// </summary>
    static Entry? PickResolution(IReadOnlyList<Entry> candidates, string? contextProjectId) =>
        candidates.FirstOrDefault(m => m.ProjectId == contextProjectId)
        ?? candidates.OrderBy(m => m.ProjectId == null ? 1 : 0).ThenBy(m => m.CreatedAt).FirstOrDefault();

    public Entry? ResolveLink(string target, string? contextProjectId)
    {
        var key = WikiLinks.Normalize(target);
        if (key.Length == 0) return null;
        using var c = Open();
        var candidates = c.Query<Entry>($"SELECT e.* FROM entries e WHERE e.title_key=@key AND {ActiveEntries}", new { key }).ToList();
        return PickResolution(candidates, contextProjectId);
    }

    List<Entry> SourcesLinkingTo(Entry target)
    {
        using var c = Open();
        var sources = c.Query<Entry>($"""
            SELECT e.* FROM links l JOIN entries e ON e.id = l.source_id
            WHERE l.target_key=@key AND {ActiveEntries}
            """, new { key = target.TitleKey }).ToList();
        if (sources.Count == 0) return sources;
        var owners = c.Query<Entry>($"SELECT e.* FROM entries e WHERE e.title_key=@key AND {ActiveEntries}",
            new { key = target.TitleKey }).ToList();
        if (owners.All(o => o.Id != target.Id)) owners.Add(target);
        return sources.Where(s => PickResolution(owners, s.ProjectId)?.Id == target.Id).ToList();
    }

    public IReadOnlyList<Backlink> GetBacklinks(Entry target)
    {
        var result = new List<Backlink>();
        foreach (var s in SourcesLinkingTo(target))
        {
            if (s.Id == target.Id) continue;
            result.Add(new Backlink(s, SnippetFor(s, target.TitleKey)));
        }
        return result.OrderBy(b => b.Source.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    string SnippetFor(Entry source, string key)
    {
        // The notes as they read: a link in a note's title shows in its heading, not in the marker line.
        foreach (var text in new[] { EntryNotes.ToMarkdown(source.Body), source.Summary })
            foreach (var m in WikiLinks.Parse(text))
                if (!m.IsEmbed && WikiLinks.Normalize(m.Target) == key)
                    return TextUtil.LineAround(text, m.Index);
        foreach (var f in GetFields(source.Id))
            foreach (var m in WikiLinks.Parse(f.Value))
                if (!m.IsEmbed && WikiLinks.Normalize(m.Target) == key)
                    return $"{f.Label}: {TextUtil.LineAround(f.Value, m.Index)}";
        return "";
    }

    public IReadOnlyList<OutLink> GetOutgoingLinks(Entry e, IReadOnlyList<EntryField>? fields = null)
    {
        fields ??= GetFields(e.Id);
        var matches = new List<WikiLinks.LinkMatch>();
        matches.AddRange(WikiLinks.Parse(e.Summary));
        matches.AddRange(WikiLinks.Parse(e.Body));
        foreach (var f in fields) matches.AddRange(WikiLinks.Parse(f.Value));
        var distinct = matches.Where(m => !m.IsEmbed)
            .GroupBy(m => WikiLinks.Normalize(m.Target))
            .Select(g => g.First())
            .ToList();
        if (distinct.Count == 0) return [];

        var keys = distinct.Select(m => WikiLinks.Normalize(m.Target)).ToList();
        using var c = Open();
        var candidates = c.Query<Entry>($"SELECT e.* FROM entries e WHERE e.title_key IN @keys AND {ActiveEntries}", new { keys })
            .GroupBy(x => x.TitleKey)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Entry>)g.ToList());
        return distinct.Select(m =>
        {
            var key = WikiLinks.Normalize(m.Target);
            var resolved = candidates.TryGetValue(key, out var list) ? PickResolution(list, e.ProjectId) : null;
            return new OutLink(m.Target, m.Display, resolved);
        }).ToList();
    }

    /// <summary>Entries whose title contains <paramref name="query"/>; current project first, prefix matches first.</summary>
    public IReadOnlyList<Entry> SuggestEntries(string? query, string? projectId, int max = 12, string? excludeId = null)
    {
        var q = WikiLinks.Normalize(query);
        using var c = Open();
        return c.Query<Entry>($"""
            SELECT e.* FROM entries e
            WHERE {ActiveEntries} AND (@q = '' OR instr(e.title_key, @q) > 0) AND (@excludeId IS NULL OR e.id <> @excludeId)
            ORDER BY CASE WHEN e.project_id = @projectId THEN 0 ELSE 1 END,
                     CASE WHEN substr(e.title_key, 1, length(@q)) = @q THEN 0 ELSE 1 END,
                     e.updated_at DESC
            LIMIT @max
            """, new { q, projectId, max, excludeId }).ToList();
    }

    // ------------------------------------------------------------------ explicit connections

    sealed class ConnRow
    {
        public string Id { get; set; } = "";
        public string OtherId { get; set; } = "";
        public string Label { get; set; } = "";
        public long IsOutgoing { get; set; }
    }

    public IReadOnlyList<ConnectionView> GetConnections(string itemId)
    {
        using var c = Open();
        var rows = c.Query<ConnRow>("""
            SELECT id AS Id, to_id AS OtherId, label AS Label, 1 AS IsOutgoing FROM connections WHERE from_id=@itemId
            UNION ALL
            SELECT id AS Id, from_id AS OtherId, label AS Label, 0 AS IsOutgoing FROM connections WHERE to_id=@itemId
            """, new { itemId }).ToList();
        if (rows.Count == 0) return [];

        var ids = rows.Select(r => r.OtherId).Distinct().ToList();
        var entries = c.Query<Entry>("SELECT * FROM entries WHERE id IN @ids", new { ids }).ToDictionary(x => x.Id);
        var notes = c.Query<BoardNote>("SELECT * FROM board_notes WHERE id IN @ids", new { ids }).ToDictionary(x => x.Id);
        var cards = c.Query<StoryCard>("SELECT * FROM story_cards WHERE id IN @ids", new { ids }).ToDictionary(x => x.Id);
        var assets = c.Query<Asset>("SELECT * FROM assets WHERE id IN @ids AND discarded_at IS NULL", new { ids }).ToDictionary(x => x.Id);
        var list = new List<ConnectionView>();
        foreach (var r in rows)
        {
            if (entries.TryGetValue(r.OtherId, out var other))
            {
                if (other.IsDiscarded) continue;
                list.Add(new ConnectionView
                {
                    Id = r.Id, OtherId = other.Id, OtherTitle = other.Title, OtherKind = other.Kind,
                    OtherProjectId = other.ProjectId, Label = r.Label, IsOutgoing = r.IsOutgoing == 1,
                });
            }
            else if (notes.TryGetValue(r.OtherId, out var note))
            {
                list.Add(new ConnectionView
                {
                    Id = r.Id, OtherId = note.Id, OtherTitle = TextUtil.Truncate(FirstLine(note.Text), 40),
                    OtherKind = ItemTypes.BoardNote, OtherProjectId = note.ProjectId, Label = r.Label, IsOutgoing = r.IsOutgoing == 1,
                });
            }
            else if (cards.TryGetValue(r.OtherId, out var card))
            {
                list.Add(new ConnectionView
                {
                    Id = r.Id, OtherId = card.Id,
                    OtherTitle = string.IsNullOrWhiteSpace(card.Title) ? StoryCardKinds.Get(card.Kind).Name : card.Title,
                    OtherKind = ItemTypes.Card, OtherProjectId = card.ProjectId, Label = r.Label, IsOutgoing = r.IsOutgoing == 1,
                });
            }
            else if (assets.TryGetValue(r.OtherId, out var asset))
            {
                list.Add(new ConnectionView
                {
                    Id = r.Id, OtherId = asset.Id, OtherTitle = asset.FileName,
                    OtherKind = ItemTypes.Asset, OtherProjectId = asset.ProjectId, Label = r.Label, IsOutgoing = r.IsOutgoing == 1,
                });
            }
        }
        return list;
    }

    static string FirstLine(string s)
    {
        var t = s.Trim();
        var i = t.IndexOf('\n');
        var line = (i < 0 ? t : t[..i]).Trim();
        return line.Length == 0 ? "Sticky note" : line;
    }

    public Connection Connect(string fromId, string toId, string? label)
    {
        if (fromId == toId) throw new ArgumentException("An item cannot be connected to itself.");
        label = (label ?? "").Trim();
        using (var c = Open())
        {
            var existing = c.QuerySingleOrDefault<Connection>(
                "SELECT * FROM connections WHERE from_id=@fromId AND to_id=@toId AND label=@label", new { fromId, toId, label });
            if (existing != null) return existing;
            var conn = new Connection { FromId = fromId, ToId = toId, Label = label, CreatedAt = Now() };
            c.Execute("INSERT INTO connections (id, from_id, to_id, label, created_at) VALUES (@Id, @FromId, @ToId, @Label, @CreatedAt)", conn);
            AfterConnectionChange(fromId, toId);
            return conn;
        }
    }

    public void UpdateConnectionLabel(string connectionId, string label)
    {
        Connection? conn;
        using (var c = Open())
        {
            conn = c.QuerySingleOrDefault<Connection>("SELECT * FROM connections WHERE id=@connectionId", new { connectionId });
            c.Execute("UPDATE connections SET label=@label WHERE id=@connectionId", new { connectionId, label = label.Trim() });
        }
        if (conn != null) AfterConnectionChange(conn.FromId, conn.ToId);
    }

    public void Disconnect(string connectionId)
    {
        Connection? conn;
        using (var c = Open())
        {
            conn = c.QuerySingleOrDefault<Connection>("SELECT * FROM connections WHERE id=@connectionId", new { connectionId });
            c.Execute("DELETE FROM connections WHERE id=@connectionId", new { connectionId });
        }
        if (conn != null) AfterConnectionChange(conn.FromId, conn.ToId);
    }

    void AfterConnectionChange(string a, string b)
    {
        WriteMirror(GetEntry(a));
        WriteMirror(GetEntry(b));
        // Connections between story cards are the story's choices: keep _Story.md current.
        var card = GetCard(a) ?? GetCard(b);
        if (card != null) WriteStoryMirror(GetProject(card.ProjectId));
        Raise(ChangeKind.Links, a);
        Raise(ChangeKind.Board);
    }

    public IReadOnlyList<Connection> GetConnectionsAmong(IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return [];
        using var c = Open();
        return c.Query<Connection>("SELECT * FROM connections WHERE from_id IN @ids AND to_id IN @ids", new { ids }).ToList();
    }

    /// <summary>[[link]] edges between the given entries (source → resolved target), deduplicated.</summary>
    public IReadOnlyList<(string FromId, string ToId)> GetLinkEdgesAmong(IReadOnlyList<Entry> entries)
    {
        if (entries.Count == 0) return [];
        var ids = entries.Select(e => e.Id).ToList();
        var byKey = entries.GroupBy(e => e.TitleKey).ToDictionary(g => g.Key, g => (IReadOnlyList<Entry>)g.ToList());
        using var c = Open();
        var rows = c.Query<(string SourceId, string TargetKey)>("SELECT source_id, target_key FROM links WHERE source_id IN @ids", new { ids });
        var lookup = entries.ToDictionary(e => e.Id);
        var edges = new HashSet<(string, string)>();
        foreach (var (src, key) in rows)
        {
            if (!byKey.TryGetValue(key, out var candidates)) continue;
            var target = PickResolution(candidates, lookup[src].ProjectId);
            if (target != null && target.Id != src) edges.Add((src, target.Id));
        }
        return edges.ToList();
    }
}
