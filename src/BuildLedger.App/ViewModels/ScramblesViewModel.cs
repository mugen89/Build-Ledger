using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace BuildLedger.App.ViewModels;

/// <summary>A file or text snippet in one of the Scrambles piles (scraps, or prompt snippets).</summary>
public sealed partial class ScrapItem : ObservableObject, IDragPayload, IMenuProvider, IPullOut
{
    public ScrapItem(Scrap scrap, string path, ScramblesViewModel owner, string preview)
    {
        Scrap = scrap;
        Path = path;
        Owner = owner;
        Preview = preview;
        uses = scrap.Uses;
        usedAt = scrap.UsedAt ?? 0;
        if (scrap.IsPrompt)
        {
            var stem = System.IO.Path.GetFileNameWithoutExtension(scrap.FileName);
            Title = Snippets.IsAutoName(stem, preview) ? "" : stem;
            Variables = PromptTools.Variables(preview);
        }
    }

    public Scrap Scrap { get; }
    public ScramblesViewModel Owner { get; }
    public string Id => Scrap.Id;
    public string Path { get; }
    public string FileName => Scrap.FileName;
    /// <summary>The pile it is in (<see cref="ScrapPiles"/>).</summary>
    public string Pile => Scrap.Pile;
    public bool IsPrompt => Scrap.IsPrompt;
    public bool IsImage => Scrap.IsImage;
    public bool IsText => Scrap.IsText;
    public bool IsFile => !IsImage && !IsText;
    public string Caption => Scrap.Caption;
    public bool HasCaption => !string.IsNullOrWhiteSpace(Scrap.Caption);
    public string Preview { get; }
    public string Glyph => AssetKinds.Glyph(Scrap.Kind);
    public string Extension => System.IO.Path.GetExtension(FileName).TrimStart('.').ToUpperInvariant();
    public string SizeText => BytesConverter.Format(Scrap.SizeBytes);
    public long CreatedAt => Scrap.CreatedAt;
    public string Color => string.IsNullOrEmpty(Scrap.Color) ? "" : Scrap.Color;
    /// <summary>The section it is in ("" = none).</summary>
    public string Section => BuildLedger.Core.Ledger.ScrapSection(Scrap);

    /// <summary>A prompt snippet's name, when it was given one ("" while its file is named after its first words).</summary>
    public string Title { get; } = "";
    public bool HasTitle => Title.Length > 0;
    /// <summary>The {{variables}} of a prompt snippet: parts filled in where it is used.</summary>
    public IReadOnlyList<string> Variables { get; } = [];
    public bool HasVariables => Variables.Count > 0;
    /// <summary>How often a prompt snippet was copied or put into a prompt.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UsesText))] int uses;
    [ObservableProperty] long usedAt;
    public string UsesText => Uses switch { 0 => "", 1 => "used once", _ => $"used {Uses}×" };

    /// <summary>Thumbnail height in the drawer: keeps the picture's shape, within limits.</summary>
    public double ThumbHeight => Scrap.Width > 0 && Scrap.Height > 0 ? Math.Clamp(262.0 * Scrap.Height / Scrap.Width, 64, 300) : 150;

    // Dragged out: the file for Explorer and pages, the words for text boxes. Prompt snippets travel as words only,
    // so a browser's or another app's prompt box takes the text rather than the file.
    public string? DragFilePath => IsPrompt ? null : Path;
    public string? DragText => IsText ? Owner.ReadText(this) : null;

    public IEnumerable<MenuEntry> BuildMenu() => Owner.MenuFor(this);

    public string? PullOutPreview => IsImage && File.Exists(Path) ? Path : null;

    /// <summary>A picture of the pile in its own window (to keep in view while drawing).</summary>
    public void PullOut(Point? at)
    {
        if (!IsImage || !File.Exists(Path)) return;
        ReferenceWindows.OpenPictures([new RefPicture(Path, HasCaption ? Caption : FileName, null, Scrap.Width, Scrap.Height)], 0, "Scrambles", null, at);
    }
}

/// <summary>The header of a section of a pile: click to fold it, drop scraps, files or text on it to put them there.</summary>
public sealed partial class ScrapSectionRow : ObservableObject, IMenuProvider
{
    public ScrapSectionRow(ScramblesViewModel owner, string pile, string name, int count, bool collapsed)
    {
        Owner = owner;
        Pile = pile;
        Name = name;
        Count = count;
        isCollapsed = collapsed;
        AcceptCommand = new RelayCommand<object?>(item => owner.DropOnSection(pile, name, item), item => owner.CanDropOnSection(pile, name, item));
    }

    public ScramblesViewModel Owner { get; }
    /// <summary>The pile the section belongs to.</summary>
    public string Pile { get; }
    /// <summary>The section's folder ("" = what is in no section).</summary>
    public string Name { get; }
    public bool IsLoose => Name.Length == 0;
    public string Title => IsLoose ? "Unsorted" : Name;
    public int Count { get; }
    [ObservableProperty] bool isCollapsed;
    public IRelayCommand<object?> AcceptCommand { get; }

    public IEnumerable<MenuEntry> BuildMenu() => Owner.MenuFor(this);
}

/// <summary>Helpers for prompt snippets.</summary>
public static partial class Snippets
{
    [GeneratedRegex(@" \(\d+\)$")]
    private static partial Regex CopySuffix();

    static string Letters(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Whether a snippet's file is named after its first words (its name then says nothing the text doesn't).</summary>
    public static bool IsAutoName(string stem, string text)
    {
        var name = Letters(CopySuffix().Replace(stem, ""));
        return name.Length > 0 && Letters(text).StartsWith(name, StringComparison.Ordinal);
    }
}

/// <summary>Writes or edits a prompt snippet: its words, a name if wanted (the file's name) and, for a new one, its section.</summary>
public sealed partial class SnippetDialog : DialogViewModel
{
    public SnippetDialog(string title, string confirm, string text, string name, IReadOnlyList<string>? sections = null, string section = "")
    {
        _title = title;
        _confirm = confirm;
        this.text = text;
        this.name = name;
        Sections = sections == null || sections.Count == 0 ? [] : ["Unsorted", .. sections];
        this.section = Sections.Count == 0 ? "" : Sections.FirstOrDefault(s => s.Equals(section, StringComparison.OrdinalIgnoreCase)) ?? Sections[0];
    }

    readonly string _title, _confirm;
    public override string Title => _title;
    public override string ConfirmText => _confirm;
    public override double Width => 540;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Variables), nameof(HasVariables))] string text;
    [ObservableProperty] string name;
    [ObservableProperty] string section;
    public IReadOnlyList<string> Sections { get; }
    public bool HasSections => Sections.Count > 0;
    public IReadOnlyList<string> Variables => PromptTools.Variables(Text);
    public bool HasVariables => Variables.Count > 0;

    /// <summary>The section picked ("" = Unsorted).</summary>
    public string SectionName => Sections.Count == 0 || Section == Sections[0] ? "" : Section;

    protected override string? Validate() => string.IsNullOrWhiteSpace(Text) ? "Write the snippet first." : null;
}

/// <summary>
/// The Scrambles: two scratch piles reachable from every page. Scraps (Vault\_Scrambles) take anything: drop or
/// paste it in, then drag it out onto entries, galleries, boards, storyboards and story lanes. Prompts
/// (Vault\_Prompt Snippets) keep bits of prompts at hand: click one to copy it, or put it into the text box you were
/// writing in. This one view model holds both piles, for the drawer and for the Scrambles page.
/// </summary>
public sealed partial class ScramblesViewModel : ObservableObject
{
    static Ledger Ledger => AppServices.Ledger;
    static AppSettings Settings => AppServices.Settings;
    readonly List<ScrapItem> _all = [];
    readonly DispatcherTimer _reloadTimer;
    List<string> _scrapSections = [];
    List<string> _promptSections = [];

    public ScramblesViewModel()
    {
        pile = ScrapPiles.Normalize(Settings.ScramblesPile);
        _reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _reloadTimer.Tick += (_, _) => { _reloadTimer.Stop(); Reload(); };
        AppServices.LedgerChanged += (_, c) =>
        {
            if (c.Kind is ChangeKind.Scraps or ChangeKind.Discards or ChangeKind.All)
            {
                _reloadTimer.Stop();
                _reloadTimer.Start();
            }
        };
        SnippetTarget.Changed += (_, _) => OnPropertyChanged(nameof(CanInsert));
    }

    /// <summary>The piles were reloaded (the Scrambles page rebuilds what it shows).</summary>
    public event EventHandler? Reloaded;

    /// <summary>Everything in both piles, each pile newest (or highest in its order) first.</summary>
    public IReadOnlyList<ScrapItem> All => _all;
    public IReadOnlyList<string> SectionsOf(string pile) => ScrapPiles.Normalize(pile) == ScrapPiles.Prompts ? _promptSections : _scrapSections;
    static List<string> CollapsedOf(string pile) => pile == ScrapPiles.Prompts ? Settings.CollapsedPromptSections : Settings.CollapsedScrapSections;
    public static string PileName(string pile) => pile == ScrapPiles.Prompts ? "Prompts" : "Scraps";

    static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
            if (names[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>Whether an item is in a section ("" = Unsorted: in none of its pile's sections).</summary>
    public static bool InSection(ScrapItem item, string section, ISet<string> known) =>
        section.Length == 0 ? !known.Contains(item.Section) : item.Section.Equals(section, StringComparison.OrdinalIgnoreCase);

    public static bool Matches(ScrapItem s, string filter) =>
        s.FileName.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
        || s.Caption.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
        || s.Preview.Contains(filter, StringComparison.CurrentCultureIgnoreCase);

    // ---- the drawer ----------------------------------------------------------------------

    /// <summary>The pile the drawer shows.</summary>
    [ObservableProperty] string pile;
    public bool IsPrompts => Pile == ScrapPiles.Prompts;

    /// <summary>The drawer's switch (two radio buttons).</summary>
    public bool ShowsScraps
    {
        get => !IsPrompts;
        set { if (value) Pile = ScrapPiles.Scraps; }
    }

    public bool ShowsPrompts
    {
        get => IsPrompts;
        set { if (value) Pile = ScrapPiles.Prompts; }
    }

    partial void OnPileChanged(string value)
    {
        Settings.ScramblesPile = value;
        AppServices.SaveSettingsSoon();
        OnPropertyChanged(nameof(IsPrompts));
        OnPropertyChanged(nameof(ShowsScraps));
        OnPropertyChanged(nameof(ShowsPrompts));
        OnPropertyChanged(nameof(JotHint));
        Refresh();
    }

    public ObservableCollection<ScrapItem> Items { get; } = [];
    /// <summary>What the drawer lists: the pile's items, under the header of their section once there are sections.</summary>
    public ObservableCollection<object> Rows { get; } = [];
    public IReadOnlyList<string> Sections => SectionsOf(Pile);
    public bool HasSections => Sections.Count > 0;
    /// <summary>Everything in both piles (the number next to "Scrambles" in the sidebar).</summary>
    [ObservableProperty] int count;
    [ObservableProperty] int scrapCount;
    [ObservableProperty] int promptCount;
    /// <summary>What is in the pile the drawer shows.</summary>
    [ObservableProperty] int pileCount;
    [ObservableProperty] bool isEmpty = true;
    [ObservableProperty] string filter = "";
    [ObservableProperty] string newText = "";
    [ObservableProperty] bool isDropOver;
    [ObservableProperty] string dropLabel = "Drop into the Scrambles";
    /// <summary>A search that finds nothing.</summary>
    [ObservableProperty] bool noMatches;

    public string FolderPath => Ledger.PileDir(Pile);
    public string JotHint => IsPrompts ? "Write a prompt snippet… (Enter)" : "Jot an idea… (Enter)";
    /// <summary>There is a text box on the page that a snippet can be put into.</summary>
    public bool CanInsert => SnippetTarget.HasTarget;

    partial void OnFilterChanged(string value) => ApplyFilter();

    public void Reload()
    {
        _all.Clear();
        try
        {
            _scrapSections = Ledger.GetScrapSections(ScrapPiles.Scraps).ToList();
            _promptSections = Ledger.GetScrapSections(ScrapPiles.Prompts).ToList();
            foreach (var s in Ledger.GetScraps())
                _all.Add(new ScrapItem(s, Ledger.ScrapPath(s), this, s.IsText ? PreviewOf(s) : ""));
        }
        catch (Exception ex)
        {
            Log.Error("Loading the Scrambles failed", ex);
        }
        PromptCount = _all.Count(i => i.IsPrompt);
        ScrapCount = _all.Count - PromptCount;
        Count = _all.Count;
        Refresh();
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    static string PreviewOf(Scrap s)
    {
        try { return TextUtil.Truncate(Ledger.ReadScrapText(s, 1200).Trim(), s.IsPrompt ? 700 : 420); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Rebuilds what the drawer shows for its pile.</summary>
    void Refresh()
    {
        PileCount = IsPrompts ? PromptCount : ScrapCount;
        IsEmpty = PileCount == 0 && Sections.Count == 0;
        OnPropertyChanged(nameof(Sections));
        OnPropertyChanged(nameof(HasSections));
        OnPropertyChanged(nameof(FolderPath));
        ApplyFilter();
    }

    void ApplyFilter()
    {
        IEnumerable<ScrapItem> q = _all.Where(i => i.Pile == Pile);
        if (!string.IsNullOrWhiteSpace(Filter))
        {
            var f = Filter.Trim();
            q = q.Where(s => Matches(s, f));
        }
        Items.Clear();
        foreach (var s in q) Items.Add(s);
        NoMatches = Items.Count == 0 && PileCount > 0;
        BuildRows();
    }

    /// <summary>Headers and items: "Unsorted" first (when something is in no section), then the sections in their order.</summary>
    void BuildRows()
    {
        Rows.Clear();
        var sections = Sections;
        if (sections.Count == 0)
        {
            foreach (var s in Items) Rows.Add(s);
            return;
        }
        bool filtering = !string.IsNullOrWhiteSpace(Filter);
        var known = new HashSet<string>(sections, StringComparer.OrdinalIgnoreCase);
        var collapsed = new HashSet<string>(CollapsedOf(Pile), StringComparer.OrdinalIgnoreCase);
        foreach (var name in sections.Prepend(""))
        {
            var members = Items.Where(i => InSection(i, name, known)).ToList();
            if (members.Count == 0 && (name.Length == 0 || filtering)) continue;
            bool folded = !filtering && collapsed.Contains(name.Length == 0 ? LooseKey : name);
            Rows.Add(new ScrapSectionRow(this, Pile, name, members.Count, folded));
            if (!folded) foreach (var m in members) Rows.Add(m);
        }
    }

    const string LooseKey = "*";

    /// <summary>Whether a pile is in view: in the drawer, or on the Scrambles page.</summary>
    bool IsShowing(string pile) =>
        (AppServices.Main.IsScramblesOpen && Pile == pile) || AppServices.Main.CurrentPage is ScramblesPageViewModel page && page.Pile == pile;

    /// <summary>Shows a pile: switches the Scrambles page to it when that is open, otherwise opens the drawer on it.</summary>
    public void ShowPile(string pile)
    {
        pile = ScrapPiles.Normalize(pile);
        if (AppServices.Main.CurrentPage is ScramblesPageViewModel page)
        {
            page.Pile = pile;
            return;
        }
        Pile = pile;
        AppServices.Main.IsScramblesOpen = true;
    }

    /// <summary>Opens the Scrambles page on the drawer's pile, in place of the drawer.</summary>
    [RelayCommand]
    void Expand()
    {
        AppServices.Main.IsScramblesOpen = false;
        AppServices.Main.OpenScramblesPage(Pile);
    }

    // ---- sections ------------------------------------------------------------------------

    [RelayCommand]
    Task NewSection() => NewSectionIn(Pile);

    /// <summary>Asks for a name and makes a section in a pile (putting <paramref name="putIn"/> there); returns its name.</summary>
    public async Task<string?> NewSectionIn(string pile, ScrapItem? putIn = null)
    {
        bool prompts = pile == ScrapPiles.Prompts;
        var label = putIn != null ? $"Make a section and put “{TextUtil.Truncate(putIn.HasTitle ? putIn.Title : putIn.FileName, 36)}” in it"
            : prompts ? "A section of the prompt snippets (a folder in _Prompt Snippets)" : "A section of the Scrambles (a folder in _Scrambles)";
        var name = await AppServices.Dialogs.PromptAsync("New section", label, "", prompts ? "e.g. Styles, Lighting, Negatives" : "e.g. Poses, Palettes, Ideas", "Add");
        if (string.IsNullOrWhiteSpace(name)) return null;
        string? made = null;
        if (!AppServices.Try(() => made = Ledger.AddScrapSection(name, pile), "Could not add the section") || made == null) return null;
        if (putIn != null) MoveToSection(putIn, made);
        return made;
    }

    [RelayCommand]
    void ToggleSection(ScrapSectionRow? row)
    {
        if (row == null) return;
        var list = CollapsedOf(row.Pile);
        var key = row.IsLoose ? LooseKey : row.Name;
        if (list.RemoveAll(n => n.Equals(key, StringComparison.OrdinalIgnoreCase)) == 0) list.Add(key);
        AppServices.SaveSettingsSoon();
        BuildRows();
    }

    public async Task RenameSection(ScrapSectionRow row)
    {
        var name = await AppServices.Dialogs.PromptAsync("Rename section", "Section name", row.Name, null, "Rename");
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == row.Name) return;
        string? renamed = null;
        if (!AppServices.Try(() => renamed = Ledger.RenameScrapSection(row.Name, name, row.Pile), "Could not rename the section (a file in it may be open)")) return;
        var list = CollapsedOf(row.Pile);
        if (renamed != null && list.RemoveAll(n => n.Equals(row.Name, StringComparison.OrdinalIgnoreCase)) > 0) list.Add(renamed);
    }

    /// <summary>The section goes; what was in it stays in the pile, unsorted (Undo puts it back).</summary>
    public void DeleteSection(ScrapSectionRow row)
    {
        var pile = row.Pile;
        var name = row.Name;
        var ids = _all.Where(i => i.Pile == pile && i.Section.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(i => i.Id).ToList();
        int place = IndexOf(SectionsOf(pile), name);
        if (!AppServices.Try(() => Ledger.DeleteScrapSection(name, pile), "Could not delete the section")) return;
        var what = pile == ScrapPiles.Prompts ? "snippets" : "scraps";
        AppServices.Toasts.Deleted(ids.Count == 0 ? $"Deleted the section “{name}”" : $"Deleted the section “{name}”: its {ids.Count} {what} are unsorted now", () =>
        {
            string? again = null;
            if (!AppServices.Try(() => again = Ledger.AddScrapSection(name, pile), "Could not bring the section back") || again == null) return;
            // Back in its old place in the list, with what was in it.
            int now = Ledger.GetScrapSections(pile).Count - 1;
            if (place >= 0 && place < now) AppServices.Try(() => Ledger.MoveScrapSection(again, place - now, pile), "Could not move the section");
            foreach (var id in ids) AppServices.Try(() => Ledger.MoveScrapToSection(id, again), "Could not move a scrap back");
        });
    }

    /// <summary>A section header dragged onto another section (its header or one of its items) takes that section's place.</summary>
    public void MoveSectionOnto(ScrapSectionRow row, object? target)
    {
        string? onto = target switch
        {
            ScrapSectionRow r when r.Pile == row.Pile => r.Name,
            ScrapItem s when s.Pile == row.Pile => s.Section,
            _ => null,
        };
        if (onto == null) return;
        var sections = SectionsOf(row.Pile);
        int from = IndexOf(sections, row.Name);
        int to = onto.Length == 0 ? 0 : IndexOf(sections, onto);
        if (from < 0 || to < 0 || from == to) return;
        AppServices.Try(() => Ledger.MoveScrapSection(row.Name, to - from, row.Pile), "Could not move the section");
    }

    public void MoveSection(string pile, string name, int delta) =>
        AppServices.Try(() => Ledger.MoveScrapSection(name, delta, pile), "Could not move the section");

    public bool CanDropOnSection(string pile, string section, object? item) => item switch
    {
        ScrapItem s => s.Pile == pile ? !s.Section.Equals(section, StringComparison.OrdinalIgnoreCase) : Ledger.PileAccepts(pile, s.Path),
        AssetItem a => Ledger.PileAccepts(pile, a.Path),
        _ => false,
    };

    /// <summary>
    /// An item dropped on a section: one of the pile's own moves there, text from the other pile changes piles, and
    /// files of entries are copied there.
    /// </summary>
    public void DropOnSection(string pile, string section, object? item)
    {
        switch (item)
        {
            case ScrapItem s when s.Pile == pile:
                MoveToSection(s, section);
                break;
            case ScrapItem s:
                MoveToPile(s, pile, section);
                break;
            case AssetItem a:
                CopyAssets(a, pile, section);
                break;
        }
    }

    /// <summary>Copies files of an entry (the whole selection when one of it is dragged) into a pile.</summary>
    void CopyAssets(AssetItem a, string pile, string section)
    {
        int copied = 0;
        foreach (var x in a.Group)
        {
            if (!Ledger.PileAccepts(pile, x.Path) || Ledger.GetAsset(x.Id) is not { } asset) continue;
            bool ok = pile == ScrapPiles.Prompts
                ? AppServices.Try(() => Ledger.AddScrapFiles([x.Path], section, pile), "Could not copy the file")
                : AppServices.Try(() => Ledger.AssetToScrap(asset, section), "Could not copy the file");
            if (ok) copied++;
        }
        var where = section.Length > 0 ? $"“{section}”" : pile == ScrapPiles.Prompts ? "the prompt snippets" : "the Scrambles";
        if (copied > 0) AppServices.Toasts.Success(copied == 1 ? $"Copied {a.FileName} to {where}" : $"Copied {copied} files to {where}");
    }

    void MoveToSection(ScrapItem item, string section) =>
        AppServices.Try(() => Ledger.MoveScrapToSection(item.Id, section), "Could not move it (the file may be open)");

    /// <summary>A text scrap becomes a prompt snippet, or the other way round.</summary>
    public void MoveToPile(ScrapItem item, string pile, string section = "")
    {
        bool moved = false;
        if (!AppServices.Try(() => moved = Ledger.MoveScrapToPile(item.Id, pile, section), "Could not move it (the file may be open)")) return;
        if (!moved)
        {
            AppServices.Toasts.Info("Only text can be a prompt snippet.");
            return;
        }
        if (!IsShowing(pile))
            AppServices.Toasts.Show($"Moved “{TextUtil.Truncate(item.HasTitle ? item.Title : item.FileName, 40)}” to {PileName(pile)}", ToastKind.Success, "Show", () => ShowPile(pile));
    }

    async Task Rename(ScrapItem item)
    {
        var label = item.IsPrompt ? "Name (the snippet's file is named so)" : "File name (the extension is kept)";
        var name = await AppServices.Dialogs.PromptAsync("Rename", label, System.IO.Path.GetFileNameWithoutExtension(item.FileName), null, "Rename");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Ledger.GetScrap(item.Id) is { } s) AppServices.Try(() => Ledger.RenameScrap(s, name), "Could not rename it (the file may be open)");
    }

    public IEnumerable<MenuEntry> MenuFor(ScrapSectionRow row)
    {
        yield return MenuEntry.Item(row.IsCollapsed ? "Unfold" : "Fold", row.IsCollapsed ? "" : "", () => ToggleSection(row));
        if (row.IsLoose)
        {
            yield return MenuEntry.Async("New section…", "", () => NewSectionIn(row.Pile));
            yield break;
        }
        foreach (var e in SectionActions(row)) yield return e;
    }

    /// <summary>What can be done to a section (its menu in the drawer and on the Scrambles page).</summary>
    public IEnumerable<MenuEntry> SectionActions(ScrapSectionRow row)
    {
        yield return MenuEntry.Async("Rename…", "", () => RenameSection(row));
        var sections = SectionsOf(row.Pile);
        int i = IndexOf(sections, row.Name);
        if (i > 0) yield return MenuEntry.Item("Move up", "", () => MoveSection(row.Pile, row.Name, -1));
        if (i >= 0 && i < sections.Count - 1) yield return MenuEntry.Item("Move down", "", () => MoveSection(row.Pile, row.Name, 1));
        yield return MenuEntry.Item("Open its folder", "", () =>
        {
            var dir = System.IO.Path.Combine(Ledger.PileDir(row.Pile), row.Name);
            Directory.CreateDirectory(dir);
            Shell.Reveal(dir);
        });
        yield return MenuEntry.Async("New section…", "", () => NewSectionIn(row.Pile));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Delete section", "", () => DeleteSection(row), danger: true);
    }

    IEnumerable<MenuEntry> SectionMenu(ScrapItem item)
    {
        var sections = SectionsOf(item.Pile);
        if (item.Section.Length > 0) yield return MenuEntry.Item("Unsorted", "", () => MoveToSection(item, ""));
        foreach (var name in sections.Where(n => !n.Equals(item.Section, StringComparison.OrdinalIgnoreCase)))
            yield return MenuEntry.Item(name, "", () => MoveToSection(item, name));
        if (sections.Count > 0) yield return MenuEntry.Separator;
        yield return MenuEntry.Async("New section…", "", () => NewSectionIn(item.Pile, item));
    }

    public string ReadText(ScrapItem item)
    {
        try { return Ledger.ReadScrapText(item.Scrap); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return item.Preview; }
    }

    // ---- adding ------------------------------------------------------------------

    /// <summary>
    /// Files dropped or pasted in are copied into a pile (by default the drawer's). Prompt snippets are text, so other
    /// files that come along go to the scraps.
    /// </summary>
    public async Task AcceptFilesAsync(IReadOnlyList<string> paths, string section = "", string? pile = null)
    {
        if (paths.Count == 0) return;
        pile = ScrapPiles.Normalize(pile ?? Pile);
        var here = pile == ScrapPiles.Prompts ? paths.Where(p => File.Exists(p) && Scraps.IsTextFile(p)).ToList() : paths.ToList();
        var aside = paths.Where(p => !here.Contains(p)).ToList();
        IReadOnlyList<Scrap>? added = here.Count == 0 ? [] : await AppServices.RunAsync(() => Ledger.AddScrapFiles(here, section, pile), "Could not add to the Scrambles");
        IReadOnlyList<Scrap>? toScraps = aside.Count == 0 ? [] : await AppServices.RunAsync(() => Ledger.AddScrapFiles(aside), "Could not add to the Scrambles");
        Shell.CleanupIncoming(paths);
        if (added == null || toScraps == null) return;
        if (added.Count == 0 && toScraps.Count == 0)
        {
            AppServices.Toasts.Warn("Nothing was added.");
            return;
        }
        if (added.Count > 0)
        {
            var where = section.Length > 0 ? $"“{section}”" : pile == ScrapPiles.Prompts ? "the prompt snippets" : "the Scrambles";
            AppServices.Toasts.Success(added.Count == 1 ? $"Added {added[0].FileName} to {where}" : $"Added {added.Count} files to {where}");
        }
        if (toScraps.Count > 0)
        {
            var what = toScraps.Count == 1 ? toScraps[0].FileName : $"{toScraps.Count} files";
            AppServices.Toasts.Show($"Added {what} to Scraps (prompt snippets are text only)", ToastKind.Success, "Show", () => ShowPile(ScrapPiles.Scraps));
        }
    }

    /// <summary>Items dragged in from the app: files of entries are copied, prompts become snippets, entries a [[link]] note.</summary>
    public bool CanAcceptItem(object? item) => item is AssetItem or EntryCard or PromptCard;

    public void AcceptItem(object? item, string section = "", string? pile = null)
    {
        pile = ScrapPiles.Normalize(pile ?? Pile);
        switch (item)
        {
            case AssetItem a:
                // Prompt snippets take text files only; pictures and other files go to the scraps.
                if (a.Group.All(x => Ledger.PileAccepts(pile, x.Path))) CopyAssets(a, pile, section);
                else
                {
                    CopyAssets(a, ScrapPiles.Scraps, "");
                    if (pile == ScrapPiles.Prompts) AppServices.Toasts.Info("Prompt snippets are text only: the files went to Scraps.");
                }
                break;
            // (A toast tells where it went when that pile is not in view, e.g. after a drop on "Scrambles" in the sidebar.)
            case PromptCard p:
                if (pile == ScrapPiles.Prompts) AddSnippet(p.Text, toast: true, section: section, pile: pile, name: p.Title);
                else AddSnippet($"[[{p.Title}]]", toast: true, section: section, pile: pile);
                break;
            case EntryCard { Kind: EntryKinds.Prompt } c when pile == ScrapPiles.Prompts:
                // Cards of lists may come without the text: read it.
                AddSnippet(Ledger.GetEntry(c.Entry.Id)?.Body ?? c.Entry.Body, toast: true, section: section, pile: pile, name: c.Title);
                break;
            case EntryCard c:
                // A [[link]] is a note, not a prompt: it goes to the scraps.
                AddSnippet($"[[{c.Title}]]", toast: true, section: pile == ScrapPiles.Scraps ? section : "", pile: ScrapPiles.Scraps);
                break;
        }
    }

    /// <summary>Saves words as a text item (a small .md file) in a pile, by default the drawer's.</summary>
    public Scrap? AddSnippet(string text, bool toast = false, string section = "", string? pile = null, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        pile = ScrapPiles.Normalize(pile ?? Pile);
        Scrap? s = null;
        if (!AppServices.Try(() => s = Ledger.AddScrapText(text.Trim(), section, pile, name), "Could not save the snippet")) return null;
        if (toast && !IsShowing(pile))
        {
            var target = pile;
            AppServices.Toasts.Show(pile == ScrapPiles.Prompts ? "Added a prompt snippet to the Scrambles" : "Added a snippet to the Scrambles",
                ToastKind.Success, "Show", () => ShowPile(target));
        }
        return s;
    }

    [RelayCommand]
    void AddNewText()
    {
        if (string.IsNullOrWhiteSpace(NewText)) return;
        AddSnippet(NewText);
        NewText = "";
    }

    [RelayCommand]
    public Task Write() => WriteIn(Pile);

    /// <summary>Writes a new snippet into a pile (and section) with a dialog.</summary>
    public async Task WriteIn(string pile, string section = "")
    {
        pile = ScrapPiles.Normalize(pile);
        if (pile == ScrapPiles.Prompts)
        {
            var dlg = new SnippetDialog("New prompt snippet", "Add", "", "", SectionsOf(pile), section);
            if (await AppServices.Dialogs.ShowAsync(dlg))
                AddSnippet(dlg.Text, toast: true, section: dlg.SectionName, pile: pile, name: string.IsNullOrWhiteSpace(dlg.Name) ? null : dlg.Name);
            return;
        }
        var text = await AppServices.Dialogs.PromptAsync("New snippet", "Jot it down — it goes to the Scrambles", "", "An idea, a line of dialogue, a link…",
            "Add", multiline: true);
        if (!string.IsNullOrWhiteSpace(text)) AddSnippet(text, toast: true, section: section, pile: pile);
    }

    [RelayCommand]
    Task AddFiles() => AddFilesTo(Pile);

    public async Task AddFilesTo(string pile, string section = "")
    {
        bool prompts = pile == ScrapPiles.Prompts;
        var dlg = new OpenFileDialog
        {
            Title = prompts ? "Add text files as prompt snippets" : "Add to the Scrambles",
            Multiselect = true,
            Filter = prompts ? "Text|*.md;*.txt" : "All files|*.*",
        };
        if (dlg.ShowDialog() == true) await AcceptFilesAsync(dlg.FileNames, section, pile);
    }

    [RelayCommand]
    Task Paste() => PasteInto(Pile);

    /// <summary>Pastes text as a snippet, or images and files as scraps (into a pile and section).</summary>
    public async Task PasteInto(string pile, string section = "")
    {
        string? text = null;
        try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); }
        catch (System.Runtime.InteropServices.COMException) { }
        // Prompts prefer the words: a copied prompt from a web page also carries HTML and sometimes an image.
        if (pile == ScrapPiles.Prompts && !string.IsNullOrWhiteSpace(text))
        {
            AddSnippet(text, toast: true, section: section, pile: pile);
            return;
        }
        if (Shell.ClipboardHasImportable())
        {
            var files = Shell.ReadClipboardFiles();
            if (files.Count > 0) { await AcceptFilesAsync(files, section, pile); return; }
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            AppServices.Toasts.Info(pile == ScrapPiles.Prompts ? "Nothing to paste — copy some text first." : "Nothing to paste — copy an image, files or text first.");
            return;
        }
        AddSnippet(text, toast: true, section: section, pile: pile);
    }

    [RelayCommand]
    void OpenFolder() => OpenPileFolder(Pile);

    public static void OpenPileFolder(string pile)
    {
        var dir = Ledger.PileDir(pile);
        Directory.CreateDirectory(dir);
        Shell.Reveal(dir);
    }

    [RelayCommand]
    public void Rescan()
    {
        var r = Ledger.RescanScraps();
        AppServices.Toasts.Info(r.Added == 0 && r.Missing == 0 ? "The Scrambles are in sync" : $"Rescan: {r.Added} new, {r.Missing} gone");
    }

    // ---- items -------------------------------------------------------------------------

    /// <summary>A click in the drawer: copies a prompt snippet, edits text, shows a picture, opens a file.</summary>
    [RelayCommand]
    Task Open(ScrapItem? item) => OpenItem(item, Items);

    /// <summary>Opens an item; <paramref name="neighbours"/> are what the lightbox can page through.</summary>
    public async Task OpenItem(ScrapItem? item, IReadOnlyList<ScrapItem> neighbours)
    {
        if (item == null) return;
        if (item.IsPrompt) { Copy(item); return; }
        if (item.IsText) { await EditText(item); return; }
        if (item.IsImage && File.Exists(item.Path))
        {
            var images = neighbours.Where(i => i.IsImage).ToList();
            if (!images.Contains(item)) images = [item];
            var assets = images.Select(i => new AssetItem(new Asset
            {
                Id = i.Id, FileRel = i.Scrap.FileRel, Kind = AssetKinds.Image, Width = i.Scrap.Width, Height = i.Scrap.Height,
                SizeBytes = i.Scrap.SizeBytes, Caption = i.Caption, OriginalName = i.FileName,
            }, i.Path, null)).ToList();
            AppServices.Main.OpenLightbox(assets, assets[images.IndexOf(item)], managed: false);
            return;
        }
        Shell.Open(item.Path);
    }

    [RelayCommand]
    public async Task Edit(ScrapItem? item)
    {
        if (item == null) return;
        if (item.IsText) await EditText(item);
        else await OpenItem(item, [item]);
    }

    async Task EditText(ScrapItem item)
    {
        var old = ReadText(item);
        if (item.IsPrompt)
        {
            var dlg = new SnippetDialog("Prompt snippet", "Save", old, item.Title);
            if (!await AppServices.Dialogs.ShowAsync(dlg)) return;
            if (string.IsNullOrWhiteSpace(dlg.Text)) { Discard(item); return; }
            if (Ledger.GetScrap(item.Id) is not { } s) return;
            if (!AppServices.Try(() => Ledger.SaveScrapText(s, dlg.Text), "Could not save the snippet")) return;
            // No name: the file keeps following the snippet's first words.
            var name = string.IsNullOrWhiteSpace(dlg.Name) ? Ledger.TextScrapName(dlg.Text) : dlg.Name.Trim();
            if (!name.Equals(System.IO.Path.GetFileNameWithoutExtension(s.FileName), StringComparison.Ordinal))
                AppServices.Try(() => Ledger.RenameScrap(s, name), "Could not rename the snippet (the file may be open)");
            return;
        }
        var text = await AppServices.Dialogs.PromptAsync("Snippet", item.FileName, old, null, "Save", multiline: true);
        if (text == null) return;
        if (string.IsNullOrWhiteSpace(text)) { Discard(item); return; }
        AppServices.Try(() => Ledger.SaveScrapText(item.Scrap, text), "Could not save the snippet");
    }

    /// <summary>Copies a snippet's words (and counts a use of a prompt snippet).</summary>
    [RelayCommand]
    public void Copy(ScrapItem? item)
    {
        if (item == null || !item.IsText) return;
        var text = ReadText(item).Trim();
        if (text.Length == 0) return;
        Shell.CopyText(text, item.HasVariables ? "Copied: fill in its {{variables}} where you paste it" : "Copied");
        CountUse(item);
    }

    /// <summary>Puts a snippet into the text box on the page at its cursor (copies it when there is no such box).</summary>
    [RelayCommand]
    public void Insert(ScrapItem? item)
    {
        if (item == null || !item.IsText) return;
        if (SnippetTarget.Insert(ReadText(item))) CountUse(item);
        else Copy(item);
    }

    void CountUse(ScrapItem item)
    {
        if (!item.IsPrompt) return;
        int n = 0;
        if (!AppServices.Try(() => n = Ledger.MarkScrapUsed(item.Id), "Could not count the use")) return;
        item.Uses = n;
        item.UsedAt = Clock.NowMs();
    }

    /// <summary>A prompt snippet becomes a prompt of the Prompt Library (with a model, seed, negative and its own gallery).</summary>
    void SaveToLibrary(ScrapItem item)
    {
        var text = ReadText(item).Trim();
        if (text.Length == 0) return;
        var title = item.HasTitle ? item.Title : TextUtil.Truncate(Ledger.TextScrapName(text), 60);
        Entry? e = null;
        if (AppServices.Try(() => e = Ledger.CreateEntry(null, EntryKinds.Prompt, title, body: text, applyDefaultTemplate: false), "Could not create the prompt") && e != null)
        {
            var id = e.Id;
            AppServices.Toasts.Show($"Saved “{title}” to the Prompt Library", ToastKind.Success, "Open", () => AppServices.Main.OpenEntry(id));
        }
    }

    [RelayCommand]
    public void Discard(ScrapItem? item)
    {
        if (item == null) return;
        if (!AppServices.Try(() => Ledger.DiscardScrap(item.Id), "Could not discard")) return;
        var label = item.HasTitle ? item.Title : item.IsPrompt ? TextUtil.Truncate(item.Preview, 40) : item.FileName;
        AppServices.Toasts.Deleted($"“{label}” moved to Discards", () => AppServices.Try(() => Ledger.RestoreScrap(item.Id), "Could not restore"));
    }

    async Task Caption(ScrapItem item)
    {
        var caption = await AppServices.Dialogs.PromptAsync("Caption", "A note about this scrap", item.Caption, "e.g. armor idea for Kael");
        if (caption == null) return;
        var s = Ledger.GetScrap(item.Id);
        if (s == null) return;
        s.Caption = caption;
        AppServices.Try(() => Ledger.SaveScrap(s), "Could not save the caption");
    }

    async Task SendToEntry(ScrapItem item, bool move)
    {
        var dlg = new PickEntryDialog($"{(move ? "Move" : "Copy")} “{TextUtil.Truncate(item.FileName, 36)}” to…", move ? "Move" : "Copy",
            AppServices.Main.ActiveProjectId, null, withLabel: false);
        if (!await AppServices.Dialogs.ShowAsync(dlg) || dlg.Selected == null) return;
        var target = dlg.Selected.Entry;
        await PullIntoAsync(item, AssetOwner.Of(target), null, move);
    }

    /// <summary>Adds a scrap to an entry or project (copy, or move out of the pile).</summary>
    public async Task<Asset?> PullIntoAsync(ScrapItem item, AssetOwner owner, string? folder, bool move)
    {
        var s = Ledger.GetScrap(item.Id);
        if (s == null) return null;
        var asset = await AppServices.RunAsync(() => Ledger.ScrapToAsset(s, owner, folder, move), "Could not add the scrap");
        if (asset == null) return null;
        var where = owner.Entry?.Title ?? owner.Project?.Name ?? "";
        if (move) AppServices.Toasts.Success($"Moved {asset.FileName} to “{where}”");
        else OfferRemoval(item, $"Added {asset.FileName} to “{where}”");
        return asset;
    }

    /// <summary>After a scrap was used somewhere: a toast that can take it out of the pile.</summary>
    public void OfferRemoval(ScrapItem item, string message) =>
        AppServices.Toasts.Show(message, ToastKind.Success, "Remove from Scrambles", () =>
            AppServices.Try(() => Ledger.RemoveUsedScrap(item.Id), "Could not remove it"));

    [RelayCommand]
    void Reorder(ReorderArgs? args)
    {
        if (args == null || !string.IsNullOrWhiteSpace(Filter)) return;
        if (args.Item is ScrapSectionRow { IsLoose: false } section)
        {
            MoveSectionOnto(section, args.Target);
            return;
        }
        if (args.Item is not ScrapItem moved) return;
        if (args.Target is ScrapSectionRow row)
        {
            DropOnSection(row.Pile, row.Name, moved);
            return;
        }
        if (args.Target is ScrapItem target) MoveNextTo(moved, target, args.After);
    }

    /// <summary>
    /// Puts an item before or after another of its pile in the pile's order; dropped among the items of another
    /// section, it moves into that section too.
    /// </summary>
    public void MoveNextTo(ScrapItem moved, ScrapItem target, bool after)
    {
        if (moved.Pile != target.Pile || ReferenceEquals(moved, target)) return;
        if (!target.Section.Equals(moved.Section, StringComparison.OrdinalIgnoreCase)
            && !AppServices.Try(() => Ledger.MoveScrapToSection(moved.Id, target.Section), "Could not move it (the file may be open)")) return;
        var list = _all.Where(i => i.Pile == moved.Pile).ToList();
        list.Remove(moved);
        int idx = list.IndexOf(target) + (after ? 1 : 0);
        list.Insert(Math.Clamp(idx, 0, list.Count), moved);
        AppServices.Try(() => Ledger.ReorderScraps(list.Select(s => s.Id).ToList()), "Could not reorder");
    }

    public IMenuProvider MoreMenuSource => new LazyMenu(() => PileMenu(Pile, ""));

    /// <summary>A pile's menu: write, add, paste, sections, its folder.</summary>
    public IEnumerable<MenuEntry> PileMenu(string pile, string section)
    {
        bool prompts = pile == ScrapPiles.Prompts;
        yield return MenuEntry.Async(prompts ? "Write a prompt snippet…" : "Write a snippet…", "\uE70B", () => WriteIn(pile, section));
        yield return MenuEntry.Async(prompts ? "Add text files…" : "Add files…", "\uE8E5", () => AddFilesTo(pile, section));
        yield return MenuEntry.Async("Paste", "\uE77F", () => PasteInto(pile, section));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("New section…", "", () => NewSectionIn(pile));
        yield return MenuEntry.Item(prompts ? "Open the Prompt Snippets folder" : "Open the Scrambles folder", "\uE838", () => OpenPileFolder(pile));
        yield return MenuEntry.Item("Rescan the folders", "\uE72C", Rescan);
        if (AppServices.Main.CurrentPage is not ScramblesPageViewModel)
        {
            yield return MenuEntry.Separator;
            yield return MenuEntry.Item("Open as a page (browse the library)", "", Expand);
        }
    }

    public IEnumerable<MenuEntry> MenuFor(ScrapItem item)
    {
        if (item.IsPrompt)
        {
            yield return MenuEntry.Item("Copy", "\uE8C8", () => Copy(item));
            if (CanInsert) yield return MenuEntry.Item("Put into the text box", "", () => Insert(item));
            yield return MenuEntry.Async("Edit…", "\uE70F", () => EditText(item));
            yield return MenuEntry.Async("Rename…", "", () => Rename(item));
            yield return MenuEntry.Sub("Move to section", "", SectionMenu(item));
            yield return MenuEntry.Item("Move to Scraps", "", () => MoveToPile(item, ScrapPiles.Scraps));
            yield return MenuEntry.Item("Save to the Prompt Library", "\uE945", () => SaveToLibrary(item));
            yield return MenuEntry.Item("Show in Explorer", "\uE838", () => Shell.Reveal(item.Path));
            yield return MenuEntry.Separator;
            yield return MenuEntry.Item("Discard", "\uE74D", () => Discard(item), "Del", danger: true);
            yield break;
        }
        yield return MenuEntry.Async(item.IsText ? "Edit" : "Open", item.IsText ? "\uE70F" : "\uE8A7", () => OpenItem(item, Items));
        if (!item.IsText) yield return MenuEntry.Item("Open with default app", "\uE7AC", () => Shell.Open(item.Path));
        yield return MenuEntry.Item("Show in Explorer", "\uE838", () => Shell.Reveal(item.Path));
        yield return MenuEntry.Async("Caption…", "\uE8D2", () => Caption(item));
        yield return MenuEntry.Async("Rename…", "", () => Rename(item));
        yield return MenuEntry.Sub("Move to section", "", SectionMenu(item));
        if (item.IsText) yield return MenuEntry.Item("Move to Prompts", "\uE945", () => MoveToPile(item, ScrapPiles.Prompts));
        yield return MenuEntry.Separator;
        if (!item.IsText)
        {
            yield return MenuEntry.Async("Copy to an entry…", "\uE8C8", () => SendToEntry(item, move: false));
            yield return MenuEntry.Async("Move to an entry…", "\uE8DE", () => SendToEntry(item, move: true));
        }
        if (item.IsText)
        {
            yield return MenuEntry.Item("Copy text", "\uE8C8", () => Shell.CopyText(ReadText(item), "Copied"));
            yield return MenuEntry.Item("Turn into an Inbox note", "\uE7C3", () =>
            {
                if (AppServices.Main.CaptureNote(ReadText(item)) != null) AppServices.Try(() => Ledger.RemoveUsedScrap(item.Id), "Could not remove it");
            });
        }
        else if (item.IsImage) yield return MenuEntry.Item("Copy image", "\uE8C8", () => Shell.CopyImage(item.Path));
        if (item.IsImage) yield return MenuEntry.Item("Pull out as a reference window", "\uE8A7", () => item.PullOut(null));
        else yield return MenuEntry.Item("Copy file", "\uE8C8", () => Shell.CopyFiles([item.Path]));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard", "\uE74D", () => Discard(item), "Del", danger: true);
    }
}
