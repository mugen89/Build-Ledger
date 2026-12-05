using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;

namespace BuildLedger.Core.Tests;

public class WikiLinkTests
{
    [Fact]
    public void Parse_finds_targets_aliases_headings_and_embeds()
    {
        var links = WikiLinks.Parse("See [[Kael Varn]], [[Duskhollow|the village]], [[Act I#Ending]] and ![[Art/map.png]].");
        Assert.Equal(4, links.Count);
        Assert.Equal("Kael Varn", links[0].Target);
        Assert.Equal("the village", links[1].Display);
        Assert.Equal("Ending", links[2].Heading);
        Assert.True(links[3].IsEmbed);
    }

    [Fact]
    public void RenameTarget_keeps_alias_and_heading_and_ignores_other_links()
    {
        var text = "[[Hero]] met [[hero|the hero]] at [[Hero#Intro]] near [[Heroes]].";
        var result = WikiLinks.RenameTarget(text, "Hero", "Kael", out var n);
        Assert.Equal(3, n);
        Assert.Equal("[[Kael]] met [[Kael|the hero]] at [[Kael#Intro]] near [[Heroes]].", result);
    }

    [Fact]
    public void PartialAtCaret_detects_unfinished_link()
    {
        var text = "Allies: [[Ser";
        var partial = WikiLinks.PartialAtCaret(text, text.Length);
        Assert.NotNull(partial);
        Assert.Equal("Ser", partial!.Value.Partial);
        Assert.Equal(8, partial.Value.Start);
        Assert.Null(WikiLinks.PartialAtCaret("[[Done]] after", 14));
    }

    [Fact]
    public void Normalize_is_case_and_whitespace_insensitive_including_unicode()
    {
        Assert.Equal(WikiLinks.Normalize("  Кейл   Варн "), WikiLinks.Normalize("кейл варн"));
    }
}

public class TokenFormatterTests
{
    static readonly TokenContext Ctx = new()
    {
        Now = new DateTime(2026, 12, 5, 14, 30, 0),
        User = "Rado",
        Project = "Ashen Crown",
        Entry = "Kael",
        Counter = 7,
        DateFormat = "yyyy-MM-dd",
        TimeFormat = "HH:mm",
    };

    [Fact]
    public void Formats_common_tokens()
    {
        Assert.Equal("Approved · 2026-12-05 by Rado", TokenFormatter.Format("Approved · {date} by {user}", Ctx));
        Assert.Equal("Kael_007", TokenFormatter.Format("{entry}_{n:000}", Ctx));
        Assert.Equal("14-30", TokenFormatter.Format("{time:HH-mm}", Ctx));
        Assert.Equal("05.12.2026 14:30", TokenFormatter.Format("{date:dd.MM.yyyy} {time}", Ctx));
    }

    [Fact]
    public void Leaves_unknown_tokens_and_supports_escapes()
    {
        Assert.Equal("{nope} {literal}", TokenFormatter.Format("{nope} {{literal}}", Ctx));
    }
}

public class VaultTests
{
    [Theory]
    [InlineData("Kael: the <Exiled>?", "Kael_ the _Exiled>_")]
    [InlineData("   ", "Untitled")]
    [InlineData("CON", "_CON")]
    [InlineData("trailing dots...", "trailing dots")]
    public void SafeName_sanitizes(string input, string expected)
    {
        // '>' is invalid too; build the expectation explicitly for clarity.
        expected = expected.Replace(">", "_");
        Assert.Equal(expected, Vault.SafeName(input));
    }

    [Fact]
    public void UniqueFileName_appends_counter()
    {
        var dir = Directory.CreateTempSubdirectory("bl-vault-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.png"), "");
            File.WriteAllText(Path.Combine(dir, "a (2).png"), "");
            Assert.Equal("a (3).png", Vault.UniqueFileName(dir, "a.png"));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class PromptToolsTests
{
    [Fact]
    public void Variables_and_fill()
    {
        var text = "A {{pose}} knight in {{ place }} — {{pose}} again";
        Assert.Equal(["pose", "place"], PromptTools.Variables(text));
        var filled = PromptTools.Fill(text, new Dictionary<string, string> { ["pose"] = "kneeling", ["place"] = "ruins" });
        Assert.Equal("A kneeling knight in ruins — kneeling again", filled);
    }

    [Fact]
    public void BuildFromFields_prefers_visual_fields()
    {
        var e = new Entry { Kind = EntryKinds.Character, Title = "Kael" };
        var prompt = PromptTools.BuildFromFields(e,
        [
            new EntryField { Label = "Appearance", Value = "scarred jaw" },
            new EntryField { Label = "Backstory", Value = "long story" },
        ]);
        Assert.Contains("scarred jaw", prompt);
        Assert.DoesNotContain("long story", prompt);
    }
}
