using BuildLedger.Core.Text;

namespace BuildLedger.Core.Models;

public static class ItemTypes
{
    public const string Project = "project";
    public const string Entry = "entry";
    public const string Asset = "asset";
    public const string BoardNote = "note";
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
    public string Text { get; set; } = "";
    public string Color { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 220;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
}

public sealed class BoardPosition
{
    public string ProjectId { get; set; } = "";
    public string ItemId { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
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
