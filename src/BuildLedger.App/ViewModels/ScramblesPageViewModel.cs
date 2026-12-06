using System.Collections.ObjectModel;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

/// <summary>A chip of the Scrambles page: everything in the pile, what is in no section, or one section.</summary>
public sealed class ScrapChip : IMenuProvider
{
    public ScrapChip(ScramblesPageViewModel owner, string? section, string label, int count)
    {
        Owner = owner;
        Section = section;
        Label = label;
        Count = count;
        if (section != null) Row = new ScrapSectionRow(owner.Scrambles, owner.Pile, section, count, false);
        AcceptCommand = new RelayCommand<object?>(
            item => { if (Row != null) owner.Scrambles.DropOnSection(Row.Pile, Row.Name, item); },
            item => Row != null && owner.Scrambles.CanDropOnSection(Row.Pile, Row.Name, item));
    }

    public ScramblesPageViewModel Owner { get; }
    /// <summary>null = everything in the pile, "" = in no section.</summary>
    public string? Section { get; }
    /// <summary>For the chip strip's selected value.</summary>
    public string Id => Section == null ? "*" : "section:" + Section;
    public string Label { get; }
    public int Count { get; }
    /// <summary>The section behind the chip (null for "All").</summary>
    public ScrapSectionRow? Row { get; }
    public bool IsAll => Section == null;
    public bool IsLoose => Section is "";
    public IRelayCommand<object?> AcceptCommand { get; }

    public IEnumerable<MenuEntry> BuildMenu() =>
        Row is { IsLoose: false } row ? Owner.Scrambles.SectionActions(row) : Owner.Scrambles.PileMenu(Owner.Pile, Section ?? "");
}

/// <summary>Items of the Scrambles page under the header of their section (no header when one section is shown).</summary>
public sealed class ScrapGroup(ScrapSectionRow? header, IReadOnlyList<ScrapItem> items)
{
    public ScrapSectionRow? Header { get; } = header;
    public bool HasHeader => Header != null;
    public IReadOnlyList<ScrapItem> Items { get; } = items;
    public bool IsEmpty => Items.Count == 0;
}

/// <summary>
/// The Scrambles as a page: both piles at full size, to browse, search, sort and sort out into sections. It shows the
/// same items as the drawer and acts on them through <see cref="ScramblesViewModel"/>.
/// </summary>
public sealed partial class ScramblesPageViewModel : PageViewModel
{
    bool _building;
    string? _section;

    public ScramblesPageViewModel(string? pile)
    {
        Title = "Scrambles";
        Crumbs.Add(new Crumb("Scrambles", null, ""));
        this.pile = ScrapPiles.Normalize(pile);
        sort = SortFor(this.pile);
    }

    public ScramblesViewModel Scrambles => Main.Scrambles;

    public override NavRoute Route => new(PageIds.Scrambles, IsPrompts ? "prompts" : "scraps");

    /// <summary>Changes in the piles reach the page through the Scrambles' own reload, not the page's.</summary>
    protected override bool Affects(BuildLedger.Core.LedgerChange change) => false;

    protected override void OnActivated()
    {
        Scrambles.Reloaded += OnScramblesReloaded;
        Rebuild();
    }

    protected override void OnDeactivated() => Scrambles.Reloaded -= OnScramblesReloaded;

    void OnScramblesReloaded(object? sender, EventArgs e) => Rebuild();

    // ---- what is shown ---------------------------------------------------------------------

    [ObservableProperty] string pile;
    public bool IsPrompts => Pile == ScrapPiles.Prompts;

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
        _section = null;
        _building = true;
        Sort = SortFor(value);
        _building = false;
        OnPropertyChanged(nameof(IsPrompts));
        OnPropertyChanged(nameof(ShowsScraps));
        OnPropertyChanged(nameof(ShowsPrompts));
        OnPropertyChanged(nameof(SortOptions));
        OnPropertyChanged(nameof(JotHint));
        OnPropertyChanged(nameof(Subtitle));
        Rebuild();
        Main.RouteChanged();
    }

    public ObservableCollection<ScrapChip> Chips { get; } = [];
    [ObservableProperty] ScrapChip? selectedChip;

    partial void OnSelectedChipChanged(ScrapChip? value)
    {
        if (_building || value == null) return;
        _section = value.Section;
        Rebuild();
    }

    public ObservableCollection<ScrapGroup> Groups { get; } = [];
    [ObservableProperty] string filter = "";
    partial void OnFilterChanged(string value) => Rebuild();

    static readonly IReadOnlyList<OptionItem> ScrapSorts =
        [new("order", "Your order"), new("newest", "Newest"), new("oldest", "Oldest"), new("name", "Name")];
    static readonly IReadOnlyList<OptionItem> PromptSorts =
        [new("order", "Your order"), new("used", "Most used"), new("lastused", "Recently used"), new("newest", "Newest"), new("name", "Name")];

    public IReadOnlyList<OptionItem> SortOptions => IsPrompts ? PromptSorts : ScrapSorts;
    [ObservableProperty] OptionItem sort;

    static OptionItem SortFor(string pile)
    {
        var options = pile == ScrapPiles.Prompts ? PromptSorts : ScrapSorts;
        var id = pile == ScrapPiles.Prompts ? Settings.PromptsLibrarySort : Settings.ScrapsLibrarySort;
        return options.FirstOrDefault(o => o.Id == id) ?? options[0];
    }

    partial void OnSortChanged(OptionItem value)
    {
        if (_building || value == null) return;
        if (IsPrompts) Settings.PromptsLibrarySort = value.Id;
        else Settings.ScrapsLibrarySort = value.Id;
        AppServices.SaveSettingsSoon();
        Rebuild();
    }

    [ObservableProperty] string newText = "";
    [ObservableProperty] int shownCount;
    /// <summary>The pile has nothing in it, not even a section.</summary>
    [ObservableProperty] bool isEmpty;
    /// <summary>A search that finds nothing.</summary>
    [ObservableProperty] bool noMatches;
    /// <summary>A section with nothing in it yet.</summary>
    [ObservableProperty] bool isSectionEmpty;
    [ObservableProperty] bool isDropOver;
    [ObservableProperty] string dropLabel = "";

    /// <summary>Dragging items reorders them while the page shows your own order and nothing is filtered.</summary>
    public bool CanReorder => Sort?.Id == "order" && string.IsNullOrWhiteSpace(Filter);
    public string JotHint => IsPrompts ? "Write a prompt snippet and press Enter…" : "Jot an idea and press Enter…";
    public string Subtitle => IsPrompts
        ? "Bits of prompts you reuse: click one to copy it, drag it into a prompt, or put it into the text box you were writing in."
        : "Pictures, files and ideas not sorted yet: drag them out onto entries, galleries, boards, storyboards and story lanes.";
    /// <summary>The section new things go into ("" = none).</summary>
    public string CurrentSection => _section ?? "";

    void Rebuild()
    {
        var items = Scrambles.All.Where(i => i.Pile == Pile).ToList();
        var sections = Scrambles.SectionsOf(Pile);
        var known = new HashSet<string>(sections, StringComparer.OrdinalIgnoreCase);
        bool filtering = !string.IsNullOrWhiteSpace(Filter);

        _building = true;
        Chips.Clear();
        Chips.Add(new ScrapChip(this, null, "All", items.Count));
        if (sections.Count > 0)
        {
            Chips.Add(new ScrapChip(this, "", "Unsorted", items.Count(i => !known.Contains(i.Section))));
            foreach (var s in sections) Chips.Add(new ScrapChip(this, s, s, items.Count(i => ScramblesViewModel.InSection(i, s, known))));
        }
        // The chip stays picked across reloads; a section that was renamed or deleted falls back to "All".
        var chip = Chips.FirstOrDefault(c => c.Section != null && _section != null && c.Section.Equals(_section, StringComparison.OrdinalIgnoreCase)) ?? Chips[0];
        SelectedChip = chip;
        _section = chip.Section;
        _building = false;

        IEnumerable<ScrapItem> q = items;
        if (_section != null) q = q.Where(i => ScramblesViewModel.InSection(i, _section, known));
        if (filtering)
        {
            var f = Filter.Trim();
            q = q.Where(i => ScramblesViewModel.Matches(i, f));
        }
        q = Sort.Id switch
        {
            "newest" => q.OrderByDescending(i => i.CreatedAt),
            "oldest" => q.OrderBy(i => i.CreatedAt),
            "name" => q.OrderBy(i => i.HasTitle ? i.Title : i.IsText ? i.Preview : i.FileName, StringComparer.CurrentCultureIgnoreCase),
            "used" => q.OrderByDescending(i => i.Uses).ThenByDescending(i => i.UsedAt),
            "lastused" => q.OrderByDescending(i => i.UsedAt).ThenByDescending(i => i.Uses),
            _ => q, // the pile's own order
        };
        var shown = q.ToList();

        Groups.Clear();
        if (_section == null && sections.Count > 0)
        {
            foreach (var name in sections.Prepend(""))
            {
                var members = shown.Where(i => ScramblesViewModel.InSection(i, name, known)).ToList();
                if (members.Count == 0 && (name.Length == 0 || filtering)) continue;
                Groups.Add(new ScrapGroup(new ScrapSectionRow(Scrambles, Pile, name, members.Count, false), members));
            }
        }
        else if (shown.Count > 0) Groups.Add(new ScrapGroup(null, shown));

        ShownCount = shown.Count;
        IsEmpty = items.Count == 0 && sections.Count == 0;
        NoMatches = filtering && shown.Count == 0 && items.Count > 0;
        IsSectionEmpty = !filtering && !IsEmpty && shown.Count == 0 && _section != null;
        OnPropertyChanged(nameof(CanReorder));
        OnPropertyChanged(nameof(CurrentSection));
    }

    /// <summary>What the lightbox pages through when a picture is opened: the pictures as the page shows them.</summary>
    List<ScrapItem> ShownItems => Groups.SelectMany(g => g.Items).ToList();

    // ---- actions ---------------------------------------------------------------------------

    [RelayCommand] Task Open(ScrapItem? item) => Scrambles.OpenItem(item, ShownItems);
    [RelayCommand] Task Edit(ScrapItem? item) => Scrambles.Edit(item);
    [RelayCommand] void Discard(ScrapItem? item) => Scrambles.Discard(item);

    /// <summary>Shows only one section (a click on its header).</summary>
    [RelayCommand]
    void ShowSection(ScrapSectionRow? row)
    {
        if (row == null) return;
        var chip = Chips.FirstOrDefault(c => c.Section != null && c.Section.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
        if (chip != null) SelectedChip = chip;
    }

    [RelayCommand]
    async Task NewSection()
    {
        var made = await Scrambles.NewSectionIn(Pile);
        if (made != null) _section = made; // shown once the pile reloads
    }

    [RelayCommand]
    void AddNewText()
    {
        if (string.IsNullOrWhiteSpace(NewText)) return;
        Scrambles.AddSnippet(NewText, section: CurrentSection, pile: Pile);
        NewText = "";
    }

    [RelayCommand] Task Write() => Scrambles.WriteIn(Pile, CurrentSection);
    [RelayCommand] Task AddFiles() => Scrambles.AddFilesTo(Pile, CurrentSection);
    [RelayCommand] Task Paste() => Scrambles.PasteInto(Pile, CurrentSection);
    [RelayCommand] void OpenFolder() => ScramblesViewModel.OpenPileFolder(Pile);

    /// <summary>Back to where you were, with the Scrambles in the drawer.</summary>
    [RelayCommand]
    void Collapse()
    {
        Scrambles.Pile = Pile;
        Main.IsScramblesOpen = true;
        Main.GoBackOrHome();
    }

    public IMenuProvider MoreMenuSource => new LazyMenu(() => Scrambles.PileMenu(Pile, CurrentSection));

    bool CanReorderItems(ReorderArgs? args) =>
        args is { Item: ScrapItem moved, Target: ScrapItem target } && moved.Pile == Pile && target.Pile == Pile && CanReorder;

    [RelayCommand(CanExecute = nameof(CanReorderItems))]
    void Reorder(ReorderArgs? args)
    {
        if (args is { Item: ScrapItem moved, Target: ScrapItem target } && CanReorder) Scrambles.MoveNextTo(moved, target, args.After);
    }
}
