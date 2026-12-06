using BuildLedger.Core.Models;
using Dapper;

namespace BuildLedger.Core;

/// <summary>
/// Nothing is deleted right away: discarded items are moved to Vault\_Discards (timestamped) and can be
/// restored. "Delete forever" sends files to the Recycle Bin (via <see cref="DeletePathHandler"/>).
/// </summary>
public sealed partial class Ledger
{
    // ------------------------------------------------------------------ entries

    public void DiscardEntry(string id)
    {
        var e = GetEntry(id);
        if (e == null || e.IsDiscarded) return;
        var dir = EntryDir(e);
        string? rel = NewDiscardRel($"{EntryKinds.Get(e.Kind).Singular} - {Vault.SafeName(e.Title, 48)}", isFile: false);
        try
        {
            if (Directory.Exists(dir)) Vault.MoveDirectory(dir, Full(rel));
            else rel = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Discard: folder kept in place ({ex.Message})");
            rel = null;
        }

        e.DiscardRel = rel;
        e.DiscardedAt = Now();
        // Board placements are kept (discarded entries are simply not shown) so a restore puts the card back.
        using (var c = Open())
            c.Execute("UPDATE entries SET discard_rel=@DiscardRel, discarded_at=@DiscardedAt WHERE id=@Id", e);
        WriteProjectMirror(e.ProjectId != null ? GetProject(e.ProjectId) : null);
        Raise(ChangeKind.Entries, e.Id, e.ProjectId);
        Raise(ChangeKind.Discards);
    }

    public Entry? RestoreEntry(string id)
    {
        var e = GetEntry(id);
        if (e == null || !e.IsDiscarded) return e;
        var project = e.ProjectId != null ? GetProject(e.ProjectId) : null;
        if (e.ProjectId != null && project == null)
        {
            // The project no longer exists: restore into the inbox.
            e.ProjectId = null;
            e.FolderRel = Vault.SafeName(e.Title);
        }

        if (e.DiscardRel != null)
        {
            var source = Full(e.DiscardRel);
            var probe = e.Clone();
            probe.DiscardRel = null;
            var target = EntryDir(probe, project);
            var parent = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(parent);
            var name = Vault.UniqueDirectoryName(parent, Path.GetFileName(target));
            Vault.MoveDirectory(source, Path.Combine(parent, name));
            e.FolderRel = Vault.ReplaceLastSegment(e.FolderRel, name);
        }

        e.DiscardRel = null;
        e.DiscardedAt = null;
        using (var c = Open()) e.SortOrder = NextEntrySortOrder(c, null, e.ProjectId, e.Kind);
        PersistEntry(e, null, touch: false);
        WriteProjectMirror(project);
        Raise(ChangeKind.Entries, e.Id, e.ProjectId);
        Raise(ChangeKind.Discards);
        return e;
    }

    public void DeleteEntryPermanently(string id)
    {
        var e = GetEntry(id);
        if (e == null) return;
        var dir = EntryDir(e);
        using (var c = Open())
        {
            var assets = c.Query<Asset>("SELECT * FROM assets WHERE entry_id=@id", new { id }).ToList();
            var itemIds = assets.Select(a => a.Id).Append(id).ToList();
            using var tx = c.BeginTransaction();
            c.Execute("DELETE FROM item_tags WHERE item_id IN @itemIds", new { itemIds }, tx);
            c.Execute("DELETE FROM stamps WHERE item_id IN @itemIds", new { itemIds }, tx);
            ForgetBoardItem(c, tx, id);
            foreach (var a in assets) ForgetBoardItem(c, tx, a.Id);
            c.Execute("UPDATE story_cards SET entry_id=NULL WHERE entry_id=@id", new { id }, tx);
            c.Execute("UPDATE entries SET parent_id=NULL WHERE parent_id=@id", new { id }, tx);
            c.Execute("UPDATE projects SET cover_asset_id=NULL WHERE cover_asset_id IN @itemIds", new { itemIds }, tx);
            c.Execute("DELETE FROM entries WHERE id=@id", new { id }, tx);
            tx.Commit();
            foreach (var a in assets.Where(a => a.DiscardRel != null))
                DeletePath(Full(a.DiscardRel!), isDirectory: false);
        }
        InvalidateProjects();
        DeletePath(dir, isDirectory: true);
        Raise(ChangeKind.Entries, id, e.ProjectId);
        Raise(ChangeKind.Discards);
    }

    // ------------------------------------------------------------------ assets

    public void DiscardAsset(string id, bool raise = true)
    {
        var a = GetAsset(id);
        if (a == null || a.IsDiscarded) return;
        var path = AssetPath(a);
        string? rel = NewDiscardRel(a.FileName, isFile: true);
        try
        {
            if (File.Exists(path)) Vault.MoveFile(path, Full(rel));
            else rel = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Discard: file kept in place ({ex.Message})");
            rel = null;
        }
        a.DiscardRel = rel;
        a.DiscardedAt = Now();
        UpdateAssetRow(a);

        if (a.EntryId != null && GetEntry(a.EntryId) is { } e)
        {
            if (e.CoverAssetId == a.Id) SetEntryCover(e.Id, FirstImage(AssetOwner.Of(e))?.Id);
            WriteMirror(GetEntry(e.Id));
        }
        else if (a.ProjectId != null && GetProject(a.ProjectId) is { } p && p.CoverAssetId == a.Id)
        {
            SetProjectCover(p.Id, null);
        }

        if (raise)
        {
            Raise(ChangeKind.Assets, a.EntryId ?? a.ProjectId);
            Raise(ChangeKind.Discards);
        }
    }

    public Asset? RestoreAsset(string id)
    {
        var a = GetAsset(id);
        if (a == null || !a.IsDiscarded) return a;
        var owner = OwnerOf(a);
        if (owner.Entry == null && owner.Project == null)
            throw new InvalidOperationException("The entry this file belonged to no longer exists.");

        if (a.DiscardRel != null)
        {
            var ownerDir = OwnerDir(owner);
            var target = Path.Combine(ownerDir, Vault.Native(a.FileRel));
            var dir = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(dir);
            var name = Vault.UniqueFileName(dir, Path.GetFileName(target));
            Vault.MoveFile(Full(a.DiscardRel), Path.Combine(dir, name));
            a.FileRel = Vault.ReplaceLastSegment(a.FileRel, name);
        }
        a.DiscardRel = null;
        a.DiscardedAt = null;
        using (var c = Open()) a.SortOrder = NextAssetSortOrder(c, owner);
        UpdateAssetRow(a);
        AfterAssetsChanged(owner, a.IsImage ? a : null);
        Raise(ChangeKind.Discards);
        return a;
    }

    public void DeleteAssetPermanently(string id)
    {
        var a = GetAsset(id);
        if (a == null) return;
        var path = AssetPath(a);
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            c.Execute("DELETE FROM item_tags WHERE item_id=@id", new { id }, tx);
            c.Execute("DELETE FROM stamps WHERE item_id=@id", new { id }, tx);
            c.Execute("UPDATE entries SET cover_asset_id=NULL WHERE cover_asset_id=@id", new { id }, tx);
            c.Execute("UPDATE projects SET cover_asset_id=NULL WHERE cover_asset_id=@id", new { id }, tx);
            c.Execute("UPDATE assets SET parent_asset_id=NULL WHERE parent_asset_id=@id", new { id }, tx);
            c.Execute("UPDATE story_panels SET asset_id=NULL WHERE asset_id=@id", new { id }, tx);
            ForgetBoardItem(c, tx, id);
            c.Execute("DELETE FROM assets WHERE id=@id", new { id }, tx);
            tx.Commit();
        }
        InvalidateProjects();
        DeletePath(path, isDirectory: false);
        Raise(ChangeKind.Assets, a.EntryId ?? a.ProjectId);
        Raise(ChangeKind.Discards);
    }

    // ------------------------------------------------------------------ projects

    public void DiscardProject(string id)
    {
        var p = GetProject(id);
        if (p == null || p.IsDiscarded) return;
        var dir = ProjectDir(p);
        string? rel = NewDiscardRel($"Project - {Vault.SafeName(p.Name, 48)}", isFile: false);
        try
        {
            if (Directory.Exists(dir)) Vault.MoveDirectory(dir, Full(rel));
            else rel = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Discard: project folder kept in place ({ex.Message})");
            rel = null;
        }
        p.DiscardRel = rel;
        p.DiscardedAt = Now();
        using (var c = Open())
            c.Execute("UPDATE projects SET discard_rel=@DiscardRel, discarded_at=@DiscardedAt WHERE id=@Id", p);
        InvalidateProjects();
        Raise(ChangeKind.Projects, p.Id, p.Id);
        Raise(ChangeKind.Discards);
    }

    public Project? RestoreProject(string id)
    {
        var p = GetProject(id);
        if (p == null || !p.IsDiscarded) return p;
        if (p.DiscardRel != null)
        {
            var name = Vault.UniqueDirectoryName(VaultRoot, Vault.LastSegment(p.FolderRel));
            Vault.MoveDirectory(Full(p.DiscardRel), Path.Combine(VaultRoot, name));
            p.FolderRel = name;
        }
        p.DiscardRel = null;
        p.DiscardedAt = null;
        using (var c = Open())
        {
            p.SortOrder = (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM projects WHERE discarded_at IS NULL");
            c.Execute("UPDATE projects SET folder_rel=@FolderRel, discard_rel=NULL, discarded_at=NULL, sort_order=@SortOrder WHERE id=@Id", p);
        }
        InvalidateProjects();
        WriteProjectMirror(p);
        Raise(ChangeKind.Projects, p.Id, p.Id);
        Raise(ChangeKind.Discards);
        return p;
    }

    public void DeleteProjectPermanently(string id)
    {
        var p = GetProject(id);
        if (p == null) return;
        var dir = ProjectDir(p);
        using (var c = Open())
        {
            var entries = c.Query<Entry>("SELECT * FROM entries WHERE project_id=@id", new { id }).ToList();
            var entryIds = entries.Select(e => e.Id).ToList();
            var assets = c.Query<Asset>("SELECT * FROM assets WHERE project_id=@id OR entry_id IN @entryIds", new { id, entryIds }).ToList();
            var notes = c.Query<string>("SELECT id FROM board_notes WHERE project_id=@id", new { id }).ToList();
            var cards = c.Query<string>("SELECT id FROM story_cards WHERE project_id=@id", new { id }).ToList();
            var itemIds = entryIds.Concat(assets.Select(a => a.Id)).Concat(notes).Concat(cards).Append(id).ToList();

            foreach (var e in entries.Where(e => e.DiscardRel != null)) DeletePath(Full(e.DiscardRel!), isDirectory: true);
            foreach (var a in assets.Where(a => a.DiscardRel != null)) DeletePath(Full(a.DiscardRel!), isDirectory: false);

            using var tx = c.BeginTransaction();
            c.Execute("DELETE FROM item_tags WHERE item_id IN @itemIds", new { itemIds }, tx);
            c.Execute("DELETE FROM stamps WHERE item_id IN @itemIds", new { itemIds }, tx);
            c.Execute("DELETE FROM connections WHERE from_id IN @itemIds OR to_id IN @itemIds", new { itemIds }, tx);
            c.Execute("DELETE FROM board_items WHERE item_id IN @itemIds", new { itemIds }, tx);
            c.Execute("UPDATE entries SET parent_id=NULL WHERE parent_id IN @entryIds", new { entryIds }, tx);
            c.Execute("DELETE FROM projects WHERE id=@id", new { id }, tx);
            tx.Commit();
        }
        InvalidateProjects();
        DeletePath(dir, isDirectory: true);
        Raise(ChangeKind.Projects, id, id);
        Raise(ChangeKind.Discards);
    }

    // ------------------------------------------------------------------ listing

    public IReadOnlyList<DiscardItem> GetDiscards()
    {
        var items = new List<DiscardItem>();
        using var c = Open();
        foreach (var p in c.Query<Project>("SELECT * FROM projects WHERE discarded_at IS NOT NULL"))
            items.Add(new DiscardItem(ItemTypes.Project, p.Id, p.Name, "Project", p.DiscardedAt!.Value, null, null));

        foreach (var e in c.Query<Entry>("SELECT * FROM entries WHERE discarded_at IS NOT NULL"))
        {
            var origin = $"{LocationLabel(e)} › {EntryKinds.Get(e.Kind).Plural}";
            items.Add(new DiscardItem(ItemTypes.Entry, e.Id, e.Title, origin, e.DiscardedAt!.Value, e.Kind, null));
        }

        foreach (var a in c.Query<Asset>("SELECT * FROM assets WHERE discarded_at IS NOT NULL"))
        {
            string origin;
            if (a.EntryId != null && GetEntry(a.EntryId) is { } owner) origin = $"{LocationLabel(owner)} › {owner.Title}";
            else if (a.ProjectId != null && GetProject(a.ProjectId) is { } proj) origin = $"{proj.Name} › Project files";
            else origin = "Unknown";
            items.Add(new DiscardItem(ItemTypes.Asset, a.Id, a.FileName, origin, a.DiscardedAt!.Value, a.Kind, AssetPath(a)));
        }

        foreach (var s in c.Query<Scrap>("SELECT * FROM scraps WHERE discarded_at IS NOT NULL"))
            items.Add(new DiscardItem(ItemTypes.Scrap, s.Id, s.FileName, s.IsPrompt ? "Scrambles › Prompts" : "Scrambles", s.DiscardedAt!.Value, s.Kind, ScrapPath(s)));

        return items.OrderByDescending(i => i.DiscardedAt).ToList();
    }

    public int CountDiscards()
    {
        using var c = Open();
        return (int)c.ExecuteScalar<long>("""
            SELECT (SELECT COUNT(*) FROM projects WHERE discarded_at IS NOT NULL)
                 + (SELECT COUNT(*) FROM entries WHERE discarded_at IS NOT NULL)
                 + (SELECT COUNT(*) FROM assets WHERE discarded_at IS NOT NULL)
                 + (SELECT COUNT(*) FROM scraps WHERE discarded_at IS NOT NULL)
            """);
    }

    public void RestoreItem(string type, string id)
    {
        switch (type)
        {
            case ItemTypes.Project: RestoreProject(id); break;
            case ItemTypes.Entry: RestoreEntry(id); break;
            case ItemTypes.Asset: RestoreAsset(id); break;
            case ItemTypes.Scrap: RestoreScrap(id); break;
        }
    }

    public void DeleteItemPermanently(string type, string id)
    {
        switch (type)
        {
            case ItemTypes.Project: DeleteProjectPermanently(id); break;
            case ItemTypes.Entry: DeleteEntryPermanently(id); break;
            case ItemTypes.Asset: DeleteAssetPermanently(id); break;
            case ItemTypes.Scrap: DeleteScrapPermanently(id); break;
        }
    }

    public int EmptyDiscards()
    {
        var items = GetDiscards();
        // Assets first, then entries, then projects (children before parents).
        foreach (var i in items.OrderBy(i => i.Type is ItemTypes.Asset or ItemTypes.Scrap ? 0 : i.Type == ItemTypes.Entry ? 1 : 2))
            DeleteItemPermanently(i.Type, i.Id);
        return items.Count;
    }
}
