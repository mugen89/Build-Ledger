using System.Text.RegularExpressions;

namespace BuildLedger.Core.Text;

/// <summary>
/// Plain-text mentions of a name ("Kael Varn rides out"), matched as whole words. Text inside [[links]],
/// ![[embeds]] and Markdown link targets is left alone: links are rewritten separately.
/// </summary>
public static partial class Mentions
{
    [GeneratedRegex(@"!?\[\[[^\[\]\r\n]*\]\]|\]\([^)\r\n]*\)")]
    private static partial Regex ProtectedRegex();

    static Regex Pattern(string term, bool ignoreCase) =>
        new(@"(?<![\p{L}\p{N}_])" + Regex.Escape(term) + @"(?![\p{L}\p{N}_])",
            ignoreCase ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant : RegexOptions.CultureInvariant);

    static List<(int Start, int End)> ProtectedSpans(string text, IEnumerable<string>? protect)
    {
        var spans = new List<(int, int)>();
        foreach (Match m in ProtectedRegex().Matches(text)) spans.Add((m.Index, m.Index + m.Length));
        if (protect != null)
        {
            foreach (var term in protect)
            {
                if (string.IsNullOrWhiteSpace(term)) continue;
                foreach (Match m in Pattern(term, ignoreCase: true).Matches(text)) spans.Add((m.Index, m.Index + m.Length));
            }
        }
        return spans;
    }

    static bool Inside(List<(int Start, int End)> spans, int index, int length) =>
        spans.Any(s => index < s.End && index + length > s.Start);

    /// <summary>
    /// Counts mentions of <paramref name="term"/> that would change when replaced by <paramref name="replacement"/>
    /// (so a case-only rename does not count text that is already right).
    /// </summary>
    public static int Count(string? text, string term, string replacement, bool ignoreCase, out int firstIndex, IEnumerable<string>? protect = null)
    {
        firstIndex = -1;
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(term)) return 0;
        if (text.IndexOf(term, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) < 0) return 0;
        var spans = ProtectedSpans(text, protect);
        int n = 0;
        foreach (Match m in Pattern(term, ignoreCase).Matches(text))
        {
            if (Inside(spans, m.Index, m.Length) || string.Equals(m.Value, replacement, StringComparison.Ordinal)) continue;
            if (n++ == 0) firstIndex = m.Index;
        }
        return n;
    }

    public static string Replace(string? text, string term, string replacement, bool ignoreCase, out int count, IEnumerable<string>? protect = null)
    {
        count = 0;
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(term)) return text ?? "";
        if (text.IndexOf(term, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) < 0) return text;
        var spans = ProtectedSpans(text, protect);
        int n = 0;
        var result = Pattern(term, ignoreCase).Replace(text, m =>
        {
            if (Inside(spans, m.Index, m.Length) || string.Equals(m.Value, replacement, StringComparison.Ordinal)) return m.Value;
            n++;
            return replacement;
        });
        count = n;
        return result;
    }

    static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "of", "and", "or", "in", "on", "at", "to", "for", "from", "with", "by", "de", "la", "le", "von", "van",
        "act", "part", "chapter", "scene", "book", "new", "old", "copy", "draft", "prompt", "sir", "lady", "lord", "king", "queen",
    };

    [GeneratedRegex(@"[\p{L}\p{N}'’]+")]
    private static partial Regex WordRegex();

    /// <summary>
    /// Single words that changed between two titles of the same length ("Kael Varn" → "Kael Ashborn": Varn → Ashborn),
    /// limited to capitalized names, so stand-alone uses ("Varn's sword") can be offered too.
    /// </summary>
    public static IReadOnlyList<(string From, string To)> ChangedNames(string oldTitle, string newTitle)
    {
        var a = WordRegex().Matches(oldTitle).Select(m => m.Value).ToArray();
        var b = WordRegex().Matches(newTitle).Select(m => m.Value).ToArray();
        if (a.Length < 2 || a.Length != b.Length) return [];
        var list = new List<(string, string)>();
        for (int i = 0; i < a.Length; i++)
        {
            if (string.Equals(a[i], b[i], StringComparison.Ordinal)) continue;
            if (a[i].Length < 3 || !char.IsUpper(a[i][0]) || StopWords.Contains(a[i])) continue;
            if (b.Contains(a[i], StringComparer.Ordinal)) continue;
            list.Add((a[i], b[i]));
        }
        return list;
    }
}
