using BuildLedger.Core;
using BuildLedger.Core.Data;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;

namespace BuildLedger.Core.Tests;

/// <summary>Several notes per entry, kept together in the entry's body (<see cref="EntryNotes"/>).</summary>
public class EntryNotesTests
{
    static EntryNotes.Note N(string title, string text) => new(title, text);

    [Fact]
    public void A_body_without_markers_is_one_untitled_note_and_stays_as_it_was()
    {
        const string body = "Raised in [[Duskhollow]].\r\n\r\n- [ ] Armor variants\r\n";
        var notes = EntryNotes.Parse(body);
        Assert.Equal(new[] { N("", body) }, notes);
        Assert.Equal(body, EntryNotes.Serialize(notes));
        Assert.Equal(body, EntryNotes.ToMarkdown(body));
    }

    [Fact]
    public void Empty_bodies_have_no_notes_and_blank_notes_are_not_stored()
    {
        Assert.Empty(EntryNotes.Parse(""));
        Assert.Empty(EntryNotes.Parse(" \n\t\n"));
        Assert.Equal("", EntryNotes.Serialize([]));
        Assert.Equal("", EntryNotes.Serialize([N("", ""), N(" ", " \n ")]));
        Assert.Equal("Only this", EntryNotes.Serialize([N("", ""), N("", "Only this"), N("", "  ")]));
    }

    [Fact]
    public void Notes_round_trip_with_titles_order_and_line_endings()
    {
        IReadOnlyList<EntryNotes.Note> notes =
        [
            N("", "Loose first thought"),
            N("Backstory", "Stripped of his oath after [[Duskhollow]].\r\n\r\n    an indented line"),
            N("Quotes", ""),
            N("", "Untitled, after a titled one"),
        ];
        var body = EntryNotes.Serialize(notes);
        Assert.Equal(
            "<!-- § -->\r\nLoose first thought\r\n\r\n<!-- § Backstory -->\r\nStripped of his oath after [[Duskhollow]].\r\n\r\n    an indented line" +
            "\r\n\r\n<!-- § Quotes -->\r\n\r\n<!-- § -->\r\nUntitled, after a titled one", body);
        Assert.Equal(notes, EntryNotes.Parse(body));
        Assert.Equal(body, EntryNotes.Serialize(EntryNotes.Parse(body)));
    }

    [Fact]
    public void Text_before_the_first_marker_is_an_untitled_note()
    {
        var notes = EntryNotes.Parse("Old notes\nkept here\n\n<!--§ Rules-->\nNo fire indoors.\n");
        Assert.Equal(new[] { N("", "Old notes\nkept here"), N("Rules", "No fire indoors.") }, notes);
    }

    [Fact]
    public void Only_a_whole_line_is_a_marker()
    {
        const string body = "Text <!-- § not a note --> more\n`<!-- § -->`";
        Assert.Equal(new[] { N("", body) }, EntryNotes.Parse(body));
        Assert.False(EntryNotes.IsMarker("<!-- note -->"));
        Assert.True(EntryNotes.IsMarker("  <!-- § Two words -->  \r"));
    }

    [Fact]
    public void Titles_are_stored_on_one_line_and_cannot_end_their_marker()
    {
        var body = EntryNotes.Serialize([N("  Two\nlines --> here ", "x"), N("B", "y")]);
        Assert.StartsWith("<!-- § Two lines -> here -->\n", body);
        Assert.Equal("Two lines -> here", EntryNotes.Parse(body)[0].Title);
    }

    [Fact]
    public void Readable_markdown_puts_titles_in_headings_and_rules_between_untitled_notes()
    {
        var body = EntryNotes.Serialize([N("", "Intro"), N("Backstory", "Text"), N("Empty title only", ""), N("", "Loose")]);
        Assert.Equal("Intro\n\n### Backstory\n\nText\n\n### Empty title only\n\n---\n\nLoose", EntryNotes.ToMarkdown(body, 3));
        Assert.StartsWith("## Backstory", EntryNotes.ToMarkdown(EntryNotes.Serialize([N("Backstory", "a"), N("", "b")]), 2));
    }

    [Fact]
    public void Preview_is_plain_text_without_marks_or_markers()
    {
        const string text = "# Heading\n\n- [x] Done thing\n> quoted\n---\n<!-- § Next -->\nMore";
        Assert.Equal("Heading · Done thing · quoted · More", EntryNotes.Preview(text));
        Assert.Equal("Heading", EntryNotes.Preview(text, firstLineOnly: true));
        Assert.Equal("Heading · Do…", EntryNotes.Preview(text, 13));
        Assert.Equal("", EntryNotes.Preview("<!-- § Only a title -->"));
    }

    [Fact]
    public void Readable_turns_a_marker_line_into_its_title()
    {
        Assert.Equal("Backstory", EntryNotes.Readable("<!-- § Backstory -->"));
        Assert.Equal("", EntryNotes.Readable("<!-- § -->"));
        Assert.Equal("Plain line", EntryNotes.Readable("Plain line"));
    }
}

/// <summary>Notes in the vault mirror, search, backlinks and renames.</summary>
public sealed class EntryNotesLedgerTests : IDisposable
{
    readonly string _root;
    readonly Ledger _ledger;
    readonly AppSettings _settings = new() { UserName = "Tester" };

    public EntryNotesLedgerTests()
    {
        _root = Directory.CreateTempSubdirectory("bl-notes-").FullName;
        _ledger = new Ledger(new AppPaths(_root), () => _settings);
        _ledger.Initialize();
    }

    public void Dispose()
    {
        Database.ReleaseAll();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    static string Notes(params (string Title, string Text)[] notes) =>
        EntryNotes.Serialize(notes.Select(n => new EntryNotes.Note(n.Title, n.Text)));

    [Fact]
    public void Mirror_shows_each_note_under_its_title()
    {
        var p = _ledger.CreateProject("P");
        var kael = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Kael",
            body: Notes(("Backstory", "Stripped of his oath."), ("Ember oath", "Swore on the last flame.")), applyDefaultTemplate: false);
        var md = File.ReadAllText(_ledger.EntryMarkdownPath(_ledger.GetEntry(kael.Id)!));
        Assert.Contains("## Notes\n### Backstory\n\nStripped of his oath.\n\n### Ember oath\n\nSwore on the last flame.", md.Replace("\r\n", "\n"));
        Assert.DoesNotContain("<!-- §", md);
    }

    [Fact]
    public void Search_finds_a_note_by_its_title_and_shows_the_title()
    {
        var p = _ledger.CreateProject("P");
        var kael = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Kael",
            body: Notes(("", "Intro"), ("Ember oath", "Swore on the last flame.")), applyDefaultTemplate: false);
        var hit = Assert.Single(_ledger.Search("ember oath"), h => h.Id == kael.Id);
        Assert.Equal("Ember oath", hit.Snippet);
        Assert.Equal("Swore on the last flame.", Assert.Single(_ledger.Search("last flame"), h => h.Id == kael.Id).Snippet);
    }

    [Fact]
    public void Links_in_note_titles_count_and_follow_a_rename()
    {
        var p = _ledger.CreateProject("P");
        var sera = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Seraphine", applyDefaultTemplate: false);
        var kael = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Kael",
            body: Notes(("Meeting [[Seraphine]]", "In the ruins."), ("Later", "Nothing.")), applyDefaultTemplate: false);

        var back = Assert.Single(_ledger.GetBacklinks(sera));
        Assert.Equal(kael.Id, back.Source.Id);
        Assert.Equal("### Meeting [[Seraphine]]", back.Snippet);

        _ledger.RenameEntry(_ledger.GetEntry(sera.Id)!, "Seraphine Vale");
        var notes = EntryNotes.Parse(_ledger.GetEntry(kael.Id)!.Body);
        Assert.Equal(new[] { "Meeting [[Seraphine Vale]]", "Later" }, notes.Select(n => n.Title));
        Assert.Equal("In the ruins.", notes[0].Text);
    }

    [Fact]
    public void Renaming_a_plain_mention_in_a_note_title_keeps_the_notes_apart()
    {
        var p = _ledger.CreateProject("P");
        var village = _ledger.CreateEntry(p.Id, EntryKinds.Location, "Duskhollow", applyDefaultTemplate: false);
        var kael = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Kael",
            body: Notes(("Duskhollow memories", "Ash everywhere."), ("Other", "x")), applyDefaultTemplate: false);

        _ledger.RenameEntry(_ledger.GetEntry(village.Id)!, "Emberfall");
        var hit = Assert.Single(_ledger.FindRenameReferences(_ledger.GetEntry(village.Id)!, "Duskhollow", "Emberfall"),
            h => h.ItemId == kael.Id && h.Target == RenameTargets.EntryBody);
        Assert.Equal("Duskhollow memories", hit.Snippet); // the title, not the marker line
        _ledger.ApplyRenameReferences([hit]);

        var notes = EntryNotes.Parse(_ledger.GetEntry(kael.Id)!.Body);
        Assert.Equal(new[] { new EntryNotes.Note("Emberfall memories", "Ash everywhere."), new EntryNotes.Note("Other", "x") }, notes);
    }

    [Fact]
    public void A_snapshot_keeps_every_note()
    {
        var p = _ledger.CreateProject("P");
        var body = Notes(("A", "one"), ("B", "two"));
        var e = _ledger.CreateEntry(p.Id, EntryKinds.Character, "Kael", body: body, applyDefaultTemplate: false);
        var r = _ledger.CreateRevision(_ledger.GetEntry(e.Id)!, _ledger.GetFields(e.Id), "test");
        Assert.Equal(body, r.Body);
        Assert.Equal(2, EntryNotes.Parse(_ledger.GetRevisions(e.Id).First(x => x.Id == r.Id).Body).Count);
    }
}
