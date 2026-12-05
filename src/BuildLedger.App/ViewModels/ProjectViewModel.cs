using System.Collections.ObjectModel;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

public sealed class SectionSummary : IMenuProvider
{
    public required KindInfo Kind { get; init; }
    public string ProjectId { get; init; } = "";
    public IEnumerable<MenuEntry> BuildMenu() => SectionActions.Menu(Kind, ProjectId);
    public int Count { get; init; }
    public IReadOnlyList<string> Thumbs { get; init; } = [];
    public string Latest { get; init; } = "";
    public bool IsEmpty => Count == 0;
}

public sealed class StatusSlice
{
    public required StatusInfo Status { get; init; }
    public int Count { get; init; }
}

public sealed partial class ProjectViewModel : PageViewModel, IMenuProvider
{
    public const string Overview = "overview";
    public const string FilesTab = "files";
    public const string BoardTab = "board";
    public const string StoryTab = "story";

    /// <summary>A story card to select once the Story tab of a freshly opened project page loads.</summary>
    public static string? PendingStoryCard { get; set; }

    public ProjectViewModel(Project p, string? tab)
    {
        Project = p;
        sort = SortOptions[0];
        foreach (var t in BuildTabs()) Tabs.Add(t);
        this.tab = Tabs.Any(t => t.Id == tab) ? tab! : Overview;
        LoadHeader();
        LoadTab();
    }

    public Project Project { get; private set; }
    public override NavRoute Route => new(PageIds.Project, Project.Id, Tab == Overview ? null : Tab);

    // ---- header -------------------------------------------------------------
    [ObservableProperty] string name = "";
    [ObservableProperty] string description = "";
    [ObservableProperty] string color = "";
    [ObservableProperty] string icon = "";
    [ObservableProperty] string? coverPath;
    bool _loading;

    // ---- tabs ---------------------------------------------------------------
    public ObservableCollection<OptionItem> Tabs { get; } = [];
    [ObservableProperty] string tab;
    public KindInfo? CurrentKind => EntryKinds.IsValid(Tab) ? EntryKinds.Get(Tab) : null;
    /// <summary>One of the project's own sections (it can be edited and deleted).</summary>
    public bool IsCustomSection => CurrentKind?.IsCustom == true;
    public bool IsOverview => Tab == Overview;
    public bool IsSection => CurrentKind != null;
    public bool IsFiles => Tab == FilesTab;
    public bool IsBoard => Tab == BoardTab;
    public bool IsStory => Tab == StoryTab;
    /// <summary>The board and the story need the room: smaller header, no pitch line.</summary>
    public bool IsCompactHeader => IsBoard || IsStory;

    // ---- overview -----------------------------------------------------------
    /// <summary>The section cards of the overview, and the card that adds one.</summary>
    public ObservableCollection<object> Sections { get; } = [];
    public ObservableCollection<StatusSlice> StatusSlices { get; } = [];
    public ObservableCollection<EntryCard> Recent { get; } = [];
    public ObservableCollection<EntryCard> Pinned { get; } = [];
    [ObservableProperty] int totalEntries;
    [ObservableProperty] int doneEntries;
    [ObservableProperty] double doneFraction;

    // ---- section ------------------------------------------------------------
    public ObservableCollection<EntryCard> Items { get; } = [];
    [ObservableProperty] string filter = "";
    [ObservableProperty] OptionItem? statusFilter;
    [ObservableProperty] OptionItem? tagFilter;
    [ObservableProperty] OptionItem sort;
    [ObservableProperty] string viewMode = "grid";
    [ObservableProperty] bool sectionEmpty;
    public ObservableCollection<OptionItem> StatusOptions { get; } = [];
    public ObservableCollection<OptionItem> TagOptions { get; } = [];
    public IReadOnlyList<OptionItem> SortOptions { get; } =
    [
        new("manual", "Manual order", ""), new("updated", "Recently edited", ""), new("created", "Newest first", ""),
        new("name", "Name", ""), new("status", "Status", ""), new("rating", "Rating", ""),
    ];
    public bool CanReorder => Sort.Id == "manual" && string.IsNullOrWhiteSpace(Filter) && StatusFilter?.Id is null or "" && TagFilter?.Id is null or "";

    // ---- files / board -------------------------------------------------------
    [ObservableProperty] GalleryViewModel? files;
    [ObservableProperty] BoardViewModel? board;
    [ObservableProperty] StoryViewModel? story;

    partial void OnSortChanged(OptionItem value) { if (!_loading) { LoadSection(); OnPropertyChanged(nameof(CanReorder)); } }
    partial void OnFilterChanged(string value) { LoadSection(); OnPropertyChanged(nameof(CanReorder)); }
    partial void OnStatusFilterChanged(OptionItem? value) { if (!_loading) { LoadSection(); OnPropertyChanged(nameof(CanReorder)); } }
    partial void OnTagFilterChanged(OptionItem? value) { if (!_loading) { LoadSection(); OnPropertyChanged(nameof(CanReorder)); } }

    partial void OnTabChanged(string value)
    {
        Story?.Flush();
        Board?.SavePositions();
        OnPropertyChanged(nameof(CurrentKind));
        OnPropertyChanged(nameof(IsCustomSection));
        OnPropertyChanged(nameof(IsOverview));
        OnPropertyChanged(nameof(IsSection));
        OnPropertyChanged(nameof(IsFiles));
        OnPropertyChanged(nameof(IsBoard));
        OnPropertyChanged(nameof(IsStory));
        OnPropertyChanged(nameof(IsCompactHeader));
        OnPropertyChanged(nameof(DropHint));
        _loading = true;
        Filter = "";
        StatusFilter = null;
        TagFilter = null;
        _loading = false;
        LoadTab();
        UpdateCrumbs();
        Main.RouteChanged();
    }

    IEnumerable<OptionItem> BuildTabs()
    {
        yield return new OptionItem(Overview, "Overview", "");
        foreach (var k in EntryKinds.ForProject(Project.Id)) yield return new OptionItem(k.Id, k.Plural, k.Glyph, k.Color);
        yield return new OptionItem(StoryTab, "Story", "\uE736");
        yield return new OptionItem(BoardTab, "Board", "");
        yield return new OptionItem(FilesTab, "Files", "");
    }

    void LoadHeader()
    {
        _loading = true;
        Name = Project.Name;
        Description = Project.Description;
        Color = string.IsNullOrEmpty(Project.Color) ? Palette.ForName(Project.Name) : Project.Color;
        Icon = string.IsNullOrEmpty(Project.Icon) ? "" : Project.Icon;
        CoverPath = Ledger.GetProjectCoverPath(Project);
        _loading = false;
        Title = Project.Name;
        var counts = Ledger.GetKindCounts(Project.Id);
        foreach (var t in Tabs)
        {
            if (EntryKinds.IsValid(t.Id)) t.Count = counts.GetValueOrDefault(t.Id);
            else if (t.Id == FilesTab) t.Count = Ledger.GetAssets(AssetOwner.Of(Project)).Count;
            else if (t.Id == StoryTab) t.Count = Ledger.CountCards(Project.Id);
        }
        UpdateCrumbs();
    }

    void UpdateCrumbs()
    {
        Crumbs.Clear();
        Crumbs.Add(new Crumb(Project.Name, new NavRoute(PageIds.Project, Project.Id), Icon, Color));
        if (Tab != Overview)
        {
            var t = Tabs.FirstOrDefault(x => x.Id == Tab);
            if (t != null) Crumbs.Add(new Crumb(t.Label, Route, t.Glyph, t.Color));
        }
    }

    void LoadTab()
    {
        if (IsOverview) LoadOverview();
        else if (IsSection) LoadSection();
        else if (IsFiles)
        {
            Files ??= new GalleryViewModel(AssetOwner.Of(Project));
            Files.Reload();
        }
        else if (IsBoard)
        {
            Board ??= new BoardViewModel(Project);
            Board.Reload();
        }
        else if (IsStory)
        {
            Story ??= new StoryViewModel(Project);
            Story.Reload();
            if (PendingStoryCard is { } cardId)
            {
                PendingStoryCard = null;
                Story.ShowCard(cardId);
            }
        }
    }

    public override void Reload()
    {
        var fresh = Ledger.GetProject(Project.Id);
        if (fresh == null || fresh.IsDiscarded)
        {
            Main.GoHome();
            return;
        }
        Project = fresh;
        SyncTabs();
        LoadHeader();
        LoadTab();
    }

    /// <summary>Follows the project's own sections (added, renamed, moved, deleted) in the tab strip.</summary>
    void SyncTabs()
    {
        var want = BuildTabs().ToList();
        if (want.Select(t => (t.Id, t.Label, t.Glyph, t.Color)).SequenceEqual(Tabs.Select(t => (t.Id, t.Label, t.Glyph, t.Color)))) return;
        var keep = Tab;
        Tabs.Clear();
        foreach (var t in want) Tabs.Add(t);
        if (Tabs.All(t => t.Id != keep)) Tab = Overview;
        else if (Tab != keep) Tab = keep;
        else
        {
            OnPropertyChanged(nameof(Tab));
            OnPropertyChanged(nameof(CurrentKind));
            OnPropertyChanged(nameof(IsCustomSection));
            OnPropertyChanged(nameof(DropHint));
            UpdateCrumbs();
        }
    }

    protected override bool Affects(LedgerChange c)
    {
        if (c.Kind is ChangeKind.Templates or ChangeKind.Scraps or ChangeKind.Panels) return false;
        if (IsStory)
        {
            // The story tab refreshes itself (and skips its own autosaves); the page only follows the project.
            Story?.OnLedgerChange(c);
            return c.Kind is ChangeKind.Projects or ChangeKind.Sections or ChangeKind.All;
        }
        // A board saves its own moves and notes.
        return c.Kind != ChangeKind.Board || !IsBoard;
    }

    // ---- overview -----------------------------------------------------------

    void LoadOverview()
    {
        var entries = Ledger.GetProjectEntries(Project.Id);
        var covers = Ledger.GetCoverPaths(entries);
        Sections.Clear();
        foreach (var k in EntryKinds.ForProject(Project.Id))
        {
            var list = entries.Where(e => e.Kind == k.Id).ToList();
            Sections.Add(new SectionSummary
            {
                Kind = k,
                ProjectId = Project.Id,
                Count = list.Count,
                Thumbs = list.Select(e => covers.GetValueOrDefault(e.Id)).OfType<string>().Take(4).ToList(),
                Latest = string.Join(", ", list.OrderByDescending(e => e.UpdatedAt).Take(3).Select(e => e.Title)),
            });
        }
        Sections.Add(new AddSectionCard(Project.Id));
        var statusCounts = Ledger.GetStatusCounts(Project.Id);
        StatusSlices.Clear();
        foreach (var s in Statuses.All)
            if (statusCounts.GetValueOrDefault(s.Id) > 0) StatusSlices.Add(new StatusSlice { Status = s, Count = statusCounts[s.Id] });
        TotalEntries = entries.Count;
        DoneEntries = statusCounts.GetValueOrDefault(Statuses.Done);
        DoneFraction = TotalEntries == 0 ? 0 : (double)DoneEntries / TotalEntries;

        Recent.Clear();
        foreach (var c in EntryCard.Build(entries.OrderByDescending(e => e.UpdatedAt).Take(8))) Recent.Add(c);
        Pinned.Clear();
        foreach (var c in EntryCard.Build(entries.Where(e => e.IsPinned))) Pinned.Add(c);
    }

    // ---- section --------------------------------------------------------------

    void LoadSection()
    {
        if (CurrentKind == null) return;
        var entries = Ledger.GetProjectEntries(Project.Id, CurrentKind.Id);
        var cards = EntryCard.Build(entries, withStamps: true);

        // filter options reflect what is in this section
        _loading = true;
        var statusId = StatusFilter?.Id;
        var tagId = TagFilter?.Id;
        StatusOptions.Clear();
        StatusOptions.Add(new OptionItem("", "Any status"));
        foreach (var s in Statuses.All)
        {
            int n = entries.Count(e => e.Status == s.Id);
            if (n > 0) StatusOptions.Add(new OptionItem(s.Id, s.Name, null, s.Color, n));
        }
        TagOptions.Clear();
        TagOptions.Add(new OptionItem("", "Any tag"));
        foreach (var t in cards.SelectMany(c => c.Tags).GroupBy(t => t.Id).OrderByDescending(g => g.Count()).ThenBy(g => g.First().Name))
            TagOptions.Add(new OptionItem(t.Key, "#" + t.First().Name, null, t.First().Color, t.Count()));
        StatusFilter = StatusOptions.FirstOrDefault(o => o.Id == statusId) ?? StatusOptions[0];
        TagFilter = TagOptions.FirstOrDefault(o => o.Id == tagId) ?? TagOptions[0];
        _loading = false;

        IEnumerable<EntryCard> q = cards;
        if (!string.IsNullOrWhiteSpace(Filter))
        {
            var f = Filter.Trim();
            q = q.Where(c => c.Title.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                             || c.Entry.Summary.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                             || c.Tags.Any(t => t.Name.Contains(f.TrimStart('#'), StringComparison.CurrentCultureIgnoreCase)));
        }
        if (!string.IsNullOrEmpty(StatusFilter?.Id)) q = q.Where(c => c.Status == StatusFilter.Id);
        if (!string.IsNullOrEmpty(TagFilter?.Id)) q = q.Where(c => c.Tags.Any(t => t.Id == TagFilter.Id));
        q = Sort.Id switch
        {
            "updated" => q.OrderByDescending(c => c.UpdatedAt),
            "created" => q.OrderByDescending(c => c.CreatedAt),
            "name" => q.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase),
            "status" => q.OrderBy(c => Statuses.All.ToList().FindIndex(s => s.Id == c.Status)).ThenBy(c => c.Title),
            "rating" => q.OrderByDescending(c => c.Rating).ThenBy(c => c.Title),
            _ => q,
        };
        Items.Clear();
        foreach (var c in q) Items.Add(c);
        SectionEmpty = entries.Count == 0;
        OnPropertyChanged(nameof(CanReorder));
    }

    [RelayCommand]
    void ReorderItems(ReorderArgs? args)
    {
        if (args?.Item is not EntryCard moved || args.Target is not EntryCard target || !CanReorder) return;
        int from = Items.IndexOf(moved);
        int to = Items.IndexOf(target);
        if (from < 0 || to < 0) return;
        Items.RemoveAt(from);
        to = Items.IndexOf(target) + (args.After ? 1 : 0);
        Items.Insert(Math.Clamp(to, 0, Items.Count), moved);
        AppServices.Try(() => Ledger.ReorderEntries(Items.Select(c => c.Id).ToList()), "Could not reorder");
    }

    [RelayCommand] void SetTab(string id) => Tab = id;
    [RelayCommand] void OpenSection(SectionSummary s) => Tab = s.Kind.Id;
    [RelayCommand] void SetViewMode(string mode) => ViewMode = mode;

    [RelayCommand]
    async Task NewInSection() => await Main.NewEntryAsync(CurrentKind?.Id ?? EntryKinds.Character, Project.Id);

    [RelayCommand]
    async Task NewOfKind(string kind) => await Main.NewEntryAsync(kind, Project.Id);

    /// <summary>Adds a section of the project's own (Scenes, Quests…).</summary>
    [RelayCommand]
    Task AddSection() => SectionActions.AddAsync(Project.Id);

    [RelayCommand]
    async Task EditSection()
    {
        if (CurrentKind is { IsCustom: true } kind) await SectionActions.EditAsync(kind.Id);
    }

    /// <summary>Quick add: type a title and press Enter.</summary>
    [ObservableProperty] string quickTitle = "";

    [RelayCommand]
    void QuickAdd()
    {
        if (CurrentKind == null || string.IsNullOrWhiteSpace(QuickTitle)) return;
        var title = QuickTitle.Trim();
        if (AppServices.Try(() => Ledger.CreateEntry(Project.Id, CurrentKind.Id, title), "Could not create"))
        {
            QuickTitle = "";
            Toasts.Success($"Added “{title}”");
        }
    }

    // ---- header edits --------------------------------------------------------

    partial void OnNameChanged(string value)
    {
        if (_loading || string.IsNullOrWhiteSpace(value) || value.Trim() == Project.Name) return;
        var fresh = Ledger.GetProject(Project.Id);
        if (fresh == null) return;
        fresh.Name = value.Trim();
        if (AppServices.Try(() => Ledger.SaveProject(fresh), "Could not rename the project")) Project = fresh;
    }

    partial void OnDescriptionChanged(string value)
    {
        if (_loading || value == Project.Description) return;
        var fresh = Ledger.GetProject(Project.Id);
        if (fresh == null) return;
        fresh.Description = value;
        if (AppServices.Try(() => Ledger.SaveProject(fresh), "Could not save the description")) Project = fresh;
    }

    [RelayCommand]
    void SetColor(string c)
    {
        var fresh = Ledger.GetProject(Project.Id);
        if (fresh == null) return;
        fresh.Color = c;
        AppServices.Try(() => Ledger.SaveProject(fresh), "Could not change the color");
    }

    [RelayCommand]
    void SetIcon(string g)
    {
        var fresh = Ledger.GetProject(Project.Id);
        if (fresh == null) return;
        fresh.Icon = g;
        AppServices.Try(() => Ledger.SaveProject(fresh), "Could not change the icon");
    }

    [RelayCommand] void OpenFolder() => Shell.Reveal(Ledger.ProjectDir(Project));
    [RelayCommand] void OpenIndex() => Shell.Open(System.IO.Path.Combine(Ledger.ProjectDir(Project), Vault.SafeName(Project.Name) + ".md"));

    public IEnumerable<MenuEntry> BuildMenu()
    {
        if (CurrentKind is { } section)
        {
            yield return MenuEntry.Sub(section.Plural, section.Glyph, SectionActions.Menu(section, Project.Id));
            yield return MenuEntry.Separator;
        }
        else yield return MenuEntry.Async("Add a section\u2026", "\uE710", () => SectionActions.AddAsync(Project.Id));
        yield return MenuEntry.Sub("Color", "", Palette.Colors.Select(c => new MenuEntry
        {
            Header = c, Glyph = "", IsChecked = string.Equals(c, Color, StringComparison.OrdinalIgnoreCase),
            Command = new RelayCommand(() => SetColor(c)),
        }));
        yield return MenuEntry.Sub("Icon", "", Glyphs.ProjectIcons.Select(g => new MenuEntry
        {
            Header = "Icon", Glyph = g, IsChecked = g == Icon, Command = new RelayCommand(() => SetIcon(g)),
        }));
        if (CoverPath != null)
            yield return MenuEntry.Item("Remove cover", "", () => AppServices.Try(() => Ledger.SetProjectCover(Project.Id, null), "Could not remove the cover"));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Open folder", "", OpenFolder);
        yield return MenuEntry.Item("Open index (Markdown)", "", OpenIndex);
        yield return MenuEntry.Item("Rescan project files", "", () =>
        {
            var r = Ledger.RescanFolder(AssetOwner.Of(Project));
            Toasts.Info($"Rescan: {r.Added} new, {r.Missing} missing");
        });
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard project", "", () => Main.DiscardProject(Project), danger: true);
    }

    // ---- drop -----------------------------------------------------------------

    public override string? DropHint => CurrentKind != null
        ? $"Drop files to create a {CurrentKind.Singular.ToLowerInvariant()} for each"
        : IsBoard || (IsStory && Story?.IsFlow == true) ? "Drop files to pin them on the board" : "Drop files to add them to the project files";

    public override async Task AcceptFilesAsync(IReadOnlyList<string> paths)
    {
        if (CurrentKind != null) await Main.CreateEntriesFromFilesAsync(Project.Id, CurrentKind.Id, paths);
        else if (IsBoard && Board != null) await Board.ImportAndPlaceAsync(paths, null);
        else if (IsStory && Story?.Flow is { } flow && Story.IsFlow) await flow.ImportAndPlaceAsync(paths, null);
        else
        {
            await Main.ImportAsync(AssetOwner.Of(Project), paths);
            if (!IsFiles) Toasts.Info("Added to project Files");
        }
    }

    protected override void OnDeactivated()
    {
        Board?.SavePositions();
        Story?.Flush();
    }

    public override void Flush()
    {
        Board?.SavePositions();
        Story?.Flush();
    }

    /// <summary>Switches to the Story tab and selects a card.</summary>
    public void ShowStoryCard(string cardId)
    {
        if (Tab != StoryTab)
        {
            PendingStoryCard = cardId;
            Tab = StoryTab;
        }
        else Story?.ShowCard(cardId);
    }
}
