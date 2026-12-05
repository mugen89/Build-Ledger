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

public class MentionTests
{
    [Fact]
    public void Replace_matches_whole_words_and_leaves_links_alone()
    {
        var text = "Kael Varn rides. kael varn sleeps. Kael Varnish. [[Kael Varn]] and ![[Kael Varn.png]] and [x](Kael Varn.md).";
        var result = Mentions.Replace(text, "Kael Varn", "Kael Ashborn", ignoreCase: true, out var n);
        Assert.Equal(2, n);
        Assert.Equal("Kael Ashborn rides. Kael Ashborn sleeps. Kael Varnish. [[Kael Varn]] and ![[Kael Varn.png]] and [x](Kael Varn.md).", result);
    }

    [Fact]
    public void Count_ignores_text_that_is_already_right_and_protected_terms()
    {
        Assert.Equal(0, Mentions.Count("Kael is here", "kael", "Kael", ignoreCase: true, out _));
        Assert.Equal(1, Mentions.Count("Varn's blade, Kael Varn, Kael Ashborn", "Varn", "Ashborn", ignoreCase: false, out var at,
            ["Kael Varn", "Kael Ashborn"]));
        Assert.Equal(0, at);
    }

    [Fact]
    public void ChangedNames_pairs_words_of_same_length_titles()
    {
        Assert.Equal([("Varn", "Ashborn")], Mentions.ChangedNames("Kael Varn", "Kael Ashborn"));
        Assert.Empty(Mentions.ChangedNames("Kael", "Kaelen"));                  // one word: the full-title match covers it
        Assert.Empty(Mentions.ChangedNames("Kael Varn", "Sir Kael Varn"));      // different shapes are not guessed
        Assert.Empty(Mentions.ChangedNames("The Hollow King", "The Hollow Queen")); // titles are not names
    }
}

public class StoryToolTests
{
    [Fact]
    public void Templates_have_lanes_and_valid_card_kinds()
    {
        Assert.NotEmpty(StoryTools.Templates);
        foreach (var t in StoryTools.Templates)
        {
            Assert.NotEmpty(t.Lanes);
            Assert.All(t.Lanes.SelectMany(l => l.Cards), c => Assert.True(StoryCardKinds.IsValid(c.Kind)));
        }
        Assert.Equal(StoryTools.Templates.Count, StoryTools.Templates.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void WhatIf_uses_project_names_or_generic_stand_ins()
    {
        var rng = new Random(7);
        for (int i = 0; i < 40; i++)
        {
            var s = StoryTools.WhatIf(["Mira", "Tobin"], ["Skyport"], ["the Key"], rng);
            Assert.StartsWith("What if", s);
            Assert.DoesNotContain("{", s);
        }
        var generic = StoryTools.WhatIf([], [], [], new Random(1));
        Assert.DoesNotContain("{", generic);
    }

    [Fact]
    public void Decks_and_twists_roll()
    {
        foreach (var deck in StoryTools.DeckNames)
        {
            var first = StoryTools.Draw(deck, new Random(3));
            Assert.False(string.IsNullOrWhiteSpace(first));
            Assert.NotEqual(first, StoryTools.Draw(deck, new Random(3), avoid: first));
        }
        foreach (var table in StoryTools.Twists.Keys)
            Assert.False(string.IsNullOrWhiteSpace(StoryTools.RollTwist(table, new Random(5))));
    }

    [Fact]
    public void Durations_format_for_shot_lists()
    {
        Assert.Equal("1.5s", StoryTools.FormatSeconds(1500));
        Assert.Equal("3s", StoryTools.FormatSeconds(3000));
        Assert.Equal("1:05", StoryTools.FormatDuration(65_000));
        Assert.Equal("Hero rides", StoryTools.StripLinks("[[Kael|Hero]] rides"));
    }

    [Theory]
    [InlineData("16:9", "16:9")]
    [InlineData(" 2.39:1 ", "2.39:1")]
    [InlineData("2.39:1 anamorphic", "2.39:1")]
    [InlineData("16x9", "16:9")]
    [InlineData("1.85/1", "1.85:1")]
    [InlineData("scope (2.39:1)", "2.39:1")]
    [InlineData("wide", null)]
    [InlineData("0:9", null)]
    [InlineData("100:1", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Frame_shapes_are_read_from_loose_text(string? value, string? expected)
    {
        Assert.Equal(expected, Shots.NormalizeAspect(value));
        if (expected != null) Assert.True(Shots.Ratio(expected) > 0);
    }
}
