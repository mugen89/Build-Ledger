using BuildLedger.Core.Data;
using BuildLedger.Core.Models;
using Dapper;

namespace BuildLedger.Core.Tests;

/// <summary>Schema v4: the Scrambles' second pile, prompt snippets (Vault\_Prompt Snippets).</summary>
public sealed class PromptSnippetTests : IDisposable
{
    readonly string _root;
    readonly Ledger _ledger;

    public PromptSnippetTests()
    {
        _root = Directory.CreateTempSubdirectory("bl-prompts-").FullName;
        _ledger = new Ledger(new AppPaths(_root));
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

    const string Prompts = ScrapPiles.Prompts;

    [Fact]
    public void The_v4_schema_gives_scraps_a_pile_and_a_use_count()
    {
        Assert.True(Database.SchemaVersion >= 4);
        using var c = _ledger.Db.Open();
        var columns = c.Query<string>("SELECT name FROM pragma_table_info('scraps')").ToList();
        Assert.Contains("pile", columns);
        Assert.Contains("uses", columns);
        Assert.Contains("used_at", columns);
        Assert.True(Directory.Exists(Path.Combine(_root, "Vault", "_Prompt Snippets")));
    }

    [Fact]
    public void Scraps_from_a_v3_database_stay_in_the_scraps_pile()
    {
        var dir = Directory.CreateTempSubdirectory("bl-v3-").FullName;
        try
        {
            var db = new Database(Path.Combine(dir, "ledger.db"));
            db.Migrate(Database.Migrations.Where(m => m.Version <= 3).ToList());
            using (var c = db.Open())
                c.Execute("INSERT INTO scraps (id, file_rel, kind, created_at, updated_at) VALUES ('s1', 'idea.md', 'document', 1, 1)");

            var result = db.Initialize();

            Assert.Equal(3, result.From);
            using var check = db.Open();
            var s = check.QuerySingle<Scrap>("SELECT * FROM scraps WHERE id='s1'");
            Assert.Equal(ScrapPiles.Scraps, s.Pile);
            Assert.Equal(0, s.Uses);
            Assert.Null(s.UsedAt);
        }
        finally
        {
            Database.ReleaseAll();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Prompt_snippets_have_their_own_folder_and_list()
    {
        var idea = _ledger.AddScrapText("What if the sword is alive?");
        var snippet = _ledger.AddScrapText("masterpiece, best quality, sharp focus", pile: Prompts);

        Assert.True(snippet.IsPrompt);
        Assert.False(idea.IsPrompt);
        Assert.StartsWith(Path.Combine(_root, "Vault", "_Prompt Snippets"), _ledger.ScrapPath(snippet));
        Assert.True(File.Exists(_ledger.ScrapPath(snippet)));
        Assert.Equal("masterpiece, best quality, sharp focus", _ledger.ReadScrapText(snippet));

        Assert.Equal(snippet.Id, Assert.Single(_ledger.GetScraps(Prompts)).Id);
        Assert.Equal(idea.Id, Assert.Single(_ledger.GetScraps(ScrapPiles.Scraps)).Id);
        Assert.Equal(2, _ledger.GetScraps().Count);
        Assert.Equal(1, _ledger.CountScraps(Prompts));
        Assert.Equal(2, _ledger.CountScraps());

        var named = _ledger.AddScrapText("rim light, volumetric fog", pile: Prompts, name: "Moody light");
        Assert.Equal("Moody light.md", named.FileName);
    }

    [Fact]
    public void Each_pile_has_its_own_sections()
    {
        var styles = _ledger.AddScrapSection("Styles", Prompts);
        _ledger.AddScrapSection("Styles"); // a scraps section with the same name is a different folder
        Assert.Equal(new[] { "Styles" }, _ledger.GetScrapSections(Prompts));
        Assert.True(Directory.Exists(Path.Combine(_ledger.PromptSnippetsDir, "Styles")));
        Assert.True(Directory.Exists(Path.Combine(_ledger.ScramblesDir, "Styles")));

        var watercolor = _ledger.AddScrapText("watercolor, soft edges", "styles", Prompts);
        Assert.Equal("Styles", Ledger.ScrapSection(watercolor));
        Assert.StartsWith(Path.Combine(_ledger.PromptSnippetsDir, "Styles"), _ledger.ScrapPath(watercolor));

        _ledger.AddScrapSection("Lighting", Prompts);
        _ledger.MoveScrapSection("Lighting", -1, Prompts);
        Assert.Equal(new[] { "Lighting", "Styles" }, _ledger.GetScrapSections(Prompts));
        Assert.Equal(new[] { "Styles" }, _ledger.GetScrapSections());

        Assert.Equal("Looks", _ledger.RenameScrapSection(styles, "Looks", Prompts));
        var renamed = _ledger.GetScrap(watercolor.Id)!;
        Assert.Equal("Looks", Ledger.ScrapSection(renamed));
        Assert.True(File.Exists(_ledger.ScrapPath(renamed)));
        Assert.True(Directory.Exists(Path.Combine(_ledger.ScramblesDir, "Styles"))); // the other pile's section is untouched

        _ledger.MoveScrapToSection(watercolor.Id, "Lighting");
        Assert.Equal("Lighting", Ledger.ScrapSection(_ledger.GetScrap(watercolor.Id)!));

        Assert.Equal(1, _ledger.DeleteScrapSection("Lighting", Prompts));
        var loose = _ledger.GetScrap(watercolor.Id)!;
        Assert.Equal("", Ledger.ScrapSection(loose));
        Assert.Equal(Prompts, loose.Pile);
        Assert.True(File.Exists(Path.Combine(_ledger.PromptSnippetsDir, loose.FileName)));
    }

    [Fact]
    public void The_prompts_pile_takes_text_only()
    {
        var added = _ledger.AddScrapFiles([MakeFile("ref.png"), MakeFile("negatives.txt", "blurry, lowres")], pile: Prompts);

        var only = Assert.Single(added);
        Assert.Equal("negatives.txt", only.FileName);
        Assert.Equal(Prompts, only.Pile);
        Assert.Equal(0, _ledger.CountScraps(ScrapPiles.Scraps));
    }

    [Fact]
    public void Rescan_picks_up_text_put_into_the_prompts_folder()
    {
        Directory.CreateDirectory(Path.Combine(_ledger.PromptSnippetsDir, "Lighting"));
        File.WriteAllText(Path.Combine(_ledger.PromptSnippetsDir, "Lighting", "rim light.md"), "rim light, backlit");
        File.WriteAllText(Path.Combine(_ledger.PromptSnippetsDir, "not a prompt.png"), "x");
        File.WriteAllText(Path.Combine(_ledger.ScramblesDir, "sketch.png"), "x");

        var r = _ledger.RescanScraps();

        Assert.Equal(2, r.Added);
        var snippet = Assert.Single(_ledger.GetScraps(Prompts));
        Assert.Equal("Lighting/rim light.md", snippet.FileRel);
        Assert.Equal(new[] { "Lighting" }, _ledger.GetScrapSections(Prompts));
        Assert.Equal("sketch.png", Assert.Single(_ledger.GetScraps(ScrapPiles.Scraps)).FileName);

        File.Delete(_ledger.ScrapPath(snippet));
        Assert.Equal(new RescanResult(0, 1), _ledger.RescanScraps(Prompts));
        Assert.Equal(0, _ledger.CountScraps(Prompts));
    }

    [Fact]
    public void Text_moves_between_the_piles()
    {
        var idea = _ledger.AddScrapText("cinematic lighting, 35mm");
        var picture = _ledger.AddScrapFiles([MakeFile("pose.png")]).Single();
        _ledger.AddScrapSection("Camera", Prompts);

        Assert.True(_ledger.MoveScrapToPile(idea.Id, Prompts, "Camera"));
        var moved = _ledger.GetScrap(idea.Id)!;
        Assert.Equal(Prompts, moved.Pile);
        Assert.Equal("Camera", Ledger.ScrapSection(moved));
        Assert.True(File.Exists(_ledger.ScrapPath(moved)));
        Assert.False(File.Exists(Path.Combine(_ledger.ScramblesDir, idea.FileName)));
        Assert.Equal(moved.Id, _ledger.GetScraps(Prompts)[0].Id);

        Assert.False(_ledger.MoveScrapToPile(picture.Id, Prompts));
        Assert.Equal(ScrapPiles.Scraps, _ledger.GetScrap(picture.Id)!.Pile);

        Assert.True(_ledger.MoveScrapToPile(idea.Id, ScrapPiles.Scraps));
        var back = _ledger.GetScrap(idea.Id)!;
        Assert.Equal(ScrapPiles.Scraps, back.Pile);
        Assert.Equal("", Ledger.ScrapSection(back));
        Assert.True(File.Exists(Path.Combine(_ledger.ScramblesDir, back.FileName)));
    }

    [Fact]
    public void Uses_are_counted_and_not_lost_by_later_saves()
    {
        var snippet = _ledger.AddScrapText("high detail", pile: Prompts);
        var shownCopy = snippet.Clone();

        Assert.Equal(1, _ledger.MarkScrapUsed(snippet.Id));
        Assert.Equal(2, _ledger.MarkScrapUsed(snippet.Id));

        shownCopy.Caption = "Detail";
        _ledger.SaveScrap(shownCopy);
        _ledger.SaveScrapText(shownCopy, "high detail, intricate");

        var saved = _ledger.GetScrap(snippet.Id)!;
        Assert.Equal(2, saved.Uses);
        Assert.NotNull(saved.UsedAt);
        Assert.Equal("Detail", saved.Caption);
    }

    [Fact]
    public void A_discarded_prompt_snippet_comes_back_to_its_pile()
    {
        _ledger.AddScrapSection("Negatives", Prompts);
        var snippet = _ledger.AddScrapText("blurry, extra fingers", "Negatives", Prompts);

        _ledger.DiscardScrap(snippet.Id);
        Assert.Equal(0, _ledger.CountScraps(Prompts));
        var discarded = Assert.Single(_ledger.GetDiscards(), d => d.Id == snippet.Id);
        Assert.Equal("Scrambles › Prompts", discarded.Origin);

        var restored = _ledger.RestoreScrap(snippet.Id)!;
        Assert.Equal(Prompts, restored.Pile);
        Assert.Equal("Negatives", Ledger.ScrapSection(restored));
        Assert.StartsWith(Path.Combine(_ledger.PromptSnippetsDir, "Negatives"), _ledger.ScrapPath(restored));
        Assert.True(File.Exists(_ledger.ScrapPath(restored)));
    }
}
