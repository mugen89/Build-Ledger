using System.Globalization;
using System.Text.RegularExpressions;

namespace BuildLedger.Core.Text;

/// <summary>Values available to stamp and file-name templates.</summary>
public sealed class TokenContext
{
    public DateTime Now { get; init; } = DateTime.Now;
    public string User { get; init; } = "";
    public string Project { get; init; } = "";
    public string Entry { get; init; } = "";
    public string Kind { get; init; } = "";
    public string File { get; init; } = "";
    public string Original { get; init; } = "";
    public string Collection { get; init; } = "";
    public int Counter { get; init; } = 1;
    public string DateFormat { get; init; } = "yyyy-MM-dd";
    public string TimeFormat { get; init; } = "HH:mm";
}

/// <summary>
/// Expands tokens such as {date}, {time:HH-mm}, {user}, {project}, {entry}, {n:000}.
/// Use {{ and }} for literal braces. Unknown tokens are left untouched.
/// </summary>
public static partial class TokenFormatter
{
    [GeneratedRegex(@"\{([a-zA-Z]+)(?::([^{}]*))?\}")]
    private static partial Regex TokenRegex();

    public static readonly IReadOnlyList<(string Token, string Description)> Help =
    [
        ("{date}", "Date using your date format (or {date:dd.MM.yyyy})"),
        ("{time}", "Time using your time format (or {time:HH-mm-ss})"),
        ("{datetime}", "Date and time"),
        ("{year} {month} {day}", "Parts of today's date"),
        ("{weekday}", "Day name, e.g. Monday"),
        ("{week}", "ISO week number"),
        ("{user}", "Your display name (Settings)"),
        ("{project}", "Project name"),
        ("{entry}", "Entry / character title"),
        ("{kind}", "Entry kind, e.g. Character"),
        ("{file}", "File name (stamps on files)"),
        ("{original}", "Original file name without extension (imports)"),
        ("{collection}", "Gallery collection, e.g. Art"),
        ("{n}", "Running number, e.g. {n:000} → 007"),
        ("{rand}", "Random 4 digit number"),
    ];

    public static string Format(string? template, TokenContext ctx)
    {
        if (string.IsNullOrEmpty(template)) return "";
        const string lb = "\u0001", rb = "\u0002";
        var t = template.Replace("{{", lb).Replace("}}", rb);
        var result = TokenRegex().Replace(t, m =>
        {
            var name = m.Groups[1].Value.ToLowerInvariant();
            var fmt = m.Groups[2].Success ? m.Groups[2].Value : null;
            try
            {
                return Resolve(name, fmt, ctx) ?? m.Value;
            }
            catch (FormatException)
            {
                return m.Value;
            }
        });
        return result.Replace(lb, "{").Replace(rb, "}");
    }

    static string? Resolve(string name, string? fmt, TokenContext c)
    {
        var culture = CultureInfo.CurrentCulture;
        return name switch
        {
            "date" => c.Now.ToString(string.IsNullOrEmpty(fmt) ? c.DateFormat : fmt, culture),
            "time" => c.Now.ToString(string.IsNullOrEmpty(fmt) ? c.TimeFormat : fmt, culture),
            "datetime" or "now" => c.Now.ToString(string.IsNullOrEmpty(fmt) ? $"{c.DateFormat} {c.TimeFormat}" : fmt, culture),
            "year" => c.Now.ToString(string.IsNullOrEmpty(fmt) ? "yyyy" : fmt, culture),
            "month" => c.Now.ToString(string.IsNullOrEmpty(fmt) ? "MM" : fmt, culture),
            "day" => c.Now.ToString(string.IsNullOrEmpty(fmt) ? "dd" : fmt, culture),
            "weekday" => c.Now.ToString(string.IsNullOrEmpty(fmt) ? "dddd" : fmt, culture),
            "week" => ISOWeek.GetWeekOfYear(c.Now).ToString(string.IsNullOrEmpty(fmt) ? "0" : fmt, culture),
            "user" or "name" or "author" => c.User,
            "project" => c.Project,
            "entry" or "title" or "character" => c.Entry,
            "kind" => c.Kind,
            "file" => c.File,
            "original" => c.Original,
            "collection" => c.Collection,
            "n" or "count" or "counter" or "num" => c.Counter.ToString(string.IsNullOrEmpty(fmt) ? "0" : fmt, culture),
            "rand" or "random" => Random.Shared.Next(1000, 10000).ToString(culture),
            _ => null,
        };
    }
}
