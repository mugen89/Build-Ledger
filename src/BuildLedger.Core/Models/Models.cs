using BuildLedger.Core.Text;

namespace BuildLedger.Core.Models;

public static class ItemTypes
{
    public const string Project = "project";
    public const string Entry = "entry";
    public const string Asset = "asset";
    public const string BoardNote = "note";
    /// <summary>A file in the Scrambles pile.</summary>
    public const string Scrap = "scrap";
    /// <summary>A card of the story outline.</summary>
    public const string Card = "card";
}

public sealed class Project
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Color { get; set; } = "";
    public string Icon { get; set; } = "";
    public string? CoverAssetId { get; set; }
    /// <summary>Vault-relative folder ("Aria Saga") while active.</summary>
    public string FolderRel { get; set; } = "";
    /// <summary>Vault-relative folder inside _Discards while discarded.</summary>
    public string? DiscardRel { get; set; }
    public int SortOrder { get; set; }
    public bool IsPinned { get; set; }
    public long? DiscardedAt { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }

    public bool IsDiscarded => DiscardedAt != null;
    public Project Clone() => (Project)MemberwiseClone();
}

public sealed class Entry
{
    public string Id { get; set; } = Ids.New();
    public string? ProjectId { get; set; }
    /// <summary>Optional parent entry (e.g. a prompt that belongs to a character).</summary>
    public string? ParentId { get; set; }
    public string Kind { get; set; } = EntryKinds.Note;
    public string Title { get; set; } = "";
    /// <summary>Normalized title used for [[link]] resolution. Always derived from <see cref="Title"/>.</summary>
    public string TitleKey { get => WikiLinks.Normalize(Title); set { } }
    public string Summary { get; set; } = "";
    public string Body { get; set; } = "";
    public string Status { get; set; } = Statuses.Idea;
    public int Rating { get; set; }
    public string Color { get; set; } = "";
    public string? CoverAssetId { get; set; }
    /// <summary>Kind specific data as JSON (e.g. prompt negative / model / parameters).</summary>
    public string PropsJson { get; set; } = "{}";
    /// <summary>Folder relative to the owner root (project folder, _Inbox or _Prompt Library).</summary>
    public string FolderRel { get; set; } = "";
    /// <summary>Vault-relative folder inside _Discards while discarded.</summary>
    public string? DiscardRel { get; set; }
    public int SortOrder { get; set; }
    public bool IsPinned { get; set; }
    public long? DiscardedAt { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }

    public bool IsDiscarded => DiscardedAt != null;
    public bool IsPrompt => Kind == EntryKinds.Prompt;
    public Entry Clone() => (Entry)MemberwiseClone();
}

public sealed class EntryField
{
    public string Id { get; set; } = Ids.New();
    public string EntryId { get; set; } = "";
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
    public bool IsMultiline { get; set; }
    public int SortOrder { get; set; }

    public EntryField Clone() => (EntryField)MemberwiseClone();
}

public sealed class Asset
{
    public string Id { get; set; } = Ids.New();
    /// <summary>Owning entry, or null for project level files.</summary>
    public string? EntryId { get; set; }
    /// <summary>Owning project for project level files (EntryId == null).</summary>
    public string? ProjectId { get; set; }
    /// <summary>Path relative to the owner folder ("Art/hero_01.png").</summary>
    public string FileRel { get; set; } = "";
    /// <summary>Vault-relative path inside _Discards while discarded.</summary>
    public string? DiscardRel { get; set; }
    public string OriginalName { get; set; } = "";
    public string Kind { get; set; } = AssetKinds.Other;
    public string Collection { get; set; } = "";
    public string Caption { get; set; } = "";
    public string Notes { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public long SizeBytes { get; set; }
    public string? ParentAssetId { get; set; }
    public int SortOrder { get; set; }
    public long? DiscardedAt { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }

    public bool IsDiscarded => DiscardedAt != null;
    public string FileName => Path.GetFileName(FileRel.Replace('/', Path.DirectorySeparatorChar));
    public bool IsImage => Kind == AssetKinds.Image;

    /// <summary>Folder of the file inside its owner ("Art", "Scenes/Tavern"; "" for files at the top level).</summary>
    public string Folder => FolderOf(FileRel, EntryId == null);

    internal static string FolderOf(string fileRel, bool projectLevel)
    {
        var rel = fileRel.Replace('\\', '/');
        if (projectLevel && rel.StartsWith(Vault.ProjectFiles + "/", StringComparison.OrdinalIgnoreCase))
            rel = rel[(Vault.ProjectFiles.Length + 1)..];
        int i = rel.LastIndexOf('/');
        return i < 0 ? "" : rel[..i];
    }

    public Asset Clone() => (Asset)MemberwiseClone();
}

public sealed class Tag
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public string NameKey { get => Name.Trim().ToLowerInvariant(); set { } }
    public string Color { get; set; } = "";
    public long CreatedAt { get; set; }
    /// <summary>Number of tagged items (only filled by queries that count usage).</summary>
    public int Usage { get; set; }
}

public sealed class StampTemplate
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    /// <summary>Text with tokens, e.g. "Approved · {date} by {user}".</summary>
    public string Template { get; set; } = "";
    public string Color { get; set; } = "";
    public string Icon { get; set; } = "";
    public int SortOrder { get; set; }

    public StampTemplate Clone() => (StampTemplate)MemberwiseClone();
}

public sealed class Stamp
{
    public string Id { get; set; } = Ids.New();
    public string? TemplateId { get; set; }
    public string ItemId { get; set; } = "";
    public string ItemType { get; set; } = "";
    public string Text { get; set; } = "";
    public string Color { get; set; } = "";
    public string Icon { get; set; } = "";
    public long CreatedAt { get; set; }
}

public sealed class Connection
{
    public string Id { get; set; } = Ids.New();
    public string FromId { get; set; } = "";
    public string ToId { get; set; } = "";
    public string Label { get; set; } = "";
    public long CreatedAt { get; set; }
}

public sealed class Revision
{
    public string Id { get; set; } = Ids.New();
    public string EntryId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Body { get; set; } = "";
    public string FieldsJson { get; set; } = "[]";
    public string PropsJson { get; set; } = "{}";
    public string Note { get; set; } = "";
    public long CreatedAt { get; set; }
}

public sealed class BoardNote
{
    public string Id { get; set; } = Ids.New();
    public string ProjectId { get; set; } = "";
    /// <summary>The board the note sits on.</summary>
    public string? BoardId { get; set; }
    public string Text { get; set; } = "";
    public string Color { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 220;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
}

public static class BoardKinds
{
    /// <summary>A free canvas for entries, images and sticky notes.</summary>
    public const string Board = "board";
    /// <summary>The story flow of a project: its story cards and the choices between them.</summary>
    public const string Story = "story";
}

/// <summary>A canvas inside a project. A project can have several boards; each one decides what is on it.</summary>
public sealed class Board
{
    public string Id { get; set; } = Ids.New();
    public string ProjectId { get; set; } = "";
    public string Kind { get; set; } = BoardKinds.Board;
    public string Title { get; set; } = "";
    /// <summary>New entries (cards on a story board) show up on their own; otherwise items are pulled onto the board.</summary>
    public bool AutoEntries { get; set; }
    public int SortOrder { get; set; }
    public long OpenedAt { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }

    public bool IsStory => Kind == BoardKinds.Story;
    public Board Clone() => (Board)MemberwiseClone();
}

/// <summary>Where an item (entry, file, sticky note or story card) sits on a board.</summary>
public sealed class BoardPlacement
{
    public string BoardId { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string ItemType { get; set; } = ItemTypes.Entry;
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>0 means the default width of the item type.</summary>
    public double Width { get; set; }
    /// <summary>Put back into the tray (keeps automatic boards from adding it again).</summary>
    public bool Hidden { get; set; }
}

/// <summary>A file in one of the global Scrambles piles (Vault\_Scrambles, or Vault\_Prompt Snippets for prompts).</summary>
public sealed class Scrap
{
    public string Id { get; set; } = Ids.New();
    /// <summary>Which pile it is in (<see cref="ScrapPiles"/>).</summary>
    public string Pile { get; set; } = ScrapPiles.Scraps;
    /// <summary>Path relative to its pile's folder.</summary>
    public string FileRel { get; set; } = "";
    /// <summary>Vault-relative path inside _Discards while discarded.</summary>
    public string? DiscardRel { get; set; }
    public string Kind { get; set; } = AssetKinds.Other;
    public string Caption { get; set; } = "";
    public string Color { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }
    /// <summary>How often a prompt snippet was copied or put into a prompt.</summary>
    public int Uses { get; set; }
    public long? UsedAt { get; set; }
    public long? DiscardedAt { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }

    public bool IsDiscarded => DiscardedAt != null;
    public string FileName => Path.GetFileName(Vault.Native(FileRel));
    public bool IsImage => Kind == AssetKinds.Image;
    /// <summary>Text snippets are kept as .md / .txt files and shown as text.</summary>
    public bool IsText => Scraps.IsTextFile(FileRel);
    public bool IsPrompt => Pile == ScrapPiles.Prompts;
    public Scrap Clone() => (Scrap)MemberwiseClone();
}

public static class Scraps
{
    public static bool IsTextFile(string? path)
    {
        var ext = Path.GetExtension(path ?? "");
        return ext.Equals(".md", StringComparison.OrdinalIgnoreCase) || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The piles of the Scrambles: one for ideas, pictures and files, one for prompt snippets.</summary>
public static class ScrapPiles
{
    /// <summary>Ideas, pictures and files (Vault\_Scrambles).</summary>
    public const string Scraps = "";
    /// <summary>Prompt snippets (Vault\_Prompt Snippets): text only.</summary>
    public const string Prompts = "prompts";

    public static string Normalize(string? pile) =>
        string.Equals(pile, Prompts, StringComparison.OrdinalIgnoreCase) ? Prompts : Scraps;
}

/// <summary>A column of the story outline: an act, chapter, route or branch.</summary>
public sealed class StoryLane
{
    public string Id { get; set; } = Ids.New();
    public string ProjectId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Color { get; set; } = "";
    public int SortOrder { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public StoryLane Clone() => (StoryLane)MemberwiseClone();
}

/// <summary>A beat, scene, choice, ending… of the story outline.</summary>
public sealed class StoryCard
{
    public string Id { get; set; } = Ids.New();
    public string ProjectId { get; set; } = "";
    public string? LaneId { get; set; }
    public string Kind { get; set; } = StoryCardKinds.Beat;
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Color { get; set; } = "";
    /// <summary>The narrative entry this card was turned into, if any.</summary>
    public string? EntryId { get; set; }
    public string Status { get; set; } = Statuses.Idea;
    public int SortOrder { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public StoryCard Clone() => (StoryCard)MemberwiseClone();
}

/// <summary>One frame of a storyboard.</summary>
public sealed class StoryPanel
{
    public string Id { get; set; } = Ids.New();
    public string EntryId { get; set; } = "";
    /// <summary>The panel image: a file of the same entry.</summary>
    public string? AssetId { get; set; }
    public int SortOrder { get; set; }
    public string Shot { get; set; } = "";
    public string Camera { get; set; } = "";
    public string Action { get; set; } = "";
    public string Dialogue { get; set; } = "";
    public string Sound { get; set; } = "";
    public string Notes { get; set; } = "";
    public int DurationMs { get; set; } = 3000;
    public string Transition { get; set; } = "";
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
    public StoryPanel Clone() => (StoryPanel)MemberwiseClone();
}

public sealed class FieldTemplate
{
    public string Id { get; set; } = Ids.New();
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string FieldsJson { get; set; } = "[]";
    public int SortOrder { get; set; }
    /// <summary>True for templates shipped with the app (not stored in the database).</summary>
    public bool IsBuiltIn { get; set; }
}

/// <summary>Serializable field definition used by templates and revisions.</summary>
/// <summary>
/// A section a project adds to the built-in ones (Scenes, Quests…). Its entries live in its own folder of the
/// project and get the parts it picks. Published as an entry kind whose id is the section's id.
/// </summary>
public sealed class ProjectSection
{
    public string Id { get; set; } = "sec_" + Ids.New();
    public string ProjectId { get; set; } = "";
    public string Singular { get; set; } = "";
    public string Plural { get; set; } = "";
    /// <summary>The section's folder, relative to the project folder.</summary>
    public string Folder { get; set; } = "";
    public string Glyph { get; set; } = "";
    public string Color { get; set; } = "";
    public string Description { get; set; } = "";
    public string CollectionsJson { get; set; } = "[]";
    public string PartsJson { get; set; } = "[]";
    public string FieldsJson { get; set; } = "[]";
    public int SortOrder { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }

    /// <summary>Gallery folders a new entry starts with.</summary>
    public IReadOnlyList<string> Collections
    {
        get => Json.ReadOrNew<List<string>>(CollectionsJson);
        set => CollectionsJson = Json.Write(value.ToList());
    }

    /// <summary>The parts (tabs) of its entries, in order; the first one opens.</summary>
    public IReadOnlyList<string> Parts
    {
        get => SectionParts.Clean(Json.ReadOrNew<List<string>>(PartsJson));
        set => PartsJson = Json.Write(SectionParts.Clean(value).ToList());
    }

    /// <summary>The fields a new entry starts with.</summary>
    public IReadOnlyList<FieldDef> Fields
    {
        get => Json.ReadOrNew<List<FieldDef>>(FieldsJson);
        set => FieldsJson = Json.Write(value.Select(f => new FieldDef(f.Label, f.IsMultiline)).ToList());
    }

    public ProjectSection Clone() => (ProjectSection)MemberwiseClone();

    public KindInfo ToKind() => new(Id, Singular, Plural, Folder, Glyph, Color, Collections.ToArray(), Description, ProjectId, Parts, Fields);
}

public sealed class FieldDef
{
    public FieldDef() { }
    public FieldDef(string label, bool multiline = false, string value = "")
    {
        Label = label; IsMultiline = multiline; Value = value;
    }
    public string Label { get; set; } = "";
    public bool IsMultiline { get; set; }
    public string Value { get; set; } = "";
}

/// <summary>Kind specific properties of prompt entries (stored in Entry.PropsJson).</summary>
public sealed class PromptProps
{
    public string Negative { get; set; } = "";
    public string Model { get; set; } = "";
    public string Parameters { get; set; } = "";
    public string Seed { get; set; } = "";
    public string Notes { get; set; } = "";
    public int Uses { get; set; }
    public long? LastUsedAt { get; set; }
}

public sealed record AssetOwner(Entry? Entry, Project? Project)
{
    public static AssetOwner Of(Entry e) => new(e, null);
    public static AssetOwner Of(Project p) => new(null, p);
    public string OwnerId => Entry?.Id ?? Project?.Id ?? "";
}

// ---- query results -------------------------------------------------------

public sealed record SearchHit(string Type, string Id, string Title, string Subtitle, string? Kind, string? ProjectId, string? Snippet);

public sealed record Backlink(Entry Source, string Snippet);

public sealed record OutLink(string Target, string Display, Entry? Resolved);

public sealed class ConnectionView
{
    public string Id { get; set; } = "";
    public string OtherId { get; set; } = "";
    public string OtherTitle { get; set; } = "";
    public string OtherKind { get; set; } = "";
    public string? OtherProjectId { get; set; }
    public string Label { get; set; } = "";
    public bool IsOutgoing { get; set; }
}

public sealed record DiscardItem(string Type, string Id, string Title, string Origin, long DiscardedAt, string? Kind, string? FilePath);

public sealed record TaggedItem(string Type, string Id, string Title, string Subtitle, string? Kind, string? FilePath, string? EntryId, string? ProjectId);

public sealed record LedgerStats(int Projects, int Entries, int Prompts, int Assets, int Images, int Tags, int Discards, int Inbox);

public sealed record RescanResult(int Added, int Missing);

public sealed record RenameResult(int LinksUpdated, bool FolderRenameFailed);

/// <summary>A sub folder of an entry's (or project's) files.</summary>
public sealed record FolderInfo(string Path, string Name, int Depth, bool Exists);

/// <summary>Where a renamed title is still mentioned (see <c>Ledger.FindRenameReferences</c>).</summary>
public static class RenameTargets
{
    public const string EntryTitle = "entry-title";
    public const string EntrySummary = "entry-summary";
    public const string EntryBody = "entry-body";
    public const string EntryField = "entry-field";
    public const string PromptNegative = "prompt-negative";
    public const string PromptNotes = "prompt-notes";
    public const string BoardNote = "board-note";
    public const string CardTitle = "card-title";
    public const string CardText = "card-text";
    public const string Panel = "panel";
    public const string Connection = "connection";
    public const string AssetCaption = "asset-caption";
    public const string AssetFile = "asset-file";
}

/// <summary>
/// A place that still mentions an old title in plain text (or a file named after it).
/// <see cref="From"/> is replaced by <see cref="To"/> there when the hit is applied.
/// </summary>
public sealed record RenameHit(
    string Key,
    string Target,
    string ItemId,
    string? SubId,
    string OwnerTitle,
    string Where,
    string Snippet,
    string From,
    string To,
    int Count,
    bool IsPartial);

public sealed record RenameApplyResult(int Changed, int Failed);
