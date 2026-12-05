using BuildLedger.Core.Models;
using Dapper;
using Microsoft.Data.Sqlite;

namespace BuildLedger.Core;

/// <summary>What deleting a section did, so it can be undone: the section, and the entries that became notes.</summary>
public sealed record SectionRemoval(ProjectSection Section, IReadOnlyList<string> MovedEntryIds);

/// <summary>
/// A project's own sections (Scenes, Quests…), next to the built-in ones. Each has a folder in the project and
/// is published as an entry kind (<see cref="EntryKinds.Custom"/>) whose id is the section's id; its entries get
/// the parts (tabs) and the fields it picks.
/// </summary>
public sealed partial class Ledger
{
    const string SectionColumns =
        "id, project_id, singular, plural, folder, glyph, color, description, collections_json, parts_json, fields_json, sort_order, created_at, updated_at";

    const string SectionValues =
        "@Id, @ProjectId, @Singular, @Plural, @Folder, @Glyph, @Color, @Description, @CollectionsJson, @PartsJson, @FieldsJson, @SortOrder, @CreatedAt, @UpdatedAt";

    /// <summary>The sections of a project (or of every project), in their order.</summary>
    public IReadOnlyList<ProjectSection> GetSections(string? projectId = null)
    {
        using var c = Open();
        return c.Query<ProjectSection>(projectId == null
                ? "SELECT * FROM sections ORDER BY project_id, sort_order, created_at"
                : "SELECT * FROM sections WHERE project_id=@projectId ORDER BY sort_order, created_at",
            new { projectId }).ToList();
    }

    public ProjectSection? GetSection(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        using var c = Open();
        return c.QueryFirstOrDefault<ProjectSection>("SELECT * FROM sections WHERE id=@id", new { id });
    }

    /// <summary>Makes the sections known as entry kinds (for lookups by id anywhere in the app).</summary>
    void PublishSections()
    {
        try
        {
            EntryKinds.SetCustom(this, GetSections().Select(s => s.ToKind()));
        }
        catch (SqliteException ex)
        {
            Log.Warn($"Could not read the project sections: {ex.Message}");
        }
    }

    /// <summary>Trims the names and fills in what is missing.</summary>
    static void Tidy(ProjectSection s)
    {
        s.Plural = TextUtil.CollapseWhitespace(s.Plural ?? "").Trim();
        s.Singular = TextUtil.CollapseWhitespace(s.Singular ?? "").Trim();
        if (s.Plural.Length == 0) s.Plural = s.Singular.Length > 0 ? s.Singular : "Section";
        if (s.Singular.Length == 0) s.Singular = SingularOf(s.Plural);
        if (s.Plural.Length > 40) s.Plural = s.Plural[..40].Trim();
        if (s.Singular.Length > 40) s.Singular = s.Singular[..40].Trim();
        if (string.IsNullOrWhiteSpace(s.Glyph)) s.Glyph = "";
        if (string.IsNullOrWhiteSpace(s.Color)) s.Color = Palette.ForName(s.Plural);
        s.Description = (s.Description ?? "").Trim();
        s.Parts = s.Parts;
        s.Collections = s.Collections.Select(n => Vault.SafeName(n)).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        s.Fields = s.Fields.Where(f => !string.IsNullOrWhiteSpace(f.Label))
            .Select(f => new FieldDef(f.Label.Trim(), f.IsMultiline)).ToList();
    }

    /// <summary>A guess at the singular of an English plural ("Scenes" → "Scene", "Factions" → "Faction").</summary>
    public static string SingularOf(string plural)
    {
        var p = (plural ?? "").Trim();
        if (p.EndsWith("ies", StringComparison.OrdinalIgnoreCase) && p.Length > 4) return p[..^3] + "y";
        if (p.EndsWith("sses", StringComparison.OrdinalIgnoreCase) || p.EndsWith("ches", StringComparison.OrdinalIgnoreCase)
            || p.EndsWith("shes", StringComparison.OrdinalIgnoreCase) || p.EndsWith("xes", StringComparison.OrdinalIgnoreCase))
            return p[..^2];
        if (p.EndsWith("s", StringComparison.OrdinalIgnoreCase) && !p.EndsWith("ss", StringComparison.OrdinalIgnoreCase) && p.Length > 2) return p[..^1];
        return p;
    }

    /// <summary>Custom section folders are numbered after the built-in ones ("09 Scenes", "10 Quests"…).</summary>
    int NextSectionNumber(string projectId)
    {
        int max = 8;
        foreach (var s in GetSections(projectId))
        {
            var digits = new string(s.Folder.TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var n)) max = Math.Max(max, n);
        }
        return max + 1;
    }

    /// <summary>Adds a section to a project, with its own folder; returns it.</summary>
    public ProjectSection AddSection(string projectId, ProjectSection draft)
    {
        var project = GetProject(projectId) ?? throw new InvalidOperationException("Project not found.");
        var s = draft.Clone();
        Tidy(s);
        s.Id = "sec_" + Ids.New();
        s.ProjectId = project.Id;
        var projectDir = ProjectDir(project);
        Directory.CreateDirectory(projectDir);
        s.Folder = Vault.UniqueDirectoryName(projectDir, $"{NextSectionNumber(project.Id):00} {Vault.SafeName(s.Plural, 48)}");
        Directory.CreateDirectory(Path.Combine(projectDir, s.Folder));
        s.CreatedAt = s.UpdatedAt = Now();
        using (var c = Open())
        {
            s.SortOrder = (int)c.ExecuteScalar<long>("SELECT COALESCE(MAX(sort_order), -1) + 1 FROM sections WHERE project_id=@projectId",
                new { projectId = project.Id });
            c.Execute($"INSERT INTO sections ({SectionColumns}) VALUES ({SectionValues})", s);
        }
        PublishSections();
        Raise(ChangeKind.Sections, s.Id, s.ProjectId);
        return s;
    }

    /// <summary>
    /// Saves a section's name, icon, color, parts and fields. A new name renames its folder too (the entries in it
    /// keep working, also those in Discards).
    /// </summary>
    public ProjectSection SaveSection(ProjectSection edited)
    {
        var old = GetSection(edited.Id) ?? throw new InvalidOperationException("That section does not exist.");
        var project = GetProject(old.ProjectId) ?? throw new InvalidOperationException("Project not found.");
        var s = edited.Clone();
        Tidy(s);
        s.ProjectId = old.ProjectId;
        s.Folder = old.Folder;
        s.SortOrder = old.SortOrder;
        s.CreatedAt = old.CreatedAt;
        s.UpdatedAt = Now();

        if (!string.Equals(old.Plural, s.Plural, StringComparison.Ordinal))
        {
            var projectDir = ProjectDir(project);
            var from = Path.Combine(projectDir, Vault.Native(old.Folder));
            var digits = new string(old.Folder.TakeWhile(char.IsDigit).ToArray());
            var wanted = (digits.Length > 0 ? digits + " " : "") + Vault.SafeName(s.Plural, 48);
            var name = Vault.UniqueDirectoryName(projectDir, wanted, allowSameAs: from);
            if (!string.Equals(name, old.Folder, StringComparison.Ordinal))
            {
                Vault.MoveDirectory(from, Path.Combine(projectDir, name));
                s.Folder = name;
                using var c = Open();
                using var tx = c.BeginTransaction();
                foreach (var (id, rel) in c.Query<(string, string)>("SELECT id, folder_rel FROM entries WHERE kind=@kind",
                             new { kind = s.Id }, tx).ToList())
                {
                    if (!rel.StartsWith(old.Folder + "/", StringComparison.OrdinalIgnoreCase)) continue;
                    c.Execute("UPDATE entries SET folder_rel=@rel WHERE id=@id", new { rel = name + rel[old.Folder.Length..], id }, tx);
                }
                tx.Commit();
            }
        }

        using (var c = Open())
            c.Execute("""
                UPDATE sections SET singular=@Singular, plural=@Plural, folder=@Folder, glyph=@Glyph, color=@Color,
                    description=@Description, collections_json=@CollectionsJson, parts_json=@PartsJson, fields_json=@FieldsJson,
                    updated_at=@UpdatedAt
                WHERE id=@Id
                """, s);
        PublishSections();
        if (!string.Equals(old.Plural, s.Plural, StringComparison.Ordinal))
        {
            // The index and the Markdown files name the section.
            WriteProjectMirror(project);
            foreach (var e in GetProjectEntries(project.Id, s.Id)) WriteMirror(e);
        }
        Raise(ChangeKind.Sections, s.Id, s.ProjectId);
        return s;
    }

    /// <summary>Moves a section up (negative) or down (positive) among the project's own sections.</summary>
    public void MoveSection(string id, int delta)
    {
        var s = GetSection(id);
        if (s == null) return;
        var list = GetSections(s.ProjectId).ToList();
        int i = list.FindIndex(x => x.Id == id);
        int j = Math.Clamp(i + delta, 0, list.Count - 1);
        if (i < 0 || i == j) return;
        var moving = list[i];
        list.RemoveAt(i);
        list.Insert(j, moving);
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            for (int k = 0; k < list.Count; k++)
                c.Execute("UPDATE sections SET sort_order=@k WHERE id=@id", new { k, id = list[k].Id }, tx);
            tx.Commit();
        }
        PublishSections();
        WriteProjectMirror(GetProject(s.ProjectId));
        Raise(ChangeKind.Sections, id, s.ProjectId);
    }

    /// <summary>
    /// Deletes a section. Its entries stay in the project, as notes (with their fields, notes and files); its folder
    /// goes when nothing is left in it. See <see cref="RestoreSection"/> to undo.
    /// </summary>
    public SectionRemoval DeleteSection(string id)
    {
        var s = GetSection(id) ?? throw new InvalidOperationException("That section does not exist.");
        var project = GetProject(s.ProjectId);
        var moved = new List<string>();
        foreach (var e in GetProjectEntries(s.ProjectId, s.Id))
        {
            MoveEntry(e, s.ProjectId, EntryKinds.Note);
            moved.Add(e.Id);
        }
        var notesFolder = EntryKinds.Get(EntryKinds.Note).Folder;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            // Entries in Discards come back as notes.
            foreach (var (eid, rel) in c.Query<(string, string)>("SELECT id, folder_rel FROM entries WHERE kind=@id", new { id }, tx).ToList())
                c.Execute("UPDATE entries SET kind=@kind, folder_rel=@rel WHERE id=@eid",
                    new { kind = EntryKinds.Note, rel = Vault.JoinRel(notesFolder, Vault.LastSegment(rel)), eid }, tx);
            c.Execute("DELETE FROM sections WHERE id=@id", new { id }, tx);
            tx.Commit();
        }
        if (project != null) Vault.TryDeleteEmptyDirectory(Path.Combine(ProjectDir(project), Vault.Native(s.Folder)));
        PublishSections();
        WriteProjectMirror(project);
        Raise(ChangeKind.Sections, id, s.ProjectId);
        Raise(ChangeKind.Entries, null, s.ProjectId);
        return new SectionRemoval(s, moved);
    }

    /// <summary>Undoes <see cref="DeleteSection"/>: the section comes back, and the notes it turned into return to it.</summary>
    public ProjectSection? RestoreSection(SectionRemoval removal)
    {
        var s = removal.Section.Clone();
        var project = GetProject(s.ProjectId);
        if (project == null) return null;
        if (GetSection(s.Id) == null)
        {
            var projectDir = ProjectDir(project);
            // Its folder, unless another section took that name meanwhile.
            if (GetSections(s.ProjectId).Any(x => string.Equals(x.Folder, s.Folder, StringComparison.OrdinalIgnoreCase)))
                s.Folder = Vault.UniqueDirectoryName(projectDir, s.Folder);
            Directory.CreateDirectory(Path.Combine(projectDir, Vault.Native(s.Folder)));
            s.UpdatedAt = Now();
            using var c = Open();
            c.Execute($"INSERT INTO sections ({SectionColumns}) VALUES ({SectionValues})", s);
        }
        PublishSections();
        foreach (var entryId in removal.MovedEntryIds)
            if (GetEntry(entryId) is { IsDiscarded: false } e && e.ProjectId == s.ProjectId && e.Kind == EntryKinds.Note)
                MoveEntry(e, s.ProjectId, s.Id);
        WriteProjectMirror(project);
        Raise(ChangeKind.Sections, s.Id, s.ProjectId);
        return s;
    }
}
