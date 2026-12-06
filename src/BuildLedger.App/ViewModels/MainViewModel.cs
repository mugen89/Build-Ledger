using System.Collections.ObjectModel;
using System.IO;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

public sealed partial class SidebarSection : ObservableObject, IMenuProvider
{
    public required string ProjectId { get; init; }
    public required KindInfo Kind { get; init; }
    [ObservableProperty] int count;
    [ObservableProperty] bool isActive;

    bool CanAccept(object? item) => item is EntryCard c && (c.Entry.ProjectId != ProjectId || c.Kind != Kind.Id);

    /// <summary>An entry card dropped on this section moves there.</summary>
    [RelayCommand(CanExecute = nameof(CanAccept))]
    void Accept(object? item)
    {
        if (item is not EntryCard c) return;
        var e = AppServices.Ledger.GetEntry(c.Id);
        if (e == null) return;
        if (AppServices.Try(() => AppServices.Ledger.MoveEntry(e, ProjectId, Kind.Id), "Could not move the entry"))
            AppServices.Toasts.Success($"Moved “{e.Title}” to {Kind.Plural}");
    }

    public IEnumerable<MenuEntry> BuildMenu() => SectionActions.Menu(Kind, ProjectId);
}

public sealed partial class SidebarProject : ObservableObject, IMenuProvider
{
    public SidebarProject(Project p) => Update(p);

    public string Id { get; private set; } = "";
    [ObservableProperty] string name = "";
    [ObservableProperty] string color = "";
    [ObservableProperty] string icon = "";
    [ObservableProperty] bool isActive;
    [ObservableProperty] bool isExpanded;
    [ObservableProperty] int entryCount;
    public ObservableCollection<SidebarSection> Sections { get; } = [];

    public void Update(Project p)
    {
        Id = p.Id;
        Name = p.Name;
        Color = string.IsNullOrEmpty(p.Color) ? Palette.ForName(p.Name) : p.Color;
        Icon = string.IsNullOrEmpty(p.Icon) ? "" : p.Icon;
    }

    [RelayCommand] void ToggleExpanded() => IsExpanded = !IsExpanded;

    /// <summary>Adds a section of its own to the project (Scenes, Quests…).</summary>
    [RelayCommand] Task AddSection() => SectionActions.AddAsync(Id);

    bool CanAccept(object? item) => item is EntryCard c && c.Entry.ProjectId != Id;

    /// <summary>An entry card dropped on the project moves into it (same section).</summary>
    [RelayCommand(CanExecute = nameof(CanAccept))]
    void Accept(object? item)
    {
        if (item is not EntryCard c) return;
        var e = AppServices.Ledger.GetEntry(c.Id);
        if (e == null) return;
        if (AppServices.Try(() => AppServices.Ledger.MoveEntry(e, Id, e.Kind), "Could not move the entry"))
            AppServices.Toasts.Success($"Moved “{e.Title}” to {Name}");
    }

    public IEnumerable<MenuEntry> BuildMenu() => AppServices.Main.ProjectMenu(Id);
}

public sealed partial class MainViewModel : ObservableObject
{
    static Ledger Ledger => AppServices.Ledger;
    static AppSettings Settings => AppServices.Settings;

    readonly List<NavRoute> _back = [];
    readonly List<NavRoute> _forward = [];

    public MainViewModel()
    {
        isSidebarCollapsed = Settings.SidebarCollapsed;
        isScramblesOpen = Settings.ScramblesOpen;
        uiScale = Math.Clamp(Settings.UiScale, 0.8, 1.5);
        RefreshSidebar();
        AppServices.LedgerChanged += (_, c) =>
        {
            if (c.Kind is ChangeKind.Projects or ChangeKind.Entries or ChangeKind.Entry or ChangeKind.Discards or ChangeKind.Sections or ChangeKind.All)
                RefreshSidebarSoon();
        };
    }

    public ToastService Toasts => AppServices.Toasts;
    public DialogService Dialogs => AppServices.Dialogs;

    [ObservableProperty] PageViewModel? currentPage;
    [ObservableProperty] bool isSidebarCollapsed;
    [ObservableProperty] bool isScramblesOpen;

    /// <summary>The scratch pile shown in the drawer on the right, reachable from every page.</summary>
    public ScramblesViewModel Scrambles { get; } = new();
    [ObservableProperty] double uiScale = 1;
    [ObservableProperty] int inboxCount;
    [ObservableProperty] int discardCount;
    [ObservableProperty] int promptCount;
    [ObservableProperty] string? busyText;
    [ObservableProperty] double busyProgress;
    [ObservableProperty] bool isDropActive;
    [ObservableProperty] LightboxViewModel? lightbox;
    [ObservableProperty] AnimaticViewModel? animatic;
    [ObservableProperty] ImageEditorViewModel? editor;
    [ObservableProperty] CommandPaletteViewModel? palette;

    public ObservableCollection<SidebarProject> Projects { get; } = [];

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;
    public string? CurrentPageId => CurrentPage?.Route.Page;
    public string? DropHint => CurrentPage?.DropHint;

    partial void OnIsSidebarCollapsedChanged(bool value)
    {
        Settings.SidebarCollapsed = value;
        AppServices.SaveSettings();
    }

    /// <summary>Quiet deleting: no "are you sure?" and no "Deleted…" notes (Ctrl+Z still undoes the last delete).</summary>
    public bool QuietDeletes
    {
        get => Settings.QuietDeletes;
        set
        {
            if (Settings.QuietDeletes == value) return;
            Settings.QuietDeletes = value;
            AppServices.SaveSettings();
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    void ToggleQuietDeletes()
    {
        QuietDeletes = !QuietDeletes;
        Toasts.Info(QuietDeletes
            ? "Quiet deleting is on: no questions or notes when you delete. Ctrl+Z still undoes the last one."
            : "Quiet deleting is off: deletes ask first and show a note with Undo again.");
    }

    partial void OnIsScramblesOpenChanged(bool value)
    {
        Settings.ScramblesOpen = value;
        AppServices.SaveSettings();
        OnPropertyChanged(nameof(IsScramblesActive));
    }

    partial void OnUiScaleChanged(double value)
    {
        Settings.UiScale = value;
    }

    // ------------------------------------------------------------------ navigation

    public void Start()
    {
        var route = NavRoute.Parse(Settings.LastPage);
        if (route == null || route.Page is PageIds.Settings) route = new NavRoute(PageIds.Home);
        Navigate(route, record: false);
        Scrambles.Reload();
    }

    PageViewModel? CreatePage(NavRoute r) => r.Page switch
    {
        PageIds.Home => new HomeViewModel(),
        PageIds.Inbox => new InboxViewModel(),
        PageIds.Project => Ledger.GetProject(r.Id) is { IsDiscarded: false } p ? new ProjectViewModel(p, r.Tab) : null,
        PageIds.Entry => Ledger.GetEntry(r.Id) is { IsDiscarded: false } e ? new EntryViewModel(e, r.Tab) : null,
        PageIds.Prompts => new PromptLibraryViewModel(),
        PageIds.Tags => new TagsViewModel(r.Id),
        PageIds.Discards => new DiscardsViewModel(),
        PageIds.Settings => new SettingsViewModel(r.Tab),
        PageIds.Scrambles => new ScramblesPageViewModel(r.Id),
        _ => null,
    };

    public void Navigate(NavRoute route, bool record = true)
    {
        var current = CurrentPage;
        if (current != null && current.Route == route) return;

        PageViewModel? page;
        try { page = CreatePage(route); }
        catch (Exception ex)
        {
            Log.Error($"Opening {route} failed", ex);
            Toasts.Error($"Could not open that page: {ex.Message}");
            return;
        }
        if (page == null)
        {
            Toasts.Warn("That item no longer exists (it may be in Discards).");
            if (current != null) return;
            page = new HomeViewModel();
        }

        if (current != null)
        {
            current.Flush();
            current.Deactivate();
            if (record)
            {
                _back.Add(current.Route);
                if (_back.Count > 60) _back.RemoveAt(0);
                _forward.Clear();
            }
        }

        CurrentPage = page;
        page.Activate();
        Settings.LastPage = page.Route.ToString();
        UpdateActive();
        NotifyNav();
    }

    /// <summary>Called by pages when their internal state (tab) changes the route.</summary>
    public void RouteChanged()
    {
        if (CurrentPage != null) Settings.LastPage = CurrentPage.Route.ToString();
        UpdateActive();
    }

    void NotifyNav()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        OnPropertyChanged(nameof(CurrentPageId));
        OnPropertyChanged(nameof(DropHint));
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    void GoBack()
    {
        if (_back.Count == 0 || CurrentPage == null) return;
        var target = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        _forward.Add(CurrentPage.Route);
        Navigate(target, record: false);
        NotifyNav();
    }

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    void GoForward()
    {
        if (_forward.Count == 0 || CurrentPage == null) return;
        var target = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        _back.Add(CurrentPage.Route);
        Navigate(target, record: false);
        NotifyNav();
    }

    [RelayCommand] public void GoHome() => Navigate(new NavRoute(PageIds.Home));

    public void GoBackOrHome()
    {
        if (CanGoBack) GoBack();
        else GoHome();
    }
    [RelayCommand] void GoInbox() => Navigate(new NavRoute(PageIds.Inbox));
    [RelayCommand] void GoPrompts() => Navigate(new NavRoute(PageIds.Prompts));
    [RelayCommand] void GoTags() => Navigate(new NavRoute(PageIds.Tags));
    [RelayCommand] void GoDiscards() => Navigate(new NavRoute(PageIds.Discards));
    [RelayCommand] void GoSettings() => Navigate(new NavRoute(PageIds.Settings));
    [RelayCommand] void GoUpdates() => Navigate(new NavRoute(PageIds.Settings, null, "about"));

    public UpdateService Updates => AppServices.Updates;

    [RelayCommand] public void OpenProject(string? id) { if (id != null) Navigate(new NavRoute(PageIds.Project, id)); }
    [RelayCommand] public void OpenEntry(string? id) { if (id != null) Navigate(new NavRoute(PageIds.Entry, id)); }

    [RelayCommand]
    void OpenSection(SidebarSection? s)
    {
        if (s != null) Navigate(new NavRoute(PageIds.Project, s.ProjectId, s.Kind.Id));
    }

    [RelayCommand] void OpenCard(EntryCard? c) { if (c != null) OpenEntry(c.Id); }

    /// <summary>Opens a [[link]] target, offering to create the entry when it does not exist.</summary>
    public async Task OpenLinkAsync(string target, string? contextProjectId)
    {
        var e = Ledger.ResolveLink(target, contextProjectId);
        if (e != null)
        {
            OpenEntry(e.Id);
            return;
        }
        var dlg = new NewEntryDialog(EntryKinds.Note, contextProjectId, target.Trim());
        if (await Dialogs.ShowAsync(dlg) && dlg.Create() is { } created) OpenEntry(created.Id);
    }

    [RelayCommand] void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;
    [RelayCommand] void ToggleScrambles() => IsScramblesOpen = !IsScramblesOpen;

    /// <summary>The Scrambles as a page, on one of its piles (by default the drawer's).</summary>
    public void OpenScramblesPage(string? pile = null)
    {
        pile = ScrapPiles.Normalize(pile ?? Scrambles.Pile);
        if (CurrentPage is ScramblesPageViewModel page)
        {
            page.Pile = pile;
            return;
        }
        Navigate(new NavRoute(PageIds.Scrambles, pile == ScrapPiles.Prompts ? "prompts" : "scraps"));
    }

    [RelayCommand] void GoScrambles() => OpenScramblesPage();

    /// <summary>The sidebar's "Scrambles": right-click for the drawer's piles and the page.</summary>
    public IMenuProvider ScramblesMenuSource => new LazyMenu(ScramblesMenu);

    IEnumerable<MenuEntry> ScramblesMenu()
    {
        yield return MenuEntry.Item(IsScramblesOpen ? "Hide the drawer" : "Show the drawer", "", () => IsScramblesOpen = !IsScramblesOpen, "Ctrl+Shift+S");
        yield return MenuEntry.Item("Scraps in the drawer", "", () => { Scrambles.Pile = ScrapPiles.Scraps; IsScramblesOpen = true; },
            isChecked: IsScramblesOpen && !Scrambles.IsPrompts);
        yield return MenuEntry.Item("Prompts in the drawer", "", () => { Scrambles.Pile = ScrapPiles.Prompts; IsScramblesOpen = true; },
            isChecked: IsScramblesOpen && Scrambles.IsPrompts);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Open as a page", "", () => { IsScramblesOpen = false; OpenScramblesPage(); });
    }

    bool CanDropOnScrambles(object? item) => Scrambles.CanAcceptItem(item);

    /// <summary>Files and entries dropped on "Scrambles" in the sidebar are copied into the pile.</summary>
    [RelayCommand(CanExecute = nameof(CanDropOnScrambles))]
    void ScramblesDrop(object? item) => Scrambles.AcceptItem(item);

    [RelayCommand] void OpenCrumb(Crumb? c) { if (c?.Route != null) Navigate(c.Route); }

    static bool CanDropOnInbox(object? item) => item is EntryCard { Entry.ProjectId: not null };

    /// <summary>An entry card dropped on "Inbox" leaves its project.</summary>
    [RelayCommand(CanExecute = nameof(CanDropOnInbox))]
    void InboxDrop(object? item)
    {
        if (item is not EntryCard c || Ledger.GetEntry(c.Id) is not { } e) return;
        if (AppServices.Try(() => Ledger.MoveEntry(e, null, e.Kind), "Could not move the entry"))
            Toasts.Success($"Moved “{e.Title}” to the Inbox");
    }

    static bool CanDropOnDiscards(object? item) => item is EntryCard or AssetItem or PromptCard;

    /// <summary>Entries and files dropped on "Discards" are discarded (with undo).</summary>
    [RelayCommand(CanExecute = nameof(CanDropOnDiscards))]
    void DiscardDrop(object? item)
    {
        switch (item)
        {
            case EntryCard c when Ledger.GetEntry(c.Id) is { } e:
                EntryActions.Discard(e);
                break;
            case PromptCard p when Ledger.GetEntry(p.Id) is { } e:
                EntryActions.Discard(e);
                break;
            case AssetItem a:
                if (a.Owner != null) a.Owner.Delete(a.Group);
                else if (AppServices.Try(() => Ledger.DiscardAsset(a.Id), "Could not discard"))
                    Toasts.Deleted($"“{a.FileName}” moved to Discards", () => AppServices.Try(() => Ledger.RestoreAsset(a.Id), "Could not restore"));
                break;
        }
    }

    /// <summary>Ctrl+1..9: the n-th project in the sidebar.</summary>
    public void OpenProjectAt(int index)
    {
        if (index >= 0 && index < Projects.Count) OpenProject(Projects[index].Id);
    }

    /// <summary>The section a new entry should default to, based on the page being viewed.</summary>
    public string? ContextKind => CurrentPage switch
    {
        ProjectViewModel p => p.CurrentKind?.Id,
        EntryViewModel e => e.Entry.Kind == EntryKinds.Prompt ? EntryKinds.Prompt : null,
        PromptLibraryViewModel => EntryKinds.Prompt,
        ScramblesPageViewModel { IsPrompts: true } => EntryKinds.Prompt,
        InboxViewModel => EntryKinds.Note,
        _ => null,
    };

    // ------------------------------------------------------------------ sidebar

    System.Windows.Threading.DispatcherTimer? _sidebarTimer;

    void RefreshSidebarSoon()
    {
        if (_sidebarTimer == null)
        {
            _sidebarTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            _sidebarTimer.Tick += (_, _) => { _sidebarTimer.Stop(); RefreshSidebar(); };
        }
        _sidebarTimer.Stop();
        _sidebarTimer.Start();
    }

    public void RefreshSidebar()
    {
        try
        {
            var projects = Ledger.GetProjects();
            var keep = new List<SidebarProject>();
            foreach (var p in projects)
            {
                var item = Projects.FirstOrDefault(x => x.Id == p.Id);
                if (item == null) item = new SidebarProject(p);
                else item.Update(p);
                var counts = Ledger.GetKindCounts(p.Id);
                item.EntryCount = counts.Values.Sum();
                // The built-in sections, then the project's own (rebuilt when those are added, changed, moved or deleted).
                var kinds = EntryKinds.ForProject(p.Id);
                if (!item.Sections.Select(s => SectionActions.Look(s.Kind)).SequenceEqual(kinds.Select(SectionActions.Look)))
                {
                    item.Sections.Clear();
                    foreach (var k in kinds) item.Sections.Add(new SidebarSection { ProjectId = p.Id, Kind = k });
                }
                foreach (var s in item.Sections) s.Count = counts.TryGetValue(s.Kind.Id, out var n) ? n : 0;
                keep.Add(item);
            }
            for (int i = 0; i < keep.Count; i++)
            {
                int at = Projects.IndexOf(keep[i]);
                if (at == -1) Projects.Insert(i, keep[i]);
                else if (at != i) Projects.Move(at, i);
            }
            while (Projects.Count > keep.Count) Projects.RemoveAt(Projects.Count - 1);

            var stats = Ledger.GetStats();
            InboxCount = stats.Inbox;
            DiscardCount = stats.Discards;
            PromptCount = stats.Prompts;
            UpdateActive();
        }
        catch (Exception ex)
        {
            Log.Error("Sidebar refresh failed", ex);
        }
    }

    void UpdateActive()
    {
        string? projectId = null, kind = null;
        switch (CurrentPage)
        {
            case ProjectViewModel pv:
                projectId = pv.Project.Id;
                kind = EntryKinds.IsValid(pv.Tab) ? pv.Tab : null;
                break;
            case EntryViewModel ev:
                projectId = ev.Entry.ProjectId;
                kind = ev.Entry.Kind;
                break;
        }
        foreach (var p in Projects)
        {
            bool active = p.Id == projectId;
            p.IsActive = active;
            if (active) p.IsExpanded = true;
            foreach (var s in p.Sections) s.IsActive = active && s.Kind.Id == kind;
        }
        OnPropertyChanged(nameof(CurrentPageId));
        OnPropertyChanged(nameof(IsScramblesActive));
    }

    /// <summary>"Scrambles" in the sidebar lights up while the drawer is open or the Scrambles page is shown.</summary>
    public bool IsScramblesActive => IsScramblesOpen || CurrentPage is ScramblesPageViewModel;

    [RelayCommand]
    void ReorderProjects(ReorderArgs? args)
    {
        if (args?.Item is not SidebarProject moved || args.Target is not SidebarProject target || moved == target) return;
        var list = Projects.ToList();
        list.Remove(moved);
        int idx = list.IndexOf(target) + (args.After ? 1 : 0);
        list.Insert(Math.Clamp(idx, 0, list.Count), moved);
        AppServices.Try(() => Ledger.ReorderProjects(list.Select(p => p.Id).ToList()), "Could not reorder projects");
    }

    public IEnumerable<MenuEntry> ProjectMenu(string projectId)
    {
        var p = Ledger.GetProject(projectId);
        if (p == null) yield break;
        yield return MenuEntry.Item("Open", "", () => OpenProject(p.Id));
        yield return MenuEntry.Sub("New", "", EntryKinds.ForProject(p.Id).Select(k =>
            MenuEntry.Async(k.Singular, k.Glyph, () => NewEntryAsync(k.Id, p.Id))));
        yield return MenuEntry.Item("Board", "", () => Navigate(new NavRoute(PageIds.Project, p.Id, "board")));
        yield return MenuEntry.Async("Add a section\u2026", "\uE710", () => SectionActions.AddAsync(p.Id));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Rename…", "", async () =>
        {
            var name = await Dialogs.PromptAsync("Rename project", "Name", p.Name);
            if (name == null || name == p.Name) return;
            p.Name = name;
            AppServices.Try(() => Ledger.SaveProject(p), "Could not rename the project");
        });
        yield return MenuEntry.Sub("Color", "", BuildLedger.Core.Palette.Colors.Select(c => new MenuEntry
        {
            Header = c, Glyph = "", IsChecked = string.Equals(c, p.Color, StringComparison.OrdinalIgnoreCase),
            Command = new RelayCommand(() =>
            {
                p.Color = c;
                AppServices.Try(() => Ledger.SaveProject(p), "Could not change the color");
            }),
        }));
        yield return MenuEntry.Item("Open folder", "", () => Shell.Reveal(Ledger.ProjectDir(p)));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard project", "", () => DiscardProject(p), danger: true);
    }

    public void DiscardProject(Project p)
    {
        if (!AppServices.Try(() => Ledger.DiscardProject(p.Id), "Could not discard the project")) return;
        if (CurrentPage is ProjectViewModel pv && pv.Project.Id == p.Id) GoHome();
        if (CurrentPage is EntryViewModel ev && ev.Entry.ProjectId == p.Id) GoHome();
        Toasts.Deleted($"“{p.Name}” moved to Discards", () =>
            AppServices.Try(() => Ledger.RestoreProject(p.Id), "Could not restore"));
    }

    // ------------------------------------------------------------------ creation

    [RelayCommand]
    async Task NewProject()
    {
        var dlg = new NewProjectDialog();
        if (!await Dialogs.ShowAsync(dlg)) return;
        Project? created = null;
        if (AppServices.Try(() => created = Ledger.CreateProject(dlg.Name.Trim(), dlg.Color, dlg.Description.Trim(), dlg.Icon), "Could not create the project")
            && created != null)
        {
            RefreshSidebar();
            OpenProject(created.Id);
        }
    }

    [RelayCommand]
    async Task NewEntry(string? kind) => await NewEntryAsync(kind, ActiveProjectId);

    public string? ActiveProjectId => CurrentPage switch
    {
        ProjectViewModel pv => pv.Project.Id,
        EntryViewModel ev => ev.Entry.ProjectId,
        _ => null,
    };

    public async Task NewEntryAsync(string? kind, string? projectId)
    {
        var dlg = new NewEntryDialog(kind ?? EntryKinds.Character, projectId);
        if (await Dialogs.ShowAsync(dlg) && dlg.Create() is { } e) OpenEntry(e.Id);
    }

    [RelayCommand]
    async Task QuickNote()
    {
        var text = await Dialogs.PromptAsync("Quick note", "Jot it down — it lands in your Inbox", "", "First line becomes the title", "Save note", multiline: true);
        if (string.IsNullOrWhiteSpace(text)) return;
        CaptureNote(text);
    }

    /// <summary>Saves a captured thought to the Inbox; the first line becomes the title.</summary>
    public Entry? CaptureNote(string text)
    {
        var lines = text.Trim().Split('\n', 2);
        var title = TextUtil.Truncate(lines[0].Trim().TrimStart('#', ' '), 80);
        var body = lines.Length > 1 ? lines[1].Trim() : "";
        if (title.Length == 0) title = "Quick note";
        Entry? e = null;
        if (AppServices.Try(() => e = Ledger.CreateEntry(null, EntryKinds.Note, title, body: body, applyDefaultTemplate: false), "Could not save the note") && e != null)
        {
            var created = e;
            Toasts.Show("Saved to Inbox", ToastKind.Success, "Open", () => OpenEntry(created.Id));
        }
        return e;
    }

    // ------------------------------------------------------------------ files

    /// <summary>Imports files into an entry or project on a background thread, with progress.</summary>
    public async Task<IReadOnlyList<Asset>> ImportAsync(AssetOwner owner, IReadOnlyList<string> paths, string? collection = null, bool quiet = false)
    {
        if (paths.Count == 0) return [];
        BusyText = paths.Count == 1 ? "Adding file…" : $"Adding {paths.Count} files…";
        BusyProgress = 0;
        var progress = new Progress<(int Done, int Total)>(p => BusyProgress = p.Total == 0 ? 0 : (double)p.Done / p.Total);
        try
        {
            var assets = await Task.Run(() => Ledger.ImportFiles(owner, paths, collection, progress));
            Shell.CleanupIncoming(paths);
            if (_importingScrap != null && assets.Count > 0) _scrapUsed = true;
            if (!quiet)
            {
                if (assets.Count == 0) Toasts.Warn("Nothing was added.");
                else if (_importingScrap is { } s && assets.Count == 1)
                {
                    _scrapOffered = true;
                    Scrambles.OfferRemoval(s, $"Added {assets[0].FileName}");
                }
                else Toasts.Success(assets.Count == 1 ? $"Added {assets[0].FileName}" : $"Added {assets.Count} files");
            }
            return assets;
        }
        catch (Exception ex)
        {
            Log.Error("Import failed", ex);
            Toasts.Error($"Import failed: {ex.Message}");
            return [];
        }
        finally
        {
            BusyText = null;
        }
    }

    /// <summary>Creates one entry per file (title from the file name, file attached as cover).</summary>
    public async Task<int> CreateEntriesFromFilesAsync(string? projectId, string kind, IReadOnlyList<string> paths)
    {
        int created = 0;
        var files = paths.Where(File.Exists).ToList();
        foreach (var f in files)
        {
            var title = Path.GetFileNameWithoutExtension(f).Replace('_', ' ').Replace('-', ' ').Trim();
            Entry? e = null;
            if (!AppServices.Try(() => e = Ledger.CreateEntry(projectId, kind, title), "Could not create an entry") || e == null) continue;
            await ImportAsync(AssetOwner.Of(e), [f], quiet: true);
            created++;
        }
        if (created > 0) Toasts.Success(created == 1 ? "Created 1 entry" : $"Created {created} entries");
        return created;
    }

    public async Task AcceptDropAsync(IReadOnlyList<string> paths)
    {
        if (CurrentPage == null || CurrentPage.DropHint == null || paths.Count == 0) return;
        await CurrentPage.AcceptFilesAsync(paths);
    }

    ScrapItem? _importingScrap;
    bool _scrapUsed, _scrapOffered;

    /// <summary>
    /// A scrap dragged from the Scrambles onto a page (not onto a board, lane or panel, which take it
    /// themselves): the page adds its file like a dropped file; the pile keeps it unless "Remove" is clicked.
    /// </summary>
    public async Task AcceptScrapAsync(ScrapItem scrap)
    {
        if (CurrentPage?.DropHint == null) return;
        if (!File.Exists(scrap.Path))
        {
            Toasts.Warn("That file is no longer in the Scrambles folder.");
            return;
        }
        _importingScrap = scrap;
        _scrapUsed = _scrapOffered = false;
        try { await CurrentPage.AcceptFilesAsync([scrap.Path]); }
        finally
        {
            _importingScrap = null;
            if (_scrapUsed && !_scrapOffered) Scrambles.OfferRemoval(scrap, $"Used “{scrap.FileName}” from the Scrambles");
        }
    }

    public async Task PasteFilesAsync()
    {
        if (CurrentPage?.DropHint == null) return;
        var files = Shell.ReadClipboardFiles();
        if (files.Count > 0) await CurrentPage.AcceptFilesAsync(files);
    }

    // ------------------------------------------------------------------ overlays

    public void OpenLightbox(IReadOnlyList<AssetItem> items, AssetItem start, bool managed = true)
    {
        var images = items.Where(i => i.IsImage).ToList();
        if (images.Count == 0) return;
        Lightbox = new LightboxViewModel(images, Math.Max(0, images.IndexOf(start))) { IsManaged = managed };
    }

    [RelayCommand] void CloseLightbox() => Lightbox = null;

    /// <summary>Plays a storyboard full-window.</summary>
    public void OpenAnimatic(AnimaticViewModel animatic)
    {
        Animatic?.Stop();
        Animatic = animatic;
    }

    public void CloseAnimatic()
    {
        Animatic?.Stop();
        Animatic = null;
    }

    public void OpenEditor(Asset asset)
    {
        var path = Ledger.AssetPath(asset);
        if (!AssetKinds.IsEditableImage(path))
        {
            Toasts.Warn("This file type cannot be edited here.");
            return;
        }
        var vm = ImageEditorViewModel.TryCreate(asset, path);
        if (vm == null) { Toasts.Error("Could not open the image."); return; }
        Lightbox = null;
        Editor = vm;
    }

    public void CloseEditor() => Editor = null;

    [RelayCommand]
    void OpenPalette()
    {
        Palette = new CommandPaletteViewModel();
    }

    public void ClosePalette() => Palette = null;

    /// <summary>Esc handling: closes the top-most overlay. Returns true when something closed.</summary>
    public bool CloseTopOverlay()
    {
        if (Dialogs.IsOpen) { Dialogs.CancelTop(); return true; }
        if (Palette != null) { Palette = null; return true; }
        if (Editor != null) { Editor.RequestClose(); return true; }
        if (Animatic != null) { CloseAnimatic(); return true; }
        if (Lightbox != null) { Lightbox = null; return true; }
        return false;
    }

    // ------------------------------------------------------------------ theme

    [RelayCommand]
    public void SetTheme(string id)
    {
        Settings.ThemeId = id;
        AppServices.Theme.Apply(id, Settings.AccentOverride);
        AppServices.SaveSettings();
    }

    public IMenuProvider ThemeMenuSource => new LazyMenu(ThemeMenu);
    public IMenuProvider NewMenuSource => new LazyMenu(NewMenu);
    public IMenuProvider QuickThemeSource => new LazyMenu(ThemeMenu);

    IEnumerable<MenuEntry> NewMenu()
    {
        foreach (var k in EntryKinds.ForProject(ActiveProjectId))
        {
            var kind = k;
            yield return MenuEntry.Async(k.Singular, k.Glyph, () => NewEntryAsync(kind.Id, ActiveProjectId));
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Project…", "", NewProjectAsync, "Ctrl+Shift+P");
        yield return MenuEntry.Async("Quick note to Inbox…", "", QuickNoteAsync, "Ctrl+Shift+N");
    }

    Task NewProjectAsync() => NewProjectCommand.ExecuteAsync(null);
    Task QuickNoteAsync() => QuickNoteCommand.ExecuteAsync(null);

    public IEnumerable<MenuEntry> ThemeMenu() =>
        AppServices.Theme.Themes.Select(t => new MenuEntry
        {
            Header = t.Name, Glyph = "", IsChecked = t.Id == AppServices.Theme.Current.Id,
            Command = new RelayCommand(() => SetTheme(t.Id)),
        });

    public void Shutdown()
    {
        CurrentPage?.Flush();
        CurrentPage?.Deactivate();
        Editor?.Dispose();
    }
}

/// <summary>Arguments of a drag-to-reorder drop.</summary>
public sealed record ReorderArgs(object Item, object Target, bool After);
