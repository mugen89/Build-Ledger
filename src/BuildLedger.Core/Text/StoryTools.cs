using System.Text;
using BuildLedger.Core.Models;

namespace BuildLedger.Core.Text;

/// <summary>A ready-made story structure: lanes (acts, routes…) with starter cards.</summary>
public sealed record StoryTemplate(string Id, string Name, string Description, IReadOnlyList<StoryTemplate.Lane> Lanes)
{
    public sealed record Lane(string Title, string Color, IReadOnlyList<Card> Cards);
    public sealed record Card(string Kind, string Title, string Text);
}

/// <summary>Story structures, brainstorm questions, "what if" rolls and twist dice for narrative drafting.</summary>
public static class StoryTools
{
    static StoryTemplate.Card B(string title, string text) => new(StoryCardKinds.Beat, title, text);
    static StoryTemplate.Card S(string title, string text) => new(StoryCardKinds.Scene, title, text);
    static StoryTemplate.Card C(string title, string text) => new(StoryCardKinds.Choice, title, text);
    static StoryTemplate.Card E(string title, string text) => new(StoryCardKinds.Ending, title, text);
    static StoryTemplate.Card T(string title, string text) => new(StoryCardKinds.Twist, title, text);
    static StoryTemplate.Card G(string title, string text) => new(StoryCardKinds.Gameplay, title, text);
    static StoryTemplate.Card Q(string title, string text) => new(StoryCardKinds.Question, title, text);
    static StoryTemplate.Lane L(string title, string color, params StoryTemplate.Card[] cards) => new(title, color, cards);

    public static readonly IReadOnlyList<StoryTemplate> Templates =
    [
        new("three-act", "Three-act structure", "Setup, confrontation, resolution: the classic shape.",
        [
            L("Act I — Setup", "#60A5FA",
                B("Hook / opening image", "Who is the hero and what does their normal world look like? Show the flaw or the need."),
                B("Inciting incident", "The event that knocks the hero's life off balance."),
                C("First plot point", "The hero commits to the journey. There is no way back.")),
            L("Act II — Confrontation", "#FBBF24",
                B("Rising action", "Allies, enemies and tests. Every obstacle is harder than the last."),
                T("Midpoint", "A reveal or reversal that changes the goal or raises the stakes."),
                B("All is lost", "The lowest point. The plan fails and something important dies.")),
            L("Act III — Resolution", "#F472B6",
                B("Climax", "The final confrontation. The hero uses what they learned."),
                E("Resolution", "The new normal. How have the world and the hero changed?")),
        ]),
        new("branching", "Branching game story", "Prologue, two routes, a bottleneck and several endings.",
        [
            L("Prologue", "#60A5FA",
                S("Opening scene", "Show the hero, the world and the tone. Teach the controls through story."),
                C("First real choice", "A small choice that teaches the player that choices matter.")),
            L("Route A", "#4ADE80",
                S("Route A — opening", "Where does this route take the hero, and who do they meet?"),
                G("Route A — challenge", "The level, fight or puzzle of this route."),
                B("Route A — cost", "What does this route take from the hero?")),
            L("Route B", "#22D3EE",
                S("Route B — opening", "How does this route differ in mood and stakes?"),
                G("Route B — challenge", "The level, fight or puzzle of this route."),
                B("Route B — cost", "What does this route take from the hero?")),
            L("Convergence", "#FBBF24",
                B("Bottleneck", "The routes meet again. What carries over from each route?"),
                C("Key decision", "The choice that decides the ending. Make both options hurt.")),
            L("Endings", "#F472B6",
                E("Good ending", "What does the player have to do, or give up, to earn it?"),
                E("Bitter ending", "The price was too high. What is left?"),
                E("Secret ending", "Needs a hidden condition. Which earlier choice unlocks it?")),
        ]),
        new("save-the-cat", "Save the Cat! beat sheet", "Fifteen beats with a strong midpoint and a dark night of the soul.",
        [
            L("Act 1", "#60A5FA",
                B("Opening image", "A snapshot of the hero's world before the story."),
                B("Theme stated", "Someone hints at the lesson the hero has to learn."),
                B("Set-up", "The hero's life, flaws and what is missing."),
                B("Catalyst", "The life-changing event."),
                B("Debate", "Should the hero go? Doubts and fears.")),
            L("Act 2A", "#4ADE80",
                C("Break into Two", "The hero chooses to act and enters a new world."),
                B("B story", "A new relationship that carries the theme."),
                G("Fun and games", "The promise of the premise: the scenes the player came for."),
                T("Midpoint", "A false victory or false defeat. Stakes rise.")),
            L("Act 2B", "#FBBF24",
                B("Bad guys close in", "Enemies regroup; doubt and jealousy grow inside the team."),
                B("All is lost", "The opposite of the midpoint. Something or someone is lost."),
                B("Dark night of the soul", "The hero hits bottom and finally sees the truth.")),
            L("Act 3", "#F472B6",
                C("Break into Three", "The hero finds the answer, often thanks to the B story."),
                B("Finale", "The hero proves they have changed and beats the bad guys."),
                E("Final image", "The opposite of the opening image.")),
        ]),
        new("heros-journey", "The Hero's Journey", "Twelve stages of departure, initiation and return.",
        [
            L("Departure", "#60A5FA",
                B("Ordinary world", "The hero's normal life, and what is missing in it."),
                B("Call to adventure", "A problem or challenge appears."),
                B("Refusal of the call", "Fear or duty holds the hero back."),
                B("Meeting the mentor", "Advice, training or a gift."),
                C("Crossing the threshold", "The hero leaves the known world.")),
            L("Initiation", "#FBBF24",
                G("Tests, allies, enemies", "The hero learns the rules of the new world."),
                B("Approach to the inmost cave", "Preparing for the biggest danger."),
                B("The ordeal", "A life-or-death crisis. Something dies so something can be born."),
                B("Reward", "The hero seizes the prize, but it comes with a cost.")),
            L("Return", "#F472B6",
                B("The road back", "Consequences chase the hero home."),
                T("Resurrection", "A final test that shows how the hero has changed."),
                E("Return with the elixir", "The hero comes home with something that helps others.")),
        ]),
        new("story-circle", "Story circle", "Eight steps: a character goes into chaos and comes back changed.",
        [
            L("Order", "#60A5FA",
                B("1. You", "A character in their comfort zone."),
                B("2. Need", "…but they want something."),
                C("3. Go", "They enter an unfamiliar situation."),
                G("4. Search", "They adapt to it.")),
            L("Chaos", "#F472B6",
                B("5. Find", "They get what they wanted."),
                T("6. Take", "…and pay a heavy price for it."),
                B("7. Return", "They go back to where they started."),
                E("8. Change", "…having changed.")),
        ]),
        new("kishotenketsu", "Kishōtenketsu", "Four parts without central conflict; the twist recolors everything.",
        [
            L("Ki — introduction", "#60A5FA", B("Introduction", "Characters, place and mood.")),
            L("Shō — development", "#4ADE80", B("Development", "Follow the characters deeper. No big conflict yet.")),
            L("Ten — twist", "#A78BFA", T("Twist", "Something unexpected that seems unrelated at first.")),
            L("Ketsu — reconciliation", "#F472B6", E("Reconciliation", "The twist and the story come together into a new meaning.")),
        ]),
        new("quest", "Quest", "A self-contained quest for a game: hook, play, payoff.",
        [
            L("Setup", "#60A5FA",
                S("Hook", "Who gives the quest, and why can't they do it themselves?"),
                B("Objective", "What exactly must the player do?")),
            L("Play", "#4ADE80",
                G("Obstacles", "Fights, puzzles, travel or talk that stand in the way."),
                T("Complication", "Something about the quest is not what it seemed."),
                C("Decision", "How does the player resolve it? Give at least two ways.")),
            L("Payoff", "#F472B6",
                G("Climax", "The quest's final challenge."),
                E("Reward & consequences", "What does the player get, and what changes in the world?")),
        ]),
        new("mystery", "Mystery / investigation", "A crime, clues and red herrings, then the reveal.",
        [
            L("The case", "#60A5FA",
                S("The hook", "The crime, disappearance or impossible event."),
                Q("Who benefits?", "List everyone who gains something.")),
            L("Investigation", "#FBBF24",
                B("Clue 1", "A clue the player finds early."),
                B("Clue 2", "A clue that points the wrong way at first."),
                T("Red herring", "A convincing suspect who is innocent."),
                S("Interrogation", "Someone lies. How does the player catch it?")),
            L("Reveal", "#F472B6",
                T("The truth", "What really happened, and which clues pointed to it?"),
                S("Confrontation", "Face the culprit."),
                E("Aftermath", "Justice, mercy or a cover-up?")),
        ]),
        new("acts", "Empty acts", "Three empty lanes to fill yourself.",
        [
            L("Act I", "#60A5FA"),
            L("Act II", "#FBBF24"),
            L("Act III", "#F472B6"),
        ]),
    ];

    public static StoryTemplate? Template(string id) => Templates.FirstOrDefault(t => t.Id == id);

    // ------------------------------------------------------------------ brainstorm questions

    public static readonly IReadOnlyDictionary<string, string[]> Decks = new Dictionary<string, string[]>
    {
        ["Premise & theme"] =
        [
            "What is the story about, in one sentence?",
            "What question does the story ask, and does the ending answer it?",
            "What is the theme, and which character argues against it?",
            "Why does this story happen now, and not a year earlier?",
            "How can the player feel the theme instead of reading it?",
            "What is the most surprising thing about this world?",
            "What does the opening scene promise the player?",
            "What should the player feel when the credits roll?",
            "Which genre rules do you keep, and which do you break?",
            "What is the story not about? Cut that.",
        ],
        ["Characters & arcs"] =
        [
            "What does the hero want, and what do they actually need?",
            "What lie does the hero believe at the start?",
            "Who is the hero at their worst? Show it early.",
            "What does the villain want, and what are they right about?",
            "Which companion disagrees with the hero most, and about what?",
            "What would each main character never do? When will they have to?",
            "Whose story is this really? Could someone else tell it?",
            "What secret is each character keeping?",
            "How does each character talk differently?",
            "Who changes the most, and what forces the change?",
        ],
        ["World & lore"] =
        [
            "What does everyday life look like for ordinary people here?",
            "Who holds power, and how do they keep it?",
            "What is forbidden, and who breaks the rule?",
            "What happened a hundred years ago that still shapes the present?",
            "What does the world get wrong about its own history?",
            "What is scarce, and who fights over it?",
            "Which place should the player remember forever? Why?",
            "Which rituals, holidays or superstitions do people share?",
            "What does magic (or technology) cost?",
            "What does the world sound, smell and feel like?",
        ],
        ["Conflict & stakes"] =
        [
            "What happens if the hero fails? Make it personal.",
            "What is the ticking clock?",
            "Who stands in the way, and why do they think they are right?",
            "What is the worst thing that could happen right now? Let it happen.",
            "What does the hero stand to lose that they love?",
            "Where do two good goals clash?",
            "How does the enemy escalate after each defeat?",
            "Which inner conflict mirrors the outer one?",
            "Who betrays whom, and was it justified?",
            "What price does victory demand?",
        ],
        ["Choices & consequences"] =
        [
            "What is the hardest choice the player makes, and what does each option cost?",
            "Which early choice comes back later in a way the player didn't expect?",
            "Where does the player choose who to save?",
            "Which choice changes how a companion sees the player?",
            "Which choice has no right answer?",
            "Where does the story branch, and where do the branches meet again?",
            "What does the player learn about themselves from their choices?",
            "Which choice should be made under time pressure?",
            "Which consequence should be shown instead of told?",
            "Which choice does the player make without knowing it is a choice?",
        ],
        ["Endings"] =
        [
            "How many endings are there, and what decides them?",
            "What does each ending say about the theme?",
            "Which ending is the 'true' one, and how is it earned?",
            "Which final image would you put on the poster?",
            "Which loose thread could carry a sequel?",
            "What does each companion do after the story ends?",
            "Is there an ending where the villain wins? What does it feel like?",
            "What would a bittersweet ending look like?",
        ],
        ["Gameplay & story"] =
        [
            "How does the main mechanic express the theme?",
            "Which story moment should be playable instead of a cutscene?",
            "Where does the player learn lore by doing, not reading?",
            "Which ability does the hero gain at the midpoint, and why does the story need it?",
            "How can a boss fight tell a story?",
            "Where can the player rest and talk with companions?",
            "Which optional content deepens a character?",
            "Which puzzle could reveal a secret about the world?",
            "How do failing and dying fit the story?",
            "Which collectible tells a story on its own?",
        ],
        ["Scenes"] =
        [
            "Whose scene is this, and what do they want in it?",
            "What has changed between the first and the last line of the scene?",
            "What is left unsaid in this conversation?",
            "Can the scene start later and end earlier?",
            "Which object in the room matters?",
            "Where is the conflict in this scene, even a small one?",
            "What does the player do while this scene plays?",
            "What is the mood, and which sound sets it?",
        ],
    };

    public static IEnumerable<string> DeckNames => Decks.Keys;

    public static string Draw(string deck, Random? rng = null, string? avoid = null)
    {
        rng ??= Random.Shared;
        if (!Decks.TryGetValue(deck, out var cards) || cards.Length == 0) return "";
        if (cards.Length == 1) return cards[0];
        string pick;
        do pick = cards[rng.Next(cards.Length)]; while (pick == avoid);
        return pick;
    }

    // ------------------------------------------------------------------ what if…

    static readonly string[] WhatIfs =
    [
        "What if {character} has been lying about who they are?",
        "What if {character} and {other} want the same thing for opposite reasons?",
        "What if {location} is not what it seems?",
        "What if {prop} is the real reason everyone is fighting?",
        "What if the player could betray {character}?",
        "What if {character} dies at the midpoint and {other} has to carry the story?",
        "What if {other} is secretly working against {character}?",
        "What if {character} already failed once, long before the story starts?",
        "What if {location} could be saved, but only by giving up {prop}?",
        "What if {character} is the villain of someone else's story?",
        "What if the villain is right about {location}?",
        "What if {character} loses their memory halfway through?",
        "What if {prop} is alive?",
        "What if {other} has met {character} before, and {character} doesn't remember?",
        "What if the story starts at the ending, in {location}, and works backwards?",
        "What if {character} has to protect the one person they hate?",
        "What if everyone in {location} knows a secret except {character}?",
        "What if {character}'s greatest strength caused the disaster?",
        "What if {prop} was made by {other}?",
        "What if the player's first choice decides who {other} becomes?",
        "What if {character} could undo one choice, at a terrible price?",
        "What if {location} is the same place in two different times?",
        "What if {character} and the villain are family?",
        "What if winning means {character} can never go back to {location}?",
        "What if {other} wants to be stopped?",
        "What if the prophecy about {character} was mistranslated?",
        "What if {prop} only works for someone who doesn't want it?",
        "What if {character} must choose between {other} and {location}?",
    ];

    /// <summary>A "what if" built from the project's own characters, places and props (generic stand-ins when there are none).</summary>
    public static string WhatIf(IReadOnlyList<string> characters, IReadOnlyList<string> locations, IReadOnlyList<string> props, Random? rng = null)
    {
        rng ??= Random.Shared;
        var template = WhatIfs[rng.Next(WhatIfs.Length)];
        string Pick(IReadOnlyList<string> list, string fallback, string? not = null)
        {
            var options = list.Where(x => !string.IsNullOrWhiteSpace(x) && x != not).ToList();
            return options.Count == 0 ? fallback : options[rng.Next(options.Count)];
        }
        var character = Pick(characters, "the hero");
        var other = Pick(characters, "their closest ally", character);
        return template
            .Replace("{character}", character)
            .Replace("{other}", other)
            .Replace("{location}", Pick(locations, "their home town"))
            .Replace("{prop}", Pick(props, "the family heirloom"));
    }

    // ------------------------------------------------------------------ twist dice

    public static readonly IReadOnlyDictionary<string, string[]> Twists = new Dictionary<string, string[]>
    {
        ["Complication"] =
        [
            "An ally is hurt", "The map is wrong", "A storm cuts off the road", "The contact is already dead",
            "The prize is a fake", "Someone recognizes the hero", "The bridge is out", "They are being followed",
            "The money runs out", "A rival gets there first", "The person to rescue doesn't want to be saved",
            "A law changes overnight",
        ],
        ["Reversal"] =
        [
            "The hunter becomes the hunted", "The mentor was wrong", "The safe place falls", "Victory makes things worse",
            "The enemy offers help", "The plan works too well", "The weakest character saves everyone",
            "The cure is the poison", "The hero gets what they wanted, and it is terrible",
        ],
        ["Revelation"] =
        [
            "The villain is family", "The hero caused the disaster", "The dead are not dead", "The quest was a distraction",
            "The prophecy was invented", "A companion is a spy", "The world is not what it seems",
            "The 'monster' was protecting something", "Someone has been helping in secret",
        ],
        ["Dilemma"] =
        [
            "Save one person or many", "Tell the truth or keep the peace", "Loyalty or justice", "Revenge or mercy",
            "Power at a price, or failure with honor", "Follow orders or follow your conscience", "Love or duty",
            "The greater good or a friend",
        ],
        ["Consequence"] =
        [
            "A town remembers what you did", "A companion leaves", "An enemy becomes an ally", "Prices rise everywhere",
            "A door closes forever", "Someone takes the blame for you", "A new faction rises", "A child repeats your words",
        ],
        ["Escalation"] =
        [
            "The villain strikes at home", "The clock speeds up", "A second threat appears", "The hero's power starts to fail",
            "An ally is captured", "The secret goes public", "The rules of magic change", "The army arrives early",
        ],
    };

    public static string RollTwist(string table, Random? rng = null)
    {
        rng ??= Random.Shared;
        return Twists.TryGetValue(table, out var list) && list.Length > 0 ? list[rng.Next(list.Length)] : "";
    }

    /// <summary>Which card kind a twist table result becomes.</summary>
    public static string TwistCardKind(string table) => table switch
    {
        "Dilemma" => StoryCardKinds.Choice,
        "Consequence" => StoryCardKinds.Beat,
        _ => StoryCardKinds.Twist,
    };

    // ------------------------------------------------------------------ AI prompt

    public sealed record AiRequest(string Id, string Name, string Instruction);

    public static readonly IReadOnlyList<AiRequest> AiRequests =
    [
        new("next", "What could happen next", "Read my story notes below and suggest five different directions the story could take next. For each, give a one-line pitch and the main consequence for the characters."),
        new("holes", "Find plot holes", "Read my story notes below. List plot holes, contradictions, unclear motivations and unearned twists. For each one, suggest a fix."),
        new("choices", "Suggest player choices", "Read my story notes below. Suggest five meaningful player choices for this narrative game. For each, describe the options, what each one costs and how its consequences show up later."),
        new("characters", "Deepen the characters", "Read my story notes below. For each main character, suggest a want, a need, a secret and the moment in the story where they must change."),
        new("endings", "Design the endings", "Read my story notes below. Propose three or four endings and the player choices that lead to each. Explain what each ending says about the theme."),
        new("scenes", "Turn beats into scenes", "Read my story notes below. Turn each card of the outline into a short scene: setting, who is there, what they want and what changes."),
        new("pitch", "Loglines and a pitch", "Read my story notes below. Write five one-sentence loglines and a 100-word pitch for this narrative game."),
    ];

    public sealed record PromptEntry(Entry Entry, IReadOnlyList<EntryField> Fields);
    public sealed record PromptChoice(string FromId, string ToId, string Label);

    static readonly string[] KeyFieldHints =
        ["role", "occupation", "archetype", "goal", "motivation", "want", "need", "flaw", "fear", "secret", "personality", "type", "atmosphere", "stakes", "conflict"];

    /// <summary>
    /// Compiles the project's characters, places and story outline into one prompt to paste into an AI chat.
    /// </summary>
    public static string BuildAiPrompt(string instruction, Project project, IReadOnlyList<PromptEntry> entries,
        IReadOnlyList<StoryLane> lanes, IReadOnlyList<StoryCard> cards, IReadOnlyList<PromptChoice> choices, string? focus = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine(instruction.Trim());
        if (!string.IsNullOrWhiteSpace(focus)) sb.AppendLine().AppendLine($"Focus on: {focus.Trim()}");
        sb.AppendLine();
        sb.AppendLine($"# {project.Name}");
        if (!string.IsNullOrWhiteSpace(project.Description)) sb.AppendLine(project.Description.Trim());

        foreach (var kind in new[] { EntryKinds.Character, EntryKinds.Location, EntryKinds.Prop, EntryKinds.Narrative })
        {
            var list = entries.Where(x => x.Entry.Kind == kind).ToList();
            if (list.Count == 0) continue;
            sb.AppendLine().AppendLine($"## {EntryKinds.Get(kind).Plural}");
            foreach (var (e, fields) in list.Select(x => (x.Entry, x.Fields)))
            {
                var line = new StringBuilder($"- **{e.Title}**");
                if (!string.IsNullOrWhiteSpace(e.Summary)) line.Append(" — ").Append(TextUtil.CollapseWhitespace(e.Summary));
                var keys = fields
                    .Where(f => !string.IsNullOrWhiteSpace(f.Value) && KeyFieldHints.Any(h => f.Label.Contains(h, StringComparison.OrdinalIgnoreCase)))
                    .Take(5)
                    .Select(f => $"{f.Label}: {TextUtil.Truncate(TextUtil.CollapseWhitespace(StripLinks(f.Value)), 140)}")
                    .ToList();
                if (keys.Count > 0) line.Append(" (").Append(string.Join("; ", keys)).Append(')');
                sb.AppendLine(line.ToString());
            }
        }

        if (cards.Count > 0)
        {
            sb.AppendLine().AppendLine("## Story outline");
            var titles = cards.ToDictionary(c => c.Id, c => string.IsNullOrWhiteSpace(c.Title) ? StoryCardKinds.Get(c.Kind).Name : c.Title);
            var laneOrder = lanes.Select(l => (string?)l.Id).Append(null).ToList();
            foreach (var laneId in laneOrder)
            {
                var inLane = cards.Where(c => c.LaneId == laneId).OrderBy(c => c.SortOrder).ToList();
                if (inLane.Count == 0) continue;
                var lane = lanes.FirstOrDefault(l => l.Id == laneId);
                sb.AppendLine().AppendLine($"### {(lane == null ? "Unsorted" : lane.Title)}");
                int n = 1;
                foreach (var card in inLane)
                {
                    var kind = StoryCardKinds.Get(card.Kind).Name;
                    var text = string.IsNullOrWhiteSpace(card.Text) ? "" : " — " + TextUtil.CollapseWhitespace(StripLinks(card.Text));
                    sb.AppendLine($"{n++}. [{kind}] {titles[card.Id]}{text}");
                    foreach (var ch in choices.Where(x => x.FromId == card.Id && titles.ContainsKey(x.ToId)))
                        sb.AppendLine($"   - {(string.IsNullOrWhiteSpace(ch.Label) ? "leads to" : $"\"{ch.Label}\" →")} {titles[ch.ToId]}");
                }
            }
        }
        sb.AppendLine().AppendLine("Answer in Markdown.");
        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>[[Target|Alias]] → Alias, [[Target]] → Target.</summary>
    public static string StripLinks(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("[[")) return text ?? "";
        var sb = new StringBuilder();
        int pos = 0;
        foreach (var m in WikiLinks.Parse(text))
        {
            sb.Append(text, pos, m.Index - pos);
            if (!m.IsEmbed) sb.Append(m.Display);
            pos = m.Index + m.Length;
        }
        sb.Append(text, pos, text.Length - pos);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ storyboards

    public static string FormatDuration(int totalMs)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, totalMs));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    public static string FormatSeconds(int ms) =>
        (ms / 1000.0).ToString(ms % 1000 == 0 ? "0" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + "s";

    /// <summary>A storyboard as a Markdown shot list (table).</summary>
    public static string ShotList(string title, IReadOnlyList<StoryPanel> panels)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {title} — shot list");
        sb.AppendLine();
        sb.AppendLine($"{panels.Count} panels · {FormatDuration(panels.Sum(p => p.DurationMs))}");
        sb.AppendLine();
        sb.AppendLine("| # | Shot | Camera | Action | Dialogue | Sound | Time | Transition |");
        sb.AppendLine("|---|------|--------|--------|----------|-------|------|------------|");
        int n = 1;
        foreach (var p in panels)
            sb.AppendLine($"| {n++} | {Cell(p.Shot)} | {Cell(p.Camera)} | {Cell(p.Action)} | {Cell(p.Dialogue)} | {Cell(p.Sound)} | {FormatSeconds(p.DurationMs)} | {Cell(p.Transition)} |");
        return sb.ToString();
    }

    static string Cell(string? s) => TextUtil.CollapseWhitespace(s).Replace("|", "\\|");
}
