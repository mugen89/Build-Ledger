using System.Collections.ObjectModel;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

/// <summary>A card of the story outline as shown in lanes, on boards and in the tray.</summary>
public sealed partial class StoryCardItem : ObservableObject, IDragPayload, IMenuProvider
{
    public StoryCardItem(StoryCard card, string laneTitle)
    {
        Card = card;
        LaneTitle = laneTitle;
    }

    public StoryCard Card { get; }
    public string Id => Card.Id;
    public string Title => Card.Title;
    public string Text => Card.Text;
    public string Kind => Card.Kind;
    public CardKindInfo KindInfo => StoryCardKinds.Get(Card.Kind);
    public string KindName => KindInfo.Name;
    public string Glyph => KindInfo.Glyph;
    public string Color => string.IsNullOrWhiteSpace(Card.Color) ? KindInfo.Color : Card.Color;
    public string LaneTitle { get; }
    public string DisplayTitle => string.IsNullOrWhiteSpace(Card.Title) ? KindName : Card.Title;
    public string Snippet => TextUtil.Truncate(StoryTools.StripLinks(Card.Text).Replace("\r", "").Replace('\n', ' ').Trim(), 160);
    public bool HasEntry => Card.EntryId != null;
    public StatusInfo Status => Statuses.Get(Card.Status);
    /// <summary>Statuses other than the default "idea" get a dot on the card.</summary>
    public bool ShowStatus => Card.Status != Statuses.Idea;

    [ObservableProperty] bool isSelected;

    /// <summary>Connections leaving this card: the options of a choice, or what follows.</summary>
    [ObservableProperty] int optionCount;
    public bool HasOptions => OptionCount > 0;
    partial void OnOptionCountChanged(int value) => OnPropertyChanged(nameof(HasOptions));

    /// <summary>Raises change notifications after <see cref="Card"/> was edited in place.</summary>
    public void Refresh()
    {
        var selected = IsSelected;
        OnPropertyChanged(string.Empty);
        IsSelected = selected;
    }

    public string? DragFilePath => null;
    public string? DragText => string.IsNullOrWhiteSpace(Card.Text) ? DisplayTitle : $"{DisplayTitle}\n{Card.Text.Trim()}";
    public IEnumerable<MenuEntry> BuildMenu() => StoryActions.Menu(this);
}

/// <summary>Story card operations shared by the outline, the flow and ordinary boards.</summary>
public static class StoryActions
{
    static Ledger Ledger => AppServices.Ledger;
    static ToastService Toasts => AppServices.Toasts;

    public static IEnumerable<MenuEntry> Menu(StoryCardItem item, Action? open = null)
    {
        var card = item.Card;
        yield return MenuEntry.Item("Open", "", open ?? (() => OpenInStory(card)), "Enter");
        yield return MenuEntry.Sub("Kind", item.Glyph, StoryCardKinds.All.Select(k =>
            MenuEntry.Item(k.Name, k.Glyph, () => SetKind(card, k.Id), isChecked: k.Id == card.Kind)));
        yield return MenuEntry.Sub("Status", "", Menus.StatusSubmenu(card.Status, s => SetStatus(card, s)));
        var lanes = Ledger.GetLanes(card.ProjectId);
        if (lanes.Count > 0)
            yield return MenuEntry.Sub("Move to lane", "", lanes
                .Select(l => MenuEntry.Item(l.Title, null, () => MoveToLane(card, l.Id), isChecked: l.Id == card.LaneId))
                .Append(MenuEntry.Item("Unsorted", null, () => MoveToLane(card, null), isChecked: card.LaneId == null)));
        yield return MenuEntry.Sub("Color", "",
            new[] { MenuEntry.Item("Color of its kind", null, () => SetColor(card, ""), isChecked: string.IsNullOrEmpty(card.Color)) }
                .Concat(Palette.Colors.Select(c => new MenuEntry
                {
                    Header = c, Glyph = "", IsChecked = string.Equals(c, card.Color, StringComparison.OrdinalIgnoreCase),
                    Command = new RelayCommand(() => SetColor(card, c)),
                })));
        yield return MenuEntry.Separator;
        if (card.EntryId != null && Ledger.GetEntry(card.EntryId) is { IsDiscarded: false } entry)
            yield return MenuEntry.Item("Open its entry", "", () => AppServices.Main.OpenEntry(entry.Id));
        else
            yield return MenuEntry.Item("Turn into an entry", "", () => Promote(card));
        yield return MenuEntry.Item("Duplicate", "", () => Duplicate(card));
        yield return MenuEntry.Item("Copy text", "", () => Shell.CopyText(item.DragText));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Delete card", "", () => Delete(card), "Del", danger: true);
    }

    static StoryCard? Fresh(StoryCard card) => Ledger.GetCard(card.Id);

    public static void SetKind(StoryCard card, string kind)
    {
        if (Fresh(card) is not { } c) return;
        c.Kind = kind;
        AppServices.Try(() => Ledger.SaveCard(c), "Could not change the kind");
    }

    public static void SetStatus(StoryCard card, string status)
    {
        if (Fresh(card) is not { } c) return;
        c.Status = status;
        AppServices.Try(() => Ledger.SaveCard(c), "Could not change the status");
    }

    public static void SetColor(StoryCard card, string color)
    {
        if (Fresh(card) is not { } c) return;
        c.Color = color;
        AppServices.Try(() => Ledger.SaveCard(c), "Could not change the color");
    }

    public static void MoveToLane(StoryCard card, string? laneId) =>
        AppServices.Try(() => Ledger.MoveCard(card.Id, laneId, int.MaxValue), "Could not move the card");

    public static Entry? Promote(StoryCard card)
    {
        Entry? entry = null;
        if (!AppServices.Try(() => entry = Ledger.PromoteCard(card.Id), "Could not create the entry") || entry == null) return null;
        var e = entry;
        Toasts.Show($"Created the narrative entry “{e.Title}”", ToastKind.Success, "Open", () => AppServices.Main.OpenEntry(e.Id));
        return e;
    }

    public static StoryCard? Duplicate(StoryCard card)
    {
        StoryCard? copy = null;
        AppServices.Try(() => copy = Ledger.DuplicateCard(card.Id), "Could not duplicate the card");
        return copy;
    }

    public static void Delete(StoryCard card)
    {
        Ledger.CardBackup? backup = null;
        if (!AppServices.Try(() => backup = Ledger.DeleteCard(card.Id), "Could not delete the card") || backup == null) return;
        var b = backup;
        var title = string.IsNullOrWhiteSpace(card.Title) ? StoryCardKinds.Get(card.Kind).Name : card.Title;
        Toasts.Deleted($"Deleted “{TextUtil.Truncate(title, 40)}”", () => AppServices.Try(() => Ledger.RestoreCard(b), "Could not bring the card back"));
    }

    /// <summary>Shows the card in its project's Story tab.</summary>
    public static void OpenInStory(StoryCard card)
    {
        if (AppServices.Main.CurrentPage is ProjectViewModel pv && pv.Project.Id == card.ProjectId)
        {
            pv.ShowStoryCard(card.Id);
            return;
        }
        ProjectViewModel.PendingStoryCard = card.Id;
        AppServices.Main.Navigate(new NavRoute(PageIds.Project, card.ProjectId, ProjectViewModel.StoryTab));
    }
}

/// <summary>A lane (act, chapter, route) of the outline, or the "Unsorted" pile.</summary>
public sealed partial class StoryLaneItem : ObservableObject, IMenuProvider
{
    readonly StoryViewModel _owner;
    bool _loading;

    public StoryLaneItem(StoryViewModel owner, StoryLane? lane)
    {
        _owner = owner;
        Update(lane);
    }

    public StoryLane? Lane { get; private set; }
    public string Key => Lane?.Id ?? "";
    public string? LaneId => Lane?.Id;
    public bool IsUnsorted => Lane == null;
    public ObservableCollection<StoryCardItem> Cards { get; } = [];

    [ObservableProperty] string title = "";
    [ObservableProperty] string color = "";
    [ObservableProperty] int count;
    [ObservableProperty] string quickTitle = "";

    public void Update(StoryLane? lane)
    {
        Lane = lane;
        _loading = true;
        Title = lane?.Title ?? "Unsorted";
        Color = string.IsNullOrWhiteSpace(lane?.Color) ? "#94A3B8" : lane!.Color;
        _loading = false;
    }

    partial void OnTitleChanged(string value)
    {
        if (_loading || Lane == null) return;
        if (string.IsNullOrWhiteSpace(value))
        {
            _loading = true;
            Title = Lane.Title;
            _loading = false;
            return;
        }
        if (value.Trim() != Lane.Title) _owner.RenameLane(this, value.Trim());
    }

    [RelayCommand(CanExecute = nameof(CanDrop))]
    void Drop(object? item) => _owner.DropOnLane(this, item, null);

    bool CanDrop(object? item) => _owner.CanDropOnLane(item);

    public IEnumerable<MenuEntry> BuildMenu() => _owner.LaneMenu(this);
}

/// <summary>A connection between two cards, seen from the card in the inspector.</summary>
public sealed partial class StoryLinkItem : ObservableObject
{
    readonly StoryViewModel _owner;
    bool _loading = true;

    public StoryLinkItem(StoryViewModel owner, ConnectionView c, StoryCard? other)
    {
        _owner = owner;
        ConnectionId = c.Id;
        OtherId = c.OtherId;
        IsOutgoing = c.IsOutgoing;
        var kind = StoryCardKinds.Get(other?.Kind);
        OtherTitle = other == null ? c.OtherTitle : string.IsNullOrWhiteSpace(other.Title) ? kind.Name : other.Title;
        Glyph = kind.Glyph;
        Color = string.IsNullOrWhiteSpace(other?.Color) ? kind.Color : other!.Color;
        label = c.Label;
        _loading = false;
    }

    public string ConnectionId { get; }
    public string OtherId { get; }
    public string OtherTitle { get; }
    public string Glyph { get; }
    public string Color { get; }
    public bool IsOutgoing { get; }
    [ObservableProperty] string label;

    partial void OnLabelChanged(string value)
    {
        if (!_loading) _owner.SaveLinkLabel(this, value);
    }
}

/// <summary>Something the brainstorm tools came up with, waiting to become a card (or be thrown away).</summary>
public sealed class IdeaItem(string text, string source, string glyph, string kind) : IDragPayload
{
    public string Text { get; } = text;
    public string Source { get; } = source;
    public string Glyph { get; } = glyph;
    public string Kind { get; } = kind;
    public string Color => StoryCardKinds.Get(Kind).Color;
    public string? DragFilePath => null;
    public string? DragText => Text;
}

/// <summary>
/// The Story tab of a project: an outline of lanes and cards (beats, scenes, choices, endings…), the same cards on
/// a flow board where connections are the choices, a card inspector, and brainstorm tools (question decks,
/// "what if", twist dice, brain dump, prompts for an AI chat).
/// </summary>
public sealed partial class StoryViewModel : ObservableObject
{
    public const string OutlineView = "outline";
    public const string FlowView = "flow";
    public const string CardPanel = "card";
    public const string IdeasPanel = "ideas";

    static Ledger Ledger => AppServices.Ledger;
    static ToastService Toasts => AppServices.Toasts;

    readonly DispatcherTimer _saveTimer;
    readonly DispatcherTimer _reloadTimer;
    readonly Random _rng = new();
    string? _quietId;
    DateTime _quietUntil;
    string? _editId;
    StoryCard? _lastSaved;
    bool _dirty;
    bool _loadingEditor;
    string? _lastQuestion;
    List<string> _characters = [], _locations = [], _props = [];
    List<StoryCard> _cards = [];

    public StoryViewModel(Project project)
    {
        Project = project;
        view = AppServices.Settings.StoryView == FlowView ? FlowView : OutlineView;
        isPanelOpen = AppServices.Settings.StoryBrainstormOpen;
        deck = Decks[0];
        twistTable = TwistTables[0];
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) => SaveEditor();
        _reloadTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) };
        _reloadTimer.Tick += (_, _) =>
        {
            _reloadTimer.Stop();
            Reload();
        };
        foreach (var k in StoryCardKinds.All) KindOptions.Add(new OptionItem(k.Id, k.Name, k.Glyph, k.Color));
        foreach (var s in Statuses.All) StatusOptions.Add(new OptionItem(s.Id, s.Name, null, s.Color));
        Ideas.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasIdeas));
    }

    public Project Project { get; private set; }

    /// <summary>Asks the view to put the caret in the card title (a card was just created).</summary>
    public event Action? FocusTitleRequested;

    // ------------------------------------------------------------------ outline / flow

    [ObservableProperty] string view;
    public bool IsOutline => View == OutlineView;
    public bool IsFlow => View == FlowView;
    [ObservableProperty] BoardViewModel? flow;

    public ObservableCollection<StoryLaneItem> Lanes { get; } = [];
    [ObservableProperty] bool isEmpty;
    [ObservableProperty] int cardCount;
    [ObservableProperty] int laneCount;
    [ObservableProperty] string summary = "";
    public IReadOnlyList<StoryTemplate> Templates => StoryTools.Templates;
    public IMenuProvider TemplateMenuSource => new LazyMenu(TemplateMenu);
    public IMenuProvider AiMenuSource => new LazyMenu(AiMenu);

    partial void OnViewChanged(string value)
    {
        OnPropertyChanged(nameof(IsOutline));
        OnPropertyChanged(nameof(IsFlow));
        AppServices.Settings.StoryView = value;
        AppServices.SaveSettings();
        if (IsFlow) EnsureFlow();
        else Flow?.SavePositions();
    }

    [RelayCommand] void SetView(string id) => View = id == FlowView ? FlowView : OutlineView;

    void EnsureFlow()
    {
        if (Flow == null)
        {
            var board = new BoardViewModel(Project, BoardKinds.Story);
            board.CardOpened += OnFlowCardOpened;
            Flow = board;
        }
        Flow.Reload();
    }

    void OnFlowCardOpened(StoryCardItem card)
    {
        var item = FindItem(card.Id);
        if (item == null)
        {
            Reload();
            item = FindItem(card.Id);
        }
        if (item == null) return;
        Selected = item;
        PanelTab = CardPanel;
        IsPanelOpen = true;
        if (string.IsNullOrWhiteSpace(item.Title) || item.Title == "New beat") FocusTitleRequested?.Invoke();
    }

    public void Reload()
    {
        _reloadTimer.Stop();
        if (Ledger.GetProject(Project.Id) is { } p) Project = p;
        var lanes = Ledger.GetLanes(Project.Id);
        _cards = Ledger.GetCards(Project.Id).ToList();
        var outgoing = Ledger.GetConnectionsAmong(_cards.Select(c => c.Id).ToList())
            .GroupBy(c => c.FromId).ToDictionary(g => g.Key, g => g.Count());
        var laneIds = lanes.Select(l => l.Id).ToHashSet();
        var selectedId = Selected?.Id;

        var existing = Lanes.ToDictionary(l => l.Key);
        var desired = new List<StoryLaneItem>();
        StoryLaneItem Sync(StoryLane? lane, IEnumerable<StoryCard> cards)
        {
            if (!existing.TryGetValue(lane?.Id ?? "", out var item)) item = new StoryLaneItem(this, lane);
            else item.Update(lane);
            item.Cards.Clear();
            foreach (var c in cards.OrderBy(c => c.SortOrder).ThenBy(c => c.CreatedAt))
                item.Cards.Add(new StoryCardItem(c, item.Title) { OptionCount = outgoing.GetValueOrDefault(c.Id), IsSelected = c.Id == selectedId });
            item.Count = item.Cards.Count;
            desired.Add(item);
            return item;
        }
        var unsorted = _cards.Where(c => c.LaneId == null || !laneIds.Contains(c.LaneId)).ToList();
        if (unsorted.Count > 0) Sync(null, unsorted);
        foreach (var lane in lanes) Sync(lane, _cards.Where(c => c.LaneId == lane.Id));
        for (int i = 0; i < desired.Count; i++)
        {
            int at = Lanes.IndexOf(desired[i]);
            if (at == i) continue;
            if (at >= 0) Lanes.Move(at, i);
            else Lanes.Insert(i, desired[i]);
        }
        while (Lanes.Count > desired.Count) Lanes.RemoveAt(Lanes.Count - 1);

        CardCount = _cards.Count;
        LaneCount = lanes.Count;
        IsEmpty = lanes.Count == 0 && _cards.Count == 0;
        Summary = BuildSummary(_cards);
        LoadLaneOptions();
        LoadEntityNames();

        Selected = selectedId == null ? null : FindItem(selectedId);
        LoadLinks();
        if (IsFlow) EnsureFlow();
    }

    static string BuildSummary(IReadOnlyList<StoryCard> cards)
    {
        if (cards.Count == 0) return "";
        var parts = new List<string> { cards.Count == 1 ? "1 card" : $"{cards.Count} cards" };
        void Add(string kind, string one, string many)
        {
            int n = cards.Count(c => c.Kind == kind);
            if (n > 0) parts.Add(n == 1 ? one : $"{n} {many}");
        }
        Add(StoryCardKinds.Scene, "1 scene", "scenes");
        Add(StoryCardKinds.Choice, "1 choice", "choices");
        Add(StoryCardKinds.Ending, "1 ending", "endings");
        Add(StoryCardKinds.Question, "1 open question", "open questions");
        return string.Join(" · ", parts);
    }

    void LoadEntityNames()
    {
        var entries = Ledger.GetProjectEntries(Project.Id);
        _characters = entries.Where(e => e.Kind == EntryKinds.Character).Select(e => e.Title).ToList();
        _locations = entries.Where(e => e.Kind == EntryKinds.Location).Select(e => e.Title).ToList();
        _props = entries.Where(e => e.Kind == EntryKinds.Prop).Select(e => e.Title).ToList();
    }

    IEnumerable<StoryCardItem> AllItems => Lanes.SelectMany(l => l.Cards);
    StoryCardItem? FindItem(string? id) => id == null ? null : AllItems.FirstOrDefault(c => c.Id == id);
    StoryLaneItem? LaneOf(StoryCardItem item) => Lanes.FirstOrDefault(l => l.Cards.Contains(item));

    /// <summary>Changes elsewhere (other pages, the flow board, the palette) refresh the outline.</summary>
    public void OnLedgerChange(LedgerChange c)
    {
        switch (c.Kind)
        {
            case ChangeKind.Story when c.ProjectId != null && c.ProjectId != Project.Id:
                return;
            case ChangeKind.Story when c.Id != null && c.Id == _quietId && DateTime.UtcNow < _quietUntil:
                return; // our own autosave
            case ChangeKind.Story or ChangeKind.Links or ChangeKind.Entries or ChangeKind.Entry or ChangeKind.All:
                _reloadTimer.Stop();
                _reloadTimer.Start();
                break;
        }
    }

    public void Flush()
    {
        SaveEditor();
        Flow?.SavePositions();
    }

    // ------------------------------------------------------------------ lanes

    [RelayCommand]
    async Task AddLane()
    {
        var name = await AppServices.Dialogs.PromptAsync("New lane", "An act, chapter, route or branch", $"Act {ToRoman(LaneCount + 1)}",
            confirm: "Add lane");
        if (string.IsNullOrWhiteSpace(name)) return;
        var color = Palette.Colors[(LaneCount * 5 + 2) % Palette.Colors.Count];
        if (AppServices.Try(() => Ledger.CreateLane(Project.Id, name.Trim(), color), "Could not add the lane")) Reload();
    }

    static string ToRoman(int n) => n switch
    {
        1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", 10 => "X",
        _ => n.ToString(),
    };

    public void RenameLane(StoryLaneItem lane, string title)
    {
        if (lane.Lane == null) return;
        var l = lane.Lane.Clone();
        l.Title = title;
        if (AppServices.Try(() => Ledger.SaveLane(l), "Could not rename the lane")) lane.Update(l);
    }

    async Task RenameLaneAsync(StoryLaneItem lane)
    {
        if (lane.Lane == null) return;
        var name = await AppServices.Dialogs.PromptAsync("Rename lane", "Name", lane.Lane.Title, confirm: "Rename");
        if (!string.IsNullOrWhiteSpace(name)) RenameLane(lane, name.Trim());
    }

    void SetLaneColor(StoryLaneItem lane, string color)
    {
        if (lane.Lane == null) return;
        var l = lane.Lane.Clone();
        l.Color = color;
        if (AppServices.Try(() => Ledger.SaveLane(l), "Could not change the color")) Reload();
    }

    void MoveLane(StoryLaneItem lane, int delta)
    {
        var ids = Lanes.Where(l => l.Lane != null).Select(l => l.Lane!.Id).ToList();
        int i = lane.LaneId == null ? -1 : ids.IndexOf(lane.LaneId);
        int j = i + delta;
        if (i < 0 || j < 0 || j >= ids.Count) return;
        (ids[i], ids[j]) = (ids[j], ids[i]);
        if (AppServices.Try(() => Ledger.ReorderLanes(Project.Id, ids), "Could not move the lane")) Reload();
    }

    void DeleteLane(StoryLaneItem lane)
    {
        if (lane.Lane == null) return;
        var title = lane.Title;
        if (!AppServices.Try(() => Ledger.DeleteLane(lane.Lane.Id, deleteCards: false), "Could not delete the lane")) return;
        Reload();
        if (!AppServices.Settings.QuietDeletes)
            Toasts.Info(lane.Count == 0 ? $"Deleted the lane “{title}”" : $"Deleted the lane “{title}”: its cards moved to the lane before it");
    }

    async Task DeleteLaneWithCardsAsync(StoryLaneItem lane)
    {
        if (lane.Lane == null) return;
        var ok = await AppServices.Dialogs.ConfirmAsync("Delete the lane and its cards?",
            $"“{lane.Title}” and its {lane.Count} card(s) will be deleted. This cannot be undone.", "Delete", danger: true);
        if (!ok) return;
        if (AppServices.Try(() => Ledger.DeleteLane(lane.Lane.Id, deleteCards: true), "Could not delete the lane")) Reload();
    }

    public IEnumerable<MenuEntry> LaneMenu(StoryLaneItem lane)
    {
        yield return MenuEntry.Item("Add a card", "", () => AddCardTo(lane));
        if (lane.Lane == null)
        {
            yield return MenuEntry.Async("New lane…", "", AddLane);
            yield break;
        }
        yield return MenuEntry.Async("Rename…", "", () => RenameLaneAsync(lane));
        yield return MenuEntry.Sub("Color", "", Palette.Colors.Select(c => new MenuEntry
        {
            Header = c, Glyph = "", IsChecked = string.Equals(c, lane.Color, StringComparison.OrdinalIgnoreCase),
            Command = new RelayCommand(() => SetLaneColor(lane, c)),
        }));
        var named = Lanes.Where(l => l.Lane != null).ToList();
        int at = named.IndexOf(lane);
        if (at > 0) yield return MenuEntry.Item("Move left", "", () => MoveLane(lane, -1));
        if (at >= 0 && at < named.Count - 1) yield return MenuEntry.Item("Move right", "", () => MoveLane(lane, +1));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item(lane.Count == 0 ? "Delete lane" : "Delete lane, keep its cards", "", () => DeleteLane(lane));
        if (lane.Count > 0) yield return MenuEntry.Async("Delete lane and its cards…", "", () => DeleteLaneWithCardsAsync(lane), danger: true);
    }

    IEnumerable<MenuEntry> TemplateMenu() =>
        Templates.Select(t => MenuEntry.Item(t.Name, "", () => ApplyTemplate(t)));

    [RelayCommand]
    void ApplyTemplate(StoryTemplate? template)
    {
        if (template == null) return;
        IReadOnlyList<StoryLane>? created = null;
        if (!AppServices.Try(() => created = Ledger.ApplyStoryTemplate(Project.Id, template), "Could not add the template") || created == null) return;
        Reload();
        int cards = template.Lanes.Sum(l => l.Cards.Count);
        Toasts.Success(cards == 0
            ? $"Added {created.Count} lanes"
            : $"Added “{template.Name}”: {created.Count} lanes, {cards} cards to rewrite in your own words");
    }

    // ------------------------------------------------------------------ cards

    static string GuessKind(string title)
    {
        var t = title.Trim();
        if (t.EndsWith('?')) return StoryCardKinds.Question;
        foreach (var k in StoryCardKinds.All)
            if (t.StartsWith(k.Name + ":", StringComparison.OrdinalIgnoreCase)) return k.Id;
        return StoryCardKinds.Beat;
    }

    /// <summary>"Choice: open the door" → kind choice, title "open the door".</summary>
    static string StripKindPrefix(string title)
    {
        var t = title.Trim();
        foreach (var k in StoryCardKinds.All)
            if (t.StartsWith(k.Name + ":", StringComparison.OrdinalIgnoreCase)) return t[(k.Name.Length + 1)..].Trim();
        return t;
    }

    [RelayCommand]
    void QuickAdd(StoryLaneItem? lane)
    {
        if (lane == null || string.IsNullOrWhiteSpace(lane.QuickTitle)) return;
        var raw = lane.QuickTitle.Trim();
        var kind = GuessKind(raw);
        var title = StripKindPrefix(raw);
        if (!AppServices.Try(() => Ledger.CreateCard(Project.Id, lane.LaneId, kind, title.Length == 0 ? null : title), "Could not add the card")) return;
        lane.QuickTitle = "";
        Reload();
    }

    void AddCardTo(StoryLaneItem lane)
    {
        StoryCard? card = null;
        if (!AppServices.Try(() => card = Ledger.CreateCard(Project.Id, lane.LaneId, StoryCardKinds.Beat, ""), "Could not add the card") || card == null) return;
        SelectNew(card.Id);
    }

    /// <summary>A new card right after the selected one (same lane), connected from it: a branch of the story.</summary>
    [RelayCommand]
    void Branch()
    {
        var from = Selected;
        if (from == null) return;
        SaveEditor();
        var lane = LaneOf(from);
        int index = lane == null ? int.MaxValue : lane.Cards.IndexOf(from) + 1 + from.OptionCount;
        StoryCard? card = null;
        if (!AppServices.Try(() =>
            {
                card = Ledger.CreateCard(Project.Id, from.Card.LaneId, StoryCardKinds.Beat, "", index: index);
                Ledger.Connect(from.Id, card.Id, "");
            }, "Could not add the card") || card == null) return;
        SelectNew(card.Id);
    }

    void SelectNew(string cardId)
    {
        Reload();
        if (FindItem(cardId) is not { } item) return;
        Selected = item;
        PanelTab = CardPanel;
        IsPanelOpen = true;
        FocusTitleRequested?.Invoke();
    }

    public bool CanDropOnLane(object? item) => item switch
    {
        StoryCardItem s => s.Card.ProjectId == Project.Id,
        IdeaItem => true,
        ScrapItem { IsText: true } => true,
        _ => false,
    };

    /// <summary>A card (or an idea, or a text snippet) let go on a lane: at <paramref name="index"/>, or at the end.</summary>
    public void DropOnLane(StoryLaneItem lane, object? item, int? index)
    {
        switch (item)
        {
            case StoryCardItem s when s.Card.ProjectId == Project.Id:
                int at = index ?? lane.Cards.Count(c => c.Id != s.Id);
                if (AppServices.Try(() => Ledger.MoveCard(s.Id, lane.LaneId, at), "Could not move the card")) Reload();
                break;
            case IdeaItem idea:
                CreateFromIdea(idea, lane.LaneId, index);
                break;
            case ScrapItem { IsText: true } scrap:
                var text = scrap.Owner.ReadText(scrap).Trim();
                if (text.Length == 0) return;
                var lines = text.Split('\n', 2);
                var title = TextUtil.Truncate(lines[0].Trim(), 90);
                var body = lines.Length > 1 ? lines[1].Trim() : lines[0].Length > 90 ? text : null;
                if (!AppServices.Try(() => Ledger.CreateCard(Project.Id, lane.LaneId, GuessKind(title), StripKindPrefix(title), body, index),
                        "Could not add the card")) return;
                Reload();
                scrap.Owner.OfferRemoval(scrap, $"Added a card to “{lane.Title}”");
                break;
        }
    }

    [RelayCommand(CanExecute = nameof(CanMoveCard))]
    void MoveCard(ReorderArgs? args)
    {
        if (args?.Target is not StoryCardItem target || LaneOf(target) is not { } lane) return;
        var others = lane.Cards.Where(c => !ReferenceEquals(c, args.Item)).ToList();
        int index = others.IndexOf(target) + (args.After ? 1 : 0);
        DropOnLane(lane, args.Item, Math.Max(0, index));
    }

    bool CanMoveCard(ReorderArgs? args) =>
        args?.Target is StoryCardItem target && !ReferenceEquals(args.Item, target) && CanDropOnLane(args.Item);

    // ------------------------------------------------------------------ selection & inspector

    [ObservableProperty] StoryCardItem? selected;
    public bool HasSelection => Selected != null;

    partial void OnSelectedChanged(StoryCardItem? oldValue, StoryCardItem? newValue)
    {
        if (oldValue != null && !ReferenceEquals(oldValue, newValue)) oldValue.IsSelected = false;
        if (newValue != null) newValue.IsSelected = true;
        OnPropertyChanged(nameof(HasSelection));
        if (oldValue?.Id != newValue?.Id)
        {
            SaveEditor();
            LoadEditor(newValue?.Card);
            LoadLinks();
            if (newValue == null && PanelTab == CardPanel) PanelTab = IdeasPanel;
        }
        else if (newValue != null) RefreshEditor(newValue.Card);
    }

    [RelayCommand]
    void Select(StoryCardItem? item)
    {
        if (item == null) return;
        Selected = item;
        PanelTab = CardPanel;
        IsPanelOpen = true;
    }

    [RelayCommand]
    void CloseCard() => Selected = null;

    /// <summary>Selects a card from outside (the board, the palette, "Open").</summary>
    public void ShowCard(string cardId)
    {
        if (FindItem(cardId) == null) Reload();
        if (FindItem(cardId) is not { } item) return;
        Selected = item;
        PanelTab = CardPanel;
        IsPanelOpen = true;
    }

    [ObservableProperty] string editTitle = "";
    [ObservableProperty] string editText = "";
    [ObservableProperty] string editKind = StoryCardKinds.Beat;
    [ObservableProperty] string editStatus = Statuses.Idea;
    [ObservableProperty] string editLaneId = "";
    [ObservableProperty] string? editEntryTitle;
    public ObservableCollection<OptionItem> KindOptions { get; } = [];
    public ObservableCollection<OptionItem> StatusOptions { get; } = [];
    public ObservableCollection<OptionItem> LaneOptions { get; } = [];
    public CardKindInfo EditKindInfo => StoryCardKinds.Get(EditKind);
    public bool IsChoice => EditKind == StoryCardKinds.Choice;
    public string LinksCaption => IsChoice ? "OPTIONS · WHAT THE PLAYER CAN CHOOSE" : "LEADS TO";
    public bool HasEntry => EditEntryTitle != null;

    partial void OnEditTitleChanged(string value) => MarkDirty();
    partial void OnEditTextChanged(string value) => MarkDirty();
    partial void OnEditEntryTitleChanged(string? value) => OnPropertyChanged(nameof(HasEntry));

    partial void OnEditKindChanged(string value)
    {
        foreach (var k in KindOptions) k.IsSelected = k.Id == value;
        OnPropertyChanged(nameof(EditKindInfo));
        OnPropertyChanged(nameof(IsChoice));
        OnPropertyChanged(nameof(LinksCaption));
        if (_loadingEditor) return;
        MarkDirty();
        SaveEditor();
    }

    partial void OnEditStatusChanged(string value)
    {
        if (_loadingEditor) return;
        MarkDirty();
        SaveEditor();
    }

    partial void OnEditLaneIdChanged(string value)
    {
        if (_loadingEditor || _editId == null) return;
        SaveEditor();
        var id = _editId;
        var laneId = string.IsNullOrEmpty(value) ? null : value;
        if (AppServices.Try(() => Ledger.MoveCard(id, laneId, int.MaxValue), "Could not move the card")) Reload();
    }

    [RelayCommand] void SetKind(string kind) => EditKind = StoryCardKinds.IsValid(kind) ? kind : StoryCardKinds.Beat;

    void LoadLaneOptions()
    {
        var lanes = Ledger.GetLanes(Project.Id);
        var keep = EditLaneId;
        bool wasLoading = _loadingEditor;
        _loadingEditor = true;
        LaneOptions.Clear();
        foreach (var l in lanes) LaneOptions.Add(new OptionItem(l.Id, l.Title, null, string.IsNullOrWhiteSpace(l.Color) ? null : l.Color));
        LaneOptions.Add(new OptionItem("", "Unsorted"));
        EditLaneId = LaneOptions.Any(o => o.Id == keep) ? keep : "";
        _loadingEditor = wasLoading;
    }

    void LoadEditor(StoryCard? card)
    {
        _saveTimer.Stop();
        _loadingEditor = true;
        _editId = card?.Id;
        _lastSaved = card?.Clone();
        EditTitle = card?.Title ?? "";
        EditText = card?.Text ?? "";
        EditKind = card?.Kind ?? StoryCardKinds.Beat;
        EditStatus = card?.Status ?? Statuses.Idea;
        EditLaneId = card?.LaneId ?? "";
        EditEntryTitle = card?.EntryId is { } eid && Ledger.GetEntry(eid) is { IsDiscarded: false } e ? e.Title : null;
        _dirty = false;
        _loadingEditor = false;
        foreach (var k in KindOptions) k.IsSelected = k.Id == EditKind;
    }

    /// <summary>After a reload: take over changes made elsewhere (menus, the board), never the user's own unsaved typing.</summary>
    void RefreshEditor(StoryCard card)
    {
        if (_dirty || _lastSaved == null || card.Id != _lastSaved.Id) return;
        if (card.Title == _lastSaved.Title && card.Text == _lastSaved.Text && card.Kind == _lastSaved.Kind &&
            card.Status == _lastSaved.Status && card.LaneId == _lastSaved.LaneId && card.EntryId == _lastSaved.EntryId) return;
        LoadEditor(card);
    }

    void MarkDirty()
    {
        if (_loadingEditor || _editId == null) return;
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void SaveEditor()
    {
        _saveTimer.Stop();
        if (!_dirty || _editId == null) return;
        _dirty = false;
        var card = Ledger.GetCard(_editId);
        if (card == null) return;
        card.Title = EditTitle.Trim();
        card.Text = EditText;
        card.Kind = EditKind;
        card.Status = EditStatus;
        _quietId = card.Id;
        _quietUntil = DateTime.UtcNow.AddSeconds(1.5);
        if (!AppServices.Try(() => Ledger.SaveCard(card), "Could not save the card")) return;
        _lastSaved = card.Clone();
        // Show the edit right away on the outline and the flow (the reload of our own save is skipped).
        void Apply(StoryCardItem? item)
        {
            if (item == null) return;
            item.Card.Title = card.Title;
            item.Card.Text = card.Text;
            item.Card.Kind = card.Kind;
            item.Card.Status = card.Status;
            item.Refresh();
        }
        Apply(FindItem(card.Id));
        Apply(Flow?.Items.FirstOrDefault(i => i.Id == card.Id)?.StoryCard);
        Summary = BuildSummary(_cards.Select(c => c.Id == card.Id ? card : c).ToList());
    }

    [RelayCommand]
    void PromoteSelected()
    {
        if (Selected == null) return;
        SaveEditor();
        if (Ledger.GetCard(Selected.Id) is not { } card) return;
        if (card.EntryId != null && Ledger.GetEntry(card.EntryId) is { IsDiscarded: false } existing)
        {
            AppServices.Main.OpenEntry(existing.Id);
            return;
        }
        if (StoryActions.Promote(card) is { } entry) EditEntryTitle = entry.Title;
    }

    [RelayCommand]
    void DuplicateSelected()
    {
        if (Selected == null) return;
        SaveEditor();
        if (StoryActions.Duplicate(Selected.Card) is { } copy) SelectNew(copy.Id);
    }

    [RelayCommand]
    void DeleteSelected()
    {
        if (Selected == null) return;
        SaveEditor();
        var card = Selected.Card;
        Selected = null;
        StoryActions.Delete(card);
        Reload();
    }

    [RelayCommand]
    void ShowOnFlow()
    {
        var id = Selected?.Id;
        View = FlowView;
        if (id != null && Flow?.Items.FirstOrDefault(i => i.Id == id) is { } item) Flow.Spotlight(item);
    }

    // ---- links (choices) ------------------------------------------------------------

    public ObservableCollection<StoryLinkItem> LeadsTo { get; } = [];
    public ObservableCollection<StoryLinkItem> ComesFrom { get; } = [];
    [ObservableProperty] bool hasLeadsTo;
    [ObservableProperty] bool hasComesFrom;
    public IMenuProvider LinkMenuSource => new LazyMenu(LinkMenu);

    void LoadLinks()
    {
        LeadsTo.Clear();
        ComesFrom.Clear();
        if (_editId != null)
        {
            var cards = _cards.ToDictionary(c => c.Id);
            foreach (var c in Ledger.GetConnections(_editId).Where(c => c.OtherKind == ItemTypes.Card))
                (c.IsOutgoing ? LeadsTo : ComesFrom).Add(new StoryLinkItem(this, c, cards.GetValueOrDefault(c.OtherId)));
        }
        HasLeadsTo = LeadsTo.Count > 0;
        HasComesFrom = ComesFrom.Count > 0;
    }

    IEnumerable<MenuEntry> LinkMenu()
    {
        if (Selected is not { } from) yield break;
        yield return MenuEntry.Item("A new card", "", Branch);
        yield return MenuEntry.Separator;
        var linked = LeadsTo.Select(l => l.OtherId).ToHashSet();
        foreach (var lane in Lanes)
        {
            var cards = lane.Cards.Where(c => c.Id != from.Id).ToList();
            if (cards.Count == 0) continue;
            yield return MenuEntry.Sub(lane.Title, null, cards.Select(c =>
                MenuEntry.Item(TextUtil.Truncate(c.DisplayTitle, 60), c.Glyph, () => LinkTo(c), isChecked: linked.Contains(c.Id))));
        }
    }

    void LinkTo(StoryCardItem target)
    {
        if (_editId == null || target.Id == _editId) return;
        var from = _editId;
        if (AppServices.Try(() => Ledger.Connect(from, target.Id, ""), "Could not connect the cards")) Reload();
    }

    [RelayCommand]
    void Unlink(StoryLinkItem? link)
    {
        if (link == null || _editId == null) return;
        var (from, to) = link.IsOutgoing ? (_editId, link.OtherId) : (link.OtherId, _editId);
        var label = link.Label;
        if (!AppServices.Try(() => Ledger.Disconnect(link.ConnectionId), "Could not remove the connection")) return;
        Reload();
        Toasts.Deleted("Removed the connection", () => AppServices.Try(() => Ledger.Connect(from, to, label), "Could not bring it back"));
    }

    [RelayCommand]
    void OpenLinked(StoryLinkItem? link)
    {
        if (link != null) ShowCard(link.OtherId);
    }

    public void SaveLinkLabel(StoryLinkItem link, string label) =>
        AppServices.Try(() => Ledger.UpdateConnectionLabel(link.ConnectionId, label ?? ""), "Could not save the option");

    // ------------------------------------------------------------------ side panel & brainstorm

    [ObservableProperty] bool isPanelOpen;
    [ObservableProperty] string panelTab = IdeasPanel;

    partial void OnIsPanelOpenChanged(bool value)
    {
        AppServices.Settings.StoryBrainstormOpen = value;
        AppServices.SaveSettings();
    }

    [RelayCommand] void TogglePanel() => IsPanelOpen = !IsPanelOpen;

    [RelayCommand]
    void ShowIdeas()
    {
        PanelTab = IdeasPanel;
        IsPanelOpen = true;
    }

    public IReadOnlyList<string> Decks { get; } = StoryTools.DeckNames.ToList();
    public IReadOnlyList<string> TwistTables { get; } = StoryTools.Twists.Keys.ToList();
    public IReadOnlyList<StoryTools.AiRequest> AiRequests => StoryTools.AiRequests;
    [ObservableProperty] string deck;
    [ObservableProperty] string twistTable;
    [ObservableProperty] string dump = "";
    [ObservableProperty] string aiFocus = "";
    [ObservableProperty] string customRequest = "";
    public ObservableCollection<IdeaItem> Ideas { get; } = [];
    public bool HasIdeas => Ideas.Count > 0;

    void AddIdea(IdeaItem idea)
    {
        Ideas.Insert(0, idea);
        while (Ideas.Count > 24) Ideas.RemoveAt(Ideas.Count - 1);
    }

    [RelayCommand]
    void DrawQuestion()
    {
        var q = StoryTools.Draw(Deck, _rng, _lastQuestion);
        if (q.Length == 0) return;
        _lastQuestion = q;
        AddIdea(new IdeaItem(q, Deck, StoryCardKinds.Get(StoryCardKinds.Question).Glyph, StoryCardKinds.Question));
    }

    [RelayCommand]
    void RollWhatIf() =>
        AddIdea(new IdeaItem(StoryTools.WhatIf(_characters, _locations, _props, _rng), "What if…", "", StoryCardKinds.Twist));

    [RelayCommand]
    void RollTwist()
    {
        var t = StoryTools.RollTwist(TwistTable, _rng);
        if (t.Length > 0) AddIdea(new IdeaItem(t, TwistTable, "", StoryTools.TwistCardKind(TwistTable)));
    }

    [RelayCommand]
    void IdeaToCard(IdeaItem? idea)
    {
        if (idea == null) return;
        // Next to the selected card when there is one, otherwise into Unsorted.
        var sel = Selected;
        var lane = sel == null ? null : LaneOf(sel);
        CreateFromIdea(idea, lane?.LaneId, sel != null && lane != null ? lane.Cards.IndexOf(sel) + 1 : null);
    }

    void CreateFromIdea(IdeaItem idea, string? laneId, int? index)
    {
        var title = TextUtil.Truncate(idea.Text, 90);
        var body = idea.Text.Length > 90 ? idea.Text : null;
        StoryCard? card = null;
        if (!AppServices.Try(() => card = Ledger.CreateCard(Project.Id, laneId, idea.Kind, title, body, index), "Could not add the card") || card == null) return;
        Ideas.Remove(idea);
        Reload();
        var id = card.Id;
        var where = laneId == null ? "Unsorted" : Lanes.FirstOrDefault(l => l.LaneId == laneId)?.Title ?? "the outline";
        Toasts.Show($"Added a card to {where}", ToastKind.Success, "Show", () => ShowCard(id));
    }

    [RelayCommand] void CopyIdea(IdeaItem? idea) => Shell.CopyText(idea?.Text);

    [RelayCommand]
    void DismissIdea(IdeaItem? idea)
    {
        if (idea != null) Ideas.Remove(idea);
    }

    [RelayCommand] void ClearIdeas() => Ideas.Clear();

    /// <summary>Brain dump: every line becomes a card in Unsorted ("?" lines become questions, "Choice: …" a choice).</summary>
    [RelayCommand]
    void AddDump()
    {
        var lines = (Dump ?? "").Replace("\r", "").Split('\n')
            .Select(l => l.Trim().TrimStart('-', '*', '•').Trim())
            .Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return;
        if (!AppServices.Try(() =>
            {
                foreach (var l in lines)
                {
                    var title = TextUtil.Truncate(StripKindPrefix(l), 90);
                    var text = StripKindPrefix(l).Length > 90 ? StripKindPrefix(l) : null;
                    Ledger.CreateCard(Project.Id, null, GuessKind(l), title, text);
                }
            }, "Could not add the cards")) return;
        Dump = "";
        Reload();
        Toasts.Success(lines.Count == 1 ? "Added a card to Unsorted" : $"Added {lines.Count} cards to Unsorted: drag them into lanes");
    }

    [RelayCommand]
    void FocusOnSelected()
    {
        if (Selected == null) return;
        SaveEditor();
        AiFocus = string.IsNullOrWhiteSpace(Selected.Text) ? Selected.DisplayTitle : $"{Selected.DisplayTitle}: {Selected.Snippet}";
    }

    IEnumerable<MenuEntry> AiMenu()
    {
        foreach (var r in AiRequests) yield return MenuEntry.Item(r.Name, "", () => CopyPrompt(r.Instruction, r.Name));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Write your own request…", "", ShowIdeas);
    }

    [RelayCommand] void CopyForAi(StoryTools.AiRequest? request)
    {
        if (request != null) CopyPrompt(request.Instruction, request.Name);
    }

    [RelayCommand]
    void CopyCustomForAi()
    {
        if (string.IsNullOrWhiteSpace(CustomRequest))
        {
            Toasts.Info("Write what you want the AI to do first");
            return;
        }
        CopyPrompt(CustomRequest, "your request");
    }

    void CopyPrompt(string instruction, string name)
    {
        SaveEditor();
        string? prompt = null;
        if (AppServices.Try(() => prompt = Ledger.BuildStoryPrompt(Project.Id, instruction, string.IsNullOrWhiteSpace(AiFocus) ? null : AiFocus), "Could not build the prompt")
            && prompt != null)
            Shell.CopyText(prompt, $"Copied the prompt for {(name == "your request" ? name : $"“{name}”")}: paste it into your AI chat");
    }
}
