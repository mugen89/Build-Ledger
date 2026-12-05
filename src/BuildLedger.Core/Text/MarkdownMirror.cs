using System.Text;
using BuildLedger.Core.Models;

namespace BuildLedger.Core.Text;

/// <summary>
/// Renders the human-readable Markdown file kept in every entry folder of the vault.
/// The output is Obsidian compatible: YAML front matter, [[wiki links]] and relative image embeds.
/// </summary>
public static class MarkdownMirror
{
    public sealed record EntryData(
        Entry Entry,
        Project? Project,
        IReadOnlyList<EntryField> Fields,
        IReadOnlyList<Tag> Tags,
        IReadOnlyList<Stamp> Stamps,
        IReadOnlyList<Asset> Assets,
        IReadOnlyList<ConnectionView> Connections,
        string? ParentTitle,
        IReadOnlyList<StoryPanel>? Panels = null);

    public static string RenderEntry(EntryData d)
    {
        var e = d.Entry;
        var kind = EntryKinds.Get(e.Kind);
        var sb = new StringBuilder();

        sb.AppendLine("---");
        Yaml(sb, "id", e.Id);
        Yaml(sb, "kind", e.Kind);
        if (kind.IsCustom) Yaml(sb, "section", kind.Plural);
        Yaml(sb, "title", e.Title);
        Yaml(sb, "status", Statuses.Get(e.Status).Name);
        if (d.Project != null) Yaml(sb, "project", d.Project.Name);
        if (d.ParentTitle != null) Yaml(sb, "parent", $"[[{d.ParentTitle}]]");
        if (e.Rating > 0) sb.AppendLine($"rating: {e.Rating}");
        if (e.IsPinned) sb.AppendLine("pinned: true");
        YamlList(sb, "tags", d.Tags.Select(t => t.Name));
        YamlList(sb, "stamps", d.Stamps.Select(s => s.Text));
        Yaml(sb, "created", Clock.ToIso(e.CreatedAt));
        Yaml(sb, "updated", Clock.ToIso(e.UpdatedAt));
        if (d.Fields.Count > 0)
        {
            sb.AppendLine("fields:");
            foreach (var f in d.Fields)
                sb.AppendLine($"  {Quote(f.Label)}: {Quote(f.Value)}");
        }
        sb.AppendLine("---");
        sb.AppendLine();

        sb.AppendLine($"# {e.Title}");
        if (!string.IsNullOrWhiteSpace(e.Summary))
        {
            sb.AppendLine();
            sb.AppendLine("> " + TextUtil.CollapseWhitespace(e.Summary));
        }

        if (e.IsPrompt)
        {
            var props = Json.ReadOrNew<PromptProps>(e.PropsJson);
            sb.AppendLine();
            sb.AppendLine("## Prompt");
            sb.AppendLine("```text");
            sb.AppendLine(e.Body.TrimEnd());
            sb.AppendLine("```");
            if (!string.IsNullOrWhiteSpace(props.Negative)) sb.AppendLine().AppendLine("**Negative:** " + props.Negative.Trim());
            if (!string.IsNullOrWhiteSpace(props.Model)) sb.AppendLine().AppendLine("**Model:** " + props.Model.Trim());
            if (!string.IsNullOrWhiteSpace(props.Parameters)) sb.AppendLine().AppendLine("**Parameters:** `" + props.Parameters.Trim() + "`");
            if (!string.IsNullOrWhiteSpace(props.Seed)) sb.AppendLine().AppendLine("**Seed:** " + props.Seed.Trim());
            if (!string.IsNullOrWhiteSpace(props.Notes)) sb.AppendLine().AppendLine("## Notes").AppendLine(props.Notes.TrimEnd());
        }
        else
        {
            var filled = d.Fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToList();
            if (filled.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(e.Kind == EntryKinds.Character ? "## Bio" : "## Details");
                foreach (var f in filled)
                {
                    if (f.IsMultiline || f.Value.Contains('\n'))
                        sb.AppendLine().AppendLine($"**{f.Label}**").AppendLine(f.Value.TrimEnd()).AppendLine();
                    else
                        sb.AppendLine($"- **{f.Label}:** {f.Value.Trim()}");
                }
            }
            if (!string.IsNullOrWhiteSpace(e.Body))
            {
                sb.AppendLine();
                sb.AppendLine("## Notes");
                sb.AppendLine(EntryNotes.ToMarkdown(e.Body, 3).TrimEnd());
            }
        }

        if (d.Connections.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Connections");
            foreach (var c in d.Connections)
            {
                var arrow = c.IsOutgoing ? "→" : "←";
                var label = string.IsNullOrWhiteSpace(c.Label) ? "" : $" *{c.Label}*";
                sb.AppendLine($"- {arrow} [[{c.OtherTitle}]]{label}");
            }
        }

        if (d.Panels is { Count: > 0 } panels)
        {
            var byId = d.Assets.Where(a => !a.IsDiscarded).ToDictionary(a => a.Id);
            sb.AppendLine();
            sb.AppendLine("## Storyboard");
            sb.AppendLine();
            sb.AppendLine($"{panels.Count} panels · {StoryTools.FormatDuration(panels.Sum(p => p.DurationMs))}");
            int n = 1;
            foreach (var p in panels)
            {
                var head = new List<string> { $"{n}" };
                if (!string.IsNullOrWhiteSpace(p.Shot)) head.Add(p.Shot.Trim());
                if (!string.IsNullOrWhiteSpace(p.Camera)) head.Add(p.Camera.Trim());
                head.Add(StoryTools.FormatSeconds(p.DurationMs));
                sb.AppendLine().AppendLine($"### {string.Join(" · ", head)}");
                if (p.AssetId != null && byId.TryGetValue(p.AssetId, out var img))
                    sb.AppendLine($"![Panel {n}]({EncodePath(img.FileRel)})");
                if (!string.IsNullOrWhiteSpace(p.Action)) sb.AppendLine().AppendLine(p.Action.TrimEnd());
                if (!string.IsNullOrWhiteSpace(p.Dialogue)) sb.AppendLine().AppendLine("> " + p.Dialogue.Trim().Replace("\n", "\n> "));
                if (!string.IsNullOrWhiteSpace(p.Sound)) sb.AppendLine().AppendLine($"*Sound:* {p.Sound.Trim()}");
                if (!string.IsNullOrWhiteSpace(p.Transition)) sb.AppendLine().AppendLine($"*Transition:* {p.Transition.Trim()}");
                if (!string.IsNullOrWhiteSpace(p.Notes)) sb.AppendLine().AppendLine($"*Notes:* {TextUtil.CollapseWhitespace(p.Notes)}");
                n++;
            }
        }

        var images = d.Assets.Where(a => !a.IsDiscarded).ToList();
        if (images.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(e.IsPrompt ? "## Results" : "## Gallery");
            foreach (var group in images.GroupBy(a => string.IsNullOrEmpty(a.Folder) ? "Files" : a.Folder))
            {
                sb.AppendLine().AppendLine($"### {group.Key}");
                foreach (var a in group)
                {
                    var rel = EncodePath(a.FileRel);
                    var caption = string.IsNullOrWhiteSpace(a.Caption) ? a.FileName : a.Caption.Trim();
                    sb.AppendLine(a.IsImage ? $"![{EscapeBrackets(caption)}]({rel})" : $"- [{EscapeBrackets(caption)}]({rel})");
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine($"<!-- {kind.Singular} mirror written by Build Ledger. Edit inside the app; this file is regenerated. -->");
        return sb.ToString();
    }

    public static string RenderProject(Project p, IReadOnlyList<Entry> entries, IReadOnlyList<Tag> tags)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");
        Yaml(sb, "id", p.Id);
        Yaml(sb, "kind", "project");
        Yaml(sb, "title", p.Name);
        YamlList(sb, "tags", tags.Select(t => t.Name));
        Yaml(sb, "created", Clock.ToIso(p.CreatedAt));
        Yaml(sb, "updated", Clock.ToIso(p.UpdatedAt));
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine($"# {p.Name}");
        if (!string.IsNullOrWhiteSpace(p.Description)) sb.AppendLine().AppendLine(p.Description.TrimEnd());
        foreach (var kind in EntryKinds.ForProject(p.Id))
        {
            var list = entries.Where(e => e.Kind == kind.Id && !e.IsDiscarded).OrderBy(e => e.SortOrder).ToList();
            if (list.Count == 0) continue;
            sb.AppendLine().AppendLine($"## {kind.Plural}");
            foreach (var e in list)
            {
                var summary = string.IsNullOrWhiteSpace(e.Summary) ? "" : " — " + TextUtil.CollapseWhitespace(e.Summary);
                sb.AppendLine($"- [[{e.Title}]]{summary}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("<!-- Project index written by Build Ledger. -->");
        return sb.ToString();
    }

    static void Yaml(StringBuilder sb, string key, string value) => sb.AppendLine($"{key}: {Quote(value)}");

    static void YamlList(StringBuilder sb, string key, IEnumerable<string> values)
    {
        var list = values.ToList();
        if (list.Count == 0) return;
        sb.AppendLine($"{key}: [{string.Join(", ", list.Select(Quote))}]");
    }

    /// <summary>Double-quoted YAML scalar with escapes.</summary>
    public static string Quote(string? s)
    {
        s ??= "";
        var sb = new StringBuilder("\"");
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.Append('"').ToString();
    }

    static string EncodePath(string rel) =>
        string.Join('/', rel.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));

    static string EscapeBrackets(string s) => s.Replace("[", "\\[").Replace("]", "\\]");
}
