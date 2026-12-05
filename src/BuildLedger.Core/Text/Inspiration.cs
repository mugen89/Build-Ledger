namespace BuildLedger.Core.Text;

/// <summary>Random name generator for quick character drafting.</summary>
public static class NameGenerator
{
    public static readonly IReadOnlyList<string> Styles = ["Fantasy", "Elven", "Dwarven", "Orcish", "Sci-Fi", "Gothic", "Eastern"];

    sealed record NameSet(string[] Starts, string[] Middles, string[] Ends, string[] SurnameA, string[] SurnameB, string[] Surnames);

    static readonly Dictionary<string, NameSet> Sets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Fantasy"] = new(
            ["Al", "Bran", "Cal", "Dar", "El", "Fen", "Gar", "Hal", "Is", "Jor", "Kael", "Lor", "Mor", "Ner", "Or", "Per", "Quel", "Ror", "Sar", "Tor", "Ul", "Val", "Wyn", "Yor", "Zar", "Ser", "Ari", "Bel"],
            ["a", "e", "i", "o", "ae", "ia", "an", "el", "or", "ar", "en", "", "", ""],
            ["ric", "wyn", "dor", "mir", "ion", "eth", "ara", "iel", "us", "ian", "on", "a", "or", "as", "en", "ith", "ra", "ys"],
            ["Storm", "Iron", "Ash", "Raven", "Thorn", "Silver", "Black", "Dawn", "Frost", "Wolf", "Oak", "Shadow", "Bright", "Stone", "Red", "Gold", "Ember"],
            ["wood", "hart", "blade", "vale", "crest", "fall", "born", "shield", "brook", "wind", "heart", "song", "mantle", "ward", "ridge"],
            []),
        ["Elven"] = new(
            ["Ae", "Ela", "Fae", "Gal", "Il", "Lae", "Lir", "Mae", "Nim", "Syl", "Tha", "Vae", "Cael", "Eru", "Ith", "Ara", "Elo"],
            ["la", "li", "ra", "re", "tha", "ri", "ne", "ndi", "", ""],
            ["wen", "riel", "thir", "ndil", "las", "ion", "ael", "iel", "wyn", "nor", "dris", "ith", "elle"],
            ["Moon", "Star", "Leaf", "Silver", "Dawn", "Mist", "Sun", "Wind", "Dew", "Night"],
            ["whisper", "song", "bough", "gleam", "shade", "river", "petal", "veil", "bloom"],
            []),
        ["Dwarven"] = new(
            ["Bar", "Bor", "Dur", "Gim", "Grom", "Thr", "Kaz", "Mor", "Bal", "Dain", "Thor", "Brok", "Dun", "Hed", "Rur"],
            ["a", "i", "o", "u", "", ""],
            ["in", "ek", "ar", "uk", "ur", "grim", "din", "dok", "rin", "bur", "li", "ga"],
            ["Iron", "Stone", "Bronze", "Deep", "Granite", "Forge", "Ember", "Oak", "Coal", "Gold"],
            ["beard", "hammer", "fist", "delve", "helm", "axe", "anvil", "brow", "mantle"],
            []),
        ["Orcish"] = new(
            ["Gr", "Kr", "Zug", "Mog", "Ug", "Grak", "Thra", "Durz", "Skar", "Vrog", "Gash", "Lug", "Bru", "Naz"],
            ["a", "o", "u", "", ""],
            ["ash", "ak", "uk", "ruk", "gor", "nak", "thar", "zug", "mok", "gul", "rash"],
            ["Skull", "Blood", "Bone", "Gut", "Rot", "Iron", "Ash", "Black", "War"],
            ["crusher", "ripper", "fang", "jaw", "maw", "splitter", "tusk", "eye"],
            []),
        ["Sci-Fi"] = new(
            ["Ax", "Cy", "Dex", "Jax", "Kai", "Lex", "Nyx", "Orin", "Rho", "Syn", "Vex", "Zed", "Ky", "Tal", "Ix", "Nova", "Qua"],
            ["a", "e", "o", "ar", "en", "", "", ""],
            ["on", "ar", "is", "ex", "ra", "ion", "us", "a", "yx", "el", "-7", "-9"],
            [], [],
            ["Voss", "Kade", "Stryker", "Nakamura", "Okafor", "Ilyan", "Varga", "Chen", "Reyes", "Kovac", "Tanaka", "Sol", "Halcyon", "Mercer", "Orlov", "Adeyemi", "Quill"]),
        ["Gothic"] = new(
            ["Vlad", "Mor", "Lucr", "Sev", "Ravn", "Drav", "Eli", "Ambr", "Cass", "Lys", "Mal", "Ister", "Corv", "Seraph"],
            ["", "", "e", "i"],
            ["ina", "ius", "ora", "ane", "ette", "ian", "el", "ith", "en", "eus"],
            [], [],
            ["Ravenscroft", "Blackwood", "Vane", "Ashgrave", "Mortlake", "Thornfield", "Harrow", "Crowley", "Nightingale", "Graves", "Valdemar", "Hollow"]),
        ["Eastern"] = new(
            ["Ka", "Ki", "Ko", "Sa", "Shi", "Su", "Ta", "Chi", "Te", "To", "Na", "Ni", "Ha", "Hi", "Ma", "Mi", "Ya", "Yu", "Ri", "Ren", "Ai", "Ei", "Ryo", "Sho"],
            ["ka", "ki", "ra", "ri", "ru", "na", "no", "mi", "ta", "to", "", ""],
            ["ko", "ki", "ro", "ru", "to", "ya", "mi", "ne", "ji", "ma", "shi", "n", "ka"],
            ["Ta", "Ya", "Ka", "Ma", "Shi", "Na", "Ha", "Mo", "Ku", "Fu"],
            ["moto", "mura", "kawa", "yama", "shima", "da", "ta", "no", "hara", "saki", "zawa"],
            []),
    };

    public static string Generate(string? style = null, bool withSurname = true, Random? rng = null)
    {
        rng ??= Random.Shared;
        if (string.IsNullOrEmpty(style) || !Sets.TryGetValue(style, out var set))
            set = Sets.Values.ElementAt(rng.Next(Sets.Count));

        string Pick(string[] arr) => arr.Length == 0 ? "" : arr[rng.Next(arr.Length)];

        var first = Pick(set.Starts) + Pick(set.Middles) + Pick(set.Ends);
        first = Capitalize(first.Replace("--", "-"));
        if (!withSurname) return first;

        string last;
        if (set.Surnames.Length > 0) last = Pick(set.Surnames);
        else if (set.SurnameA.Length > 0) last = Capitalize(Pick(set.SurnameA) + Pick(set.SurnameB));
        else return first;
        return $"{first} {last}";
    }

    static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
}

/// <summary>"Inspiration dice": random traits, flaws, motivations and more for drafting.</summary>
public static class Inspiration
{
    public static readonly IReadOnlyDictionary<string, string[]> Tables = new Dictionary<string, string[]>
    {
        ["Trait"] =
        [
            "Fiercely loyal", "Quietly observant", "Reckless optimist", "Dry sense of humor", "Meticulous planner",
            "Gentle with animals", "Endlessly curious", "Stubborn to a fault", "Charming liar", "Soft-spoken leader",
            "Restless wanderer", "Protective of the weak", "Competitive", "Superstitious", "Bookish", "Theatrical",
            "Stoic under pressure", "Generous with strangers", "Pragmatic", "Idealistic", "Melancholic dreamer",
            "Fearless in battle", "Patient teacher", "Sharp-tongued", "Warm-hearted",
        ],
        ["Flaw"] =
        [
            "Can't admit being wrong", "Trusts too easily", "Holds grudges for years", "Addicted to danger",
            "Hoards secrets", "Arrogant about their skill", "Paralyzed by guilt", "Jealous of a sibling",
            "Quick to anger", "Cowardly when alone", "Obsessed with legacy", "Greedy", "Self-destructive",
            "Never finishes what they start", "Lies to protect others", "Afraid of intimacy", "Vain",
            "Blindly follows orders", "Paranoid", "Impulsive spender",
        ],
        ["Motivation"] =
        [
            "Avenge a fallen mentor", "Pay off a crushing debt", "Find a missing sibling", "Earn a noble title",
            "Break a family curse", "Protect their hometown", "Prove a prophecy wrong", "Recover a stolen relic",
            "Escape a forced marriage", "Become a legend", "Atone for a massacre", "Discover where they came from",
            "Win back a lost love", "Overthrow a tyrant", "Master a forbidden art", "Keep a dangerous promise",
            "Map the unknown", "Buy freedom for a friend", "Stop a coming war", "Restore a ruined guild",
        ],
        ["Quirk"] =
        [
            "Collects teeth", "Hums when nervous", "Talks to their weapon", "Always eats dessert first",
            "Never sits with their back to a door", "Names every horse 'Biscuit'", "Counts steps", "Sketches strangers",
            "Speaks in proverbs", "Keeps a pet beetle", "Can't stand silence", "Wears mismatched gloves",
            "Taps fingers in rhythm", "Smells everything first", "Writes letters they never send",
        ],
        ["Fear"] =
        [
            "Deep water", "Being forgotten", "Fire", "Losing control", "Their own reflection", "Crowds",
            "Small spaces", "Becoming their father", "Magic", "The dark", "Heights", "Being alone",
            "Failure in front of others", "Sickness", "Gods",
        ],
        ["Secret"] =
        [
            "Is royalty in hiding", "Sold out their old crew", "Is slowly turning into something else",
            "Has a child no one knows about", "Made a pact with a demon", "Is not who they claim to be",
            "Started the fire that killed their village", "Is a spy for the enemy", "Can hear the dead",
            "Stole their name from a dead friend", "Is in love with their rival", "Has only a year to live",
        ],
    };

    public static IEnumerable<string> Categories => Tables.Keys;

    public static string Roll(string category, Random? rng = null)
    {
        rng ??= Random.Shared;
        return Tables.TryGetValue(category, out var list) && list.Length > 0 ? list[rng.Next(list.Length)] : "";
    }
}
