namespace BuildLedger.Core.Models;

/// <summary>
/// Describes a section/kind of entry (Character, Prop, ...). A project's own sections (Scenes, Quests…) carry
/// their project, the parts (tabs) their entries get, in order, and the fields a new entry starts with.
/// </summary>
public sealed record KindInfo(
    string Id,
    string Singular,
    string Plural,
    string Folder,
    string Glyph,
    string Color,
    string[] Collections,
    string Description,
    string? ProjectId = null,
    IReadOnlyList<string>? Parts = null,
    IReadOnlyList<FieldDef>? Fields = null)
{
    /// <summary>A section a project added (not one of the built-in kinds).</summary>
    public bool IsCustom => ProjectId != null;

    /// <summary>Whether entries of this kind have <paramref name="part"/> (the built-in kinds decide for themselves).</summary>
    public bool Has(string part) => Parts == null || Parts.Contains(part);
}

/// <summary>The parts (tabs) an entry page can have. A project's own sections choose theirs.</summary>
public static class SectionParts
{
    public const string Details = "bio";
    public const string Notes = "notes";
    public const string Gallery = "gallery";
    public const string Storyboard = "storyboard";
    public const string Prompts = "prompts";
    public const string History = "history";

    public sealed record PartInfo(string Id, string Name, string Glyph, string Hint);

    public static readonly IReadOnlyList<PartInfo> All =
    [
        new(Details, "Details", "\uE8A5", "A spec sheet: the fields you list below, ready to fill in"),
        new(Notes, "Notes", "\uE70B", "Free writing in Markdown, with [[links]] and pictures"),
        new(Gallery, "Gallery", "\uE8B9", "Pictures and files, in folders"),
        new(Storyboard, "Storyboard", "\uE8B2", "Shot by shot panels you can play as an animatic"),
        new(Prompts, "AI prompts", "\uE945", "Image prompts made from the entry, and their results"),
        new(History, "History", "\uE81C", "Earlier versions of the entry"),
    ];

    public static IReadOnlyList<string> Default { get; } = [Details, Notes, Gallery, History];

    public static PartInfo Get(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    /// <summary>Known parts only, each once, in the given order; never empty (notes are the fallback).</summary>
    public static IReadOnlyList<string> Clean(IEnumerable<string>? parts)
    {
        var list = (parts ?? []).Where(p => All.Any(a => a.Id == p)).Distinct().ToList();
        return list.Count == 0 ? [Notes] : list;
    }
}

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

    /// <summary>The built-in kinds shown as sections inside every project, in display order.</summary>
    public static IEnumerable<KindInfo> Sections => All;

    // ---- a project's own sections -------------------------------------------------------------
    // Each ledger publishes the sections of its projects here, so every lookup by id (cards, icons, colors) finds them.

    static readonly object _gate = new();
    static readonly Dictionary<object, KindInfo[]> _byOwner = new(ReferenceEqualityComparer.Instance);
    static KindInfo[] _custom = [];

    /// <summary>Every project's own sections.</summary>
    public static IReadOnlyList<KindInfo> Custom => Volatile.Read(ref _custom);

    /// <summary>Replaces the sections published by <paramref name="owner"/> (a ledger).</summary>
    public static void SetCustom(object owner, IEnumerable<KindInfo> kinds)
    {
        lock (_gate)
        {
            _byOwner[owner] = kinds.ToArray();
            Volatile.Write(ref _custom, _byOwner.Values.SelectMany(k => k).ToArray());
        }
    }

    /// <summary>The sections of a project: the built-in ones, then its own, in their order (outside projects: the built-in ones).</summary>
    public static IReadOnlyList<KindInfo> ForProject(string? projectId) =>
        projectId == null ? All : [.. All, .. Custom.Where(k => k.ProjectId == projectId)];

    public static KindInfo Get(string? id) =>
        All.FirstOrDefault(k => k.Id == id) ?? Custom.FirstOrDefault(k => k.Id == id) ?? All[^1];

    public static bool IsValid(string? id) => IsBuiltIn(id) || Custom.Any(k => k.Id == id);

    public static bool IsBuiltIn(string? id) => All.Any(k => k.Id == id);

    /// <summary>
    /// The kind an entry can have in <paramref name="projectId"/>: the built-in kinds fit anywhere, a project's own
    /// sections only in that project (anything else becomes a note).
    /// </summary>
    public static string FitFor(string? kind, string? projectId)
    {
        if (IsBuiltIn(kind)) return kind!;
        var custom = Custom.FirstOrDefault(k => k.Id == kind);
        return custom != null && projectId != null && custom.ProjectId == projectId ? custom.Id : Note;
    }
}

/// <summary>Ready-made sections a project can add (Scenes, Quests…); every part of them can be changed.</summary>
public sealed record SectionPreset(string Singular, string Plural, string Glyph, string Color, string Description,
    string[] Parts, FieldDef[] Fields, string[] Collections);

public static class SectionPresets
{
    static FieldDef L(string label) => new(label);
    static FieldDef M(string label) => new(label, multiline: true);

    public static readonly IReadOnlyList<SectionPreset> All =
    [
        new("Scene", "Scenes", "\uE8B2", "#FB7185", "Scenes and shots: where and when, who is there, what happens.",
            ["bio", "notes", "gallery", "storyboard", "history"],
            [L("Location"), L("Time of day"), L("Characters"), L("Mood"), L("Goal"), L("Conflict"), M("Beats"), L("Outcome")],
            ["Art", "References", "Sketches"]),
        new("Quest", "Quests", "\uE7C1", "#FBBF24", "Missions and objectives, who gives them and what they pay.",
            ["bio", "notes", "gallery", "history"],
            [L("Giver"), L("Location"), M("Objective"), M("Steps"), L("Reward"), L("Level"), L("Outcome")],
            ["Art", "Maps", "References"]),
        new("Faction", "Factions", "\uEA18", "#F97316", "Guilds, houses, cults and armies: who leads them and what they want.",
            ["bio", "notes", "gallery", "prompts", "history"],
            [L("Leader"), L("Base"), L("Goal"), L("Allies"), L("Enemies"), L("Symbol"), M("Beliefs"), M("History")],
            ["Art", "Symbols", "References"]),
        new("Creature", "Creatures", "\uEBE8", "#84CC16", "Beasts, monsters and spirits.",
            ["bio", "gallery", "notes", "prompts", "history"],
            [L("Habitat"), L("Size"), L("Diet"), M("Behavior"), M("Abilities"), L("Weakness"), L("Danger level")],
            ["Art", "References", "Sketches"]),
        new("Vehicle", "Vehicles", "\uE804", "#38BDF8", "Ships, mounts, mechs and machines.",
            ["bio", "gallery", "notes", "prompts", "history"],
            [L("Type"), L("Crew"), L("Speed"), L("Armament"), L("Owner"), L("Origin")],
            ["Art", "Blueprints", "References"]),
        new("Level", "Levels", "\uE7FC", "#2DD4BF", "Levels, maps and encounters.",
            ["bio", "notes", "gallery", "storyboard", "history"],
            [L("Theme"), M("Objective"), L("Enemies"), M("Mechanics"), M("Secrets"), L("Boss"), L("Music")],
            ["Art", "Maps", "References"]),
        new("Chapter", "Chapters", "\uE736", "#C084FC", "Chapters of the story, written out.",
            ["notes", "bio", "gallery", "history"],
            [L("Number"), L("POV"), L("Setting"), L("Goal"), L("Twist")],
            ["Images", "Docs"]),
        new("Lore", "Lore", "\uE8F1", "#E879F9", "Myths, history, religions and legends of the world.",
            ["notes", "bio", "gallery", "history"],
            [L("Era"), L("Source"), L("Related"), L("Truth or legend")],
            ["Images", "Docs"]),
    ];

    /// <summary>Icons offered for sections.</summary>
    public static readonly IReadOnlyList<string> Glyphs =
    [
        "\uE8B2", "\uE7C1", "\uE7FC", "\uE909", "\uE774", "\uE8F1", "\uE736", "\uE77B",
        "\uE716", "\uE707", "\uE80F", "\uE790", "\uE945", "\uEB51", "\uE706", "\uE708",
        "\uEA86", "\uE8D6", "\uE7BE", "\uE9CA", "\uEBE8", "\uE90F", "\uE735", "\uE70B",
        "\uE722", "\uE714", "\uE8BD", "\uEA18", "\uE804", "\uE709", "\uE72E", "\uE8B7",
    ];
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
