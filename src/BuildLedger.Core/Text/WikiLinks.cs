using System.Text.RegularExpressions;

namespace BuildLedger.Core.Text;

/// <summary>
/// Obsidian style links: [[Target]], [[Target|Alias]], [[Target#Heading]] and embeds ![[file.png]].
/// </summary>
public static partial class WikiLinks
{
    [GeneratedRegex(@"(!?)\[\[([^\[\]\r\n]+?)\]\]")]
    private static partial Regex LinkRegex();

    public readonly record struct LinkMatch(int Index, int Length, string Target, string? Heading, string? Alias, bool IsEmbed)
    {
        public string Display => string.IsNullOrWhiteSpace(Alias) ? Target : Alias!;
    }

    public static IReadOnlyList<LinkMatch> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("[[")) return [];
        var list = new List<LinkMatch>();
        foreach (Match m in LinkRegex().Matches(text))
        {
            var (target, heading, alias) = SplitInner(m.Groups[2].Value);
            if (target.Length == 0) continue;
            list.Add(new LinkMatch(m.Index, m.Length, target, heading, alias, m.Groups[1].Value == "!"));
        }
        return list;
    }

    static (string Target, string? Heading, string? Alias) SplitInner(string inner)
    {
        string? alias = null;
        int pipe = inner.IndexOf('|');
        if (pipe >= 0)
        {
            alias = inner[(pipe + 1)..].Trim();
            inner = inner[..pipe];
        }
        string? heading = null;
        int hash = inner.IndexOf('#');
        if (hash >= 0)
        {
            heading = inner[(hash + 1)..].Trim();
            inner = inner[..hash];
        }
        return (inner.Trim(), heading, alias);
    }

    /// <summary>Normalized key used to match link targets with entry titles.</summary>
    public static string Normalize(string? s) => TextUtil.CollapseWhitespace(s).ToLowerInvariant();

    /// <summary>Distinct normalized targets of all non-embed links in the given texts.</summary>
    public static IReadOnlyList<(string Key, string Text)> Targets(params string?[] texts)
    {
        var seen = new HashSet<string>();
        var result = new List<(string, string)>();
        foreach (var t in texts)
        {
            foreach (var m in Parse(t))
            {
                if (m.IsEmbed) continue;
                var key = Normalize(m.Target);
                if (key.Length == 0 || !seen.Add(key)) continue;
                result.Add((key, m.Target));
            }
        }
        return result;
    }

    /// <summary>Rewrites links pointing to <paramref name="oldTitle"/> so they point to <paramref name="newTitle"/>.</summary>
    public static string RenameTarget(string? text, string oldTitle, string newTitle, out int replaced)
    {
        replaced = 0;
        if (string.IsNullOrEmpty(text) || !text.Contains("[[")) return text ?? "";
        var oldKey = Normalize(oldTitle);
        int count = 0;
        var result = LinkRegex().Replace(text, m =>
        {
            if (m.Groups[1].Value == "!") return m.Value;
            var (target, heading, alias) = SplitInner(m.Groups[2].Value);
            if (Normalize(target) != oldKey) return m.Value;
            count++;
            var rebuilt = newTitle
                + (heading != null ? "#" + heading : "")
                + (alias != null ? "|" + alias : "");
            return "[[" + rebuilt + "]]";
        });
        replaced = count;
        return result;
    }

    [GeneratedRegex(@"(?<head>!?\[[^\]\r\n]*\]\()(?<url>[^)\s]+)(?<tail>\))")]
    private static partial Regex MarkdownLinkRegex();

    /// <summary>
    /// Rewrites embeds and links to a file that was renamed: <c>![[old.png]]</c>, <c>[[Art/old.png|alias]]</c> and
    /// <c>![alt](Art/old%20name.png)</c>. A link keeps its form: a bare file name stays bare, a path stays a path.
    /// </summary>
    public static string RenameFile(string? text, string oldRel, string newRel, out int replaced)
    {
        replaced = 0;
        if (string.IsNullOrEmpty(text)) return text ?? "";
        oldRel = oldRel.Replace('\\', '/');
        newRel = newRel.Replace('\\', '/');
        var oldName = oldRel[(oldRel.LastIndexOf('/') + 1)..];
        var newName = newRel[(newRel.LastIndexOf('/') + 1)..];
        if (oldName.Length == 0 || newName.Length == 0) return text;

        string? Map(string target)
        {
            var t = target.Trim().Replace('\\', '/');
            if (string.Equals(t, oldRel, StringComparison.OrdinalIgnoreCase)) return newRel;
            if (string.Equals(t, oldName, StringComparison.OrdinalIgnoreCase)) return newName;
            return null;
        }

        int count = 0;
        var result = text;
        if (result.Contains("[["))
            result = LinkRegex().Replace(result, m =>
            {
                var (target, heading, alias) = SplitInner(m.Groups[2].Value);
                if (Map(target) is not { } mapped) return m.Value;
                count++;
                return m.Groups[1].Value + "[[" + mapped + (heading != null ? "#" + heading : "") + (alias != null ? "|" + alias : "") + "]]";
            });
        if (result.Contains("]("))
            result = MarkdownLinkRegex().Replace(result, m =>
            {
                var url = m.Groups["url"].Value;
                bool escaped = url.Contains("%20");
                if (Map(escaped ? url.Replace("%20", " ") : url) is not { } mapped) return m.Value;
                count++;
                // A Markdown link cannot hold a plain space: spaces are always written as %20.
                return m.Groups["head"].Value + mapped.Replace(" ", "%20") + m.Groups["tail"].Value;
            });
        replaced = count;
        return result;
    }

    /// <summary>The link that contains the character at <paramref name="index"/>, if any.</summary>
    public static LinkMatch? LinkAt(string? text, int index)
    {
        foreach (var m in Parse(text))
            if (index >= m.Index && index <= m.Index + m.Length) return m;
        return null;
    }

    /// <summary>
    /// If the caret is inside an unfinished link ("[[Her|"), returns the index of "[[" and the
    /// partial text typed so far. Used for autocomplete.
    /// </summary>
    public static (int Start, string Partial)? PartialAtCaret(string? text, int caret)
    {
        if (string.IsNullOrEmpty(text) || caret < 2 || caret > text.Length) return null;
        int lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var segment = text[lineStart..caret];
        int open = segment.LastIndexOf("[[", StringComparison.Ordinal);
        if (open < 0) return null;
        var partial = segment[(open + 2)..];
        if (partial.IndexOfAny(['[', ']', '|', '#']) >= 0) return null;
        if (partial.Length > 80) return null;
        return (lineStart + open, partial);
    }
}
