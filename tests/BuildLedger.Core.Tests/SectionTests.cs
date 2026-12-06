using BuildLedger.Core;
using BuildLedger.Core.Data;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;

namespace BuildLedger.Core.Tests;

/// <summary>Schema v3: a project's own sections. Also the Scrambles sections and renaming files.</summary>
public sealed class SectionTests : IDisposable
{
    readonly string _root;
    readonly Ledger _ledger;
    readonly AppSettings _settings = new() { UserName = "Tester" };

    public SectionTests()
    {
        _root = Directory.CreateTempSubdirectory("bl-sections-").FullName;
        _ledger = new Ledger(new AppPaths(_root), () => _settings);
        _ledger.Initialize();
    }

    public void Dispose()
    {
        Database.ReleaseAll();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    string MakeFile(string name, string content = "x")
    {
        var dir = Path.Combine(_root, "incoming", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    static ProjectSection Scenes() => new()
    {
        Plural = "Scenes",
        Glyph = "",
        Color = "#FB7185",
        Parts = [SectionParts.Notes, SectionParts.Details, SectionParts.Gallery],
        Fields = [new FieldDef("Location"), new FieldDef("Beats", multiline: true)],
        Collections = ["Art", "References"],
    };

    // ------------------------------------------------------------------ a project's own sections

    [Fact]
    public void The_v3_schema_has_the_sections_table()
    {
        using var c = _ledger.Db.Open();
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='sections'"));
        Assert.True(Database.SchemaVersion >= 3);
    }

    [Fact]
    public void A_section_is_a_kind_with_its_own_folder_parts_and_fields()
    {
        var p = _ledger.CreateProject("Saga");
        var s = _ledger.AddSection(p.Id, Scenes());

        Assert.Equal("Scene", s.Singular); // guessed from the name
        Assert.Equal("09 Scenes", s.Folder);
        Assert.True(Directory.Exists(Path.Combine(_ledger.ProjectDir(p), "09 Scenes")));
        var kind = EntryKinds.Get(s.Id);
        Assert.True(kind.IsCustom);
        Assert.Equal("Scenes", kind.Plural);
        Assert.Equal(new[] { "notes", "bio", "gallery" }, kind.Parts);
        Assert.False(kind.Has(SectionParts.Storyboard));
        Assert.Contains(EntryKinds.ForProject(p.Id), k => k.Id == s.Id);
        Assert.DoesNotContain(EntryKinds.ForProject(null), k => k.Id == s.Id);

        var e = _ledger.CreateEntry(p.Id, s.Id, "The ruins");
        Assert.Equal(s.Id, e.Kind);
        Assert.StartsWith("09 Scenes/", e.FolderRel);
        var fields = _ledger.GetFields(e.Id);
        Assert.Equal(new[] { "Location", "Beats" }, fields.Select(f => f.Label));
        Assert.True(fields[1].IsMultiline);
        Assert.Equal(1, _ledger.GetKindCounts(p.Id)[s.Id]);
        Assert.Equal("Scene", Assert.Single(BuiltInTemplates.For(s.Id)).Name);

        var quests = _ledger.AddSection(p.Id, new ProjectSection { Plural = "Quests" });
        Assert.Equal("10 Quests", quests.Folder);
        Assert.Equal(new[] { s.Id, quests.Id }, _ledger.GetSections(p.Id).Select(x => x.Id));
        _ledger.MoveSection(quests.Id, -1);
        Assert.Equal(new[] { quests.Id, s.Id }, _ledger.GetSections(p.Id).Select(x => x.Id));
        Assert.Equal(new[] { quests.Id, s.Id }, EntryKinds.ForProject(p.Id).Where(k => k.IsCustom).Select(k => k.Id));
    }

    [Fact]
    public void Renaming_a_section_moves_its_folder_and_its_entries_keep_working()
    {
        var p = _ledger.CreateProject("Saga");
        var s = _ledger.AddSection(p.Id, Scenes());
        var e = _ledger.CreateEntry(p.Id, s.Id, "The ruins");
        var cut = _ledger.CreateEntry(p.Id, s.Id, "Cut scene");
        _ledger.DiscardEntry(cut.Id);

        s.Plural = "Shots";
        s.Singular = "Shot";
        var saved = _ledger.SaveSection(s);

        Assert.Equal("09 Shots", saved.Folder);
        Assert.False(Directory.Exists(Path.Combine(_ledger.ProjectDir(p), "09 Scenes")));
        var fresh = _ledger.GetEntry(e.Id)!;
        Assert.StartsWith("09 Shots/", fresh.FolderRel);
        Assert.True(Directory.Exists(_ledger.EntryDir(fresh)));
        Assert.Equal("Shot", EntryKinds.Get(s.Id).Singular);

        // The entry in Discards comes back into the renamed folder.
        var back = _ledger.RestoreEntry(cut.Id)!;
        Assert.StartsWith("09 Shots/", back.FolderRel);
        Assert.True(Directory.Exists(_ledger.EntryDir(back)));
    }

    [Fact]
    public void Deleting_a_section_keeps_its_entries_as_notes_and_undo_brings_them_back()
    {
        var p = _ledger.CreateProject("Saga");
        var s = _ledger.AddSection(p.Id, Scenes());
        var e = _ledger.CreateEntry(p.Id, s.Id, "The ruins");
        File.WriteAllText(Path.Combine(_ledger.EntryDir(e), "sketch.txt"), "x");

        var removal = _ledger.DeleteSection(s.Id);

        Assert.Equal(e.Id, Assert.Single(removal.MovedEntryIds));
        Assert.Null(_ledger.GetSection(s.Id));
        Assert.False(EntryKinds.IsValid(s.Id));
        var note = _ledger.GetEntry(e.Id)!;
        Assert.Equal(EntryKinds.Note, note.Kind);
        Assert.StartsWith("07 Notes/", note.FolderRel);
        Assert.True(File.Exists(Path.Combine(_ledger.EntryDir(note), "sketch.txt")));
        Assert.False(Directory.Exists(Path.Combine(_ledger.ProjectDir(p), "09 Scenes")));

        _ledger.RestoreSection(removal);

        Assert.NotNull(_ledger.GetSection(s.Id));
        var again = _ledger.GetEntry(e.Id)!;
        Assert.Equal(s.Id, again.Kind);
        Assert.StartsWith("09 Scenes/", again.FolderRel);
        Assert.True(File.Exists(Path.Combine(_ledger.EntryDir(again), "sketch.txt")));
    }

    [Fact]
    public void A_section_belongs_to_its_project()
    {
        var a = _ledger.CreateProject("A");
        var b = _ledger.CreateProject("B");
        var s = _ledger.AddSection(a.Id, Scenes());
        var e = _ledger.CreateEntry(a.Id, s.Id, "The ruins");

        _ledger.MoveEntry(e, b.Id, s.Id);

        Assert.Equal(EntryKinds.Note, _ledger.GetEntry(e.Id)!.Kind);
        Assert.Equal(EntryKinds.Note, _ledger.CreateEntry(b.Id, s.Id, "Elsewhere").Kind);
        Assert.Equal(EntryKinds.Note, _ledger.CreateEntry(null, s.Id, "In the inbox").Kind);
    }

    [Fact]
    public void The_project_index_and_the_entry_file_name_the_section()
    {
        var p = _ledger.CreateProject("Saga");
        var s = _ledger.AddSection(p.Id, Scenes());
        var e = _ledger.CreateEntry(p.Id, s.Id, "The ruins");

        var index = File.ReadAllText(Path.Combine(_ledger.ProjectDir(p), "Saga.md"));
        Assert.Contains("## Scenes", index);
        Assert.Contains("[[The ruins]]", index);
        var mirror = Directory.GetFiles(_ledger.EntryDir(e), "*.md").Single();
        Assert.Contains("section: \"Scenes\"", File.ReadAllText(mirror));
    }

    [Fact]
    public void Singulars_are_guessed_from_plurals()
    {
        Assert.Equal("Scene", Ledger.SingularOf("Scenes"));
        Assert.Equal("Story", Ledger.SingularOf("Stories"));
        Assert.Equal("Sketch", Ledger.SingularOf("Sketches"));
        Assert.Equal("Lore", Ledger.SingularOf("Lore"));
        Assert.Equal("Boss", Ledger.SingularOf("Boss"));
    }

    // ------------------------------------------------------------------ Scrambles sections

    [Fact]
    public void Scrambles_sections_are_folders_that_scraps_move_between()
    {
        var poses = _ledger.AddScrapSection("Poses");
        _ledger.AddScrapSection("Ideas");
        Assert.Equal(new[] { "Poses", "Ideas" }, _ledger.GetScrapSections());
        Assert.True(Directory.Exists(Path.Combine(_ledger.ScramblesDir, "Poses")));

        var pose = _ledger.AddScrapFiles([MakeFile("pose.png")], poses).Single();
        Assert.Equal("Poses/pose.png", pose.FileRel);
        Assert.Equal("Poses", Ledger.ScrapSection(pose));
        var thought = _ledger.AddScrapText("A thought", "ideas"); // any case
        Assert.Equal("Ideas", Ledger.ScrapSection(thought));
        var loose = _ledger.AddScrapFiles([MakeFile("loose.png")]).Single();
        Assert.Equal("", Ledger.ScrapSection(loose));

        _ledger.MoveScrapToSection(loose.Id, "Ideas");
        var moved = _ledger.GetScrap(loose.Id)!;
        Assert.Equal("Ideas/loose.png", moved.FileRel);
        Assert.True(File.Exists(_ledger.ScrapPath(moved)));

        _ledger.MoveScrapSection("Ideas", -1);
        Assert.Equal(new[] { "Ideas", "Poses" }, _ledger.GetScrapSections());

        // A new name renames the folder; the scraps follow, also one in Discards.
        _ledger.DiscardScrap(thought.Id);
        Assert.Equal("Thoughts", _ledger.RenameScrapSection("Ideas", "Thoughts"));
        Assert.Equal(new[] { "Thoughts", "Poses" }, _ledger.GetScrapSections());
        Assert.Equal("Thoughts/loose.png", _ledger.GetScrap(loose.Id)!.FileRel);
        Assert.True(File.Exists(_ledger.ScrapPath(_ledger.GetScrap(loose.Id)!)));
        var restored = _ledger.RestoreScrap(thought.Id)!;
        Assert.Equal("Thoughts", Ledger.ScrapSection(restored));
        Assert.True(File.Exists(_ledger.ScrapPath(restored)));

        // Deleting a section keeps what was in it, unsorted.
        Assert.Equal(2, _ledger.DeleteScrapSection("Thoughts"));
        Assert.Equal(new[] { "Poses" }, _ledger.GetScrapSections());
        var unsorted = _ledger.GetScrap(loose.Id)!;
        Assert.Equal("loose.png", unsorted.FileRel);
        Assert.True(File.Exists(_ledger.ScrapPath(unsorted)));
        Assert.False(Directory.Exists(Path.Combine(_ledger.ScramblesDir, "Thoughts")));

        // Files put into a section folder in Explorer show up in that section.
        File.WriteAllText(Path.Combine(_ledger.ScramblesDir, "Poses", "from explorer.txt"), "hi");
        _ledger.RescanScraps();
        Assert.Contains(_ledger.GetScraps(), s => s.FileRel == "Poses/from explorer.txt");
    }

    // ------------------------------------------------------------------ renaming files

    [Fact]
    public void Scraps_can_be_renamed_and_keep_their_extension()
    {
        var scrap = _ledger.AddScrapFiles([MakeFile("IMG_0042.png")]).Single();

        Assert.Equal("Kael pose.png", _ledger.RenameScrap(scrap, "Kael pose"));
        Assert.True(File.Exists(Path.Combine(_ledger.ScramblesDir, "Kael pose.png")));
        Assert.False(File.Exists(Path.Combine(_ledger.ScramblesDir, "IMG_0042.png")));
        Assert.Equal("Kael pose.png", _ledger.GetScrap(scrap.Id)!.FileRel);
    }

    [Fact]
    public void Renaming_a_picture_rewrites_the_notes_that_show_it()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        var asset = _ledger.ImportFiles(AssetOwner.Of(hero), [MakeFile("IMG_1.png")], "Art").Single();
        Assert.Equal("Art/IMG_1.png", asset.FileRel);
        hero = _ledger.GetEntry(hero.Id)!;
        hero.Body = "Front: ![[IMG_1.png]]\nSide: [[Art/IMG_1.png|the sketch]]\nOld: ![x](Art/IMG_1.png)\nOther: ![[IMG_2.png]]";
        _ledger.SaveEntry(hero);

        Assert.Equal("Hero front.png", _ledger.RenameAssetFile(asset, "Hero front"));

        var body = _ledger.GetEntry(hero.Id)!.Body;
        Assert.Contains("Front: ![[Hero front.png]]", body);
        Assert.Contains("Side: [[Art/Hero front.png|the sketch]]", body);
        Assert.Contains("Old: ![x](Art/Hero%20front.png)", body);
        Assert.Contains("Other: ![[IMG_2.png]]", body);
    }

    [Fact]
    public void File_renames_keep_the_form_of_each_link()
    {
        var text = "![[old name.png]] [[Art/old name.png#top|alias]] ![a](Art/old%20name.png) [[old name]] ![b](other.png)";

        var result = WikiLinks.RenameFile(text, "Art/old name.png", "Art/new.png", out int replaced);

        Assert.Equal(3, replaced);
        Assert.Equal("![[new.png]] [[Art/new.png#top|alias]] ![a](Art/new.png) [[old name]] ![b](other.png)", result);
    }
}
