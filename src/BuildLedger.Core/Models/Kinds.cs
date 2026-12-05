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
