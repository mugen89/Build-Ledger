namespace BuildLedger.Core.Models;

/// <summary>Describes a section/kind of entry (Character, Prop, ...).</summary>
public sealed record KindInfo(
    string Id,
    string Singular,
    string Plural,
    string Folder,
    string Glyph,
    string Color,
    string[] Collections,
    string Description);

public static class EntryKinds
{
    public const string Character = "character";
    public const string Prop = "prop";
    public const string Location = "location";
    public const string Narrative = "narrative";
    public const string Storyboard = "storyboard";
    public const string Style = "style";
    public const string Prompt = "prompt";
    public const string Note = "note";

    // Glyphs are Segoe MDL2 / Fluent icon code points.
    public static readonly IReadOnlyList<KindInfo> All =
    [
        new(Character, "Character", "Characters", "01 Characters", "", "#4ADE80",
            ["Art", "References", "Sketches"], "Heroes, villains, creatures and the people of your world."),
        new(Prop, "Prop", "Props", "02 Props", "", "#FBBF24",
            ["Art", "References"], "Weapons, artifacts, items and gear."),
        new(Location, "Location", "Locations", "03 Locations", "", "#60A5FA",
            ["Art", "References", "Maps"], "Places, regions, maps and environments."),
        new(Narrative, "Narrative", "Narrative", "04 Narrative", "", "#F472B6",
            ["Images", "Docs"], "Plots, arcs, scenes, quests and lore."),
        new(Storyboard, "Storyboard", "Storyboards", "08 Storyboards", "", "#FB923C",
            ["Panels", "References"], "Shot-by-shot boards for scenes, cutscenes and trailers."),
        new(Style, "Style", "Styles", "05 Styles", "", "#A78BFA",
            ["Samples", "References"], "Art direction, palettes and visual rules."),
        new(Prompt, "Prompt", "Prompts", "06 Prompts", "", "#22D3EE",
            ["Results", "References"], "AI prompts and their results."),
        new(Note, "Note", "Notes", "07 Notes", "", "#94A3B8",
            ["Files"], "Loose notes, ideas and drafts."),
    ];

    /// <summary>The kinds shown as sections inside a project, in display order.</summary>
    public static IEnumerable<KindInfo> Sections => All;

    public static KindInfo Get(string? id) =>
        All.FirstOrDefault(k => k.Id == id) ?? All[^1];

    public static bool IsValid(string? id) => All.Any(k => k.Id == id);
}

/// <summary>What a card of the story outline stands for.</summary>
public sealed record CardKindInfo(string Id, string Name, string Glyph, string Color, string Hint);

public static class StoryCardKinds
{
    public const string Beat = "beat";
    public const string Scene = "scene";
    public const string Choice = "choice";
    public const string Ending = "ending";
    public const string Twist = "twist";
    public const string Gameplay = "gameplay";
    public const string Question = "question";
    public const string Note = "note";

    public static readonly IReadOnlyList<CardKindInfo> All =
    [
        new(Beat, "Beat", "", "#60A5FA", "A story moment: what changes here?"),
        new(Scene, "Scene", "", "#4ADE80", "Where and when it plays, who is there, what they want."),
        new(Choice, "Choice", "", "#FBBF24", "A decision for the player. Draw its options as connections on the flow."),
        new(Ending, "Ending", "", "#F472B6", "One way the story can end."),
        new(Twist, "Twist", "", "#A78BFA", "A reveal or reversal that changes what came before."),
        new(Gameplay, "Gameplay", "", "#22D3EE", "A level, puzzle, fight or mechanic that carries the story."),
        new(Question, "Question", "", "#FB923C", "Something you still have to figure out."),
        new(Note, "Note", "", "#94A3B8", "Anything else."),
    ];

    public static CardKindInfo Get(string? id) => All.FirstOrDefault(k => k.Id == id) ?? All[0];
    public static bool IsValid(string? id) => All.Any(k => k.Id == id);
}

/// <summary>Vocabulary for storyboard panels.</summary>
public static class Shots
{
    public static readonly IReadOnlyList<string> Sizes =
    [
        "Establishing", "Extreme wide", "Wide", "Full", "Medium wide", "Medium", "Medium close-up", "Close-up",
        "Extreme close-up", "Over the shoulder", "Two shot", "POV", "Insert", "Aerial",
    ];

    public static readonly IReadOnlyList<string> Moves =
    [
        "Static", "Pan", "Tilt", "Dolly in", "Dolly out", "Truck", "Tracking", "Crane", "Zoom in", "Zoom out",
        "Handheld", "Whip pan", "Orbit", "Push in",
    ];

    public static readonly IReadOnlyList<string> Transitions =
    [
        "Cut", "Fade in", "Fade out", "Fade to black", "Dissolve", "Match cut", "Smash cut", "Wipe", "J-cut", "L-cut", "Iris",
    ];

    public static readonly IReadOnlyList<string> Aspects = ["16:9", "2.39:1", "4:3", "1:1", "9:16"];

    /// <summary>
    /// A frame shape in its usual spelling ("16:9", "1.85:1"), or null when <paramref name="value"/> is not one.
    /// Accepts "16x9", "16/9" and spaces; a field that says more ("2.39:1 anamorphic") gives its first shape.
    /// </summary>
    public static string? NormalizeAspect(string? value)
    {
        foreach (var word in (value ?? "").Split([' ', ',', ';', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            var s = word.Replace('x', ':').Replace('X', ':').Replace('×', ':').Replace('/', ':');
            var known = Aspects.FirstOrDefault(a => string.Equals(a, s, StringComparison.OrdinalIgnoreCase));
            if (known != null) return known;
            var parts = s.Split(':');
            if (parts.Length == 2
                && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)
                && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h)
                && w > 0 && h > 0 && w / h is > 0.2 and < 6)
                return s;
        }
        return null;
    }

    /// <summary>Width / height of an aspect such as "2.39:1"; 16:9 when unknown.</summary>
    public static double Ratio(string? aspect)
    {
        var parts = (aspect ?? "").Split(':');
        if (parts.Length == 2
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h)
            && w > 0 && h > 0)
            return w / h;
        return 16.0 / 9.0;
    }
}

public sealed record StatusInfo(string Id, string Name, string Color);

public static class Statuses
{
    public const string Idea = "idea";
    public const string Draft = "draft";
    public const string Wip = "wip";
    public const string Review = "review";
    public const string Done = "done";
    public const string Hold = "hold";

    public static readonly IReadOnlyList<StatusInfo> All =
    [
        new(Idea, "Idea", "#94A3B8"),
        new(Draft, "Draft", "#FBBF24"),
        new(Wip, "In progress", "#60A5FA"),
        new(Review, "Review", "#A78BFA"),
        new(Done, "Done", "#4ADE80"),
        new(Hold, "On hold", "#F87171"),
    ];

    public static StatusInfo Get(string? id) => All.FirstOrDefault(s => s.Id == id) ?? All[0];
}

public static class AssetKinds
{
    public const string Image = "image";
    public const string Document = "document";
    public const string Audio = "audio";
    public const string Video = "video";
    public const string Model = "model";
    public const string Design = "design";
    public const string Other = "other";

    static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase);

    static AssetKinds()
    {
        void Map(string kind, params string[] exts) { foreach (var e in exts) ByExtension[e] = kind; }
        Map(Image, ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".ico", ".heic", ".heif", ".avif", ".dds", ".tga");
        Map(Document, ".pdf", ".doc", ".docx", ".txt", ".md", ".rtf", ".odt", ".xls", ".xlsx", ".csv", ".ppt", ".pptx", ".json", ".xml", ".yaml", ".yml", ".html", ".htm", ".epub");
        Map(Audio, ".mp3", ".wav", ".ogg", ".flac", ".m4a", ".aac", ".wma", ".opus");
        Map(Video, ".mp4", ".mov", ".webm", ".mkv", ".avi", ".wmv", ".m4v");
        Map(Model, ".fbx", ".obj", ".blend", ".glb", ".gltf", ".stl", ".3ds", ".max", ".ma", ".mb", ".ztl", ".zpr", ".vrm", ".usd", ".usdz", ".dae", ".spp", ".sbsar");
        Map(Design, ".psd", ".psb", ".kra", ".clip", ".xcf", ".ai", ".svg", ".afphoto", ".afdesign", ".procreate", ".sai", ".sai2", ".mdp", ".fig", ".sketch");
    }

    /// <summary>Raster formats the app can decode for thumbnails (others show a file icon).</summary>
    static readonly HashSet<string> Decodable = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".ico", ".heic", ".heif", ".avif" };

    /// <summary>Formats the built-in editor can open.</summary>
    static readonly HashSet<string> Editable = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".tif", ".tiff", ".webp" };

    public static string FromPath(string path) =>
        ByExtension.TryGetValue(Path.GetExtension(path), out var k) ? k : Other;

    public static bool IsImagePath(string? path) =>
        !string.IsNullOrEmpty(path) && Decodable.Contains(Path.GetExtension(path));

    public static bool IsEditableImage(string? path) =>
        !string.IsNullOrEmpty(path) && Editable.Contains(Path.GetExtension(path));

    /// <summary>Default collection (sub folder) for a file dropped onto an entry of the given kind.</summary>
    public static string DefaultCollection(string? entryKind, string assetKind)
    {
        if (assetKind == Image) return entryKind == null ? "Images" : EntryKinds.Get(entryKind).Collections[0];
        return assetKind switch
        {
            Document => "Docs",
            Audio => "Audio",
            Video => "Video",
            Model => "Models",
            Design => "Source",
            _ => "Files",
        };
    }

    public static string Glyph(string kind) => kind switch
    {
        Image => "",
        Document => "",
        Audio => "",
        Video => "",
        Model => "",
        Design => "",
        _ => "",
    };
}
