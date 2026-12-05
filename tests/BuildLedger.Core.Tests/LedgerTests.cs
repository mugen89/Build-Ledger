using BuildLedger.Core;
using BuildLedger.Core.Data;
using BuildLedger.Core.Models;

namespace BuildLedger.Core.Tests;

/// <summary>End-to-end tests against a real SQLite file and vault folder in a temp directory.</summary>
public sealed class LedgerTests : IDisposable
{
    readonly string _root;
    readonly Ledger _ledger;
    readonly AppSettings _settings = new() { UserName = "Tester" };

    public LedgerTests()
    {
        _root = Directory.CreateTempSubdirectory("bl-ledger-").FullName;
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
        var dir = Path.Combine(_root, "incoming");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Initialize_seeds_stamps_and_welcome_note()
    {
        Assert.NotEmpty(_ledger.GetStampTemplates());
        Assert.Contains(_ledger.GetInbox(), e => e.Title == "Welcome to Build Ledger");
        Assert.True(File.Exists(_ledger.Paths.DbPath));
    }

    [Fact]
    public void Creating_entries_builds_ordered_folder_structure_with_markdown_mirror()
    {
        var p = _ledger.CreateProject("Ashen Crown");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Kael Varn");

        var dir = _ledger.EntryDir(hero);
        Assert.Equal(Path.Combine(_root, "Vault", "Ashen Crown", "01 Characters", "Kael Varn"), dir);
        Assert.True(File.Exists(Path.Combine(dir, "Kael Varn.md")));
        Assert.True(File.Exists(Path.Combine(_root, "Vault", "Ashen Crown", "Ashen Crown.md")));
        Assert.NotEmpty(_ledger.GetFields(hero.Id)); // default bio template applied
    }

    [Fact]
    public void Bool_and_int_columns_round_trip()
    {
        var e = _ledger.CreateEntry(null, EntryKinds.Note, "Flags");
        e.IsPinned = true;
        e.Rating = 4;
        _ledger.SaveEntry(e);
        var loaded = _ledger.GetEntry(e.Id)!;
        Assert.True(loaded.IsPinned);
        Assert.Equal(4, loaded.Rating);
    }

    [Fact]
    public void Import_copies_files_into_collection_and_sets_cover()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        var assets = _ledger.ImportFiles(AssetOwner.Of(hero), [MakeFile("art.png"), MakeFile("notes.pdf")]);

        Assert.Equal(2, assets.Count);
        Assert.Equal("Art/art.png", assets[0].FileRel);
        Assert.Equal("Docs/notes.pdf", assets[1].FileRel);
        Assert.True(File.Exists(_ledger.AssetPath(assets[0])));
        Assert.Equal(assets[0].Id, _ledger.GetEntry(hero.Id)!.CoverAssetId);
    }

    [Fact]
    public void Import_name_pattern_is_applied()
    {
        _settings.ImportNamePattern = "{entry}_{n:00}";
        var hero = _ledger.CreateEntry(_ledger.CreateProject("P").Id, EntryKinds.Character, "Hero");
        var assets = _ledger.ImportFiles(AssetOwner.Of(hero), [MakeFile("a.png"), MakeFile("b.png")]);
        Assert.Equal("Hero_01.png", assets[0].FileName);
        Assert.Equal("Hero_02.png", assets[1].FileName);
    }

    [Fact]
    public void Renaming_entry_moves_folder_and_rewrites_links()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        _ledger.ImportFiles(AssetOwner.Of(hero), [MakeFile("art.png")]);
        var villain = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Villain", body: "Hates [[Hero]] and [[hero|that guy]].");

        Assert.Single(_ledger.GetBacklinks(hero));

        var result = _ledger.RenameEntry(hero, "Kael");
        Assert.Equal(1, result.LinksUpdated);
        Assert.False(result.FolderRenameFailed);

        var reloaded = _ledger.GetEntry(villain.Id)!;
        Assert.Equal("Hates [[Kael]] and [[Kael|that guy]].", reloaded.Body);
        Assert.EndsWith(Path.Combine("01 Characters", "Kael"), _ledger.EntryDir(_ledger.GetEntry(hero.Id)!));
        Assert.True(File.Exists(_ledger.AssetPath(_ledger.GetAssets(AssetOwner.Of(hero)).Single())));
        Assert.Single(_ledger.GetBacklinks(_ledger.GetEntry(hero.Id)!));
    }

    [Fact]
    public void Links_resolve_to_same_project_first()
    {
        var a = _ledger.CreateProject("A");
        var b = _ledger.CreateProject("B");
        var heroA = _ledger.CreateEntry(a.Id, EntryKinds.Character, "Hero");
        var heroB = _ledger.CreateEntry(b.Id, EntryKinds.Character, "Hero");
        var note = _ledger.CreateEntry(b.Id, EntryKinds.Note, "Note", body: "[[Hero]]");

        Assert.Equal(heroB.Id, _ledger.ResolveLink("hero", b.Id)!.Id);
        Assert.Empty(_ledger.GetBacklinks(heroA));
        Assert.Single(_ledger.GetBacklinks(heroB));
        Assert.Equal(heroB.Id, _ledger.GetOutgoingLinks(note).Single().Resolved!.Id);
    }

    [Fact]
    public void Discard_and_restore_entry_moves_folder_through_discards()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        var liveDir = _ledger.EntryDir(hero);

        _ledger.DiscardEntry(hero.Id);
        var discarded = _ledger.GetEntry(hero.Id)!;
        Assert.True(discarded.IsDiscarded);
        Assert.False(Directory.Exists(liveDir));
        Assert.StartsWith(Path.Combine(_root, "Vault", "_Discards"), _ledger.EntryDir(discarded));
        Assert.Contains(_ledger.GetDiscards(), d => d.Id == hero.Id);
        Assert.DoesNotContain(_ledger.GetProjectEntries(p.Id), e => e.Id == hero.Id);

        _ledger.RestoreEntry(hero.Id);
        Assert.True(Directory.Exists(liveDir));
        Assert.Empty(_ledger.GetDiscards());
    }

    [Fact]
    public void Discard_asset_moves_file_and_updates_cover()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        var assets = _ledger.ImportFiles(AssetOwner.Of(hero), [MakeFile("one.png"), MakeFile("two.png")]);
        var path = _ledger.AssetPath(assets[0]);

        _ledger.DiscardAsset(assets[0].Id);
        Assert.False(File.Exists(path));
        Assert.Equal(assets[1].Id, _ledger.GetEntry(hero.Id)!.CoverAssetId);

        _ledger.RestoreAsset(assets[0].Id);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Discard_project_then_restore_keeps_entries_reachable()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        _ledger.DiscardProject(p.Id);
        Assert.Empty(_ledger.GetProjects());
        Assert.True(Directory.Exists(_ledger.EntryDir(_ledger.GetEntry(hero.Id)!)));
        _ledger.RestoreProject(p.Id);
        Assert.Single(_ledger.GetProjects());
        Assert.Equal(Path.Combine(_root, "Vault", "P", "01 Characters", "Hero"), _ledger.EntryDir(_ledger.GetEntry(hero.Id)!));
    }

    [Fact]
    public void Permanent_delete_removes_rows_and_files()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        _ledger.AddTag(hero.Id, ItemTypes.Entry, "keep");
        var dir = _ledger.EntryDir(hero);
        _ledger.DeleteEntryPermanently(hero.Id);
        Assert.Null(_ledger.GetEntry(hero.Id));
        Assert.False(Directory.Exists(dir));
        Assert.Equal(0, _ledger.GetTags().Single().Usage);
    }

    [Fact]
    public void Tags_are_case_insensitive_and_mergeable()
    {
        var e1 = _ledger.CreateEntry(null, EntryKinds.Note, "One");
        var e2 = _ledger.CreateEntry(null, EntryKinds.Note, "Two");
        _ledger.AddTag(e1.Id, ItemTypes.Entry, "#Hero");
        _ledger.AddTag(e2.Id, ItemTypes.Entry, "hero");
        var tags = _ledger.GetTags();
        Assert.Single(tags);
        Assert.Equal(2, tags[0].Usage);

        var villain = _ledger.AddTag(e1.Id, ItemTypes.Entry, "villain");
        _ledger.RenameTag(villain.Id, "HERO"); // merges
        Assert.Single(_ledger.GetTags());
    }

    [Fact]
    public void Stamps_expand_tokens_and_count()
    {
        var p = _ledger.CreateProject("Proj");
        var e = _ledger.CreateEntry(p.Id, EntryKinds.Prop, "Sword");
        var template = new StampTemplate { Name = "Draft", Template = "Draft #{n} by {user} for {project}" };
        _ledger.SaveStampTemplate(template);
        _ledger.ApplyStamp(e.Id, ItemTypes.Entry, template);
        var second = _ledger.ApplyStamp(e.Id, ItemTypes.Entry, template);
        Assert.Equal("Draft #2 by Tester for Proj", second.Text);
        Assert.Equal(2, _ledger.GetStamps(e.Id).Count);
    }

    [Fact]
    public void Revisions_and_search()
    {
        var e = _ledger.CreateEntry(null, EntryKinds.Note, "Dragon lore", body: "The wyrm sleeps under the mountain.");
        _ledger.CreateRevision(e, _ledger.GetFields(e.Id), "first");
        Assert.Single(_ledger.GetRevisions(e.Id));
        Assert.Contains(_ledger.Search("wyrm"), h => h.Id == e.Id && h.Snippet != null);
        Assert.Contains(_ledger.Search("DRAGON"), h => h.Id == e.Id);
    }

    [Fact]
    public void Move_entry_between_projects_and_kinds()
    {
        var idea = _ledger.CreateEntry(null, EntryKinds.Note, "Idea");
        var p = _ledger.CreateProject("P");
        _ledger.MoveEntry(idea, p.Id, EntryKinds.Location);
        var moved = _ledger.GetEntry(idea.Id)!;
        Assert.Equal(p.Id, moved.ProjectId);
        Assert.Equal(Path.Combine(_root, "Vault", "P", "03 Locations", "Idea"), _ledger.EntryDir(moved));
    }

    [Fact]
    public void Duplicate_copies_fields_tags_and_files()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        _ledger.AddTag(hero.Id, ItemTypes.Entry, "main");
        _ledger.ImportFiles(AssetOwner.Of(hero), [MakeFile("art.png")]);
        var copy = _ledger.DuplicateEntry(hero.Id);
        Assert.Equal("Hero (copy)", copy.Title);
        Assert.Single(_ledger.GetTagsFor(copy.Id));
        var copyAsset = _ledger.GetAssets(AssetOwner.Of(copy)).Single();
        Assert.True(File.Exists(_ledger.AssetPath(copyAsset)));
        Assert.Equal(copyAsset.Id, _ledger.GetEntry(copy.Id)!.CoverAssetId);
    }

    [Fact]
    public void Rescan_registers_files_added_outside_the_app()
    {
        var hero = _ledger.CreateEntry(_ledger.CreateProject("P").Id, EntryKinds.Character, "Hero");
        var dir = Path.Combine(_ledger.EntryDir(hero), "Renders");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "gen_001.png"), "x");
        var result = _ledger.RescanFolder(AssetOwner.Of(hero));
        Assert.Equal(1, result.Added);
        Assert.Equal("Renders", _ledger.GetAssets(AssetOwner.Of(hero)).Single().Collection);
    }

    [Fact]
    public void Connections_and_board()
    {
        var p = _ledger.CreateProject("P");
        var a = _ledger.CreateEntry(p.Id, EntryKinds.Character, "A");
        var b = _ledger.CreateEntry(p.Id, EntryKinds.Character, "B", body: "[[A]]");
        _ledger.Connect(a.Id, b.Id, "rival of");
        Assert.Equal("rival of", _ledger.GetConnections(b.Id).Single().Label);
        Assert.Single(_ledger.GetLinkEdgesAmong([a, b]));
        var board = _ledger.GetCurrentBoard(p.Id);
        _ledger.SavePlacements(board.Id, [new BoardPlacement { BoardId = board.Id, ItemId = a.Id, ItemType = ItemTypes.Entry, X = 10, Y = 20 }]);
        var placed = _ledger.GetPlacements(board.Id).Single(x => x.ItemId == a.Id);
        Assert.Equal((10d, 20d), (placed.X, placed.Y));
    }

    [Fact]
    public void Demo_project_and_backup()
    {
        var demo = _ledger.CreateDemoProject();
        Assert.True(_ledger.GetProjectEntries(demo.Id).Count >= 9);
        var backup = Backups.BackupDatabase(_ledger, 3);
        Assert.True(File.Exists(backup));
        var zip = Backups.CreateFullBackup(_ledger);
        Assert.True(new FileInfo(zip).Length > 0);
    }
}
