using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;

namespace BuildLedger.Core;

/// <summary>
/// Renaming an entry: [[links]] are rewritten automatically (see <see cref="SaveEntry"/>). Plain-text mentions
/// ("Portrait of Kael Varn…"), titles of other entries, captions and files named after the old title are found
/// by <see cref="FindRenameReferences"/> so the user can review them, then changed by <see cref="ApplyRenameReferences"/>.
/// </summary>
public sealed partial class Ledger
{
    /// <summary>
    /// Places that still mention <paramref name="oldTitle"/> after <paramref name="renamed"/> got its new title:
    /// the entry itself, the other entries of its project, loose entries (Inbox, prompt library), sticky notes,
    /// story cards, storyboard panels, connection labels, captions and file names.
    /// Changed single names ("Varn" in "Kael Varn" → "Kael Ashborn") are reported as partial hits.
    /// </summary>
    public IReadOnlyList<RenameHit> FindRenameReferences(Entry renamed, string oldTitle, string newTitle)
    {
        oldTitle = (oldTitle ?? "").Trim();
        newTitle = (newTitle ?? "").Trim();
        var hits = new List<RenameHit>();
        if (oldTitle.Length == 0 || newTitle.Length == 0 || string.Equals(oldTitle, newTitle, StringComparison.Ordinal)) return hits;
        var partials = Mentions.ChangedNames(oldTitle, newTitle);
        string[] protect = [oldTitle, newTitle];

        void Scan(string target, string itemId, string? subId, string owner, string where, string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            int n = Mentions.Count(text, oldTitle, newTitle, ignoreCase: true, out var at);
            if (n > 0)
                hits.Add(new RenameHit($"{target}:{itemId}:{subId}:", target, itemId, subId, owner, where,
                    EntryNotes.Readable(TextUtil.LineAround(text, at, 120)), oldTitle, newTitle, n, IsPartial: false));
            foreach (var (from, to) in partials)
            {
                int m = Mentions.Count(text, from, to, ignoreCase: false, out var at2, protect);
                if (m > 0)
                    hits.Add(new RenameHit($"{target}:{itemId}:{subId}:{from}", target, itemId, subId, owner, where,
                        EntryNotes.Readable(TextUtil.LineAround(text, at2, 120)), from, to, m, IsPartial: true));
            }
        }

        var project = renamed.ProjectId != null ? GetProject(renamed.ProjectId) : null;
        var scope = GetAllActiveEntries()
            .Where(e => e.ProjectId == null || e.ProjectId == renamed.ProjectId)
            .OrderBy(e => e.Id == renamed.Id ? 0 : e.ParentId == renamed.Id ? 1 : 2)
            .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        foreach (var e in scope)
        {
            var self = e.Id == renamed.Id;
            if (!self) Scan(RenameTargets.EntryTitle, e.Id, null, e.Title, "Title", e.Title);
            Scan(RenameTargets.EntrySummary, e.Id, null, e.Title, "Summary", e.Summary);
            Scan(RenameTargets.EntryBody, e.Id, null, e.Title, e.IsPrompt ? "Prompt" : "Notes", e.Body);
            var section = e.Kind == EntryKinds.Character ? "Bio" : "Details";
            foreach (var f in GetFields(e.Id))
                Scan(RenameTargets.EntryField, e.Id, f.Id, e.Title, $"{section} · {f.Label}", f.Value);
            if (e.IsPrompt)
            {
                var props = Json.ReadOrNew<PromptProps>(e.PropsJson);
                Scan(RenameTargets.PromptNegative, e.Id, null, e.Title, "Negative prompt", props.Negative);
                Scan(RenameTargets.PromptNotes, e.Id, null, e.Title, "Prompt notes", props.Notes);
            }
        }

        using (var c = Open())
        {
            var scopeIds = scope.Select(e => e.Id).ToList();
            var titles = scope.ToDictionary(e => e.Id, e => e.Title);

            foreach (var p in c.Query<StoryPanel>("SELECT * FROM story_panels WHERE entry_id IN @scopeIds ORDER BY entry_id, sort_order", new { scopeIds }))
            {
                var text = string.Join("\n", new[] { p.Action, p.Dialogue, p.Sound, p.Notes }.Where(s => !string.IsNullOrWhiteSpace(s)));
                Scan(RenameTargets.Panel, p.Id, null, titles.GetValueOrDefault(p.EntryId, ""), $"Storyboard · panel {p.SortOrder + 1}", text);
            }

            var ownedAssets = c.Query<Asset>("SELECT * FROM assets WHERE discarded_at IS NULL AND (entry_id IN @scopeIds OR (entry_id IS NULL AND project_id=@pid))",
                new { scopeIds, pid = project?.Id }).ToList();
            foreach (var a in ownedAssets)
                Scan(RenameTargets.AssetCaption, a.Id, null, a.EntryId != null ? titles.GetValueOrDefault(a.EntryId, "") : project?.Name ?? "",
                    $"Caption · {a.FileName}", a.Caption);

            // Files named after the old title (e.g. imported with the {entry} name pattern).
            var oldStem = Vault.SafeName(oldTitle);
            var newStem = Vault.SafeName(newTitle);
            if (!string.Equals(oldStem, newStem, StringComparison.Ordinal))
            {
                foreach (var a in ownedAssets.Where(a => a.EntryId == renamed.Id))
                {
                    var stem = Path.GetFileNameWithoutExtension(a.FileName);
                    var renamedStem = Mentions.Replace(stem, oldStem, newStem, ignoreCase: true, out var n);
                    if (n == 0 || renamedStem == stem) continue;
                    var to = renamedStem + Path.GetExtension(a.FileName);
                    hits.Add(new RenameHit($"{RenameTargets.AssetFile}:{a.Id}", RenameTargets.AssetFile, a.Id, null, renamed.Title,
                        a.Folder.Length > 0 ? $"File · {a.Folder}" : "File", $"{a.FileName} → {to}", a.FileName, to, 1, IsPartial: false));
                }
            }

            if (project != null)
            {
                var boards = c.Query<Board>("SELECT * FROM boards WHERE project_id=@Id", project).ToDictionary(b => b.Id, b => b.Title);
                foreach (var n in c.Query<BoardNote>("SELECT * FROM board_notes WHERE project_id=@Id", project))
                    Scan(RenameTargets.BoardNote, n.Id, null, n.BoardId != null ? boards.GetValueOrDefault(n.BoardId, "Board") : "Board", "Sticky note", n.Text);

                foreach (var card in c.Query<StoryCard>("SELECT * FROM story_cards WHERE project_id=@Id ORDER BY sort_order", project))
                {
                    var name = string.IsNullOrWhiteSpace(card.Title) ? StoryCardKinds.Get(card.Kind).Name : card.Title;
                    Scan(RenameTargets.CardTitle, card.Id, null, name, "Story card title", card.Title);
                    Scan(RenameTargets.CardText, card.Id, null, name, "Story card", card.Text);
                }
            }

            var itemIds = scopeIds.ToList();
            if (project != null)
            {
                itemIds.AddRange(c.Query<string>("SELECT id FROM board_notes WHERE project_id=@Id", project));
                itemIds.AddRange(c.Query<string>("SELECT id FROM story_cards WHERE project_id=@Id", project));
            }
            foreach (var conn in c.Query<Connection>("SELECT * FROM connections WHERE label <> '' AND (from_id IN @itemIds OR to_id IN @itemIds)", new { itemIds }))
            {
                var label = $"{titles.GetValueOrDefault(conn.FromId, "…")} → {titles.GetValueOrDefault(conn.ToId, "…")}";
                Scan(RenameTargets.Connection, conn.Id, null, label, "Connection label", conn.Label);
            }
        }
        return hits;
    }

    /// <summary>Applies reviewed rename hits. Entry titles that change rename those entries too (folders, links).</summary>
    public RenameApplyResult ApplyRenameReferences(IEnumerable<RenameHit> selected)
    {
        var hits = selected.OrderBy(h => h.IsPartial).ToList();
        int changed = 0, failed = 0;

        static string Apply(string? text, RenameHit h) =>
            Mentions.Replace(text, h.From, h.To, ignoreCase: !h.IsPartial, out _);

        void Try(int count, Action action)
        {
            try { action(); changed += count; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Log.Warn($"Rename reference not updated: {ex.Message}");
                failed += count;
            }
        }

        string[] entryTargets =
        [
            RenameTargets.EntryTitle, RenameTargets.EntrySummary, RenameTargets.EntryBody, RenameTargets.EntryField,
            RenameTargets.PromptNegative, RenameTargets.PromptNotes,
        ];
        foreach (var g in hits.Where(h => entryTargets.Contains(h.Target)).GroupBy(h => h.ItemId))
        {
            Try(g.Count(), () =>
            {
                var e = GetEntry(g.Key);
                if (e == null || e.IsDiscarded) throw new InvalidOperationException("The entry is gone.");
                var fields = GetFields(e.Id).ToList();
                var props = e.IsPrompt ? Json.ReadOrNew<PromptProps>(e.PropsJson) : null;
                var title = e.Title;
                foreach (var h in g)
                {
                    switch (h.Target)
                    {
                        case RenameTargets.EntryTitle: title = Apply(title, h); break;
                        case RenameTargets.EntrySummary: e.Summary = Apply(e.Summary, h); break;
                        case RenameTargets.EntryBody: e.Body = Apply(e.Body, h); break;
                        case RenameTargets.EntryField:
                            if (fields.FirstOrDefault(f => f.Id == h.SubId) is { } field) field.Value = Apply(field.Value, h);
                            break;
                        case RenameTargets.PromptNegative: if (props != null) props.Negative = Apply(props.Negative, h); break;
                        case RenameTargets.PromptNotes: if (props != null) props.Notes = Apply(props.Notes, h); break;
                    }
                }
                if (props != null) e.PropsJson = Json.Write(props);
                if (!string.IsNullOrWhiteSpace(title)) e.Title = title.Trim();
                SaveEntry(e, fields, touch: false);
            });
        }

        foreach (var h in hits.Where(h => h.Target == RenameTargets.BoardNote))
        {
            Try(1, () =>
            {
                var n = GetBoardNote(h.ItemId) ?? throw new InvalidOperationException("The note is gone.");
                n.Text = Apply(n.Text, h);
                UpdateBoardNote(n);
            });
        }
        if (hits.Any(h => h.Target == RenameTargets.BoardNote)) Raise(ChangeKind.Board);

        foreach (var g in hits.Where(h => h.Target is RenameTargets.CardTitle or RenameTargets.CardText).GroupBy(h => h.ItemId))
        {
            Try(g.Count(), () =>
            {
                var card = GetCard(g.Key) ?? throw new InvalidOperationException("The card is gone.");
                foreach (var h in g)
                {
                    if (h.Target == RenameTargets.CardTitle) card.Title = Apply(card.Title, h);
                    else card.Text = Apply(card.Text, h);
                }
                SaveCard(card);
            });
        }

        foreach (var g in hits.Where(h => h.Target == RenameTargets.Panel).GroupBy(h => h.ItemId))
        {
            Try(g.Count(), () =>
            {
                var p = GetPanel(g.Key) ?? throw new InvalidOperationException("The panel is gone.");
                foreach (var h in g)
                {
                    p.Action = Apply(p.Action, h);
                    p.Dialogue = Apply(p.Dialogue, h);
                    p.Sound = Apply(p.Sound, h);
                    p.Notes = Apply(p.Notes, h);
                }
                SavePanel(p);
            });
        }

        foreach (var h in hits.Where(h => h.Target == RenameTargets.Connection))
        {
            Try(1, () =>
            {
                Connection? conn;
                using (var c = Open()) conn = c.QuerySingleOrDefault<Connection>("SELECT * FROM connections WHERE id=@ItemId", h);
                if (conn == null) throw new InvalidOperationException("The connection is gone.");
                UpdateConnectionLabel(conn.Id, Apply(conn.Label, h));
            });
        }

        foreach (var g in hits.Where(h => h.Target == RenameTargets.AssetCaption).GroupBy(h => h.ItemId))
        {
            Try(g.Count(), () =>
            {
                var a = GetAsset(g.Key) ?? throw new InvalidOperationException("The file is gone.");
                foreach (var h in g) a.Caption = Apply(a.Caption, h);
                SaveAsset(a);
                TouchOwnerMirror(a);
            });
        }

        foreach (var h in hits.Where(h => h.Target == RenameTargets.AssetFile))
        {
            Try(1, () =>
            {
                var a = GetAsset(h.ItemId) ?? throw new InvalidOperationException("The file is gone.");
                var oldName = a.FileName;
                var newName = RenameAssetFile(a, Path.GetFileNameWithoutExtension(h.To));
                if (a.EntryId != null && !string.Equals(oldName, newName, StringComparison.Ordinal)) RewriteEmbeds(a.EntryId, oldName, newName);
            });
        }
        return new RenameApplyResult(changed, failed);
    }

    /// <summary>Points ![[old.png]] embeds of an entry at a renamed file.</summary>
    void RewriteEmbeds(string entryId, string oldName, string newName)
    {
        var e = GetEntry(entryId);
        if (e == null) return;
        string Fix(string? text) => string.IsNullOrEmpty(text) ? text ?? "" :
            text.Replace("![[" + oldName + "]]", "![[" + newName + "]]", StringComparison.OrdinalIgnoreCase)
                .Replace("![[" + oldName + "|", "![[" + newName + "|", StringComparison.OrdinalIgnoreCase);
        var fields = GetFields(e.Id).ToList();
        var body = Fix(e.Body);
        var summary = Fix(e.Summary);
        bool changed = body != e.Body || summary != e.Summary;
        foreach (var f in fields)
        {
            var v = Fix(f.Value);
            if (v != f.Value) { f.Value = v; changed = true; }
        }
        if (!changed) return;
        e.Body = body;
        e.Summary = summary;
        SaveEntry(e, fields, touch: false);
    }

    /// <summary>
    /// [[links]] to a renamed title inside sticky notes, story cards and storyboard panels of the project.
    /// Returns the number of items changed.
    /// </summary>
    int RewriteLinksOutsideEntries(string? projectId, string oldTitle, string newTitle)
    {
        if (projectId == null) return 0;
        int count = 0;
        List<BoardNote> notes;
        List<StoryCard> cards;
        List<StoryPanel> panels;
        using (var c = Open())
        {
            notes = c.Query<BoardNote>("SELECT * FROM board_notes WHERE project_id=@projectId AND text LIKE '%[[%'", new { projectId }).ToList();
            cards = c.Query<StoryCard>("SELECT * FROM story_cards WHERE project_id=@projectId AND (text LIKE '%[[%' OR title LIKE '%[[%')", new { projectId }).ToList();
            panels = c.Query<StoryPanel>("""
                SELECT p.* FROM story_panels p JOIN entries e ON e.id = p.entry_id
                WHERE e.project_id=@projectId AND (p.action LIKE '%[[%' OR p.dialogue LIKE '%[[%' OR p.notes LIKE '%[[%' OR p.sound LIKE '%[[%')
                """, new { projectId }).ToList();
        }
        foreach (var n in notes)
        {
            var text = WikiLinks.RenameTarget(n.Text, oldTitle, newTitle, out var k);
            if (k == 0) continue;
            n.Text = text;
            UpdateBoardNote(n);
            count++;
        }
        foreach (var card in cards)
        {
            card.Title = WikiLinks.RenameTarget(card.Title, oldTitle, newTitle, out var a);
            card.Text = WikiLinks.RenameTarget(card.Text, oldTitle, newTitle, out var b);
            if (a + b == 0) continue;
            SaveCard(card);
            count++;
        }
        foreach (var p in panels)
        {
            int k = 0;
            p.Action = WikiLinks.RenameTarget(p.Action, oldTitle, newTitle, out var x); k += x;
            p.Dialogue = WikiLinks.RenameTarget(p.Dialogue, oldTitle, newTitle, out x); k += x;
            p.Notes = WikiLinks.RenameTarget(p.Notes, oldTitle, newTitle, out x); k += x;
            p.Sound = WikiLinks.RenameTarget(p.Sound, oldTitle, newTitle, out x); k += x;
            if (k == 0) continue;
            SavePanel(p);
            count++;
        }
        if (notes.Count > 0) Raise(ChangeKind.Board, null, projectId);
        return count;
    }
}
