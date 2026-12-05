using System.Text;
using System.Text.RegularExpressions;

namespace BuildLedger.Core.Text;

/// <summary>
/// An entry can hold several notes, each with an optional title. They live together in the entry's Markdown
/// body, so [[links]], search, renames, history and the vault mirror cover every note. A marker line, which
/// Markdown viewers do not show, starts each note:
/// <code>
/// &lt;!-- § Backstory --&gt;
/// Raised in the ash of Duskhollow…
///
/// &lt;!-- § --&gt;
/// A note without a title.
/// </code>
/// The marker holds no word, so renaming an entry, searching or filtering never matches it.
/// A body without markers is a single untitled note (notes were stored that way before), and a single
/// untitled note is stored as plain text again.
/// </summary>
public static partial class EntryNotes
{
    public sealed record Note(string Title, string Text);

    /// <summary>A whole marker line; the title runs to the last <c>--&gt;</c>.</summary>
    [GeneratedRegex(@"^[ \t]*<!--[ \t]*§[ \t]*(?<title>.*?)[ \t]*-->[ \t]*$")]
    private static partial Regex MarkerRegex();

    public static bool IsMarker(string? line) => line != null && MarkerRegex().IsMatch(line.TrimEnd('\r', '\n'));

    /// <summary>A marker line as it reads, its title; any other line as it is.</summary>
    public static string Readable(string line) =>
        MarkerRegex().Match(line.TrimEnd('\r', '\n')) is { Success: true } m ? m.Groups["title"].Value.Trim() : line;

    /// <summary>The notes of <paramref name="body"/>, in order. Empty or blank bodies have none.</summary>
    public static IReadOnlyList<Note> Parse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return [];
        var markers = Markers(body);
        if (markers.Count == 0) return [new Note("", body)];

        var notes = new List<Note>();
        var lead = body[..markers[0].Start];
        if (!string.IsNullOrWhiteSpace(lead)) notes.Add(new Note("", TrimEdges(lead)));
        for (int i = 0; i < markers.Count; i++)
        {
            int from = markers[i].End, to = i + 1 < markers.Count ? markers[i + 1].Start : body.Length;
            notes.Add(new Note(markers[i].Title, TrimEdges(body[from..to])));
        }
        return notes;
    }

    /// <summary>
    /// The body that holds <paramref name="notes"/>. Notes with neither a title nor text are left out, and a
    /// single untitled note is its text alone.
    /// </summary>
    public static string Serialize(IEnumerable<Note> notes)
    {
        var kept = notes.Where(n => !string.IsNullOrWhiteSpace(n.Title) || !string.IsNullOrWhiteSpace(n.Text)).ToList();
        if (kept.Count == 0) return "";
        if (kept.Count == 1 && string.IsNullOrWhiteSpace(kept[0].Title)) return kept[0].Text;
        // Keep the line endings the text already uses (a WPF text box writes \r\n).
        var nl = kept.Any(n => n.Text.Contains("\r\n", StringComparison.Ordinal)) ? "\r\n" : "\n";
        var sb = new StringBuilder();
        foreach (var n in kept)
        {
            if (sb.Length > 0) sb.Append(nl).Append(nl);
            var title = CleanTitle(n.Title);
            sb.Append(title.Length == 0 ? "<!-- § -->" : $"<!-- § {title} -->");
            var text = n.Text.TrimEnd();
            if (text.Length > 0) sb.Append(nl).Append(text);
        }
        return sb.ToString();
    }

    /// <summary>
    /// The notes as ordinary Markdown for reading (the vault mirror, a history snapshot, a pulled-out sheet):
    /// a titled note under a heading of <paramref name="headingLevel"/>, a later untitled one after a rule.
    /// A body without markers comes back unchanged.
    /// </summary>
    public static string ToMarkdown(string? body, int headingLevel = 3)
    {
        if (string.IsNullOrEmpty(body) || Markers(body).Count == 0) return body ?? "";
        var nl = body.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var hashes = new string('#', Math.Clamp(headingLevel, 1, 6));
        var sb = new StringBuilder();
        foreach (var n in Parse(body).Where(n => n.Title.Length > 0 || n.Text.Length > 0))
        {
            bool first = sb.Length == 0;
            if (!first) sb.Append(nl).Append(nl);
            var head = n.Title.Length > 0 ? $"{hashes} {n.Title}" : first ? "" : "---";
            sb.Append(head);
            if (n.Text.Length == 0) continue;
            if (head.Length > 0) sb.Append(nl).Append(nl);
            sb.Append(n.Text);
        }
        return sb.ToString();
    }

    /// <summary>
    /// The start of <paramref name="markdown"/> as plain text on one line, for a list or a card. Marks at the start
    /// of a line (headings, quotes, bullets, task boxes), rules and note markers are left out.
    /// </summary>
    public static string Preview(string? markdown, int max = 160, bool firstLineOnly = false)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var sb = new StringBuilder();
        int pos = 0;
        while (pos < markdown.Length && sb.Length < max)
        {
            int nl = markdown.IndexOf('\n', pos);
            var raw = markdown[pos..(nl < 0 ? markdown.Length : nl)];
            pos = nl < 0 ? markdown.Length : nl + 1;
            if (IsMarker(raw)) continue;
            var line = raw.Trim().TrimStart('#', '>', '-', '*', '+', ' ', '\t');
            if (line.StartsWith("[ ]", StringComparison.Ordinal) || line.StartsWith("[x]", StringComparison.OrdinalIgnoreCase)) line = line[3..];
            line = line.Trim();
            if (line.Length == 0) continue;
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(line);
            if (firstLineOnly) break;
        }
        return TextUtil.Truncate(TextUtil.CollapseWhitespace(sb.ToString()), max);
    }

    /// <summary>A title as it is stored: one line, trimmed, and never ending its marker early.</summary>
    public static string CleanTitle(string? title) => TextUtil.CollapseWhitespace(title).Replace("-->", "->", StringComparison.Ordinal);

    readonly record struct Marker(int Start, int End, string Title);

    /// <summary>Marker lines of <paramref name="body"/>: where each starts, where the next line starts, its title.</summary>
    static List<Marker> Markers(string body)
    {
        var list = new List<Marker>();
        if (!body.Contains("<!--", StringComparison.Ordinal)) return list;
        int pos = 0;
        while (pos < body.Length)
        {
            int nl = body.IndexOf('\n', pos);
            int lineEnd = nl < 0 ? body.Length : nl;
            int next = nl < 0 ? body.Length : nl + 1;
            var m = MarkerRegex().Match(body[pos..lineEnd].TrimEnd('\r'));
            if (m.Success) list.Add(new Marker(pos, next, m.Groups["title"].Value.Trim()));
            pos = next;
        }
        return list;
    }

    /// <summary>Drops blank lines before the text (an indented first line keeps its indent) and whitespace after it.</summary>
    static string TrimEdges(string s)
    {
        int start = 0;
        while (true)
        {
            int nl = s.IndexOf('\n', start);
            if (nl < 0 || !string.IsNullOrWhiteSpace(s[start..nl])) break;
            start = nl + 1;
        }
        return s[start..].TrimEnd();
    }
}
