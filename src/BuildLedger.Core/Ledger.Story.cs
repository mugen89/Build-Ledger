using System.Text;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core;

/// <summary>
/// The story outline of a project: lanes (acts, chapters, routes) holding ordered cards (beats, scenes,
/// choices, endings…). The same cards appear on the project's story flow board, where connections between
/// them are the choices. Mirrored to "_Story.md" in the project folder.
/// </summary>
public sealed partial class Ledger
{
    const string CardInsert = """
        INSERT INTO story_cards (id, project_id, lane_id, kind, title, text, color, entry_id, status, sort_order, created_at, updated_at)
        VALUES (@Id, @ProjectId, @LaneId, @Kind, @Title, @Text, @Color, @EntryId, @Status, @SortOrder, @CreatedAt, @UpdatedAt)
        """;

    const string LaneInsert = """
        INSERT INTO story_lanes (id, project_id, title, color, sort_order, created_at, updated_at)
        VALUES (@Id, @ProjectId, @Title, @Color, @SortOrder, @CreatedAt, @UpdatedAt)
        """;

    public const string StoryMirrorFile = "_Story.md";

    // ------------------------------------------------------------------ lanes

    public IReadOnlyList<StoryLane> GetLanes(string projectId)
    {
        using var c = Open();
        return c.Query<StoryLane>("SELECT * FROM story_lanes WHERE project_id=@projectId ORDER BY sort_order, created_at", new { projectId }).ToList();
    }

    public StoryLane CreateLane(string projectId, string title, string color = "", int? index = null)
    {
        var now = Now();
        var lane = new StoryLane
        {
            ProjectId = projectId, Title = string.IsNullOrWhiteSpace(title) ? "New lane" : title.Trim(), Color = color,
            CreatedAt = now, UpdatedAt = now,
        };
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            var ids = c.Query<string>("SELECT id FROM story_lanes WHERE project_id=@projectId ORDER BY sort_order, created_at", new { projectId }, tx).ToList();
            int at = Math.Clamp(index ?? ids.Count, 0, ids.Count);
            ids.Insert(at, lane.Id);
            lane.SortOrder = at;
            c.Execute(LaneInsert, lane, tx);
            for (int i = 0; i < ids.Count; i++)
                c.Execute("UPDATE story_lanes SET sort_order=@i WHERE id=@id", new { i, id = ids[i] }, tx);
            tx.Commit();
        }
        AfterStoryChange(projectId);
        return lane;
    }

    public void SaveLane(StoryLane lane)
    {
        lane.Title = string.IsNullOrWhiteSpace(lane.Title) ? "Lane" : lane.Title.Trim();
        lane.UpdatedAt = Now();
        using (var c = Open())
            c.Execute("UPDATE story_lanes SET title=@Title, color=@Color, updated_at=@UpdatedAt WHERE id=@Id", lane);
        AfterStoryChange(lane.ProjectId);
    }

    public void ReorderLanes(string projectId, IReadOnlyList<string> orderedIds)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            for (int i = 0; i < orderedIds.Count; i++)
                c.Execute("UPDATE story_lanes SET sort_order=@i WHERE id=@id AND project_id=@projectId", new { i, id = orderedIds[i], projectId }, tx);
            tx.Commit();
        }
        AfterStoryChange(projectId);
    }

    /// <summary>Deletes a lane. Its cards are deleted too, or moved to the lane before it (unsorted when it was the first).</summary>
    public void DeleteLane(string laneId, bool deleteCards)
    {
        string? projectId;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            var lane = c.QuerySingleOrDefault<StoryLane>("SELECT * FROM story_lanes WHERE id=@laneId", new { laneId }, tx);
            if (lane == null) return;
            projectId = lane.ProjectId;
            var cards = c.Query<string>("SELECT id FROM story_cards WHERE lane_id=@laneId ORDER BY sort_order", new { laneId }, tx).ToList();
            if (deleteCards)
            {
                foreach (var id in cards) ForgetBoardItem(c, tx, id);
                c.Execute("DELETE FROM story_cards WHERE lane_id=@laneId", new { laneId }, tx);
            }
            else if (cards.Count > 0)
            {
                var before = c.QueryFirstOrDefault<string?>("""
                    SELECT id FROM story_lanes WHERE project_id=@ProjectId AND sort_order < @SortOrder AND id <> @Id
                    ORDER BY sort_order DESC LIMIT 1
                    """, lane, tx);
                int start = (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM story_cards WHERE project_id=@ProjectId AND lane_id IS @before",
                    new { lane.ProjectId, before }, tx);
                for (int i = 0; i < cards.Count; i++)
                    c.Execute("UPDATE story_cards SET lane_id=@before, sort_order=@order WHERE id=@id", new { before, order = start + i, id = cards[i] }, tx);
            }
            c.Execute("DELETE FROM story_lanes WHERE id=@laneId", new { laneId }, tx);
            tx.Commit();
        }
        AfterStoryChange(projectId);
    }

    // ------------------------------------------------------------------ cards

    public IReadOnlyList<StoryCard> GetCards(string projectId)
    {
        using var c = Open();
        return c.Query<StoryCard>("SELECT * FROM story_cards WHERE project_id=@projectId ORDER BY sort_order, created_at", new { projectId }).ToList();
    }

    public StoryCard? GetCard(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        using var c = Open();
        return c.QuerySingleOrDefault<StoryCard>("SELECT * FROM story_cards WHERE id=@id", new { id });
    }

    public int CountCards(string projectId)
    {
        using var c = Open();
        return (int)c.ExecuteScalar<long>("SELECT COUNT(*) FROM story_cards WHERE project_id=@projectId", new { projectId });
    }

    /// <summary>Adds a card to a lane (null = unsorted) at <paramref name="index"/> (default: the end).</summary>
    public StoryCard CreateCard(string projectId, string? laneId, string kind, string? title, string? text = null, int? index = null)
    {
        if (GetProject(projectId) == null) throw new InvalidOperationException("Project not found.");
        var now = Now();
        var card = new StoryCard
        {
            ProjectId = projectId, LaneId = laneId,
            Kind = StoryCardKinds.IsValid(kind) ? kind : StoryCardKinds.Beat,
            Title = (title ?? "").Trim(), Text = (text ?? "").Trim(), CreatedAt = now, UpdatedAt = now,
        };
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            var ids = LaneCardIds(c, tx, projectId, laneId);
            int at = Math.Clamp(index ?? ids.Count, 0, ids.Count);
            ids.Insert(at, card.Id);
            card.SortOrder = at;
            c.Execute(CardInsert, card, tx);
            WriteCardOrder(c, tx, ids, laneId);
            tx.Commit();
        }
        AfterStoryChange(projectId, card.Id);
        return card;
    }

    static List<string> LaneCardIds(SqliteConnection c, SqliteTransaction tx, string projectId, string? laneId) =>
        c.Query<string>("SELECT id FROM story_cards WHERE project_id=@projectId AND lane_id IS @laneId ORDER BY sort_order, created_at",
            new { projectId, laneId }, tx).ToList();

    static void WriteCardOrder(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<string> ids, string? laneId)
    {
        for (int i = 0; i < ids.Count; i++)
            c.Execute("UPDATE story_cards SET sort_order=@i, lane_id=@laneId WHERE id=@id", new { i, laneId, id = ids[i] }, tx);
    }

    public void SaveCard(StoryCard card)
    {
        card.UpdatedAt = Now();
        if (!StoryCardKinds.IsValid(card.Kind)) card.Kind = StoryCardKinds.Beat;
        using (var c = Open())
            c.Execute("""
                UPDATE story_cards SET kind=@Kind, title=@Title, text=@Text, color=@Color, entry_id=@EntryId, status=@Status, updated_at=@UpdatedAt
                WHERE id=@Id
                """, card);
        AfterStoryChange(card.ProjectId, card.Id);
    }

    /// <summary>Moves a card into a lane (null = unsorted) at a position.</summary>
    public void MoveCard(string cardId, string? laneId, int index)
    {
        var card = GetCard(cardId);
        if (card == null) return;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            if (card.LaneId != laneId)
            {
                var old = LaneCardIds(c, tx, card.ProjectId, card.LaneId);
                old.Remove(cardId);
                WriteCardOrder(c, tx, old, card.LaneId);
            }
            var ids = LaneCardIds(c, tx, card.ProjectId, laneId);
            ids.Remove(cardId);
            ids.Insert(Math.Clamp(index, 0, ids.Count), cardId);
            WriteCardOrder(c, tx, ids, laneId);
            tx.Commit();
        }
        AfterStoryChange(card.ProjectId, cardId);
    }

    /// <summary>Everything needed to bring a deleted card back (undo).</summary>
    public sealed record CardBackup(StoryCard Card, IReadOnlyList<BoardPlacement> Placements, IReadOnlyList<Connection> Connections);

    public CardBackup? DeleteCard(string cardId)
    {
        var card = GetCard(cardId);
        if (card == null) return null;
        CardBackup backup;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            backup = new CardBackup(card,
                c.Query<BoardPlacement>("SELECT * FROM board_items WHERE item_id=@cardId", new { cardId }, tx).ToList(),
                c.Query<Connection>("SELECT * FROM connections WHERE from_id=@cardId OR to_id=@cardId", new { cardId }, tx).ToList());
            ForgetBoardItem(c, tx, cardId);
            c.Execute("DELETE FROM item_tags WHERE item_id=@cardId", new { cardId }, tx);
            c.Execute("DELETE FROM story_cards WHERE id=@cardId", new { cardId }, tx);
            WriteCardOrder(c, tx, LaneCardIds(c, tx, card.ProjectId, card.LaneId), card.LaneId);
            tx.Commit();
        }
        AfterStoryChange(card.ProjectId, cardId);
        Raise(ChangeKind.Board, cardId, card.ProjectId);
        return backup;
    }

    public void RestoreCard(CardBackup backup)
    {
        var card = backup.Card;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            if (card.LaneId != null && c.ExecuteScalar<long>("SELECT COUNT(*) FROM story_lanes WHERE id=@LaneId", card, tx) == 0) card.LaneId = null;
            var ids = LaneCardIds(c, tx, card.ProjectId, card.LaneId);
            ids.Insert(Math.Clamp(card.SortOrder, 0, ids.Count), card.Id);
            c.Execute(CardInsert, card, tx);
            WriteCardOrder(c, tx, ids, card.LaneId);
            foreach (var p in backup.Placements)
                c.Execute("""
                    INSERT OR IGNORE INTO board_items (board_id, item_id, item_type, x, y, width, hidden)
                    SELECT @BoardId, @ItemId, @ItemType, @X, @Y, @Width, @Hidden WHERE EXISTS (SELECT 1 FROM boards WHERE id=@BoardId)
                    """, p, tx);
            foreach (var conn in backup.Connections)
                c.Execute("INSERT OR IGNORE INTO connections (id, from_id, to_id, label, created_at) VALUES (@Id, @FromId, @ToId, @Label, @CreatedAt)", conn, tx);
            tx.Commit();
        }
        AfterStoryChange(card.ProjectId, card.Id);
        Raise(ChangeKind.Board, card.Id, card.ProjectId);
    }

    public StoryCard DuplicateCard(string cardId)
    {
        var src = GetCard(cardId) ?? throw new InvalidOperationException("Card not found.");
        var copy = CreateCard(src.ProjectId, src.LaneId, src.Kind, src.Title + " (copy)", src.Text, src.SortOrder + 1);
        copy.Color = src.Color;
        copy.Status = src.Status;
        SaveCard(copy);
        return copy;
    }

    /// <summary>
    /// Turns a card into a narrative entry (story beat template) when it has outgrown the outline.
    /// The card stays and links to the entry.
    /// </summary>
    public Entry PromoteCard(string cardId)
    {
        var card = GetCard(cardId) ?? throw new InvalidOperationException("Card not found.");
        if (card.EntryId != null && GetEntry(card.EntryId) is { IsDiscarded: false } existing) return existing;
        var lane = card.LaneId != null ? GetLanes(card.ProjectId).FirstOrDefault(l => l.Id == card.LaneId) : null;
        var kind = StoryCardKinds.Get(card.Kind);
        var title = string.IsNullOrWhiteSpace(card.Title) ? kind.Name : card.Title;
        var e = CreateEntry(card.ProjectId, EntryKinds.Narrative, title, body: card.Text);
        var fields = GetFields(e.Id).ToList();
        void Set(string label, string value)
        {
            var f = fields.FirstOrDefault(x => string.Equals(x.Label, label, StringComparison.OrdinalIgnoreCase));
            if (f != null && !string.IsNullOrWhiteSpace(value)) f.Value = value;
        }
        Set("Type", kind.Name);
        Set("Act / Chapter", lane?.Title ?? "");
        e.Status = card.Status;
        SaveEntry(e, fields);
        card.EntryId = e.Id;
        SaveCard(card);
        return e;
    }

    /// <summary>Adds a template's lanes and cards after the existing ones. Returns the lanes created.</summary>
    public IReadOnlyList<StoryLane> ApplyStoryTemplate(string projectId, StoryTemplate template)
    {
        if (GetProject(projectId) == null) throw new InvalidOperationException("Project not found.");
        var created = new List<StoryLane>();
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            int laneOrder = (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM story_lanes WHERE project_id=@projectId", new { projectId }, tx);
            foreach (var l in template.Lanes)
            {
                var now = Now();
                var lane = new StoryLane { ProjectId = projectId, Title = l.Title, Color = l.Color, SortOrder = laneOrder++, CreatedAt = now, UpdatedAt = now };
                c.Execute(LaneInsert, lane, tx);
                created.Add(lane);
                int i = 0;
                foreach (var t in l.Cards)
                {
                    var card = new StoryCard
                    {
                        ProjectId = projectId, LaneId = lane.Id, Kind = t.Kind, Title = t.Title, Text = t.Text, SortOrder = i++,
                        CreatedAt = now, UpdatedAt = now,
                    };
                    c.Execute(CardInsert, card, tx);
                }
            }
            tx.Commit();
        }
        AfterStoryChange(projectId);
        return created;
    }

    /// <summary>Choices of the story flow: labelled connections between cards of the project.</summary>
    public IReadOnlyList<StoryTools.PromptChoice> GetStoryChoices(string projectId)
    {
        var ids = GetCards(projectId).Select(c => c.Id).ToList();
        return GetConnectionsAmong(ids).Select(c => new StoryTools.PromptChoice(c.FromId, c.ToId, c.Label)).ToList();
    }

    /// <summary>The prompt for "Copy for AI": project, characters, places and the outline.</summary>
    public string BuildStoryPrompt(string projectId, string instruction, string? focus = null)
    {
        var p = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        var entries = GetProjectEntries(projectId)
            .Where(e => e.Kind is EntryKinds.Character or EntryKinds.Location or EntryKinds.Prop or EntryKinds.Narrative)
            .Select(e => new StoryTools.PromptEntry(e, GetFields(e.Id)))
            .ToList();
        return StoryTools.BuildAiPrompt(instruction, p, entries, GetLanes(projectId), GetCards(projectId), GetStoryChoices(projectId), focus);
    }

    void AfterStoryChange(string? projectId, string? cardId = null)
    {
        if (projectId == null) return;
        WriteStoryMirror(GetProject(projectId));
        Raise(ChangeKind.Story, cardId, projectId);
    }

    /// <summary>Writes (or removes, when the outline is empty) "_Story.md" in the project folder.</summary>
    public void WriteStoryMirror(Project? p)
    {
        if (p == null || p.IsDiscarded || !Settings.WriteMarkdownMirror) return;
        var path = Path.Combine(ProjectDir(p), StoryMirrorFile);
        try
        {
            var lanes = GetLanes(p.Id);
            var cards = GetCards(p.Id);
            if (lanes.Count == 0 && cards.Count == 0)
            {
                TryDeleteFile(path);
                return;
            }
            var choices = GetStoryChoices(p.Id);
            var titles = cards.ToDictionary(c => c.Id, c => string.IsNullOrWhiteSpace(c.Title) ? StoryCardKinds.Get(c.Kind).Name : c.Title);
            var entryTitles = GetEntries(cards.Where(c => c.EntryId != null).Select(c => c.EntryId!)).ToDictionary(e => e.Id, e => e.Title);
            var sb = new StringBuilder();
            sb.AppendLine("---");
            sb.AppendLine($"kind: {MarkdownMirror.Quote("story")}");
            sb.AppendLine($"project: {MarkdownMirror.Quote(p.Name)}");
            sb.AppendLine($"updated: {MarkdownMirror.Quote(Clock.ToIso(Now()))}");
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine($"# {p.Name} — story outline");
            foreach (var laneId in lanes.Select(l => (string?)l.Id).Append(null))
            {
                var inLane = cards.Where(c => c.LaneId == laneId).OrderBy(c => c.SortOrder).ToList();
                var lane = lanes.FirstOrDefault(l => l.Id == laneId);
                if (lane == null && inLane.Count == 0) continue;
                sb.AppendLine().AppendLine($"## {(lane == null ? "Unsorted" : lane.Title)}");
                foreach (var card in inLane)
                {
                    var kind = StoryCardKinds.Get(card.Kind);
                    sb.AppendLine().AppendLine($"### {titles[card.Id]} · {kind.Name}");
                    if (card.EntryId != null && entryTitles.TryGetValue(card.EntryId, out var et)) sb.AppendLine($"Entry: [[{et}]]");
                    if (!string.IsNullOrWhiteSpace(card.Text)) sb.AppendLine(card.Text.TrimEnd());
                    foreach (var ch in choices.Where(x => x.FromId == card.Id && titles.ContainsKey(x.ToId)))
                        sb.AppendLine($"- {(string.IsNullOrWhiteSpace(ch.Label) ? "→" : $"*{ch.Label}* →")} {titles[ch.ToId]}");
                }
            }
            sb.AppendLine();
            sb.AppendLine("<!-- Story outline written by Build Ledger. Edit inside the app; this file is regenerated. -->");
            Directory.CreateDirectory(ProjectDir(p));
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Story mirror write failed for {p.Name}: {ex.Message}");
        }
    }
}
