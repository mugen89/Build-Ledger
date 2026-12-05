using BuildLedger.Core.Models;

namespace BuildLedger.Core.Text;

/// <summary>Bio-maker field templates shipped with the app. The first template of a kind is its default.</summary>
public static class BuiltInTemplates
{
    static FieldDef L(string label) => new(label);
    static FieldDef M(string label) => new(label, multiline: true);

    static readonly Dictionary<string, (string Name, FieldDef[] Fields)[]> ByKind = new()
    {
        [EntryKinds.Character] =
        [
            ("Character — Core",
            [
                L("Full name"), L("Aliases"), L("Age"), L("Gender / Pronouns"), L("Species / Race"), L("Origin"),
                L("Role / Occupation"), L("Archetype"), M("Appearance"), M("Outfit / Gear"), M("Personality"),
                L("Strengths"), L("Flaws"), M("Goals / Motivation"), L("Fears"), M("Backstory"),
                M("Skills / Abilities"), M("Relationships"), L("Voice & Mannerisms"), L("Signature quote"),
                L("Color palette"), M("Design notes"),
            ]),
            ("Character — RPG",
            [
                L("Name"), L("Race"), L("Class"), L("Level"), L("Alignment"), L("Faction"), L("Stats"),
                L("HP / Defense"), M("Abilities"), M("Equipment"), L("Weaknesses"), L("Combat style"), M("Lore"),
            ]),
            ("Character — Quick sketch",
            [
                L("Name"), L("Concept"), M("Look"), L("Vibe"), L("Hook"),
            ]),
        ],
        [EntryKinds.Prop] =
        [
            ("Prop — Core",
            [
                L("Name"), L("Type / Category"), L("Owner"), L("Origin"), L("Materials"), L("Size / Scale"),
                M("Function"), M("Appearance"), M("Powers / Properties"), M("History"), L("Rarity / Value"), M("Design notes"),
            ]),
        ],
        [EntryKinds.Location] =
        [
            ("Location — Core",
            [
                L("Name"), L("Type"), L("Region"), L("Climate / Biome"), L("Era / Period"), L("Population"),
                M("Atmosphere / Mood"), M("Landmarks"), M("Inhabitants / Factions"), M("History"),
                M("Dangers / Secrets"), L("Sounds & Smells"), L("Lighting / Palette"), M("Connected places"),
            ]),
        ],
        [EntryKinds.Narrative] =
        [
            ("Narrative — Story beat",
            [
                L("Type"), L("Logline"), L("Act / Chapter"), L("POV"), M("Characters involved"), L("Setting"),
                L("Goal"), M("Conflict"), L("Stakes"), L("Turning point"), M("Outcome"), L("Themes"), M("Open questions"),
            ]),
            ("Narrative — Quest",
            [
                L("Quest name"), L("Giver"), L("Objective"), M("Steps"), L("Rewards"), L("Failure state"), M("Branches"),
            ]),
        ],
        [EntryKinds.Storyboard] =
        [
            ("Storyboard — Sequence",
            [
                L("Sequence / Scene"), L("Logline"), L("Setting"), M("Characters"), L("Mood / Tone"), L("Aspect ratio"),
                L("Target length"), M("Music / Sound"), M("Notes for the artist"),
            ]),
        ],
        [EntryKinds.Style] =
        [
            ("Style — Guide",
            [
                L("Medium"), L("Rendering / Technique"), L("Line & Shape language"), L("Color palette"), L("Lighting"),
                L("Mood"), L("Composition"), M("Influences / References"), M("Do"), M("Don't"),
                M("Prompt keywords"), L("Negative keywords"),
            ]),
        ],
        [EntryKinds.Note] = [("Blank", [])],
        [EntryKinds.Prompt] = [("Blank", [])],
    };

    public static IReadOnlyList<FieldTemplate> For(string kind)
    {
        if (!ByKind.TryGetValue(kind, out var list))
        {
            // A project's own section: its fields are its one built-in template.
            var info = EntryKinds.Get(kind);
            if (info.Id != kind || !info.IsCustom || info.Fields is not { Count: > 0 } fields) return [];
            return
            [
                new FieldTemplate
                {
                    Id = $"builtin:{kind}:0", Kind = kind, Name = info.Singular, SortOrder = 0, IsBuiltIn = true,
                    FieldsJson = Json.Write(fields.Select(f => new FieldDef(f.Label, f.IsMultiline)).ToList()),
                },
            ];
        }
        return list.Select((t, i) => new FieldTemplate
        {
            Id = $"builtin:{kind}:{i}",
            Kind = kind,
            Name = t.Name,
            FieldsJson = Json.Write(t.Fields.ToList()),
            SortOrder = i,
            IsBuiltIn = true,
        }).ToList();
    }

    public static IReadOnlyList<FieldDef> DefaultFields(string kind)
    {
        if (ByKind.TryGetValue(kind, out var list))
            return list.Length > 0 ? list[0].Fields.Select(f => new FieldDef(f.Label, f.IsMultiline)).ToList() : [];
        var info = EntryKinds.Get(kind);
        return info.Id == kind && info.Fields != null ? info.Fields.Select(f => new FieldDef(f.Label, f.IsMultiline)).ToList() : [];
    }

    public static IReadOnlyList<FieldDef> Parse(FieldTemplate t) =>
        Json.ReadOrNew<List<FieldDef>>(t.FieldsJson);
}
