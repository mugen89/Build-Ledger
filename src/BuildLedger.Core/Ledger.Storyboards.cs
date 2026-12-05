using BuildLedger.Core.Models;
using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core;

/// <summary>
/// Storyboards: ordered panels of an entry (usually a Storyboard or Narrative entry). A panel's image is a
/// file of the same entry, normally in its "Panels" folder, so it also shows in the gallery and the vault.
/// </summary>
public sealed partial class Ledger
{
    public const string PanelsFolder = "Panels";

    const string PanelInsert = """
        INSERT INTO story_panels (id, entry_id, asset_id, sort_order, shot, camera, action, dialogue, sound, notes, duration_ms, transition, created_at, updated_at)
        VALUES (@Id, @EntryId, @AssetId, @SortOrder, @Shot, @Camera, @Action, @Dialogue, @Sound, @Notes, @DurationMs, @Transition, @CreatedAt, @UpdatedAt)
        """;

    public IReadOnlyList<StoryPanel> GetPanels(string entryId)
    {
        using var c = Open();
        return c.Query<StoryPanel>("SELECT * FROM story_panels WHERE entry_id=@entryId ORDER BY sort_order, created_at", new { entryId }).ToList();
    }

    public StoryPanel? GetPanel(string id)
    {
        using var c = Open();
        return c.QuerySingleOrDefault<StoryPanel>("SELECT * FROM story_panels WHERE id=@id", new { id });
    }

    public int CountPanels(string entryId)
    {
        using var c = Open();
        return (int)c.ExecuteScalar<long>("SELECT COUNT(*) FROM story_panels WHERE entry_id=@entryId", new { entryId });
    }

    static List<string> PanelIds(SqliteConnection c, SqliteTransaction tx, string entryId) =>
        c.Query<string>("SELECT id FROM story_panels WHERE entry_id=@entryId ORDER BY sort_order, created_at", new { entryId }, tx).ToList();

    static void WritePanelOrder(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<string> ids)
    {
        for (int i = 0; i < ids.Count; i++)
            c.Execute("UPDATE story_panels SET sort_order=@i WHERE id=@id", new { i, id = ids[i] }, tx);
    }

    /// <summary>Adds a panel at <paramref name="index"/> (default: the end), optionally showing a file of the entry.</summary>
    public StoryPanel AddPanel(string entryId, int? index = null, string? assetId = null, StoryPanel? template = null)
    {
        var now = Now();
        var p = template?.Clone() ?? new StoryPanel();
        p.Id = Ids.New();
        p.EntryId = entryId;
        p.AssetId = assetId ?? template?.AssetId;
        p.CreatedAt = p.UpdatedAt = now;
        if (p.DurationMs <= 0) p.DurationMs = 3000;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            var ids = PanelIds(c, tx, entryId);
            int at = Math.Clamp(index ?? ids.Count, 0, ids.Count);
            ids.Insert(at, p.Id);
            p.SortOrder = at;
            c.Execute(PanelInsert, p, tx);
            WritePanelOrder(c, tx, ids);
            tx.Commit();
        }
        AfterPanelsChange(entryId);
        return p;
    }

    /// <summary>Imports image files into the entry's Panels folder and adds one panel per image.</summary>
    public IReadOnlyList<StoryPanel> AddPanelsFromFiles(Entry e, IEnumerable<string> paths, int? index = null)
    {
        var assets = ImportFiles(AssetOwner.Of(e), paths, PanelsFolder);
        var panels = new List<StoryPanel>();
        int? at = index;
        foreach (var a in assets.Where(a => a.IsImage))
        {
            panels.Add(AddPanel(e.Id, at, a.Id));
            if (at != null) at++;
        }
        return panels;
    }

    public void SavePanel(StoryPanel p)
    {
        p.UpdatedAt = Now();
        if (p.DurationMs <= 0) p.DurationMs = 500;
        using (var c = Open())
            c.Execute("""
                UPDATE story_panels SET asset_id=@AssetId, shot=@Shot, camera=@Camera, action=@Action, dialogue=@Dialogue, sound=@Sound,
                    notes=@Notes, duration_ms=@DurationMs, transition=@Transition, updated_at=@UpdatedAt
                WHERE id=@Id
                """, p);
        AfterPanelsChange(p.EntryId, p.Id);
    }

    public void SetPanelImage(string panelId, string? assetId)
    {
        var p = GetPanel(panelId);
        if (p == null) return;
        p.AssetId = assetId;
        SavePanel(p);
    }

    public void ReorderPanels(string entryId, IReadOnlyList<string> orderedIds)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            WritePanelOrder(c, tx, orderedIds);
            tx.Commit();
        }
        AfterPanelsChange(entryId);
    }

    /// <summary>Removes a panel (its image stays in the gallery). Returns the panel for undo.</summary>
    public StoryPanel? DeletePanel(string panelId)
    {
        var p = GetPanel(panelId);
        if (p == null) return null;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            c.Execute("DELETE FROM story_panels WHERE id=@panelId", new { panelId }, tx);
            WritePanelOrder(c, tx, PanelIds(c, tx, p.EntryId));
            tx.Commit();
        }
        AfterPanelsChange(p.EntryId, panelId);
        return p;
    }

    public void RestorePanel(StoryPanel p)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            var ids = PanelIds(c, tx, p.EntryId);
            ids.Insert(Math.Clamp(p.SortOrder, 0, ids.Count), p.Id);
            c.Execute(PanelInsert, p, tx);
            WritePanelOrder(c, tx, ids);
            tx.Commit();
        }
        AfterPanelsChange(p.EntryId, p.Id);
    }

    public StoryPanel DuplicatePanel(string panelId)
    {
        var p = GetPanel(panelId) ?? throw new InvalidOperationException("Panel not found.");
        return AddPanel(p.EntryId, p.SortOrder + 1, template: p);
    }

    void AfterPanelsChange(string entryId, string? panelId = null)
    {
        var e = GetEntry(entryId);
        WriteMirror(e);
        Raise(ChangeKind.Panels, panelId ?? entryId, e?.ProjectId);
    }
}
