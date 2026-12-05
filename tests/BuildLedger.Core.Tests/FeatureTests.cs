using BuildLedger.Core;
using BuildLedger.Core.Data;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;

namespace BuildLedger.Core.Tests;

/// <summary>Boards, Scrambles, folders, story outlines, storyboards and rename references (schema v2).</summary>
public sealed class FeatureTests : IDisposable
{
    readonly string _root;
    readonly Ledger _ledger;
    readonly AppSettings _settings = new() { UserName = "Tester" };

    public FeatureTests()
    {
        _root = Directory.CreateTempSubdirectory("bl-feature-").FullName;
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

    string VaultFile(params string[] parts) => Path.Combine([_root, "Vault", .. parts]);

    // ------------------------------------------------------------------ migration

    [Fact]
    public void Upgrading_a_v1_database_moves_the_board_into_a_main_board()
    {
        var dir = Directory.CreateTempSubdirectory("bl-v1-").FullName;
        try
        {
            var db = new Database(Path.Combine(dir, "ledger.db"));
            db.Migrate([Database.Migrations[0]]);
            using (var c = db.Open())
            {
                c.Execute("""
                    INSERT INTO projects (id, name, folder_rel, created_at, updated_at) VALUES ('p1', 'Old', 'Old', 1, 1);
                    INSERT INTO board_positions (project_id, item_id, x, y) VALUES ('p1', 'e1', 10, 20), ('p1', 'n1', 99, 99);
                    INSERT INTO board_notes (id, project_id, text, color, x, y, width, created_at, updated_at)
                    VALUES ('n1', 'p1', 'Theme', '#FBBF24', 30, 40, 250, 1, 1);
                    """);
            }

            var result = db.Initialize(Path.Combine(dir, "Backups"));

            Assert.True(result.Upgraded);
            Assert.Equal(Database.SchemaVersion, result.To);
            using var check = db.Open();
            var board = check.QuerySingle<Board>("SELECT * FROM boards WHERE project_id='p1'");
            Assert.Equal("Main board", board.Title);
            Assert.True(board.AutoEntries);
            var items = check.Query<BoardPlacement>("SELECT * FROM board_items WHERE board_id=@Id", board).ToDictionary(p => p.ItemId);
            Assert.Equal((ItemTypes.Entry, 10d, 20d), (items["e1"].ItemType, items["e1"].X, items["e1"].Y));
            Assert.Equal((ItemTypes.BoardNote, 30d, 40d, 250d), (items["n1"].ItemType, items["n1"].X, items["n1"].Y, items["n1"].Width));
            Assert.Equal(board.Id, check.ExecuteScalar<string>("SELECT board_id FROM board_notes WHERE id='n1'"));
            Assert.Equal(0, check.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master WHERE name='board_positions'"));
        }
        finally
        {
            Database.ReleaseAll();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    // ------------------------------------------------------------------ boards

    [Fact]
    public void Boards_place_hide_duplicate_and_delete()
    {
        var p = _ledger.CreateProject("P");
        var a = _ledger.CreateEntry(p.Id, EntryKinds.Character, "A");
        var main = _ledger.GetCurrentBoard(p.Id);
        Assert.True(main.AutoEntries);
        Assert.Equal("Main board", main.Title);

        var mood = _ledger.CreateBoard(p.Id, "Mood");
        Assert.False(mood.AutoEntries);
        _ledger.PlaceOnBoard(mood.Id, a.Id, ItemTypes.Entry, 10, 20);
        var note = _ledger.CreateBoardNote(mood, 300, 40, "Palette", "#4ADE80");
        _ledger.Connect(a.Id, note.Id, "mood");
        Assert.Equal(2, _ledger.GetPlacements(mood.Id).Count);
        Assert.Contains(_ledger.BoardsShowing(a.Id), b => b.Id == mood.Id);

        // Removing from an automatic board only hides the entry there.
        _ledger.RemoveFromBoard(main.Id, a.Id, ItemTypes.Entry);
        Assert.True(_ledger.GetPlacements(main.Id).Single(x => x.ItemId == a.Id).Hidden);
        // Placing it again shows it.
        _ledger.PlaceOnBoard(main.Id, a.Id, ItemTypes.Entry, 5, 5);
        Assert.False(_ledger.GetPlacements(main.Id).Single(x => x.ItemId == a.Id).Hidden);

        var copy = _ledger.DuplicateBoard(mood.Id);
        Assert.Equal(2, _ledger.GetPlacements(copy.Id).Count);
        var copiedNote = Assert.Single(_ledger.GetBoardNotes(copy.Id));
        Assert.NotEqual(note.Id, copiedNote.Id);
        Assert.Contains(_ledger.GetConnections(a.Id), x => x.OtherId == copiedNote.Id);

        // Removing from a curated board deletes the placement.
        _ledger.RemoveFromBoard(mood.Id, a.Id, ItemTypes.Entry);
        Assert.DoesNotContain(_ledger.GetPlacements(mood.Id), x => x.ItemId == a.Id);

        _ledger.DeleteBoard(copy.Id);
        Assert.Null(_ledger.GetBoard(copy.Id));
        Assert.Null(_ledger.GetBoardNote(copiedNote.Id));
        Assert.DoesNotContain(_ledger.GetConnections(a.Id), x => x.OtherId == copiedNote.Id);
        Assert.Equal(2, _ledger.GetBoards(p.Id).Count);

        _ledger.MarkBoardOpened(mood.Id);
        Assert.Equal(mood.Id, _ledger.GetCurrentBoard(p.Id).Id);
    }

    // ------------------------------------------------------------------ scrambles

    [Fact]
    public void Scrambles_hold_files_and_text_and_go_through_discards()
    {
        var text = _ledger.AddScrapText("Idea: the sword is alive\nIt hums at night.");
        Assert.True(text.IsText);
        Assert.Equal("Idea: the sword is alive\nIt hums at night.", _ledger.ReadScrapText(text));
        Assert.True(File.Exists(_ledger.ScrapPath(text)));
        Assert.StartsWith(Path.Combine(_root, "Vault", "_Scrambles"), _ledger.ScrapPath(text));

        var files = _ledger.AddScrapFiles([MakeFile("ref.png"), MakeFile("ref.png")]);
        Assert.Equal(2, files.Count);
        Assert.NotEqual(files[0].FileName, files[1].FileName);
        Assert.Equal(3, _ledger.CountScraps());
        Assert.Equal(files[1].Id, _ledger.GetScraps()[0].Id); // newest first

        _ledger.DiscardScrap(files[0].Id);
        Assert.Equal(2, _ledger.CountScraps());
        var discarded = Assert.Single(_ledger.GetDiscards(), d => d.Type == ItemTypes.Scrap);
        Assert.Equal("Scrambles", discarded.Origin);
        Assert.False(File.Exists(Path.Combine(_ledger.ScramblesDir, files[0].FileName)));

        _ledger.RestoreItem(ItemTypes.Scrap, files[0].Id);
        Assert.Equal(3, _ledger.CountScraps());
        Assert.True(File.Exists(_ledger.ScrapPath(_ledger.GetScrap(files[0].Id)!)));

        // Files dropped into the folder from outside, and files deleted outside.
        File.WriteAllText(Path.Combine(_ledger.ScramblesDir, "outside.txt"), "hello");
        File.Delete(_ledger.ScrapPath(text));
        var rescan = _ledger.RescanScraps();
        Assert.Equal((1, 1), (rescan.Added, rescan.Missing));
        Assert.Contains(_ledger.GetScraps(), s => s.FileName == "outside.txt");
        Assert.Null(_ledger.GetScrap(text.Id));
    }

    [Fact]
    public void Scraps_can_be_pulled_into_an_entry_and_pushed_back()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        var scrap = _ledger.AddScrapFiles([MakeFile("pose.png")]).Single();

        var asset = _ledger.ScrapToAsset(scrap, AssetOwner.Of(hero), "Scenes/Tavern")!;
        Assert.Equal("Scenes/Tavern/pose.png", asset.FileRel);
        Assert.True(File.Exists(_ledger.AssetPath(asset)));
        Assert.NotNull(_ledger.GetScrap(scrap.Id)); // copy by default

        var moved = _ledger.ScrapToAsset(scrap, AssetOwner.Of(hero), null, move: true)!;
        Assert.Null(_ledger.GetScrap(scrap.Id));
        Assert.True(File.Exists(_ledger.AssetPath(moved)));

        var back = _ledger.AssetToScrap(asset)!;
        Assert.True(File.Exists(_ledger.ScrapPath(back)));
        Assert.True(File.Exists(_ledger.AssetPath(asset))); // the entry keeps its file
    }

    // ------------------------------------------------------------------ folders

    [Fact]
    public void Entry_folders_nest_rename_move_and_delete()
    {
        var p = _ledger.CreateProject("P");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        var owner = AssetOwner.Of(hero);

        var scenes = _ledger.CreateFolder(owner, null, "Scenes");
        var tavern = _ledger.CreateFolder(owner, scenes, "Tavern");
        Assert.Equal("Scenes", scenes);
        Assert.Equal("Scenes/Tavern", tavern);
        Assert.True(Directory.Exists(Path.Combine(_ledger.EntryDir(hero), "Scenes", "Tavern")));
        Assert.Equal("Scenes/Tavern (2)", _ledger.CreateFolder(owner, null, "Scenes/Tavern"));
        Assert.Equal("Act 1/Day", _ledger.CreateFolder(owner, "", " Act 1 / Day "));

        var asset = _ledger.ImportFiles(owner, [MakeFile("shot.png")], tavern).Single();
        Assert.Equal("Scenes/Tavern/shot.png", asset.FileRel);
        Assert.Equal("Scenes/Tavern", asset.Folder);

        var folders = _ledger.GetFolders(owner).Select(f => f.Path).ToList();
        Assert.Contains("Scenes", folders);
        Assert.Contains("Scenes/Tavern", folders);
        Assert.Contains("Art", folders); // the kind's default folders are offered too
        Assert.True(folders.IndexOf("Scenes") < folders.IndexOf("Scenes/Tavern"));

        var renamed = _ledger.RenameFolder(owner, "Scenes", "Shots");
        Assert.Equal("Shots", renamed);
        asset = _ledger.GetAsset(asset.Id)!;
        Assert.Equal("Shots/Tavern/shot.png", asset.FileRel);
        Assert.True(File.Exists(_ledger.AssetPath(asset)));

        var moved = _ledger.MoveFolder(owner, "Shots/Tavern", null);
        Assert.Equal("Tavern", moved);
        asset = _ledger.GetAsset(asset.Id)!;
        Assert.Equal("Tavern/shot.png", asset.FileRel);
        Assert.Throws<InvalidOperationException>(() => _ledger.MoveFolder(owner, "Shots", "Shots"));

        _ledger.MoveAssetToFolder(asset, "Shots");
        Assert.Equal("Shots/shot.png", _ledger.GetAsset(asset.Id)!.FileRel);

        Assert.Equal(1, _ledger.DeleteFolder(owner, "Shots"));
        Assert.True(_ledger.GetAsset(asset.Id)!.IsDiscarded);
        Assert.False(Directory.Exists(Path.Combine(_ledger.EntryDir(hero), "Shots")));
    }

    [Fact]
    public void Project_files_folders_and_nested_rescan()
    {
        var p = _ledger.CreateProject("P");
        var owner = AssetOwner.Of(p);
        var f = _ledger.CreateFolder(owner, null, "Concepts");
        Assert.True(Directory.Exists(VaultFile("P", "_Project Files", "Concepts")));
        var a = _ledger.ImportFiles(owner, [MakeFile("map.png")], f).Single();
        Assert.Equal("_Project Files/Concepts/map.png", a.FileRel);
        Assert.Equal("Concepts", a.Folder);

        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Hero");
        var deep = Path.Combine(_ledger.EntryDir(hero), "Renders", "Day 1");
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "gen.png"), "x");
        _ledger.RescanFolder(AssetOwner.Of(hero));
        var found = _ledger.GetAssets(AssetOwner.Of(hero)).Single();
        Assert.Equal("Renders/Day 1", found.Folder);
        Assert.Equal("Renders/Day 1", found.Collection);

        _ledger.MoveAssetToEntry(a, _ledger.GetEntry(hero.Id)!);
        Assert.Equal("Concepts/map.png", _ledger.GetAsset(a.Id)!.FileRel);
    }

    // ------------------------------------------------------------------ story

    [Fact]
    public void Story_lanes_and_cards_move_delete_restore_and_mirror()
    {
        var p = _ledger.CreateProject("Saga");
        var act1 = _ledger.CreateLane(p.Id, "Act I", "#60A5FA");
        var act2 = _ledger.CreateLane(p.Id, "Act II");
        var a = _ledger.CreateCard(p.Id, act1.Id, StoryCardKinds.Scene, "Arrival", "The hero arrives.");
        var b = _ledger.CreateCard(p.Id, act1.Id, StoryCardKinds.Choice, "Fight or flee?");
        var c = _ledger.CreateCard(p.Id, act1.Id, StoryCardKinds.Ending, "Fled");
        var first = _ledger.CreateCard(p.Id, act1.Id, StoryCardKinds.Beat, "Opening", index: 0);
        Assert.Equal(["Opening", "Arrival", "Fight or flee?", "Fled"], Titles(act1.Id));

        _ledger.MoveCard(c.Id, act2.Id, 0);
        Assert.Equal(["Opening", "Arrival", "Fight or flee?"], Titles(act1.Id));
        Assert.Equal(["Fled"], Titles(act2.Id));
        _ledger.MoveCard(first.Id, act1.Id, 2);
        Assert.Equal(["Arrival", "Fight or flee?", "Opening"], Titles(act1.Id));

        _ledger.Connect(b.Id, c.Id, "Flee");
        var mirror = File.ReadAllText(VaultFile("Saga", Ledger.StoryMirrorFile));
        Assert.Contains("## Act I", mirror);
        Assert.Contains("### Fight or flee? · Choice", mirror);
        Assert.Contains("*Flee* → Fled", mirror);

        var story = _ledger.GetStoryBoard(p.Id);
        _ledger.PlaceOnBoard(story.Id, b.Id, ItemTypes.Card, 100, 100);
        var backup = _ledger.DeleteCard(b.Id)!;
        Assert.Null(_ledger.GetCard(b.Id));
        Assert.Empty(_ledger.GetConnections(c.Id));
        _ledger.RestoreCard(backup);
        Assert.NotNull(_ledger.GetCard(b.Id));
        Assert.Single(_ledger.GetConnections(c.Id));
        Assert.Contains(_ledger.GetPlacements(story.Id), x => x.ItemId == b.Id);
        Assert.Equal(["Arrival", "Fight or flee?", "Opening"], Titles(act1.Id));

        _ledger.DeleteLane(act2.Id, deleteCards: false);
        Assert.Equal(["Arrival", "Fight or flee?", "Opening", "Fled"], Titles(act1.Id));
        _ledger.DeleteLane(act1.Id, deleteCards: true);
        Assert.Equal(0, _ledger.CountCards(p.Id));
        Assert.False(File.Exists(VaultFile("Saga", Ledger.StoryMirrorFile)));

        List<string> Titles(string laneId) =>
            _ledger.GetCards(p.Id).Where(x => x.LaneId == laneId).OrderBy(x => x.SortOrder).Select(x => x.Title).ToList();
    }

    [Fact]
    public void Story_templates_promote_and_ai_prompt()
    {
        var p = _ledger.CreateProject("Saga", description: "A heist in a floating city.");
        var hero = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Mira Quell");
        hero.Summary = "A thief who can't lie.";
        _ledger.SaveEntry(hero);

        var template = StoryTools.Template("branching")!;
        var lanes = _ledger.ApplyStoryTemplate(p.Id, template);
        Assert.Equal(template.Lanes.Count, lanes.Count);
        Assert.Equal(template.Lanes.Sum(l => l.Cards.Count), _ledger.CountCards(p.Id));

        var choice = _ledger.GetCards(p.Id).First(c => c.Kind == StoryCardKinds.Choice);
        var entry = _ledger.PromoteCard(choice.Id);
        Assert.Equal(EntryKinds.Narrative, entry.Kind);
        Assert.Equal(choice.Title, entry.Title);
        Assert.Equal("Choice", _ledger.GetFields(entry.Id).Single(f => f.Label == "Type").Value);
        Assert.Equal(entry.Id, _ledger.GetCard(choice.Id)!.EntryId);
        Assert.Equal(entry.Id, _ledger.PromoteCard(choice.Id).Id); // promoting twice reuses the entry

        var prompt = _ledger.BuildStoryPrompt(p.Id, StoryTools.AiRequests[0].Instruction);
        Assert.Contains("A heist in a floating city.", prompt);
        Assert.Contains("**Mira Quell** — A thief who can't lie.", prompt);
        Assert.Contains("### Prologue", prompt);
        Assert.Contains("[Choice] First real choice", prompt);
    }

    // ------------------------------------------------------------------ storyboards

    [Fact]
    public void Storyboard_panels_reorder_delete_restore_and_mirror()
    {
        var p = _ledger.CreateProject("P");
        var sb = _ledger.CreateEntry(p.Id, EntryKinds.Storyboard, "Opening");
        Assert.Contains(_ledger.GetFields(sb.Id), f => f.Label == "Aspect ratio");

        var fromFiles = _ledger.AddPanelsFromFiles(sb, [MakeFile("one.png"), MakeFile("notes.txt")]);
        var img = Assert.Single(fromFiles); // only images become panels
        Assert.Equal("Panels/one.png", _ledger.GetAsset(img.AssetId)!.FileRel);

        var two = _ledger.AddPanel(sb.Id);
        two.Shot = "Close-up";
        two.Action = "A hand on the hilt.";
        two.Dialogue = "Not yet.";
        two.DurationMs = 1500;
        _ledger.SavePanel(two);
        var zero = _ledger.AddPanel(sb.Id, 0);

        Assert.Equal([zero.Id, img.Id, two.Id], _ledger.GetPanels(sb.Id).Select(x => x.Id));
        _ledger.ReorderPanels(sb.Id, [two.Id, zero.Id, img.Id]);
        Assert.Equal([two.Id, zero.Id, img.Id], _ledger.GetPanels(sb.Id).Select(x => x.Id));

        var dup = _ledger.DuplicatePanel(two.Id);
        Assert.Equal("Close-up", dup.Shot);
        Assert.Equal(1, _ledger.GetPanels(sb.Id).ToList().FindIndex(x => x.Id == dup.Id));

        var removed = _ledger.DeletePanel(zero.Id)!;
        Assert.Equal(3, _ledger.CountPanels(sb.Id));
        _ledger.RestorePanel(removed);
        Assert.Equal(4, _ledger.CountPanels(sb.Id));
        Assert.Equal(zero.Id, _ledger.GetPanels(sb.Id)[2].Id);

        var md = File.ReadAllText(Path.Combine(_ledger.EntryDir(sb), "Opening.md"));
        Assert.Contains("## Storyboard", md);
        Assert.Contains("### 1 · Close-up · 1.5s", md);
        Assert.Contains("> Not yet.", md);
        Assert.Contains("![Panel 4](Panels/one.png)", md);

        var list = StoryTools.ShotList("Opening", _ledger.GetPanels(sb.Id));
        Assert.Contains("| 1 | Close-up |  | A hand on the hilt. | Not yet. |  | 1.5s |  |", list);
    }

    // ------------------------------------------------------------------ rename references

    [Fact]
    public void Renaming_rewrites_links_everywhere_and_finds_plain_mentions()
    {
        var p = _ledger.CreateProject("P");
        var kael = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Kael Varn");
        var fields = _ledger.GetFields(kael.Id).ToList();
        fields.Single(f => f.Label == "Full name").Value = "Kael Varn";
        _ledger.SaveEntry(kael, fields);
        var prompt = _ledger.CreateEntry(p.Id, EntryKinds.Prompt, "Kael Varn — prompt", parentId: kael.Id,
            body: "Portrait of Kael Varn, scarred jaw", applyDefaultTemplate: false);
        var other = _ledger.CreateEntry(p.Id, EntryKinds.Narrative, "Act I",
            body: "[[Kael Varn]] meets Seraphine. Varn's sword is cracked. Kael Varnish is unrelated.", applyDefaultTemplate: false);
        var note = _ledger.CreateBoardNote(_ledger.GetCurrentBoard(p.Id), 0, 0, "Ask [[Kael Varn]] about the oath");
        var card = _ledger.CreateCard(p.Id, null, StoryCardKinds.Beat, "Kael Varn falls", "[[Kael Varn|Kael]] falls.");
        var file = _ledger.ImportFiles(AssetOwner.Of(kael), [MakeFile("Kael Varn turnaround.png")]).Single();

        kael = _ledger.GetEntry(kael.Id)!;
        var result = _ledger.RenameEntry(kael, "Kael Ashborn");
        Assert.True(result.LinksUpdated >= 3);
        Assert.StartsWith("[[Kael Ashborn]] meets", _ledger.GetEntry(other.Id)!.Body);
        Assert.Equal("Ask [[Kael Ashborn]] about the oath", _ledger.GetBoardNote(note.Id)!.Text);
        Assert.Equal("[[Kael Ashborn|Kael]] falls.", _ledger.GetCard(card.Id)!.Text);

        var hits = _ledger.FindRenameReferences(_ledger.GetEntry(kael.Id)!, "Kael Varn", "Kael Ashborn");
        Assert.Contains(hits, h => h.Target == RenameTargets.EntryField && h.ItemId == kael.Id && !h.IsPartial);
        Assert.Contains(hits, h => h.Target == RenameTargets.EntryTitle && h.ItemId == prompt.Id);
        Assert.Contains(hits, h => h.Target == RenameTargets.EntryBody && h.ItemId == prompt.Id);
        Assert.Contains(hits, h => h.Target == RenameTargets.CardTitle && h.ItemId == card.Id);
        Assert.Contains(hits, h => h.Target == RenameTargets.AssetFile && h.ItemId == file.Id && h.To == "Kael Ashborn turnaround.png");
        var partial = Assert.Single(hits, h => h.IsPartial && h.ItemId == other.Id);
        Assert.Equal(("Varn", "Ashborn", 1), (partial.From, partial.To, partial.Count)); // not "Varnish", not the link
        Assert.DoesNotContain(hits, h => h.ItemId == other.Id && !h.IsPartial); // only a link, already rewritten
        Assert.DoesNotContain(hits, h => h.Target == RenameTargets.BoardNote); // only a link, already rewritten

        var applied = _ledger.ApplyRenameReferences(hits.Where(h => !h.IsPartial));
        Assert.Equal(0, applied.Failed);
        var fresh = _ledger.GetEntry(prompt.Id)!;
        Assert.Equal("Kael Ashborn — prompt", fresh.Title);
        Assert.Equal("Portrait of Kael Ashborn, scarred jaw", fresh.Body);
        Assert.EndsWith("Kael Ashborn — prompt", _ledger.EntryDir(fresh));
        Assert.Equal("Kael Ashborn", _ledger.GetFields(kael.Id).Single(f => f.Label == "Full name").Value);
        Assert.Equal("Kael Ashborn falls", _ledger.GetCard(card.Id)!.Title);
        var renamedFile = _ledger.GetAsset(file.Id)!;
        Assert.Equal("Kael Ashborn turnaround.png", renamedFile.FileName);
        Assert.True(File.Exists(_ledger.AssetPath(renamedFile)));
        Assert.Contains("Varn's sword", _ledger.GetEntry(other.Id)!.Body); // partial hits were not selected

        _ledger.ApplyRenameReferences([partial]);
        Assert.Contains("Ashborn's sword", _ledger.GetEntry(other.Id)!.Body);
        Assert.Contains("Kael Varnish", _ledger.GetEntry(other.Id)!.Body);
        Assert.Empty(_ledger.FindRenameReferences(_ledger.GetEntry(kael.Id)!, "Kael Varn", "Kael Ashborn"));
    }

    [Fact]
    public void Demo_project_has_boards_story_and_storyboard()
    {
        var demo = _ledger.CreateDemoProject();
        Assert.Equal(2, _ledger.GetBoards(demo.Id).Count);
        Assert.True(_ledger.CountCards(demo.Id) >= 8);
        var sb = _ledger.GetProjectEntries(demo.Id).Single(e => e.Kind == EntryKinds.Storyboard);
        Assert.Equal(5, _ledger.CountPanels(sb.Id));
        Assert.NotEmpty(_ledger.GetStoryChoices(demo.Id));
        Assert.Equal("Main board", _ledger.GetCurrentBoard(demo.Id).Title);
    }
}
