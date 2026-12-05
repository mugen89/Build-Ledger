using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;

namespace BuildLedger.Core;

public sealed partial class Ledger
{
    // ------------------------------------------------------------------ tags

    public static string CleanTagName(string? name)
    {
        var s = TextUtil.CollapseWhitespace(name).TrimStart('#').Trim();
        return s.Length > 40 ? s[..40].Trim() : s;
    }

    public IReadOnlyList<Tag> GetTags()
    {
        using var c = Open();
        return c.Query<Tag>("""
            SELECT t.*, (SELECT COUNT(*) FROM item_tags it WHERE it.tag_id = t.id) AS usage
            FROM tags t ORDER BY t.name_key
            """).ToList();
    }

    public IReadOnlyList<Tag> GetTagsFor(string itemId)
    {
        using var c = Open();
        return c.Query<Tag>("""
            SELECT t.* FROM tags t JOIN item_tags it ON it.tag_id = t.id
            WHERE it.item_id=@itemId ORDER BY it.created_at
            """, new { itemId }).ToList();
    }

    sealed class TagLinkRow
    {
        public string ItemId { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Color { get; set; } = "";
    }

    public IReadOnlyDictionary<string, List<Tag>> GetTagsForMany(IEnumerable<string> itemIds)
    {
        var ids = itemIds.Distinct().ToList();
        var result = new Dictionary<string, List<Tag>>();
        if (ids.Count == 0) return result;
        using var c = Open();
        var rows = c.Query<TagLinkRow>("""
            SELECT it.item_id AS ItemId, t.id AS Id, t.name AS Name, t.color AS Color
            FROM item_tags it JOIN tags t ON t.id = it.tag_id
            WHERE it.item_id IN @ids ORDER BY it.created_at
            """, new { ids });
        foreach (var r in rows)
        {
            if (!result.TryGetValue(r.ItemId, out var list)) result[r.ItemId] = list = [];
            list.Add(new Tag { Id = r.Id, Name = r.Name, Color = r.Color });
        }
        return result;
    }

    public Tag GetOrCreateTag(string name)
    {
        name = CleanTagName(name);
        if (name.Length == 0) throw new ArgumentException("Tag name is empty.", nameof(name));
        var key = name.ToLowerInvariant();
        using var c = Open();
        var existing = c.QuerySingleOrDefault<Tag>("SELECT * FROM tags WHERE name_key=@key", new { key });
        if (existing != null) return existing;
        var t = new Tag { Name = name, Color = Palette.ForName(name), CreatedAt = Now() };
        c.Execute("INSERT INTO tags (id, name, name_key, color, created_at) VALUES (@Id, @Name, @NameKey, @Color, @CreatedAt)", t);
        Raise(ChangeKind.Tags, t.Id);
        return t;
    }

    public Tag AddTag(string itemId, string itemType, string name)
    {
        var t = GetOrCreateTag(name);
        LinkTag(itemId, itemType, t.Id);
        TouchMirrorFor(itemId, itemType);
        Raise(ChangeKind.Tags, itemId);
        return t;
    }

    internal void LinkTag(string itemId, string itemType, string tagId)
    {
        using var c = Open();
        c.Execute("""
            INSERT OR IGNORE INTO item_tags (tag_id, item_id, item_type, created_at)
            VALUES (@tagId, @itemId, @itemType, @now)
            """, new { tagId, itemId, itemType, now = Now() });
    }

    public void RemoveTag(string itemId, string tagId)
    {
        string? itemType;
        using (var c = Open())
        {
            itemType = c.ExecuteScalar<string?>("SELECT item_type FROM item_tags WHERE item_id=@itemId AND tag_id=@tagId", new { itemId, tagId });
            c.Execute("DELETE FROM item_tags WHERE item_id=@itemId AND tag_id=@tagId", new { itemId, tagId });
        }
        if (itemType != null) TouchMirrorFor(itemId, itemType);
        Raise(ChangeKind.Tags, itemId);
    }

    /// <summary>Renames a tag; if another tag already has that name, the two are merged.</summary>
    public void RenameTag(string tagId, string newName)
    {
        newName = CleanTagName(newName);
        if (newName.Length == 0) return;
        var key = newName.ToLowerInvariant();
        using (var c = Open())
        {
            var other = c.QuerySingleOrDefault<Tag>("SELECT * FROM tags WHERE name_key=@key AND id<>@tagId", new { key, tagId });
            if (other != null)
            {
                MergeTagsCore(c, tagId, other.Id);
            }
            else
            {
                c.Execute("UPDATE tags SET name=@newName, name_key=@key WHERE id=@tagId", new { newName, key, tagId });
            }
        }
        Raise(ChangeKind.Tags, tagId);
    }

    public void SetTagColor(string tagId, string color)
    {
        using (var c = Open()) c.Execute("UPDATE tags SET color=@color WHERE id=@tagId", new { tagId, color });
        Raise(ChangeKind.Tags, tagId);
    }

    public void DeleteTag(string tagId)
    {
        using (var c = Open()) c.Execute("DELETE FROM tags WHERE id=@tagId", new { tagId });
        Raise(ChangeKind.Tags, tagId);
    }

    public void MergeTags(string fromTagId, string intoTagId)
    {
        if (fromTagId == intoTagId) return;
        using (var c = Open()) MergeTagsCore(c, fromTagId, intoTagId);
        Raise(ChangeKind.Tags);
    }

    static void MergeTagsCore(Microsoft.Data.Sqlite.SqliteConnection c, string fromTagId, string intoTagId)
    {
        using var tx = c.BeginTransaction();
        c.Execute("""
            INSERT OR IGNORE INTO item_tags (tag_id, item_id, item_type, created_at)
            SELECT @intoTagId, item_id, item_type, created_at FROM item_tags WHERE tag_id=@fromTagId
            """, new { fromTagId, intoTagId }, tx);
        c.Execute("DELETE FROM tags WHERE id=@fromTagId", new { fromTagId }, tx);
        tx.Commit();
    }

    public IReadOnlyList<TaggedItem> GetItemsWithTag(string tagId)
    {
        var list = new List<TaggedItem>();
        using var c = Open();
        foreach (var p in c.Query<Project>("""
                     SELECT p.* FROM projects p JOIN item_tags it ON it.item_id = p.id
                     WHERE it.tag_id=@tagId AND p.discarded_at IS NULL
                     """, new { tagId }))
            list.Add(new TaggedItem(ItemTypes.Project, p.Id, p.Name, "Project", null, null, null, p.Id));

        foreach (var e in c.Query<Entry>($"""
                     SELECT e.* FROM entries e JOIN item_tags it ON it.item_id = e.id
                     WHERE it.tag_id=@tagId AND {ActiveEntries} ORDER BY e.title_key
                     """, new { tagId }))
            list.Add(new TaggedItem(ItemTypes.Entry, e.Id, e.Title, $"{LocationLabel(e)} · {EntryKinds.Get(e.Kind).Singular}", e.Kind, null, e.Id, e.ProjectId));

        foreach (var a in c.Query<Asset>("""
                     SELECT a.* FROM assets a JOIN item_tags it ON it.item_id = a.id
                     WHERE it.tag_id=@tagId AND a.discarded_at IS NULL
                     """, new { tagId }))
        {
            var owner = a.EntryId != null ? GetEntry(a.EntryId) : null;
            if (owner is { IsDiscarded: true }) continue;
            var subtitle = owner != null ? $"{LocationLabel(owner)} › {owner.Title}" : "Project file";
            list.Add(new TaggedItem(ItemTypes.Asset, a.Id, a.FileName, subtitle, a.Kind, AssetPath(a), a.EntryId, owner?.ProjectId ?? a.ProjectId));
        }
        return list;
    }

    // ------------------------------------------------------------------ stamps

    public IReadOnlyList<StampTemplate> GetStampTemplates()
    {
        using var c = Open();
        return c.Query<StampTemplate>("SELECT * FROM stamp_templates ORDER BY sort_order, name").ToList();
    }

    public void SaveStampTemplate(StampTemplate t)
    {
        using (var c = Open())
            c.Execute("""
                INSERT INTO stamp_templates (id, name, template, color, icon, sort_order)
                VALUES (@Id, @Name, @Template, @Color, @Icon, @SortOrder)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, template=excluded.template, color=excluded.color,
                    icon=excluded.icon, sort_order=excluded.sort_order
                """, t);
        Raise(ChangeKind.Templates);
    }

    public void DeleteStampTemplate(string id)
    {
        using (var c = Open()) c.Execute("DELETE FROM stamp_templates WHERE id=@id", new { id });
        Raise(ChangeKind.Templates);
    }

    public IReadOnlyList<Stamp> GetStamps(string itemId)
    {
        using var c = Open();
        return c.Query<Stamp>("SELECT * FROM stamps WHERE item_id=@itemId ORDER BY created_at", new { itemId }).ToList();
    }

    public IReadOnlyDictionary<string, List<Stamp>> GetStampsForMany(IEnumerable<string> itemIds)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<string, List<Stamp>>();
        using var c = Open();
        return c.Query<Stamp>("SELECT * FROM stamps WHERE item_id IN @ids ORDER BY created_at", new { ids })
            .GroupBy(s => s.ItemId)
            .ToDictionary(g => g.Key, g => g.ToList());
    }

    /// <summary>Builds the token values ({project}, {entry}, {file}, ...) for an item.</summary>
    public TokenContext BuildTokenContext(string itemId, string itemType, int counter = 1)
    {
        var s = Settings;
        string project = "", entry = "", kind = "", file = "", collection = "";
        switch (itemType)
        {
            case ItemTypes.Entry:
                if (GetEntry(itemId) is { } e)
                {
                    entry = e.Title;
                    kind = EntryKinds.Get(e.Kind).Singular;
                    project = GetProject(e.ProjectId)?.Name ?? "";
                }
                break;
            case ItemTypes.Asset:
                if (GetAsset(itemId) is { } a)
                {
                    file = a.FileName;
                    collection = a.Collection;
                    var owner = a.EntryId != null ? GetEntry(a.EntryId) : null;
                    entry = owner?.Title ?? "";
                    kind = owner != null ? EntryKinds.Get(owner.Kind).Singular : "";
                    project = GetProject(owner?.ProjectId ?? a.ProjectId)?.Name ?? "";
                }
                break;
            case ItemTypes.Project:
                if (GetProject(itemId) is { } p)
                {
                    project = p.Name;
                    entry = p.Name;
                    kind = "Project";
                }
                break;
        }
        return new TokenContext
        {
            User = s.UserName,
            DateFormat = s.DateFormat,
            TimeFormat = s.TimeFormat,
            Project = project,
            Entry = entry,
            Kind = kind,
            File = file,
            Original = Path.GetFileNameWithoutExtension(file),
            Collection = collection,
            Counter = counter,
        };
    }

    public Stamp ApplyStamp(string itemId, string itemType, StampTemplate template)
    {
        int count;
        using (var c = Open())
            count = (int)c.ExecuteScalar<long>("SELECT COUNT(*) FROM stamps WHERE item_id=@itemId AND template_id=@tid",
                new { itemId, tid = template.Id });
        var ctx = BuildTokenContext(itemId, itemType, count + 1);
        var stamp = new Stamp
        {
            TemplateId = template.Id,
            ItemId = itemId,
            ItemType = itemType,
            Text = TokenFormatter.Format(template.Template, ctx),
            Color = template.Color,
            Icon = template.Icon,
            CreatedAt = Now(),
        };
        InsertStamp(stamp);
        return stamp;
    }

    /// <summary>Adds a one-off stamp; tokens such as {date} are expanded.</summary>
    public Stamp AddCustomStamp(string itemId, string itemType, string text, string? color = null, string? icon = null)
    {
        var ctx = BuildTokenContext(itemId, itemType);
        var stamp = new Stamp
        {
            ItemId = itemId,
            ItemType = itemType,
            Text = TokenFormatter.Format(text.Trim(), ctx),
            Color = color ?? "#94A3B8",
            Icon = icon ?? "",
            CreatedAt = Now(),
        };
        InsertStamp(stamp);
        return stamp;
    }

    void InsertStamp(Stamp s)
    {
        using (var c = Open())
            c.Execute("""
                INSERT INTO stamps (id, template_id, item_id, item_type, text, color, icon, created_at)
                VALUES (@Id, @TemplateId, @ItemId, @ItemType, @Text, @Color, @Icon, @CreatedAt)
                """, s);
        TouchMirrorFor(s.ItemId, s.ItemType);
        Raise(ChangeKind.Stamps, s.ItemId);
    }

    public void RemoveStamp(string stampId)
    {
        Stamp? s;
        using (var c = Open())
        {
            s = c.QuerySingleOrDefault<Stamp>("SELECT * FROM stamps WHERE id=@stampId", new { stampId });
            c.Execute("DELETE FROM stamps WHERE id=@stampId", new { stampId });
        }
        if (s != null)
        {
            TouchMirrorFor(s.ItemId, s.ItemType);
            Raise(ChangeKind.Stamps, s.ItemId);
        }
    }
}
