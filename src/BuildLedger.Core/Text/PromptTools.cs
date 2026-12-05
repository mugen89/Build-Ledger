using System.Text;
using System.Text.RegularExpressions;
using BuildLedger.Core.Models;

namespace BuildLedger.Core.Text;

/// <summary>Helpers for AI prompts: {{variables}} and building prompts from bio fields.</summary>
public static partial class PromptTools
{
    [GeneratedRegex(@"\{\{\s*([^{}]+?)\s*\}\}")]
    private static partial Regex VariableRegex();

    public static readonly IReadOnlyList<string> KnownModels =
    [
        "Midjourney", "Stable Diffusion", "SDXL", "Flux", "DALL·E", "GPT Image", "Imagen", "Ideogram",
        "Leonardo", "Firefly", "NovelAI", "ComfyUI", "Krea", "Recraft", "Sora", "Runway", "Kling", "Veo",
        "ChatGPT", "Claude", "Gemini", "Suno", "Udio", "ElevenLabs", "Other",
    ];

    /// <summary>Distinct variable names in order of appearance.</summary>
    public static IReadOnlyList<string> Variables(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("{{")) return [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (Match m in VariableRegex().Matches(text))
        {
            var name = m.Groups[1].Value.Trim();
            if (name.Length > 0 && seen.Add(name)) list.Add(name);
        }
        return list;
    }

    public static string Fill(string? text, IReadOnlyDictionary<string, string> values)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return VariableRegex().Replace(text, m =>
        {
            var name = m.Groups[1].Value.Trim();
            foreach (var kv in values)
                if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            return m.Value;
        });
    }

    /// <summary>Prompt text plus negative / parameters in a single paste-ready string.</summary>
    public static string Compose(string prompt, PromptProps props)
    {
        var sb = new StringBuilder(prompt.Trim());
        if (!string.IsNullOrWhiteSpace(props.Parameters)) sb.Append(' ').Append(props.Parameters.Trim());
        if (!string.IsNullOrWhiteSpace(props.Negative)) sb.AppendLine().AppendLine().Append("Negative prompt: ").Append(props.Negative.Trim());
        return sb.ToString();
    }

    static readonly string[] VisualHints =
    [
        "appearance", "look", "outfit", "gear", "clothing", "palette", "color", "colour", "species", "race",
        "age", "gender", "build", "hair", "eyes", "material", "lighting", "mood", "atmosphere", "climate",
        "biome", "medium", "rendering", "technique", "style", "landmark", "size", "type", "role", "class",
        "archetype", "keywords", "composition",
    ];

    /// <summary>
    /// Builds a starting AI image prompt from an entry's bio fields, favouring visual fields.
    /// </summary>
    public static string BuildFromFields(Entry entry, IEnumerable<EntryField> fields, string? styleKeywords = null)
    {
        var kind = EntryKinds.Get(entry.Kind);
        var filled = fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToList();
        var visual = filled.Where(f => VisualHints.Any(h => f.Label.Contains(h, StringComparison.OrdinalIgnoreCase))).ToList();
        var chosen = visual.Count > 0 ? visual : filled.Take(6).ToList();

        var subject = kind.Id switch
        {
            EntryKinds.Character => "Character concept art",
            EntryKinds.Prop => "Prop design sheet",
            EntryKinds.Location => "Environment concept art",
            EntryKinds.Style => "Style reference",
            EntryKinds.Narrative => "Story illustration",
            _ => "Concept art",
        };

        var sb = new StringBuilder();
        sb.Append(subject).Append(" of ").Append(entry.Title.Trim());
        if (!string.IsNullOrWhiteSpace(entry.Summary)) sb.Append(", ").Append(OneLine(entry.Summary));
        sb.Append('.');
        foreach (var f in chosen)
            sb.Append(' ').Append(f.Label.Trim()).Append(": ").Append(OneLine(f.Value)).Append('.');
        if (!string.IsNullOrWhiteSpace(styleKeywords)) sb.Append(' ').Append(OneLine(styleKeywords));
        if (kind.Id == EntryKinds.Character) sb.Append(" Full body, clean background, high detail.");
        return sb.ToString();
    }

    /// <summary>Readable Markdown bio composed from the fields.</summary>
    public static string ComposeBio(Entry entry, IEnumerable<EntryField> fields)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Profile");
        foreach (var f in fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)))
        {
            if (f.IsMultiline || f.Value.Contains('\n'))
            {
                sb.AppendLine().AppendLine("### " + f.Label.Trim()).AppendLine(f.Value.Trim());
            }
            else
            {
                sb.AppendLine($"- **{f.Label.Trim()}:** {f.Value.Trim()}");
            }
        }
        return sb.ToString().TrimEnd();
    }

    static string OneLine(string s) => TextUtil.CollapseWhitespace(s).TrimEnd('.', ' ');
}
