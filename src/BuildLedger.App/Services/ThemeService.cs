using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using BuildLedger.Core;

namespace BuildLedger.App.Services;

/// <summary>
/// A theme palette. Only the base colors are required: hover, pressed, soft accent, selection,
/// scrollbar and status colors are derived. Custom themes are JSON files with the same fields,
/// dropped into Data\Themes.
/// </summary>
public sealed class ThemeDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsDark { get; set; } = true;
    public string Bg { get; set; } = "#0B0F0D";
    public string Sidebar { get; set; } = "#0E1411";
    public string Surface { get; set; } = "#131A16";
    public string Raised { get; set; } = "#18221C";
    public string Border { get; set; } = "#22302A";
    public string Text { get; set; } = "#E3EDE7";
    public string TextMuted { get; set; } = "#8FA398";
    public string TextFaint { get; set; } = "#5C6E64";
    public string Accent { get; set; } = "#2FBF71";
    public string AccentText { get; set; } = "#04140B";

    // Optional overrides.
    public string? Input { get; set; }
    public string? Danger { get; set; }
    public string? Warning { get; set; }
    public string? Success { get; set; }
    public string? Link { get; set; }
    /// <summary>Optional UI font override, e.g. "Cascadia Mono, Consolas".</summary>
    public string? FontFamily { get; set; }

    [JsonIgnore] public bool IsCustom { get; set; }
    [JsonIgnore] public string? FilePath { get; set; }

    public ThemeDefinition Clone() => (ThemeDefinition)MemberwiseClone();
}

public sealed class ThemeService
{
    public const string DefaultThemeId = "verdant";

    static readonly ThemeDefinition[] BuiltIn =
    [
        new() { Id = "verdant", Name = "Verdant", Description = "Black-green with an emerald accent",
            Bg = "#090D0B", Sidebar = "#0B110E", Surface = "#111814", Raised = "#17201B", Border = "#1F2B25",
            Text = "#E2ECE6", TextMuted = "#93A69B", TextFaint = "#5F7268", Accent = "#2FBF71", AccentText = "#03140A" },
        new() { Id = "terminal", Name = "Terminal", Description = "Pure black with phosphor green",
            Bg = "#000000", Sidebar = "#030604", Surface = "#070C08", Raised = "#0C150F", Border = "#123A1E",
            Text = "#B8F5C9", TextMuted = "#5FBF7E", TextFaint = "#3A7A4F", Accent = "#00FF6A", AccentText = "#001A0A",
            Input = "#020503", FontFamily = "Cascadia Mono, Cascadia Code, Consolas" },
        new() { Id = "forest", Name = "Forest", Description = "Deep woodland greens with a gold accent",
            Bg = "#0C1410", Sidebar = "#0F1913", Surface = "#142119", Raised = "#1A2A20", Border = "#233629",
            Text = "#E6EFE4", TextMuted = "#9DB3A0", TextFaint = "#66806C", Accent = "#E0B54A", AccentText = "#1A1405" },
        new() { Id = "moss", Name = "Moss", Description = "Muted olive greens, soft and calm",
            Bg = "#11140F", Sidebar = "#141811", Surface = "#1A1F16", Raised = "#20261B", Border = "#2A3223",
            Text = "#E4E9DC", TextMuted = "#A3AD95", TextFaint = "#6C7661", Accent = "#9CCB5B", AccentText = "#10180A" },
        new() { Id = "obsidian", Name = "Obsidian", Description = "Neutral graphite with a violet accent",
            Bg = "#141414", Sidebar = "#181818", Surface = "#1E1E1E", Raised = "#262626", Border = "#2E2E2E",
            Text = "#DCDDDE", TextMuted = "#A0A0A6", TextFaint = "#6B6B73", Accent = "#8B6CEF", AccentText = "#FFFFFF" },
        new() { Id = "midnight", Name = "Midnight", Description = "Ink-blue night with a sky accent",
            Bg = "#0A0F1C", Sidebar = "#0C1222", Surface = "#111A2E", Raised = "#17223A", Border = "#1E2A44",
            Text = "#DCE6F5", TextMuted = "#8EA2C2", TextFaint = "#5A6B88", Accent = "#4F9DFF", AccentText = "#04101F" },
        new() { Id = "ember", Name = "Ember", Description = "Charcoal with a glowing orange accent",
            Bg = "#110D0B", Sidebar = "#15100D", Surface = "#1B1512", Raised = "#231B17", Border = "#2F241E",
            Text = "#F0E6DF", TextMuted = "#B39D90", TextFaint = "#7A6559", Accent = "#FF7A2F", AccentText = "#1F0C02" },
        new() { Id = "crimson", Name = "Crimson", Description = "Black and blood red",
            Bg = "#0D0A0B", Sidebar = "#110D0E", Surface = "#171214", Raised = "#1F181A", Border = "#2C2023",
            Text = "#F2E4E7", TextMuted = "#B8959C", TextFaint = "#7D6066", Accent = "#E3294F", AccentText = "#FFFFFF" },
        new() { Id = "synthwave", Name = "Synthwave", Description = "Neon pink on deep purple",
            Bg = "#120B1F", Sidebar = "#160E26", Surface = "#1D1331", Raised = "#251A3D", Border = "#33244F",
            Text = "#F3E8FF", TextMuted = "#B9A2D9", TextFaint = "#7D679E", Accent = "#FF4FB8", AccentText = "#1F0016" },
        new() { Id = "nord", Name = "Nord", Description = "Arctic, north-bluish calm",
            Bg = "#242933", Sidebar = "#272C36", Surface = "#2E3440", Raised = "#353C4A", Border = "#3B4252",
            Text = "#ECEFF4", TextMuted = "#AEB7C6", TextFaint = "#7B8497", Accent = "#88C0D0", AccentText = "#1D232D" },
        new() { Id = "paper", Name = "Paper", Description = "Warm light theme for daytime drafting", IsDark = false,
            Bg = "#F3F2EE", Sidebar = "#EAE9E3", Surface = "#FFFFFF", Raised = "#FFFFFF", Border = "#DEDCD3",
            Text = "#1E2420", TextMuted = "#5C655F", TextFaint = "#8F978F", Accent = "#1E8E55", AccentText = "#FFFFFF" },
    ];

    readonly List<ThemeDefinition> _themes = [.. BuiltIn];

    public IReadOnlyList<ThemeDefinition> Themes => _themes;
    public ThemeDefinition Current { get; private set; } = BuiltIn[0];
    public string? CurrentAccentOverride { get; private set; }

    public event EventHandler? ThemeChanged;

    public ThemeDefinition Get(string? id) =>
        _themes.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? BuiltIn[0];

    /// <summary>Loads *.json themes from the themes folder (invalid files are logged and skipped).</summary>
    public int LoadCustomThemes(string dir)
    {
        _themes.RemoveAll(t => t.IsCustom);
        if (!Directory.Exists(dir)) return 0;
        int n = 0;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var t = JsonSerializer.Deserialize<ThemeDefinition>(File.ReadAllText(file), Json.Indented);
                if (t == null) continue;
                if (string.IsNullOrWhiteSpace(t.Id)) t.Id = "custom-" + Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(t.Name)) t.Name = Path.GetFileNameWithoutExtension(file);
                if (!IsValid(t)) { Log.Warn($"Theme '{file}' has invalid colors; skipped."); continue; }
                t.IsCustom = true;
                t.FilePath = file;
                _themes.RemoveAll(x => string.Equals(x.Id, t.Id, StringComparison.OrdinalIgnoreCase));
                _themes.Add(t);
                n++;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Could not load theme '{file}': {ex.Message}");
            }
        }
        return n;
    }

    static bool IsValid(ThemeDefinition t) =>
        new[] { t.Bg, t.Sidebar, t.Surface, t.Raised, t.Border, t.Text, t.TextMuted, t.TextFaint, t.Accent, t.AccentText }
            .All(h => TryParse(h, out _));

    /// <summary>Writes the given theme as an editable JSON starting point and returns its path.</summary>
    public string Export(ThemeDefinition t, string dir)
    {
        Directory.CreateDirectory(dir);
        var copy = t.Clone();
        copy.Id = "custom-" + (t.IsCustom ? t.Id.Replace("custom-", "") : t.Id);
        copy.Name = t.IsCustom ? t.Name : t.Name + " (custom)";
        var path = Path.Combine(dir, Vault.UniqueFileName(dir, Vault.SafeName(copy.Name) + ".json"));
        File.WriteAllText(path, JsonSerializer.Serialize(copy, Json.Indented));
        return path;
    }

    public void Apply(string? themeId, string? accentOverride)
    {
        var t = Get(themeId);
        Current = t;
        CurrentAccentOverride = accentOverride;
        var res = Application.Current.Resources;

        Color C(string? hex, string fallback) => TryParse(hex, out var c) ? c : Parse(fallback);

        bool dark = t.IsDark;
        var bg = C(t.Bg, "#0B0F0D");
        var surface = C(t.Surface, "#131A16");
        var border = C(t.Border, "#22302A");
        var text = C(t.Text, "#E3EDE7");
        var accent = C(t.Accent, "#2FBF71");
        var accentText = C(t.AccentText, "#000000");
        if (TryParse(accentOverride, out var ov))
        {
            accent = ov;
            accentText = Luminance(ov) > 0.5 ? Color.FromRgb(0x0A, 0x0F, 0x0C) : Colors.White;
        }

        var white = Colors.White;
        var black = Colors.Black;

        void Set(string key, Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            res["B." + key] = b;
            res["C." + key] = c;
        }

        Set("Bg", bg);
        Set("Sidebar", C(t.Sidebar, t.Bg));
        Set("Surface", surface);
        Set("Raised", C(t.Raised, t.Surface));
        Set("Border", border);
        Set("BorderStrong", Mix(border, text, dark ? 0.16 : 0.18));
        Set("Text", text);
        Set("TextMuted", C(t.TextMuted, t.Text));
        Set("TextFaint", C(t.TextFaint, t.TextMuted));
        Set("Accent", accent);
        Set("AccentText", accentText);
        Set("AccentHover", dark ? Mix(accent, white, 0.14) : Mix(accent, black, 0.1));
        Set("AccentPressed", dark ? Mix(accent, black, 0.14) : Mix(accent, black, 0.2));
        Set("AccentSoft", Alpha(accent, dark ? 0.17 : 0.13));
        Set("AccentSofter", Alpha(accent, dark ? 0.09 : 0.07));
        Set("Selection", Alpha(accent, 0.38));
        Set("Hover", dark ? Alpha(white, 0.055) : Alpha(black, 0.045));
        Set("Pressed", dark ? Alpha(white, 0.1) : Alpha(black, 0.085));
        Set("Control", dark ? Alpha(white, 0.06) : Alpha(black, 0.04));
        Set("ControlHover", dark ? Alpha(white, 0.095) : Alpha(black, 0.065));
        Set("ControlPressed", dark ? Alpha(white, 0.13) : Alpha(black, 0.095));
        Set("Input", TryParse(t.Input, out var input) ? input : dark ? Mix(bg, surface, 0.45) : white);
        Set("Link", TryParse(t.Link, out var link) ? link : dark ? Mix(accent, white, 0.22) : Mix(accent, black, 0.12));
        var danger = TryParse(t.Danger, out var d) ? d : Parse(dark ? "#F25F5C" : "#C9302C");
        Set("Danger", danger);
        Set("DangerSoft", Alpha(danger, dark ? 0.16 : 0.12));
        Set("Warning", TryParse(t.Warning, out var w) ? w : Parse(dark ? "#F5B83D" : "#B7791F"));
        Set("Success", TryParse(t.Success, out var s) ? s : Parse(dark ? "#34D399" : "#1E8E55"));
        Set("ScrollThumb", Alpha(text, dark ? 0.16 : 0.2));
        Set("ScrollThumbHover", Alpha(text, dark ? 0.32 : 0.38));
        Set("Overlay", dark ? Alpha(black, 0.62) : Alpha(Parse("#1E2420"), 0.4));
        Set("Lightbox", Alpha(Parse("#050706"), 0.985));
        Set("Placeholder", dark ? Mix(surface, white, 0.035) : Mix(surface, black, 0.035));

        // A gentle accent-tinted gradient for hero headers.
        var hero = new LinearGradientBrush(Alpha(accent, dark ? 0.22 : 0.16), Alpha(accent, 0), new Point(0, 0), new Point(1, 1));
        hero.Freeze();
        res["B.Hero"] = hero;

        res["F.UI"] = new FontFamily(string.IsNullOrWhiteSpace(t.FontFamily) ? "Segoe UI Variable Text, Segoe UI" : t.FontFamily);
        res["F.Display"] = new FontFamily(string.IsNullOrWhiteSpace(t.FontFamily) ? "Segoe UI Variable Display, Segoe UI" : t.FontFamily);
        res["Theme.IsDark"] = dark;

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyEditorFont(AppSettings s)
    {
        var res = Application.Current.Resources;
        var family = string.IsNullOrWhiteSpace(s.EditorFont) ? "Segoe UI" : s.EditorFont;
        res["F.Editor"] = new FontFamily(family + ", Segoe UI");
        res["S.EditorFontSize"] = Math.Clamp(s.EditorFontSize, 9, 32);
    }

    // ---- color math ---------------------------------------------------------

    public static bool TryParse(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(hex.Trim());
            return true;
        }
        catch (FormatException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (byte)Math.Round(a.A + (b.A - a.A) * t),
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static Color Alpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);

    public static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            double x = v / 255.0;
            return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
