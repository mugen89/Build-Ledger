using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using Dapper;

namespace BuildLedger.Core;

public sealed partial class Ledger
{
    public static readonly IReadOnlyList<StampTemplate> DefaultStampTemplates =
    [
        new() { Name = "Date", Template = "{date}", Color = "#60A5FA", Icon = "" },
        new() { Name = "Timestamp", Template = "{date} {time}", Color = "#22D3EE", Icon = "" },
        new() { Name = "Signed", Template = "{user} · {date}", Color = "#A78BFA", Icon = "" },
        new() { Name = "Approved", Template = "Approved · {date}", Color = "#4ADE80", Icon = "" },
        new() { Name = "Final", Template = "Final", Color = "#34D399", Icon = "" },
        new() { Name = "Needs revision", Template = "Revise · {date}", Color = "#FBBF24", Icon = "" },
        new() { Name = "AI generated", Template = "AI · {date}", Color = "#F472B6", Icon = "" },
        new() { Name = "Hand-drawn", Template = "Hand-drawn", Color = "#F97316", Icon = "" },
        new() { Name = "Draft #", Template = "Draft #{n}", Color = "#94A3B8", Icon = "" },
        new() { Name = "Rejected", Template = "Rejected · {date}", Color = "#F05252", Icon = "" },
    ];

    void SeedDefaults()
    {
        bool welcome;
        using (var c = Open())
        {
            if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM stamp_templates") == 0)
            {
                int i = 0;
                foreach (var t in DefaultStampTemplates)
                {
                    var row = t.Clone();
                    row.Id = Ids.New();
                    row.SortOrder = i++;
                    c.Execute("INSERT INTO stamp_templates (id, name, template, color, icon, sort_order) VALUES (@Id, @Name, @Template, @Color, @Icon, @SortOrder)", row);
                }
            }
            welcome = c.ExecuteScalar<string?>("SELECT value FROM meta WHERE key='welcome'") == null;
            if (welcome) c.Execute("INSERT OR REPLACE INTO meta (key, value) VALUES ('welcome', '1')");
        }
        if (welcome) CreateWelcomeNote();
    }

    void CreateWelcomeNote()
    {
        const string body = """
            # Welcome to Build Ledger 👋

            This is your **Inbox** — a place for loose ideas. Capture anything here, then move it into a project.

            ## How it fits together
            - **Projects** hold sections: Characters, Props, Locations, Narrative, Styles, Prompts and Notes.
            - Every entry has a **bio maker** (fields), **notes** (Markdown), a **gallery** (drag & drop files) and **history**.
            - Link entries by typing `[[` and a title — like [[Welcome to Build Ledger]]. Backlinks appear automatically.
            - Use **Connect** or the project **Board** to draw labelled relations ("rival of", "lives in"...).
            - **Tags** and **Stamps** (date / time / name / custom) can be put on entries and files.
            - Nothing is deleted right away: discarded things wait in **Discards** and drafts are kept in **History**.

            ## Storage
            Everything lives next to the app: `Data\ledger.db` (database) and `Vault\` (folders + Markdown).
            Move the whole folder anywhere — it is portable. The Vault can also be opened in Obsidian.

            ## Shortcuts
            - `Ctrl+K` search & commands · `Ctrl+N` quick capture · `Ctrl+Shift+N` new project
            - `Ctrl+S` save a snapshot · `Ctrl+E` edit / preview · `Alt+←` back
            - `Ctrl+;` insert date · `Ctrl+Shift+;` insert date & time
            - `Ctrl+V` in a gallery pastes an image from the clipboard
            """;
        var e = CreateEntry(null, EntryKinds.Note, "Welcome to Build Ledger", body: body, applyDefaultTemplate: false);
        e.Summary = "Start here: a 1-minute tour of the app.";
        e.IsPinned = true;
        SaveEntry(e);
    }

    /// <summary>
    /// Creates a sample project to explore the app. <paramref name="makeImage"/> renders a placeholder
    /// image (title, hex color) and returns a temporary file path, or null.
    /// </summary>
    public Project CreateDemoProject(Func<string, string, string?>? makeImage = null)
    {
        var p = CreateProject("Ashen Crown", "#2FBF71",
            "A dark-fantasy action RPG. A disgraced knight escorts the last flame-mage across a kingdom of ash.");

        Entry Make(string kind, string title, string summary, string status, string body, params (string Label, string Value)[] values)
        {
            var e = CreateEntry(p.Id, kind, title, body: body);
            e.Summary = summary;
            e.Status = status;
            var fields = GetFields(e.Id).ToList();
            foreach (var (label, value) in values)
            {
                var f = fields.FirstOrDefault(x => string.Equals(x.Label, label, StringComparison.OrdinalIgnoreCase));
                if (f != null) f.Value = value;
                else fields.Add(new EntryField { EntryId = e.Id, Label = label, Value = value });
            }
            SaveEntry(e, fields);
            return e;
        }

        var kael = Make(EntryKinds.Character, "Kael Varn", "Disgraced knight, sworn shield of the last flame-mage.", Statuses.Wip,
            EntryNotes.Serialize(
            [
                new("Backstory", "Kael was stripped of his oath after the fall of [[Duskhollow]]. He now protects [[Seraphine Vale]] and carries [[Emberfang]]."),
                new("Design tasks", "- [x] Silhouette pass\n- [ ] Armor variants\n- [ ] Final turnaround"),
                new("Voice", "Few words, dry humor. Speaks to his sword more kindly than to people."),
            ]),
            ("Full name", "Kael Varn"), ("Age", "34"), ("Species / Race", "Human"), ("Role / Occupation", "Exiled knight"),
            ("Appearance", "Tall, scarred jaw, ash-grey eyes, braided dark hair"),
            ("Outfit / Gear", "Blackened plate with a cracked sun crest, tattered green cloak"),
            ("Personality", "Stoic, dry humor, fiercely loyal"), ("Flaws", "Can't admit being wrong"),
            ("Relationships", "Protects [[Seraphine Vale]]; hunted by [[The Hollow King]]"),
            ("Color palette", "Charcoal, moss green, ember orange"));
        var sera = Make(EntryKinds.Character, "Seraphine Vale", "The last flame-mage. Curious, reckless, kind.", Statuses.Draft,
            "Raised in [[The Ashen Citadel]]. Her fire answers emotion, not will.",
            ("Full name", "Seraphine Vale"), ("Age", "19"), ("Species / Race", "Human (flame-touched)"),
            ("Appearance", "Freckled, copper hair that smoulders at the tips"),
            ("Outfit / Gear", "Layered travel robes, brass lantern-focus"),
            ("Personality", "Endlessly curious, impulsive"));
        var king = Make(EntryKinds.Character, "The Hollow King", "A crown of cinders with nobody inside.", Statuses.Idea,
            "Wants the flame of [[Seraphine Vale]] to rekindle his body.",
            ("Full name", "Unknown"), ("Archetype", "Tragic tyrant"), ("Appearance", "Floating ember crown, armor filled with smoke"));
        var sword = Make(EntryKinds.Prop, "Emberfang", "A sword that drinks heat.", Statuses.Done,
            "Forged in [[The Ashen Citadel]]. Glows when [[The Hollow King]] is near.",
            ("Type / Category", "Bastard sword"), ("Materials", "Obsidian steel, ember core"), ("Owner", "[[Kael Varn]]"));
        var village = Make(EntryKinds.Location, "Duskhollow", "Burned village where the story begins.", Statuses.Draft,
            "Ruins under a permanent ash-fall.",
            ("Type", "Village (ruined)"), ("Atmosphere / Mood", "Quiet, grey, smouldering"), ("Lighting / Palette", "Low orange sun through ash"));
        var citadel = Make(EntryKinds.Location, "The Ashen Citadel", "Seat of the flame-mages, now silent.", Statuses.Idea,
            "", ("Type", "Fortress-monastery"), ("Landmarks", "The Cold Hearth, the Bell of Cinders"));
        Make(EntryKinds.Narrative, "Act I — The Burning Road", "Kael meets Seraphine in the ruins of Duskhollow.", Statuses.Draft,
            "[[Kael Varn]] finds [[Seraphine Vale]] hiding in [[Duskhollow]]. Ends with the first sighting of [[The Hollow King]].",
            ("Type", "Act"), ("Goal", "Escape Duskhollow alive"), ("Stakes", "The last flame dies with Seraphine"));
        Make(EntryKinds.Style, "Ashen Crown — Art Direction", "Painterly, high contrast, embers as the only saturated color.", Statuses.Review,
            "", ("Medium", "Digital painting"), ("Color palette", "Desaturated greys + ember orange + moss green accents"),
            ("Prompt keywords", "painterly, volumetric ash, rim light, dark fantasy"));

        var prompt = CreateEntry(p.Id, EntryKinds.Prompt, "Kael — hero portrait", parentId: kael.Id,
            body: "Portrait of Kael Varn, exiled knight, scarred jaw, blackened plate armor with cracked sun crest, tattered green cloak, {{pose}}, ash falling, ember rim light, painterly dark fantasy",
            applyDefaultTemplate: false);
        prompt.PropsJson = Json.Write(new PromptProps
        {
            Model = "Midjourney",
            Parameters = "--ar 2:3 --stylize 250",
            Negative = "blurry, extra fingers, text, watermark",
            Notes = "Try 'kneeling' and 'looking over shoulder' for {{pose}}.",
        });
        prompt.Rating = 4;
        SaveEntry(prompt);

        var note = CreateEntry(p.Id, EntryKinds.Note, "Open questions", body: "- Who forged [[Emberfang]]?\n- Does [[The Hollow King]] remember being human?", applyDefaultTemplate: false);

        Connect(kael.Id, sera.Id, "protects");
        Connect(king.Id, sera.Id, "hunts");
        Connect(kael.Id, sword.Id, "wields");
        Connect(sera.Id, citadel.Id, "raised in");
        Connect(kael.Id, village.Id, "haunted by");

        AddTag(kael.Id, ItemTypes.Entry, "hero");
        AddTag(sera.Id, ItemTypes.Entry, "hero");
        AddTag(sera.Id, ItemTypes.Entry, "magic");
        AddTag(king.Id, ItemTypes.Entry, "villain");
        AddTag(sword.Id, ItemTypes.Entry, "artifact");
        AddTag(p.Id, ItemTypes.Project, "rpg");

        var approved = GetStampTemplates().FirstOrDefault(t => t.Name == "Approved");
        if (approved != null) ApplyStamp(sword.Id, ItemTypes.Entry, approved);

        var mainBoard = GetCurrentBoard(p.Id);
        var theme = CreateBoardNote(mainBoard, 772, 196, "Theme: protecting a flame vs. becoming one.", "#FBBF24");
        Connect(theme.Id, note.Id, "");

        var portraits = new Dictionary<string, Asset>();
        if (makeImage != null)
        {
            foreach (var (e, color) in new[] { (kael, "#2FBF71"), (sera, "#F97316"), (king, "#A78BFA"), (sword, "#FBBF24"), (village, "#60A5FA"), (citadel, "#94A3B8") })
            {
                var path = makeImage(e.Title, color);
                if (path == null) continue;
                try
                {
                    var imported = ImportFiles(AssetOwner.Of(GetEntry(e.Id)!), [path], null);
                    if (imported.Count > 0) portraits[e.Id] = imported[0];
                }
                finally { TryDeleteFile(path); }
            }
        }

        SeedDemoStoryboard(p, kael, sera, king, village, makeImage);
        SeedDemoStory(p);

        // A curated board next to the automatic one: only what was pulled onto it.
        var mood = CreateBoard(p.Id, "Mood board");
        PlaceOnBoard(mood.Id, kael.Id, ItemTypes.Entry, 60, 60);
        PlaceOnBoard(mood.Id, sera.Id, ItemTypes.Entry, 292, 60);
        PlaceOnBoard(mood.Id, citadel.Id, ItemTypes.Entry, 524, 60);
        double imageX = 60;
        foreach (var id in new[] { village.Id, sword.Id, king.Id })
        {
            if (!portraits.TryGetValue(id, out var img)) continue;
            PlaceOnBoard(mood.Id, img.Id, ItemTypes.Asset, imageX, 300, 220);
            imageX += 244;
        }
        CreateBoardNote(mood, 788, 70, "Palette: charcoal, moss green, ember orange.\nEmbers are the only saturated color.", "#4ADE80");
        CreateBoardNote(mood, 788, 300, "Mood: quiet ruins, falling ash, warm rim light.", "#94A3B8");
        MarkBoardOpened(mainBoard.Id);

        p.IsPinned = true;
        SaveProject(p);
        return GetProject(p.Id)!;
    }

    void SeedDemoStoryboard(Project p, Entry kael, Entry sera, Entry king, Entry village, Func<string, string, string?>? makeImage)
    {
        var sb = CreateEntry(p.Id, EntryKinds.Storyboard, "Opening — Ashfall");
        sb.Summary = "Intro cutscene: Kael finds Seraphine in the ruins.";
        sb.Status = Statuses.Wip;
        var fields = GetFields(sb.Id).ToList();
        void Set(string label, string value)
        {
            var f = fields.FirstOrDefault(x => string.Equals(x.Label, label, StringComparison.OrdinalIgnoreCase));
            if (f != null) f.Value = value;
        }
        Set("Sequence / Scene", "Prologue — the ruins");
        Set("Setting", $"[[{village.Title}]] at dusk");
        Set("Characters", $"[[{kael.Title}]], [[{sera.Title}]], [[{king.Title}]]");
        Set("Mood / Tone", "Quiet, grey, then a burst of fire");
        Set("Aspect ratio", "2.39:1");
        SaveEntry(sb, fields);

        (string Shot, string Camera, string Action, string Dialogue, string Sound, int Ms, string Transition, string Color)[] shots =
        [
            ("Establishing", "Static", $"Ash falls over the ruins of [[{village.Title}]]. A crow lands on a burnt sign.", "", "Wind, a distant bell", 4000, "Fade in", "#60A5FA"),
            ("Wide", "Tracking", $"[[{kael.Title}]] walks through the ash, cloak dragging.", "", "Footsteps in ash", 3000, "Cut", "#2FBF71"),
            ("Close-up", "Push in", "A faint glow under a collapsed roof.", "", "Crackle of embers", 2500, "Cut", "#FBBF24"),
            ("Medium", "Handheld", $"Kael lifts a beam: [[{sera.Title}]] stares back, her hands on fire.", "SERAPHINE: Stay back. I can't hold it!", "Roar of flame", 3500, "Smash cut", "#F97316"),
            ("Extreme wide", "Crane", $"On the ridge, the ember crown of [[{king.Title}]] rises.", "", "Low choir swell", 5000, "Fade to black", "#A78BFA"),
        ];
        int i = 0;
        foreach (var s in shots)
        {
            i++;
            StoryPanel panel;
            var path = makeImage?.Invoke($"Shot {i} — {s.Shot}", s.Color);
            if (path != null)
            {
                try { panel = AddPanelsFromFiles(GetEntry(sb.Id)!, [path]).FirstOrDefault() ?? AddPanel(sb.Id); }
                finally { TryDeleteFile(path); }
            }
            else panel = AddPanel(sb.Id);
            panel.Shot = s.Shot;
            panel.Camera = s.Camera;
            panel.Action = s.Action;
            panel.Dialogue = s.Dialogue;
            panel.Sound = s.Sound;
            panel.DurationMs = s.Ms;
            panel.Transition = s.Transition;
            SavePanel(panel);
        }
    }

    void SeedDemoStory(Project p)
    {
        var prologue = CreateLane(p.Id, "Prologue", "#60A5FA");
        var act1 = CreateLane(p.Id, "Act I — The Burning Road", "#FBBF24");
        var act2 = CreateLane(p.Id, "Act II — The Cold Hearth", "#A78BFA");
        var endings = CreateLane(p.Id, "Endings", "#F472B6");

        CreateCard(p.Id, prologue.Id, StoryCardKinds.Scene, "Ashfall over Duskhollow", "Kael searches the ruins and finds [[Seraphine Vale]] hiding under a collapsed roof.");
        var help = CreateCard(p.Id, prologue.Id, StoryCardKinds.Choice, "Help her or walk away?", "Her fire is out of control. Kael can calm her, or leave her to the soldiers.");
        var escort = CreateCard(p.Id, act1.Id, StoryCardKinds.Beat, "The escort begins", "Kael swears a new oath, to a person instead of a crown.");
        CreateCard(p.Id, act1.Id, StoryCardKinds.Gameplay, "Ember shield", "Kael blocks fire with [[Emberfang]] and stores the heat. This teaches the heat mechanic.");
        CreateCard(p.Id, act1.Id, StoryCardKinds.Twist, "The crown remembers", "[[The Hollow King]] calls Seraphine by her mother's name.");
        CreateCard(p.Id, act2.Id, StoryCardKinds.Question, "Who forged Emberfang?", "Is the sword older than the citadel?");
        var giveUp = CreateCard(p.Id, act2.Id, StoryCardKinds.Choice, "Give up the flame?", "Seraphine can pour her fire into the Cold Hearth and become ordinary.");
        var endures = CreateCard(p.Id, endings.Id, StoryCardKinds.Ending, "The flame endures", "Seraphine keeps her fire; Kael grows old guarding the new citadel.");
        var crown = CreateCard(p.Id, endings.Id, StoryCardKinds.Ending, "Crown of embers", "Seraphine takes the crown and becomes what she feared.");

        Connect(help.Id, escort.Id, "Help her");
        Connect(help.Id, crown.Id, "Walk away");
        Connect(giveUp.Id, endures.Id, "Keep the flame");
        Connect(giveUp.Id, crown.Id, "Take the crown");
    }
}
