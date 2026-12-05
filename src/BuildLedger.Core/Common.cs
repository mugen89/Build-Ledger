using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuildLedger.Core;

/// <summary>Identifier helpers. Ids are 32-char lowercase hex GUIDs stored as TEXT.</summary>
public static class Ids
{
    public static string New() => Guid.NewGuid().ToString("N");
}

/// <summary>Time helpers. All timestamps are stored as Unix milliseconds (UTC).</summary>
public static class Clock
{
    public static Func<DateTimeOffset> UtcNowProvider { get; set; } = () => DateTimeOffset.UtcNow;

    public static long NowMs() => UtcNowProvider().ToUnixTimeMilliseconds();

    public static DateTime ToLocal(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;

    public static string ToIso(long ms) => ToLocal(ms).ToString("yyyy-MM-ddTHH:mm:ss");
}

public static class Json
{
    public static readonly JsonSerializerOptions Indented = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static readonly JsonSerializerOptions Compact = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static T ReadOrNew<T>(string? json) where T : new()
    {
        if (string.IsNullOrWhiteSpace(json)) return new T();
        try { return JsonSerializer.Deserialize<T>(json, Compact) ?? new T(); }
        catch (JsonException) { return new T(); }
    }

    public static string Write<T>(T value, bool indented = false) =>
        JsonSerializer.Serialize(value, indented ? Indented : Compact);
}

public static class TextUtil
{
    /// <summary>Collapses runs of whitespace to single spaces and trims.</summary>
    public static string CollapseWhitespace(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>Stable (process independent) 32-bit FNV-1a hash, used for deterministic colors.</summary>
    public static uint StableHash(string s)
    {
        uint h = 2166136261;
        foreach (var ch in s)
        {
            h ^= ch;
            h *= 16777619;
        }
        return h;
    }

    public static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length <= max ? s : s[..Math.Max(0, max - 1)].TrimEnd() + "…";
    }

    public static int WordCount(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        int count = 0; bool inWord = false;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch)) { inWord = false; }
            else if (!inWord) { inWord = true; count++; }
        }
        return count;
    }

    /// <summary>Returns the line of <paramref name="text"/> containing <paramref name="index"/>, trimmed.</summary>
    public static string LineAround(string text, int index, int max = 140)
    {
        if (string.IsNullOrEmpty(text)) return "";
        index = Math.Clamp(index, 0, text.Length - 1);
        int start = text.LastIndexOf('\n', index) + 1;
        int end = text.IndexOf('\n', index);
        if (end < 0) end = text.Length;
        var line = text[start..end].Trim();
        if (line.Length <= max) return line;
        // centre the window on the index
        int rel = index - start;
        int from = Math.Clamp(rel - max / 2, 0, Math.Max(0, line.Length - max));
        var cut = line.Substring(from, Math.Min(max, line.Length - from));
        return (from > 0 ? "…" : "") + cut + (from + max < line.Length ? "…" : "");
    }
}
