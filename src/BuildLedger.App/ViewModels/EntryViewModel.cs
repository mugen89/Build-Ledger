using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

public sealed partial class FieldItem : ObservableObject
{
    public string Id { get; init; } = Ids.New();
    [ObservableProperty] string label = "";
    [ObservableProperty] string value = "";
    [ObservableProperty] bool isMultiline;
    public Action? Changed { get; set; }

    partial void OnLabelChanged(string value) => Changed?.Invoke();
    partial void OnValueChanged(string value) => Changed?.Invoke();
    partial void OnIsMultilineChanged(bool value) => Changed?.Invoke();
}

public sealed partial class VariableItem : ObservableObject
{
    public required string Name { get; init; }
    [ObservableProperty] string value = "";
    public Action? Changed { get; set; }
    partial void OnValueChanged(string value) => Changed?.Invoke();
}

/// <summary>One of an entry's notes. All of them are kept together in the entry's body (see <see cref="EntryNotes"/>).</summary>
public sealed partial class NoteItem : ObservableObject
{
    [ObservableProperty] string title = "";
    [ObservableProperty] string text = "";
    public Action? Changed { get; set; }

    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);
    public string DisplayTitle => HasTitle ? TextUtil.CollapseWhitespace(Title) : "Untitled note";
    /// <summary>The start of the text, for the list.</summary>
    public string Snippet => EntryNotes.Preview(Text, 140);
    public int WordCount => TextUtil.WordCount(Text);
    public bool IsBlank => !HasTitle && string.IsNullOrWhiteSpace(Text);

    partial void OnTitleChanged(string value)
    {
        OnPropertyChanged(nameof(HasTitle));
        OnPropertyChanged(nameof(DisplayTitle));
        Changed?.Invoke();
    }

    partial void OnTextChanged(string value)
    {
        OnPropertyChanged(nameof(Snippet));
        OnPropertyChanged(nameof(WordCount));
        Changed?.Invoke();
    }
}

public sealed partial class EntryViewModel : PageViewModel, IMenuProvider
{
    readonly DispatcherTimer _saveTimer;
    bool _loading;
    bool _dirty;
    long _lastKnownUpdatedAt;
    PromptProps _props = new();

    public EntryViewModel(Entry e, string? tab)
    {
        Entry = e;
        Gallery = new GalleryViewModel(AssetOwner.Of(e));
        Storyboard = new StoryboardViewModel(e);
        Storyboard.Reload();
        MdContext = new MarkdownContext
        {
            LinkExists = t => Ledger.ResolveLink(t, Entry.ProjectId) != null,
            OpenLink = t => _ = Main.OpenLinkAsync(t, Entry.ProjectId),
            ResolveImage = ResolveImage,
        };
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            Save();
        };
        showSidePanel = Settings.EntrySidePanel;
        LoadEditable();
        LoadMeta();
        LoadRelations();
        Storyboard.UseAspect(AspectField?.Value);
        Storyboard.AspectPicked += shape =>
        {
            if (AspectField is { } f) f.Value = shape;
        };
        Storyboard.PanelsChanged += () =>
        {
            if (Tabs.Count > 0) UpdateTabCounts();
        };
        foreach (var t in BuildTabs()) Tabs.Add(t);
        this.tab = Tabs.Any(t => t.Id == tab) ? tab! : Tabs[0].Id;
        UpdateTabCounts();
        if (this.tab == "history") LoadRevisions();
        CoverDropCommand = new RelayCommand<object?>(item => _ = DropOnCoverAsync(item), CanDropOnCover);
    }

    public Entry Entry { get; private set; }

    // ---- the picture on top ------------------------------------------------------------------

    /// <summary>The entry's pictures, to switch the one shown on top.</summary>
    public IReadOnlyList<AssetItem> CoverPictures => Gallery.AllItems.Where(a => a.IsImage && a.Exists).ToList();
    public bool HasCoverChoices => CoverPictures.Count > 1;
    public bool HasPictures => CoverPictures.Count > 0;
    /// <summary>The picture on top (null while none is chosen).</summary>
    public AssetItem? CoverItem => Entry.CoverAssetId is { } id ? CoverPictures.FirstOrDefault(a => a.Id == id) : null;
    public string CoverCounter => CoverItem is { } c && HasCoverChoices ? $"{CoverPictures.ToList().IndexOf(c) + 1} / {CoverPictures.Count}" : "";
    [ObservableProperty] bool isCoverPickerOpen;
    public IRelayCommand<object?> CoverDropCommand { get; }

    void NotifyCover()
    {
        OnPropertyChanged(nameof(CoverPictures));
        OnPropertyChanged(nameof(HasCoverChoices));
        OnPropertyChanged(nameof(HasPictures));
        OnPropertyChanged(nameof(CoverItem));
        OnPropertyChanged(nameof(CoverCounter));
    }

    [RelayCommand] void NextCover() => StepCover(1);
    [RelayCommand] void PrevCover() => StepCover(-1);

    void StepCover(int step)
    {
        var pictures = CoverPictures.ToList();
        if (pictures.Count == 0) return;
        int i = CoverItem is { } c ? pictures.IndexOf(c) : -1;
        int next = i < 0 ? (step > 0 ? 0 : pictures.Count - 1) : (i + step + pictures.Count) % pictures.Count;
        UseAsCover(pictures[next]);
    }

    [RelayCommand]
    void PickCover(AssetItem? item)
    {
        if (item != null) UseAsCover(item);
    }

    void UseAsCover(AssetItem item)
    {
        if (item.Id == Entry.CoverAssetId) return;
        AppServices.Try(() => Ledger.SetEntryCover(Entry.Id, item.Id), "Could not change the picture");
    }

    /// <summary>A click on the picture: the picker (or the gallery, while there are no pictures).</summary>
    [RelayCommand]
    void ToggleCoverPicker()
    {
        if (!HasPictures)
        {
            Reveal("gallery");
            return;
        }
        IsCoverPickerOpen = !IsCoverPickerOpen;
    }

    [RelayCommand]
    void ViewCover()
    {
        IsCoverPickerOpen = false;
        var pictures = CoverPictures;
        if (pictures.Count > 0) Main.OpenLightbox(pictures, CoverItem ?? pictures[0]);
    }

    /// <summary>The pictures in a reference window, starting with the one on top.</summary>
    [RelayCommand]
    void PullOutCover()
    {
        IsCoverPickerOpen = false;
        var pictures = CoverPictures.ToList();
        if (pictures.Count == 0) return;
        int start = CoverItem is { } c ? Math.Max(0, pictures.IndexOf(c)) : 0;
        ReferenceWindows.OpenPictures(pictures.Select(p => p.ToPicture()).ToList(), start, Entry.Title, Entry.Id);
    }

    /// <summary>The entry's sheet in a reference window: the picture on top, the fields and the notes.</summary>
    [RelayCommand]
    void PullOutEntry()
    {
        Save();
        ReferenceWindows.OpenEntry(Entry);
    }

    [RelayCommand]
    void CoverToGallery()
    {
        IsCoverPickerOpen = false;
        Reveal("gallery");
    }

    static bool CanDropOnCover(object? item) => item switch
    {
        AssetItem a => a.IsImage && a.Exists,
        ScrapItem s => s.IsImage,
        _ => false,
    };

    /// <summary>A picture dropped on the cover goes on top (pictures from elsewhere are copied in first).</summary>
    async Task DropOnCoverAsync(object? item)
    {
        switch (item)
        {
            case AssetItem a when a.Asset.EntryId == Entry.Id:
                UseAsCover(a);
                break;
            case AssetItem a:
            {
                var added = await Main.ImportAsync(AssetOwner.Of(Entry), [a.Path], null, quiet: true);
                if (added.FirstOrDefault(x => x.IsImage) is { } copy) AppServices.Try(() => Ledger.SetEntryCover(Entry.Id, copy.Id), "Could not change the picture");
                break;
            }
            case ScrapItem s:
            {
                var asset = await Main.Scrambles.PullIntoAsync(s, AssetOwner.Of(Entry), null, move: false);
                if (asset != null) AppServices.Try(() => Ledger.SetEntryCover(Entry.Id, asset.Id), "Could not change the picture");
                break;
            }
        }
    }

    /// <summary>Pictures dropped on the cover from Explorer: added to the gallery, the first one goes on top.</summary>
    public async Task CoverFromFilesAsync(IReadOnlyList<string> paths)
    {
        var added = await Main.ImportAsync(AssetOwner.Of(Entry), paths, null);
        if (added.FirstOrDefault(x => x.IsImage) is { } first) AppServices.Try(() => Ledger.SetEntryCover(Entry.Id, first.Id), "Could not change the picture");
    }
    public Project? Project { get; private set; }
    public StoryboardViewModel Storyboard { get; }
    /// <summary>"Start a storyboard" was picked on an entry whose kind does not show one by default.</summary>
    bool _storyboardShown;
    public const string StoryboardTabId = "storyboard";
    static OptionItem StoryboardTab => new(StoryboardTabId, "Storyboard", "\uE8B2");
    public bool IsStoryboardTab => Tab == StoryboardTabId;
    /// <summary>Storyboards have an "Aspect ratio" field: the panels take their shape from it.</summary>
    FieldItem? AspectField => Fields.FirstOrDefault(f => string.Equals(f.Label.Trim(), "Aspect ratio", StringComparison.OrdinalIgnoreCase));
    public KindInfo Kind => EntryKinds.Get(Entry.Kind);
    public bool IsPrompt => Entry.IsPrompt;
    public bool IsCharacter => Entry.Kind == EntryKinds.Character;
    public override NavRoute Route => new(PageIds.Entry, Entry.Id, Tab == Tabs.FirstOrDefault()?.Id ? null : Tab);
    public GalleryViewModel Gallery { get; }
    public MarkdownContext MdContext { get; }
    public string? ProjectId => Entry.ProjectId;
    public string LinkProjectId => Entry.ProjectId ?? "";

    // ---- editable ---------------------------------------------------------------
    [ObservableProperty] string titleText = "";
    [ObservableProperty] string summary = "";
    [ObservableProperty] string body = "";
    [ObservableProperty] string status = Statuses.Idea;
    [ObservableProperty] int rating;
    [ObservableProperty] bool isPinned;
    public ObservableCollection<FieldItem> Fields { get; } = [];
    /// <summary>The notes, each with an optional title (not for prompts: a prompt's body is its text).</summary>
    public ObservableCollection<NoteItem> Notes { get; } = [];
    [ObservableProperty] NoteItem? selectedNote;
    /// <summary>A note was added: its title box takes the caret.</summary>
    public event Action? NoteTitleFocusRequested;
    /// <summary>Another note went into the editor (the text boxes forget the undo steps of the one before).</summary>
    public event Action? NoteSwitched;

    // prompt
    [ObservableProperty] string negative = "";
    [ObservableProperty] string model = "";
    [ObservableProperty] string parameters = "";
    [ObservableProperty] string seed = "";
    [ObservableProperty] string promptNotes = "";
    [ObservableProperty] string composedPrompt = "";
    [ObservableProperty] int uses;
    [ObservableProperty] long lastUsedAt;
    public ObservableCollection<VariableItem> Variables { get; } = [];
    public IReadOnlyList<string> KnownModels => PromptTools.KnownModels;
    [ObservableProperty] Entry? parentEntry;

    // ---- meta / relations ------------------------------------------------------------
    [ObservableProperty] string location = "";
    [ObservableProperty] string? coverPath;
    [ObservableProperty] string projectColor = "";
    public ObservableCollection<Tag> Tags { get; } = [];
    public ObservableCollection<Stamp> Stamps { get; } = [];
    public ObservableCollection<ConnectionView> Connections { get; } = [];
    public ObservableCollection<Backlink> Backlinks { get; } = [];
    public ObservableCollection<OutLink> OutLinks { get; } = [];
    public ObservableCollection<EntryCard> ChildPrompts { get; } = [];
    public ObservableCollection<Revision> Revisions { get; } = [];
    [ObservableProperty] Revision? selectedRevision;
    [ObservableProperty] string revisionPreview = "";
    [ObservableProperty] int wordCount;

    // ---- ui ------------------------------------------------------------------------------
    public ObservableCollection<OptionItem> Tabs { get; } = [];
    [ObservableProperty] string tab;
    [RelayCommand] void SetTab(string id) { if (Tabs.Any(t => t.Id == id)) Tab = id; }
    [ObservableProperty] string notesMode = "write";
    [ObservableProperty] bool showSidePanel;
    /// <summary>The page is too narrow for the side panel next to the content: it then floats over it, only when asked for.</summary>
    [ObservableProperty] bool isNarrow;
    [ObservableProperty] bool isFloatingPanelOpen;
    public bool IsSidePanelShown => IsNarrow ? IsFloatingPanelOpen : ShowSidePanel;

    /// <summary>The header's panel toggle: the docked panel normally, the floating one on a narrow page.</summary>
    public bool SidePanelToggle
    {
        get => IsSidePanelShown;
        set
        {
            if (IsNarrow) IsFloatingPanelOpen = value;
            else ShowSidePanel = value;
        }
    }

    void NotifySidePanel()
    {
        OnPropertyChanged(nameof(IsSidePanelShown));
        OnPropertyChanged(nameof(SidePanelToggle));
    }

    partial void OnIsNarrowChanged(bool value)
    {
        IsFloatingPanelOpen = false;
        NotifySidePanel();
    }

    partial void OnIsFloatingPanelOpenChanged(bool value) => NotifySidePanel();
    [RelayCommand] void CloseFloatingPanel() => IsFloatingPanelOpen = false;
    [ObservableProperty] string saveState = "Saved";
    [ObservableProperty] string newTag = "";
    public IReadOnlyList<OptionItem> StatusOptions { get; } = KindOptions.StatusList();
    [ObservableProperty] OptionItem? selectedStatus;

    // inspiration
    public IReadOnlyList<string> NameStyles => NameGenerator.Styles;
    [ObservableProperty] string nameStyle = "Fantasy";
    public ObservableCollection<string> NameIdeas { get; } = [];
    public ObservableCollection<InspirationRoll> Sparks { get; } = [];

    IEnumerable<OptionItem> BuildTabs()
    {
        if (IsPrompt)
        {
            yield return new OptionItem("prompt", "Prompt", "");
            yield return new OptionItem("gallery", "Results", "");
            yield return new OptionItem("notes", "Notes", "");
            yield return new OptionItem("history", "History", "");
            yield break;
        }
        if (Kind.IsCustom)
        {
            foreach (var t in CustomTabs()) yield return t;
            yield break;
        }
        if (Entry.Kind == EntryKinds.Note) yield return new OptionItem("notes", "Notes", "");
        if (Entry.Kind == EntryKinds.Storyboard) yield return StoryboardTab;
        yield return new OptionItem("bio", Entry.Kind == EntryKinds.Character ? "Bio" : "Details", "");
        if (Entry.Kind == EntryKinds.Narrative) yield return StoryboardTab;
        if (Entry.Kind != EntryKinds.Note) yield return new OptionItem("notes", "Notes", "");
        yield return new OptionItem("gallery", "Gallery", "");
        if (Entry.Kind is not (EntryKinds.Storyboard or EntryKinds.Narrative) && (_storyboardShown || Storyboard.Panels.Count > 0)) yield return StoryboardTab;
        yield return new OptionItem("prompts", "AI prompts", "");
        yield return new OptionItem("history", "History", "");
    }

    /// <summary>Parts asked for although the section does not pick them (a file dropped in, a prompt made).</summary>
    readonly HashSet<string> _shownParts = [];

    /// <summary>The tabs of an entry of a project's own section: the parts it picks, then any other part that holds something.</summary>
    IEnumerable<OptionItem> CustomTabs()
    {
        var picked = Kind.Parts ?? SectionParts.Default;
        foreach (var part in picked) yield return TabFor(part);
        foreach (var part in SectionParts.All.Select(x => x.Id).Where(x => !picked.Contains(x)))
            if (_shownParts.Contains(part) || HasContent(part)) yield return TabFor(part);
    }

    bool HasContent(string part) => part switch
    {
        SectionParts.Details => Fields.Count > 0,
        SectionParts.Gallery => Gallery.TotalCount > 0,
        SectionParts.Storyboard => _storyboardShown || Storyboard.Panels.Count > 0,
        SectionParts.Prompts => ChildPrompts.Count > 0,
        _ => false,
    };

    OptionItem TabFor(string part) => part switch
    {
        SectionParts.Storyboard => StoryboardTab,
        _ => new OptionItem(part, SectionParts.Get(part).Name, SectionParts.Get(part).Glyph),
    };

    /// <summary>Rebuilds the tab strip when the tabs changed (another kind, the section's parts edited).</summary>
    void RebuildTabs()
    {
        var want = BuildTabs().ToList();
        if (want.Select(t => (t.Id, t.Label)).SequenceEqual(Tabs.Select(t => (t.Id, t.Label)))) return;
        var keep = Tab;
        Tabs.Clear();
        foreach (var t in want) Tabs.Add(t);
        Tab = Tabs.Any(t => t.Id == keep) ? keep : Tabs[0].Id;
        UpdateTabCounts();
    }

    /// <summary>Goes to a tab, showing it first when the section does not pick that part.</summary>
    void Reveal(string tabId)
    {
        if (Tabs.All(t => t.Id != tabId))
        {
            _shownParts.Add(tabId);
            RebuildTabs();
        }
        if (Tabs.Any(t => t.Id == tabId)) Tab = tabId;
    }

    void UpdateTabCounts()
    {
        foreach (var t in Tabs)
        {
            t.Count = t.Id switch
            {
                "gallery" => Gallery.TotalCount,
                StoryboardTabId => Storyboard.Panels.Count,
                "prompts" => ChildPrompts.Count,
                "bio" => Fields.Count(f => !string.IsNullOrWhiteSpace(f.Value)),
                _ => 0,
            };
        }
    }

    partial void OnTabChanged(string value)
    {
        if (value == "history") LoadRevisions();
        if (value == StoryboardTabId)
        {
            Storyboard.UseAspect(AspectField?.Value);
            Storyboard.Reload();
        }
        else Storyboard.Flush();
        OnPropertyChanged(nameof(IsStoryboardTab));
        OnPropertyChanged(nameof(DropHint));
        Main.RouteChanged();
    }

    // ---- loading --------------------------------------------------------------------------

    void LoadEditable()
    {
        _loading = true;
        try
        {
            _lastKnownUpdatedAt = Entry.UpdatedAt;
            TitleText = Entry.Title;
            Summary = Entry.Summary;
            Body = Entry.Body;
            LoadNotes();
            Status = Entry.Status;
            SelectedStatus = StatusOptions.FirstOrDefault(s => s.Id == Entry.Status) ?? StatusOptions[0];
            Rating = Entry.Rating;
            IsPinned = Entry.IsPinned;

            Fields.Clear();
            foreach (var f in Ledger.GetFields(Entry.Id))
                Fields.Add(new FieldItem { Id = f.Id, Label = f.Label, Value = f.Value, IsMultiline = f.IsMultiline, Changed = MarkDirty });

            if (IsPrompt)
            {
                _props = Json.ReadOrNew<PromptProps>(Entry.PropsJson);
                Negative = _props.Negative;
                Model = _props.Model;
                Parameters = _props.Parameters;
                Seed = _props.Seed;
                PromptNotes = _props.Notes;
                Uses = _props.Uses;
                LastUsedAt = _props.LastUsedAt ?? 0;
                SyncVariables();
            }
            WordCount = TextUtil.WordCount(Body);
            Title = Entry.Title;
        }
        finally
        {
            _loading = false;
        }
        UpdateComposed();
    }

    void LoadMeta()
    {
        Project = Entry.ProjectId != null ? Ledger.GetProject(Entry.ProjectId) : null;
        Location = Ledger.LocationLabel(Entry);
        ProjectColor = Project == null ? "" : string.IsNullOrEmpty(Project.Color) ? Palette.ForName(Project.Name) : Project.Color;
        CoverPath = Ledger.GetCoverPaths([Entry]).GetValueOrDefault(Entry.Id);
        ParentEntry = Entry.ParentId != null ? Ledger.GetEntry(Entry.ParentId) : null;
        OnPropertyChanged(nameof(Kind));
        OnPropertyChanged(nameof(ProjectId));
        OnPropertyChanged(nameof(LinkProjectId));

        Crumbs.Clear();
        if (Project != null)
        {
            Crumbs.Add(new Crumb(Project.Name, new NavRoute(PageIds.Project, Project.Id), string.IsNullOrEmpty(Project.Icon) ? "" : Project.Icon, ProjectColor));
            Crumbs.Add(new Crumb(Kind.Plural, new NavRoute(PageIds.Project, Project.Id, Kind.Id), Kind.Glyph, Kind.Color));
        }
        else if (IsPrompt) Crumbs.Add(new Crumb("Prompt library", new NavRoute(PageIds.Prompts), ""));
        else Crumbs.Add(new Crumb("Inbox", new NavRoute(PageIds.Inbox), ""));
        Crumbs.Add(new Crumb(Entry.Title, null, Kind.Glyph, Kind.Color));
    }

    void LoadRelations()
    {
        Replace(Tags, Ledger.GetTagsFor(Entry.Id));
        Replace(Stamps, Ledger.GetStamps(Entry.Id));
        Replace(Connections, Ledger.GetConnections(Entry.Id));
        Replace(Backlinks, Ledger.GetBacklinks(Entry));
        Replace(OutLinks, Ledger.GetOutgoingLinks(Entry));
        if (!IsPrompt) Replace(ChildPrompts, EntryCard.Build(Ledger.GetChildEntries(Entry.Id, EntryKinds.Prompt)));
    }

    static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }

    void LoadRevisions()
    {
        Replace(Revisions, Ledger.GetRevisions(Entry.Id));
        SelectedRevision = Revisions.FirstOrDefault();
    }

    partial void OnSelectedRevisionChanged(Revision? value)
    {
        if (value == null) { RevisionPreview = ""; return; }
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# {value.Title}");
        if (!string.IsNullOrWhiteSpace(value.Summary)) sb.AppendLine().AppendLine($"> {value.Summary}");
        var fields = Ledger.RevisionFields(value).Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToList();
        if (fields.Count > 0)
        {
            sb.AppendLine();
            foreach (var f in fields) sb.AppendLine($"- **{f.Label}:** {f.Value.Replace("\n", " ")}");
        }
        if (!string.IsNullOrWhiteSpace(value.Body)) sb.AppendLine().AppendLine(EntryNotes.ToMarkdown(value.Body, 2));
        RevisionPreview = sb.ToString();
    }

    public override void Reload()
    {
        var fresh = Ledger.GetEntry(Entry.Id);
        if (fresh == null || fresh.IsDiscarded)
        {
            _dirty = false;
            Main.GoBackOrHome();
            return;
        }
        bool external = fresh.UpdatedAt != _lastKnownUpdatedAt;
        bool kindChanged = fresh.Kind != Entry.Kind;
        Entry = fresh;
        if (external && !_dirty) LoadEditable();
        else if (fresh.Title != TitleText && !_dirty) { _loading = true; TitleText = fresh.Title; Title = fresh.Title; _loading = false; }
        LoadMeta();
        LoadRelations();
        Gallery.Reload();
        Storyboard.UseAspect(AspectField?.Value);
        Storyboard.Reload(fresh);
        if (kindChanged) _shownParts.Clear();
        // Also when the entry's section changed its parts.
        RebuildTabs();
        if (kindChanged)
        {
            OnPropertyChanged(nameof(IsPrompt));
            OnPropertyChanged(nameof(IsCharacter));
        }
        OnPropertyChanged(nameof(Kind));
        OnPropertyChanged(nameof(FieldSuggestions));
        UpdateTabCounts();
        if (Tab == "history") LoadRevisions();
        NotifyCover();
    }

    // Panels save themselves (the storyboard reloads after its own changes); boards, the story outline and the Scrambles are not shown here.
    protected override bool Affects(LedgerChange c) =>
        c.Kind is not (ChangeKind.Templates or ChangeKind.Board or ChangeKind.Panels or ChangeKind.Story or ChangeKind.Scraps);

    // ---- editing & autosave ------------------------------------------------------------

    void MarkDirty()
    {
        if (_loading) return;
        _dirty = true;
        SaveState = "Editing…";
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    partial void OnSummaryChanged(string value) => MarkDirty();
    partial void OnBodyChanged(string value)
    {
        MarkDirty();
        if (!_loading)
        {
            WordCount = TextUtil.WordCount(value);
            if (IsPrompt) { SyncVariables(); UpdateComposed(); }
        }
    }
    partial void OnStatusChanged(string value) => MarkDirty();
    partial void OnRatingChanged(int value) => MarkDirty();
    partial void OnIsPinnedChanged(bool value) => MarkDirty();
    partial void OnNegativeChanged(string value) { MarkDirty(); UpdateComposed(); }
    partial void OnModelChanged(string value) { MarkDirty(); UpdateComposed(); }
    partial void OnParametersChanged(string value) { MarkDirty(); UpdateComposed(); }
    partial void OnSeedChanged(string value) { MarkDirty(); UpdateComposed(); }
    partial void OnPromptNotesChanged(string value) => MarkDirty();

    partial void OnSelectedStatusChanged(OptionItem? value)
    {
        if (value != null && !_loading) Status = value.Id;
    }

    partial void OnShowSidePanelChanged(bool value)
    {
        Settings.EntrySidePanel = value;
        AppServices.SaveSettings();
        NotifySidePanel();
    }

    partial void OnTitleTextChanged(string value)
    {
        if (_loading) return;
        var title = (value ?? "").Trim();
        if (title.Length == 0 || title == Entry.Title)
        {
            if (title.Length == 0) { _loading = true; TitleText = Entry.Title; _loading = false; }
            return;
        }
        Save();
        var fresh = Ledger.GetEntry(Entry.Id);
        if (fresh == null) return;
        var oldTitle = fresh.Title;
        try
        {
            var result = Ledger.RenameEntry(fresh, title);
            Entry = Ledger.GetEntry(Entry.Id) ?? fresh;
            _lastKnownUpdatedAt = Entry.UpdatedAt;
            Title = Entry.Title;
            LoadMeta();
            if (result.LinksUpdated > 0)
                Toasts.Success(result.LinksUpdated == 1 ? "Renamed — updated 1 [[link]]" : $"Renamed — updated [[links]] in {result.LinksUpdated} places");
            if (result.FolderRenameFailed)
                Toasts.Warn("Renamed, but the folder could not be renamed (a file inside may be open).");
            if (Settings.ReviewRenameReferences) _ = ReviewRenameReferencesAsync(oldTitle, Entry.Title);
        }
        catch (Exception ex)
        {
            Log.Error("Rename failed", ex);
            Toasts.Error($"Rename failed: {ex.Message}");
            _loading = true;
            TitleText = Entry.Title;
            _loading = false;
        }
    }

    /// <summary>
    /// Plain-text mentions of the old name (the full name in a bio field, "Portrait of Kael Varn…" in a prompt,
    /// child entries named after it, captions, file names…) are offered for renaming too.
    /// </summary>
    async Task ReviewRenameReferencesAsync(string oldTitle, string newTitle)
    {
        IReadOnlyList<RenameHit> hits;
        try { hits = Ledger.FindRenameReferences(Entry, oldTitle, newTitle); }
        catch (Exception ex)
        {
            Log.Warn($"Looking for mentions of {oldTitle} failed: {ex.Message}");
            return;
        }
        if (hits.Count == 0) return;
        var dlg = new RenameReferencesDialog(oldTitle, newTitle, hits);
        if (!await Dialogs.ShowAsync(dlg)) return;
        var selected = dlg.Selected;
        if (selected.Count == 0) return;
        Flush();
        RenameApplyResult? result = null;
        if (!AppServices.Try(() => result = Ledger.ApplyRenameReferences(selected), "Could not rename the mentions") || result == null) return;
        // This entry's own fields may have changed underneath the editor: load them again.
        if (Ledger.GetEntry(Entry.Id) is { } reloaded)
        {
            Entry = reloaded;
            LoadEditable();
            LoadMeta();
            LoadRelations();
            UpdateTabCounts();
        }
        if (result.Failed > 0) Toasts.Warn($"Renamed {result.Changed}; {result.Failed} could not be changed (a file may be open).");
        else Toasts.Success(result.Changed == 1 ? "Renamed 1 more mention" : $"Renamed {result.Changed} more mentions");
    }

    public override void Flush()
    {
        _saveTimer.Stop();
        Save();
        Storyboard.Flush();
    }

    protected override void OnDeactivated() => Flush();

    void Save()
    {
        if (!_dirty) return;
        var fresh = Ledger.GetEntry(Entry.Id);
        if (fresh == null || fresh.IsDiscarded)
        {
            _dirty = false;
            return;
        }
        fresh.Summary = Summary ?? "";
        fresh.Body = Body ?? "";
        fresh.Status = Status;
        fresh.Rating = Rating;
        fresh.IsPinned = IsPinned;
        if (fresh.IsPrompt)
        {
            var stored = Json.ReadOrNew<PromptProps>(fresh.PropsJson);
            stored.Negative = Negative ?? "";
            stored.Model = Model ?? "";
            stored.Parameters = Parameters ?? "";
            stored.Seed = Seed ?? "";
            stored.Notes = PromptNotes ?? "";
            fresh.PropsJson = Json.Write(stored);
            _props = stored;
        }
        var fields = Fields.Select((f, i) => new EntryField
        {
            Id = f.Id, EntryId = fresh.Id, Label = f.Label.Trim(), Value = f.Value ?? "", IsMultiline = f.IsMultiline, SortOrder = i,
        }).ToList();
        try
        {
            Ledger.SaveEntry(fresh, fields);
            _dirty = false;
            Entry = fresh;
            _lastKnownUpdatedAt = fresh.UpdatedAt;
            SaveState = "Saved";
            MaybeAutoRevision(fresh, fields);
        }
        catch (Exception ex)
        {
            Log.Error("Save failed", ex);
            SaveState = "Not saved";
            Toasts.Error($"Saving failed: {ex.Message}");
        }
    }

    void MaybeAutoRevision(Entry e, IReadOnlyList<EntryField> fields)
    {
        int minutes = Settings.RevisionIntervalMinutes;
        if (minutes <= 0) return;
        var last = Ledger.GetLastRevisionTime(e.Id);
        if (last != null && Clock.NowMs() - last.Value < minutes * 60_000L) return;
        try { Ledger.CreateRevision(e, fields, "Auto"); }
        catch (Exception ex) { Log.Warn($"Auto revision failed: {ex.Message}"); }
    }

    // ---- fields (bio maker) -----------------------------------------------------------------

    [RelayCommand]
    void AddField(string? label)
    {
        var f = new FieldItem { Label = string.IsNullOrWhiteSpace(label) ? "New field" : label, Changed = MarkDirty };
        Fields.Add(f);
        MarkDirty();
        UpdateTabCounts();
    }

    [RelayCommand]
    void RemoveField(FieldItem f)
    {
        int idx = Fields.IndexOf(f);
        if (idx < 0) return;
        Fields.RemoveAt(idx);
        MarkDirty();
        Toasts.Deleted($"Removed “{f.Label}”", () =>
        {
            if (!IsActive || Fields.Contains(f)) return; // only while this entry is still open
            Fields.Insert(Math.Min(idx, Fields.Count), f);
            MarkDirty();
        });
    }

    [RelayCommand]
    void ToggleMultiline(FieldItem f) => f.IsMultiline = !f.IsMultiline;

    [RelayCommand]
    void ReorderFields(ReorderArgs? args)
    {
        if (args?.Item is not FieldItem moved || args.Target is not FieldItem target) return;
        Fields.Remove(moved);
        int to = Fields.IndexOf(target) + (args.After ? 1 : 0);
        Fields.Insert(Math.Clamp(to, 0, Fields.Count), moved);
        MarkDirty();
    }

    // ---- notes --------------------------------------------------------------------------------------------

    /// <summary>The list changes underneath the selection (a note moved or put back): it must not fall back to another note.</summary>
    bool _rearrangingNotes;
    NoteItem? _lastNote;

    NoteItem NewNote(string title = "", string text = "") => new() { Title = title, Text = text, Changed = SyncBody };

    /// <summary>Splits the body into notes. There is always one, so an empty entry can be written in right away.</summary>
    void LoadNotes()
    {
        if (IsPrompt)
        {
            Notes.Clear();
            SelectedNote = null;
            return;
        }
        // Unchanged (our own save coming back): keep the notes, the selection and the caret.
        if (Notes.Count > 0 && EntryNotes.Serialize(CurrentNotes()) == EntryNotes.Serialize(EntryNotes.Parse(Body))) return;
        int keep = SelectedNote is { } s ? Notes.IndexOf(s) : 0;
        _rearrangingNotes = true;
        try
        {
            Notes.Clear();
            foreach (var n in EntryNotes.Parse(Body)) Notes.Add(NewNote(n.Title, n.Text));
            if (Notes.Count == 0) Notes.Add(NewNote());
        }
        finally { _rearrangingNotes = false; }
        SelectedNote = Notes[Math.Clamp(keep, 0, Notes.Count - 1)];
    }

    IEnumerable<EntryNotes.Note> CurrentNotes() => Notes.Select(n => new EntryNotes.Note(n.Title, n.Text));

    /// <summary>A note changed: the body is rebuilt from all of them (and saved shortly).</summary>
    void SyncBody()
    {
        if (_loading || IsPrompt) return;
        Body = EntryNotes.Serialize(CurrentNotes());
    }

    partial void OnSelectedNoteChanged(NoteItem? value)
    {
        if (value != null)
        {
            _lastNote = value;
            NoteSwitched?.Invoke();
            return;
        }
        // A list never leaves the editor without a note (Ctrl+Click can clear a selection).
        if (_rearrangingNotes || Notes.Count == 0) return;
        Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            if (SelectedNote == null && Notes.Count > 0)
                SelectedNote = _lastNote != null && Notes.Contains(_lastNote) ? _lastNote : Notes[0];
        }, DispatcherPriority.Input);
    }

    [RelayCommand]
    void AddNote()
    {
        // A blank note is used rather than piling up empty ones.
        var note = Notes.FirstOrDefault(n => n.IsBlank);
        if (note == null)
        {
            note = NewNote();
            Notes.Add(note);
        }
        SelectedNote = note;
        NoteTitleFocusRequested?.Invoke();
    }

    [RelayCommand]
    void DeleteNote(NoteItem? note)
    {
        if (note == null) return;
        int idx = Notes.IndexOf(note);
        if (idx < 0) return;
        bool wasSelected = SelectedNote == note;
        _rearrangingNotes = true;
        try
        {
            Notes.RemoveAt(idx);
            if (Notes.Count == 0) Notes.Add(NewNote());
        }
        finally { _rearrangingNotes = false; }
        if (wasSelected || SelectedNote == null) SelectedNote = Notes[Math.Min(idx, Notes.Count - 1)];
        SyncBody();
        if (note.IsBlank) return; // nothing worth putting back
        Toasts.Deleted($"Deleted the note “{TextUtil.Truncate(note.DisplayTitle, 40)}”", () =>
        {
            if (!IsActive || IsPrompt || Notes.Contains(note)) return; // only while this entry is still open
            _rearrangingNotes = true;
            try
            {
                // The blank note that stood in for the last one goes again.
                if (Notes.Count == 1 && Notes[0].IsBlank) Notes.Clear();
                Notes.Insert(Math.Min(idx, Notes.Count), note);
            }
            finally { _rearrangingNotes = false; }
            SelectedNote = note;
            SyncBody();
        });
    }

    [RelayCommand]
    void ReorderNotes(ReorderArgs? args)
    {
        if (args?.Item is not NoteItem moved || args.Target is not NoteItem target || moved == target) return;
        var selected = SelectedNote;
        _rearrangingNotes = true;
        try
        {
            Notes.Remove(moved);
            int to = Notes.IndexOf(target) + (args.After ? 1 : 0);
            Notes.Insert(Math.Clamp(to, 0, Notes.Count), moved);
        }
        finally { _rearrangingNotes = false; }
        SelectedNote = selected ?? moved;
        SyncBody();
    }

    public IReadOnlyList<string> FieldSuggestions => Entry.Kind switch
    {
        EntryKinds.Character => ["Age", "Height", "Species", "Pronouns", "Occupation", "Affiliation", "Voice", "Likes", "Dislikes", "Signature item", "Theme song"],
        EntryKinds.Prop => ["Rarity", "Weight", "Value", "Owner", "Origin", "Abilities"],
        EntryKinds.Location => ["Climate", "Population", "Ruler", "Landmarks", "Dangers", "Sounds & smells"],
        EntryKinds.Narrative => ["Act", "Chapter", "POV", "Stakes", "Twist", "Outcome"],
        EntryKinds.Style => ["Palette", "Lighting", "Line work", "Texture", "References"],
        _ when Kind.Fields is { Count: > 0 } own => own.Select(f => f.Label).Concat(["Source", "Idea", "Question"]).Distinct().ToList(),
        _ => ["Source", "Due", "Idea", "Question"],
    };

    public IMenuProvider TemplateMenuSource => new LazyMenu(TemplateMenu);
    public IMenuProvider PromptMenuSource => new LazyMenu(PromptMenu);
    public IMenuProvider StampMenuSource => new LazyMenu(StampMenu);

    public IEnumerable<MenuEntry> TemplateMenu()
    {
        var templates = Ledger.GetFieldTemplates(Entry.Kind);
        foreach (var t in templates)
        {
            var template = t;
            yield return MenuEntry.Item($"Apply “{t.Name}”", t.IsBuiltIn ? "" : "", () => ApplyTemplate(template));
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Save fields as template…", "", SaveAsTemplateAsync);
        var custom = templates.Where(t => !t.IsBuiltIn).ToList();
        if (custom.Count > 0)
            yield return MenuEntry.Sub("Delete template", "", custom.Select(t => MenuEntry.Item(t.Name, "", () =>
                AppServices.Try(() => Ledger.DeleteFieldTemplate(t.Id), "Could not delete the template"), danger: true)));
    }

    void ApplyTemplate(FieldTemplate t)
    {
        int added = 0;
        foreach (var def in BuiltInTemplates.Parse(t))
        {
            if (Fields.Any(f => string.Equals(f.Label.Trim(), def.Label, StringComparison.OrdinalIgnoreCase))) continue;
            Fields.Add(new FieldItem { Label = def.Label, Value = def.Value, IsMultiline = def.IsMultiline, Changed = MarkDirty });
            added++;
        }
        if (added > 0) MarkDirty();
        Toasts.Info(added == 0 ? "All template fields already exist" : $"Added {added} field{(added == 1 ? "" : "s")}");
    }

    async Task SaveAsTemplateAsync()
    {
        var name = await Dialogs.PromptAsync("Save as template", $"Template name (for {Kind.Plural.ToLowerInvariant()})", "", "e.g. Villain sheet");
        if (name == null) return;
        if (AppServices.Try(() => Ledger.SaveFieldTemplate(Entry.Kind, name, Fields.Select(f => new FieldDef(f.Label, f.IsMultiline))), "Could not save the template"))
            Toasts.Success($"Saved template “{name}”");
    }

    // ---- character tools ----------------------------------------------------------------------

    [RelayCommand]
    void GenerateNames()
    {
        NameIdeas.Clear();
        for (int i = 0; i < 5; i++) NameIdeas.Add(NameGenerator.Generate(NameStyle, withSurname: IsCharacter));
    }

    partial void OnNameStyleChanged(string value) => GenerateNames();

    [RelayCommand] void UseName(string n) => TitleText = n;

    [RelayCommand]
    void RollSparks()
    {
        Sparks.Clear();
        foreach (var c in Inspiration.Categories) Sparks.Add(new InspirationRoll { Category = c, Value = Inspiration.Roll(c) });
    }

    [RelayCommand] void RerollSpark(InspirationRoll r) => r.Value = Inspiration.Roll(r.Category);

    [RelayCommand]
    void AddSpark(InspirationRoll r)
    {
        var existing = Fields.FirstOrDefault(f => string.Equals(f.Label, r.Category, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
            existing.Value = string.IsNullOrWhiteSpace(existing.Value) ? r.Value : existing.Value.TrimEnd() + "; " + r.Value;
        else
            Fields.Add(new FieldItem { Label = r.Category, Value = r.Value, Changed = MarkDirty });
        MarkDirty();
        UpdateTabCounts();
    }

    [RelayCommand]
    void CopyBio()
    {
        Flush();
        Shell.CopyText(PromptTools.ComposeBio(Entry, CurrentFields()), "Bio copied as Markdown");
    }

    IReadOnlyList<EntryField> CurrentFields() =>
        Fields.Select((f, i) => new EntryField { Label = f.Label, Value = f.Value, IsMultiline = f.IsMultiline, SortOrder = i }).ToList();

    public IEnumerable<MenuEntry> PromptMenu()
    {
        yield return MenuEntry.Item("Create prompt from details", "", () => CreatePromptFromFields(null));
        var styles = Entry.ProjectId != null ? Ledger.GetProjectEntries(Entry.ProjectId, EntryKinds.Style) : [];
        if (styles.Count > 0)
            yield return MenuEntry.Sub("…using a style", "", styles.Select(s => MenuEntry.Item(s.Title, "", () => CreatePromptFromFields(s))));
        yield return MenuEntry.Item("Copy prompt from details", "", () =>
            Shell.CopyText(PromptTools.BuildFromFields(Entry, CurrentFields()), "Prompt copied"));
        yield return MenuEntry.Item("Blank prompt", "", () => CreatePrompt("", null));
    }

    void CreatePromptFromFields(Entry? style)
    {
        Flush();
        string? keywords = null;
        if (style != null)
        {
            var sf = Ledger.GetFields(style.Id);
            keywords = sf.FirstOrDefault(f => f.Label.Contains("keyword", StringComparison.OrdinalIgnoreCase) && !f.Label.Contains("negative", StringComparison.OrdinalIgnoreCase))?.Value;
            if (string.IsNullOrWhiteSpace(keywords)) keywords = style.Summary;
        }
        var text = PromptTools.BuildFromFields(Entry, CurrentFields(), keywords);
        string? negative = style == null ? null : Ledger.GetFields(style.Id).FirstOrDefault(f => f.Label.Contains("negative", StringComparison.OrdinalIgnoreCase))?.Value;
        CreatePrompt(text, negative, style?.Title);
    }

    void CreatePrompt(string text, string? negative, string? styleName = null)
    {
        var title = styleName == null ? $"{Entry.Title} — prompt" : $"{Entry.Title} — {styleName}";
        Entry? p = null;
        if (!AppServices.Try(() => p = Ledger.CreateEntry(Entry.ProjectId, EntryKinds.Prompt, title, parentId: Entry.Id, body: text, applyDefaultTemplate: false), "Could not create the prompt") || p == null)
            return;
        if (!string.IsNullOrWhiteSpace(negative))
        {
            p.PropsJson = Json.Write(new PromptProps { Negative = negative });
            AppServices.Try(() => Ledger.SaveEntry(p), "Could not save the prompt");
        }
        var created = p;
        Reveal("prompts");
        Toasts.Show($"Created “{created.Title}”", ToastKind.Success, "Open", () => Main.OpenEntry(created.Id));
    }

    // ---- prompt editing --------------------------------------------------------------------------

    void SyncVariables()
    {
        var names = PromptTools.Variables(Body);
        var old = Variables.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);
        Variables.Clear();
        foreach (var n in names)
            Variables.Add(new VariableItem { Name = n, Value = old.GetValueOrDefault(n) ?? "", Changed = UpdateComposed });
    }

    void UpdateComposed()
    {
        if (!IsPrompt) return;
        var values = Variables.Where(v => !string.IsNullOrWhiteSpace(v.Value)).ToDictionary(v => v.Name, v => v.Value);
        var filled = PromptTools.Fill(Body, values);
        ComposedPrompt = PromptTools.Compose(filled, new PromptProps { Negative = Negative, Model = Model, Parameters = Parameters, Seed = Seed });
    }

    [RelayCommand]
    void CopyPrompt()
    {
        Flush();
        var values = Variables.Where(v => !string.IsNullOrWhiteSpace(v.Value)).ToDictionary(v => v.Name, v => v.Value);
        var text = PromptTools.Fill(Body, values).Trim();
        if (!string.IsNullOrWhiteSpace(Parameters)) text += " " + Parameters.Trim();
        Shell.CopyText(text, "Prompt copied");
        AppServices.Try(() => Ledger.MarkPromptUsed(Entry.Id), "Could not update usage");
        Uses++;
        LastUsedAt = Clock.NowMs();
    }

    [RelayCommand] void CopyComposed() { Shell.CopyText(ComposedPrompt, "Prompt with settings copied"); AppServices.Try(() => Ledger.MarkPromptUsed(Entry.Id), "Could not update usage"); Uses++; }
    [RelayCommand] void CopyNegative() => Shell.CopyText(Negative, "Negative prompt copied");
    [RelayCommand] void OpenParent() { if (ParentEntry != null) Main.OpenEntry(ParentEntry.Id); }

    // ---- tags & stamps -------------------------------------------------------------------------------

    [RelayCommand]
    void AddTag(string? name)
    {
        name ??= NewTag;
        if (string.IsNullOrWhiteSpace(name)) return;
        foreach (var part in name.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            AppServices.Try(() => Ledger.AddTag(Entry.Id, ItemTypes.Entry, part), "Could not add the tag");
        NewTag = "";
    }

    [RelayCommand] void RemoveTag(Tag t) => AppServices.Try(() => Ledger.RemoveTag(Entry.Id, t.Id), "Could not remove the tag");
    [RelayCommand] void OpenTag(Tag t) => Main.Navigate(new NavRoute(PageIds.Tags, t.Id));
    [RelayCommand] void RemoveStamp(Stamp s) => AppServices.Try(() => Ledger.RemoveStamp(s.Id), "Could not remove the stamp");

    public IEnumerable<MenuEntry> StampMenu() => Menus.StampSubmenu(Entry.Id, ItemTypes.Entry);

    public IReadOnlyList<string> TagSuggestions => Ledger.GetTags().Select(t => t.Name).ToList();

    // ---- connections & links ---------------------------------------------------------------------------

    [RelayCommand]
    async Task Connect()
    {
        var dlg = new PickEntryDialog($"Connect “{TextUtil.Truncate(Entry.Title, 30)}” to…", "Connect", Entry.ProjectId, Entry.Id, withLabel: true);
        if (!await Dialogs.ShowAsync(dlg) || dlg.Selected == null) return;
        var label = string.IsNullOrWhiteSpace(dlg.Label) ? null : dlg.Label.Trim();
        AppServices.Try(() => Ledger.Connect(Entry.Id, dlg.Selected.Id, label), "Could not connect");
    }

    [RelayCommand] void OpenConnection(ConnectionView c) => Main.OpenEntry(c.OtherId);
    [RelayCommand] void Disconnect(ConnectionView c) => AppServices.Try(() => Ledger.Disconnect(c.Id), "Could not remove the connection");

    [RelayCommand]
    async Task EditConnectionLabel(ConnectionView c)
    {
        var label = await Dialogs.PromptAsync("Connection label", $"How does it relate to “{c.OtherTitle}”?", c.Label, "e.g. rival of");
        if (label != null) AppServices.Try(() => Ledger.UpdateConnectionLabel(c.Id, label), "Could not rename the connection");
    }

    [RelayCommand] void OpenBacklink(Backlink b) => Main.OpenEntry(b.Source.Id);

    [RelayCommand]
    async Task OpenOutLink(OutLink l)
    {
        if (l.Resolved != null) Main.OpenEntry(l.Resolved.Id);
        else await Main.OpenLinkAsync(l.Target, Entry.ProjectId);
    }

    [RelayCommand] void OpenChild(EntryCard c) => Main.OpenEntry(c.Id);

    // ---- history ------------------------------------------------------------------------------------------

    [RelayCommand]
    async Task Snapshot()
    {
        Flush();
        var note = await Dialogs.PromptAsync("Save a snapshot", "Note (what changed?)", "", "e.g. Before rewriting the backstory", "Save snapshot");
        if (note == null) return;
        var fresh = Ledger.GetEntry(Entry.Id);
        if (fresh == null) return;
        if (AppServices.Try(() => Ledger.CreateRevision(fresh, Ledger.GetFields(fresh.Id), note), "Could not save the snapshot"))
        {
            LoadRevisions();
            Toasts.Success("Snapshot saved");
        }
    }

    [RelayCommand]
    async Task RestoreRevision(Revision? r)
    {
        r ??= SelectedRevision;
        if (r == null) return;
        if (!await Dialogs.ConfirmAsync("Restore this version?",
                $"The entry will be replaced with the version from {Clock.ToLocal(r.CreatedAt):g}. The current version is saved to History first.", "Restore"))
            return;
        Flush();
        var fresh = Ledger.GetEntry(Entry.Id);
        if (fresh == null) return;
        try
        {
            Ledger.CreateRevision(fresh, Ledger.GetFields(fresh.Id), "Before restore");
            fresh.Summary = r.Summary;
            fresh.Body = r.Body;
            fresh.PropsJson = r.PropsJson;
            var fields = Ledger.RevisionFields(r).Select((f, i) => new EntryField
            {
                EntryId = fresh.Id, Label = f.Label, Value = f.Value, IsMultiline = f.IsMultiline, SortOrder = i,
            }).ToList();
            Ledger.SaveEntry(fresh, fields);
            if (!string.IsNullOrWhiteSpace(r.Title) && r.Title != fresh.Title) Ledger.RenameEntry(fresh, r.Title);
            Entry = Ledger.GetEntry(Entry.Id) ?? fresh;
            LoadEditable();
            LoadMeta();
            LoadRevisions();
            Toasts.Success("Version restored");
        }
        catch (Exception ex)
        {
            Log.Error("Restore failed", ex);
            Toasts.Error($"Restore failed: {ex.Message}");
        }
    }

    [RelayCommand]
    void DeleteRevision(Revision r)
    {
        if (AppServices.Try(() => Ledger.DeleteRevision(r.Id), "Could not delete the snapshot")) LoadRevisions();
    }

    // ---- misc actions -----------------------------------------------------------------------------------------

    [RelayCommand] void SetRating(string n) => Rating = int.TryParse(n, out var r) ? (Rating == r ? 0 : r) : 0;
    [RelayCommand] void TogglePin() => IsPinned = !IsPinned;
    [RelayCommand] void ToggleSidePanel() => SidePanelToggle = !SidePanelToggle;
    [RelayCommand] void SetNotesMode(string mode) => NotesMode = mode;
    [RelayCommand] async Task Move() { Flush(); await EntryActions.MoveAsync(Entry); }
    [RelayCommand] void Discard() { Flush(); EntryActions.Discard(Entry); }
    [RelayCommand] void Duplicate() { Flush(); if (EntryActions.Duplicate(Entry) is { } copy) Main.OpenEntry(copy.Id); }
    [RelayCommand] void OpenFolder() => Shell.Reveal(Ledger.EntryDir(Entry));
    [RelayCommand] void OpenMarkdown() { Flush(); Shell.Open(Ledger.EntryMarkdownPath(Entry)); }
    [RelayCommand] void CopyLink() => Shell.CopyText($"[[{Entry.Title}]]", "Link copied");
    [RelayCommand] void OpenProject() { if (Project != null) Main.OpenProject(Project.Id); }

    public IEnumerable<MenuEntry> BuildMenu()
    {
        yield return MenuEntry.Item("Copy [[link]]", "", CopyLink);
        yield return MenuEntry.Item("Duplicate", "", Duplicate);
        yield return MenuEntry.Async("Move to…", "", Move);
        if (!IsPrompt && Tabs.All(x => x.Id != StoryboardTabId))
            yield return MenuEntry.Item("Start a storyboard", "\uE8B2", StartStoryboard);
        yield return MenuEntry.Sub("Stamp", "", StampMenu());
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Open folder", "", OpenFolder);
        yield return MenuEntry.Item("Open Markdown file", "", OpenMarkdown);
        yield return MenuEntry.Item("Rescan folder for new files", "", () =>
        {
            var r = Ledger.RescanFolder(AssetOwner.Of(Entry));
            Toasts.Info($"Rescan: {r.Added} new, {r.Missing} missing");
        });
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard", "", Discard, danger: true);
    }

    void StartStoryboard()
    {
        _storyboardShown = true;
        var keep = Tab;
        Tabs.Clear();
        foreach (var t in BuildTabs()) Tabs.Add(t);
        UpdateTabCounts();
        Tab = Tabs.Any(x => x.Id == StoryboardTabId) ? StoryboardTabId : keep;
    }

    string? ResolveImage(string target)
    {
        var name = target.Replace('\\', '/').Trim();
        foreach (var a in Gallery.AllItems)
            if (string.Equals(a.Asset.FileName, Path.GetFileName(name), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Asset.FileRel, name, StringComparison.OrdinalIgnoreCase))
                return a.Path;
        try
        {
            var candidate = Path.GetFullPath(Path.Combine(Ledger.EntryDir(Entry), Vault.Native(name)));
            if (File.Exists(candidate) && AssetKinds.IsImagePath(candidate)) return candidate;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        return null;
    }

    // ---- drop -------------------------------------------------------------------------------------------

    public override string? DropHint => IsStoryboardTab
        ? "Drop pictures to add them as panels"
        : $"Drop files to add them to “{TextUtil.Truncate(Entry.Title, 40)}”";

    public override async Task AcceptFilesAsync(IReadOnlyList<string> paths)
    {
        if (IsStoryboardTab)
        {
            var pictures = paths.Where(AssetKinds.IsImagePath).ToList();
            var others = paths.Where(p => !AssetKinds.IsImagePath(p)).ToList();
            if (pictures.Count > 0) await Storyboard.AcceptFilesAsync(pictures);
            if (others.Count > 0)
            {
                var added = await Main.ImportAsync(AssetOwner.Of(Entry), others, quiet: true);
                if (added.Count > 0)
                    Toasts.Show(added.Count == 1 ? $"“{added[0].FileName}” is not a picture: added it to the gallery" : $"{added.Count} files are not pictures: added them to the gallery",
                        ToastKind.Info, "Show", () => Reveal("gallery"));
            }
            UpdateTabCounts();
            return;
        }
        var collection = Tab == "gallery" ? Gallery.TargetCollection : null;
        await Main.ImportAsync(AssetOwner.Of(Entry), paths, collection);
        if (Tab != "gallery" && Tab != "notes") Reveal("gallery");
    }
}
