using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

/// <summary>Something on a board: an entry card, a sticky note, a picture or file, or a story card.</summary>
public sealed partial class BoardItem : ObservableObject, IMenuProvider
{
    public const double EntryWidth = 184, NoteWidth = 220, ImageWidth = 240, FileWidth = 210, CardWidth = 212;

    public BoardItem(BoardViewModel board, EntryCard card)
    {
        Board = board;
        Type = ItemTypes.Entry;
        Card = card;
        Id = card.Id;
        width = EntryWidth;
        height = EstimatedHeight(card);
    }

    /// <summary>Card height before layout measures it (cover strip + title block).</summary>
    public static double EstimatedHeight(EntryCard card) => card.HasCover ? 158 : 64;

    public BoardItem(BoardViewModel board, BoardNote note)
    {
        Board = board;
        Type = ItemTypes.BoardNote;
        Note = note;
        Id = note.Id;
        text = note.Text;
        color = string.IsNullOrEmpty(note.Color) ? BoardViewModel.NoteColors[0] : note.Color;
        width = note.Width <= 0 ? NoteWidth : note.Width;
        height = 120;
    }

    public BoardItem(BoardViewModel board, Asset asset, string path)
    {
        Board = board;
        Type = ItemTypes.Asset;
        Asset = asset;
        Path = path;
        Id = asset.Id;
        width = asset.IsImage ? ImageWidth : FileWidth;
        height = asset.IsImage ? ImageHeightFor(width) : 62;
    }

    public BoardItem(BoardViewModel board, StoryCardItem card)
    {
        Board = board;
        Type = ItemTypes.Card;
        StoryCard = card;
        Id = card.Id;
        width = CardWidth;
        height = 96;
    }

    public BoardViewModel Board { get; }
    public string Id { get; }
    /// <summary>One of <see cref="ItemTypes"/>: entry, note, asset or card.</summary>
    public string Type { get; }
    public EntryCard? Card { get; }
    public BoardNote? Note { get; }
    public Asset? Asset { get; }
    public string? Path { get; }
    public StoryCardItem? StoryCard { get; }

    public bool IsEntry => Type == ItemTypes.Entry;
    public bool IsNote => Type == ItemTypes.BoardNote;
    public bool IsAsset => Type == ItemTypes.Asset;
    public bool IsCard => Type == ItemTypes.Card;
    public bool IsImage => Asset?.IsImage == true;
    public bool IsFile => IsAsset && !IsImage;
    public bool CanResize => IsNote || IsAsset;
    public double MinWidth => IsImage ? 90 : IsNote ? 140 : 160;
    public double MaxWidth => IsImage ? 1400 : 640;

    // Files
    public string FileName => Asset?.FileName ?? "";
    public string FileCaption => Asset == null ? "" : string.IsNullOrWhiteSpace(Asset.Caption) ? Asset.FileName : Asset.Caption;
    public string FileGlyph => Asset == null ? "" : AssetKinds.Glyph(Asset.Kind);
    public string FileDetails => Asset == null ? "" : $"{System.IO.Path.GetExtension(Asset.FileName).TrimStart('.').ToUpperInvariant()} · {BytesConverter.Format(Asset.SizeBytes)}";
    public bool FileExists => Path != null && File.Exists(Path);
    public double ImageHeight => ImageHeightFor(Width);

    double ImageHeightFor(double w) =>
        Asset is { Width: > 0, Height: > 0 } a ? Math.Round(w * a.Height / a.Width) : Math.Round(w * 0.75);

    /// <summary>A short name for menus and connection labels.</summary>
    public string DisplayTitle => Type switch
    {
        ItemTypes.Entry => Card!.Title,
        ItemTypes.Asset => FileCaption,
        ItemTypes.Card => StoryCard!.DisplayTitle,
        _ => TextUtil.Truncate(FirstLine(Text), 40),
    };

    static string FirstLine(string? s)
    {
        var t = (s ?? "").Trim();
        var i = t.IndexOf('\n');
        var line = (i < 0 ? t : t[..i]).Trim();
        return line.Length == 0 ? "Sticky note" : line;
    }

    [ObservableProperty] double x;
    [ObservableProperty] double y;
    [ObservableProperty] double width;
    [ObservableProperty] double height = 120;
    [ObservableProperty] string text = "";
    [ObservableProperty] string color = "";
    [ObservableProperty] bool isLinkSource;
    [ObservableProperty] bool isDimmed;

    partial void OnTextChanged(string value) => Board.NoteEdited(this);
    partial void OnWidthChanged(double value) => OnPropertyChanged(nameof(ImageHeight));

    public Point Center => new(X + Width / 2, Y + Height / 2);

    public BoardPlacement ToPlacement() => new() { ItemId = Id, ItemType = Type, X = X, Y = Y, Width = CanResize ? Width : 0 };

    public IEnumerable<MenuEntry> BuildMenu() => Board.MenuFor(this);
}

public sealed partial class BoardEdge : ObservableObject, IMenuProvider
{
    public BoardEdge(BoardViewModel board, BoardItem from, BoardItem to, string? connectionId, string label, bool isLink)
    {
        Board = board;
        From = from;
        To = to;
        ConnectionId = connectionId;
        this.label = label;
        IsLink = isLink;
        from.PropertyChanged += OnEndMoved;
        to.PropertyChanged += OnEndMoved;
        Recompute();
    }

    public BoardViewModel Board { get; }
    public BoardItem From { get; }
    public BoardItem To { get; }
    public string? ConnectionId { get; }
    public IEnumerable<MenuEntry> BuildMenu() => Board.EdgeMenu(this);
    public bool IsLink { get; }
    [ObservableProperty] string label;
    [ObservableProperty] double x1;
    [ObservableProperty] double y1;
    [ObservableProperty] double x2;
    [ObservableProperty] double y2;
    [ObservableProperty] double labelX;
    [ObservableProperty] double labelY;
    [ObservableProperty] string arrowPoints = "";
    [ObservableProperty] bool isDimmed;

    public bool HasLabel => !string.IsNullOrWhiteSpace(Label);
    partial void OnLabelChanged(string value) => OnPropertyChanged(nameof(HasLabel));

    void OnEndMoved(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BoardItem.X) or nameof(BoardItem.Y) or nameof(BoardItem.Width) or nameof(BoardItem.Height)) Recompute();
        if (e.PropertyName is nameof(BoardItem.IsDimmed)) IsDimmed = From.IsDimmed || To.IsDimmed;
    }

    public void Detach()
    {
        From.PropertyChanged -= OnEndMoved;
        To.PropertyChanged -= OnEndMoved;
    }

    static Point Clip(BoardItem item, Vector dir, double pad)
    {
        var c = item.Center;
        if (dir.Length < 0.001) return c;
        double hw = item.Width / 2 + pad, hh = item.Height / 2 + pad;
        double tx = Math.Abs(dir.X) < 1e-6 ? double.MaxValue : hw / Math.Abs(dir.X);
        double ty = Math.Abs(dir.Y) < 1e-6 ? double.MaxValue : hh / Math.Abs(dir.Y);
        double t = Math.Min(tx, ty);
        return c + dir * t;
    }

    void Recompute()
    {
        var a = From.Center;
        var b = To.Center;
        var dir = b - a;
        if (dir.Length < 0.001) return;
        dir.Normalize();
        var p1 = Clip(From, dir, 2);
        var p2 = Clip(To, -dir, IsLink ? 2 : 6);
        X1 = p1.X; Y1 = p1.Y; X2 = p2.X; Y2 = p2.Y;
        LabelX = (p1.X + p2.X) / 2;
        LabelY = (p1.Y + p2.Y) / 2;
        if (!IsLink)
        {
            var n = new Vector(-dir.Y, dir.X);
            var tip = p2;
            var back = tip - dir * 10;
            var l = back + n * 5;
            var r = back - n * 5;
            ArrowPoints = FormattableString.Invariant($"{tip.X:0.#},{tip.Y:0.#} {l.X:0.#},{l.Y:0.#} {r.X:0.#},{r.Y:0.#}");
        }
    }
}

/// <summary>
/// A board of a project: a canvas of entries, pictures, files, story cards and sticky notes with connections
/// between them. A project has several boards ("automatic" ones show every entry; the others only what was
/// pulled on from the tray), plus its story flow, where story cards and the choices between them live.
/// </summary>
public sealed partial class BoardViewModel : ObservableObject
{
    static Ledger Ledger => AppServices.Ledger;
    public static readonly string[] NoteColors = ["#FBBF24", "#4ADE80", "#60A5FA", "#F472B6", "#A78BFA", "#94A3B8"];
    public static readonly (string Name, string Hex)[] NoteColorNames =
        [("Yellow", "#FBBF24"), ("Green", "#4ADE80"), ("Blue", "#60A5FA"), ("Pink", "#F472B6"), ("Violet", "#A78BFA"), ("Grey", "#94A3B8")];
    /// <summary>Project files dropped straight onto a board are kept in this folder of the project files.</summary>
    public const string BoardFilesFolder = "Board";

    readonly DispatcherTimer _noteTimer;
    readonly HashSet<BoardItem> _dirtyNotes = [];
    readonly HashSet<BoardItem> _unsaved = [];
    string? _boardId;

    public BoardViewModel(Project project, string kind = BoardKinds.Board)
    {
        Project = project;
        Kind = kind;
        foreach (var k in EntryKinds.ForProject(project.Id)) AddKindFilter(k);
        _noteTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _noteTimer.Tick += (_, _) => { _noteTimer.Stop(); SaveNotes(); };
        // The story flow shows every card by itself and shares the Story tab with the brainstorm panel: its tray starts closed.
        isTrayOpen = !IsStory && AppServices.Settings.BoardTrayOpen;
        trayTab = TrayEntriesTab;
    }

    public Project Project { get; private set; }
    /// <summary><see cref="BoardKinds.Board"/> or <see cref="BoardKinds.Story"/> (the story flow).</summary>
    public string Kind { get; }
    public bool IsStory => Kind == BoardKinds.Story;
    public ObservableCollection<BoardItem> Items { get; } = [];
    public ObservableCollection<BoardEdge> Edges { get; } = [];
    public ObservableCollection<OptionItem> KindFilters { get; } = [];
    public ObservableCollection<Board> Boards { get; } = [];
    [ObservableProperty] Board? currentBoard;
    [ObservableProperty] double zoom = 1;
    [ObservableProperty] bool showLinks = true;
    [ObservableProperty] bool showConnections = true;
    [ObservableProperty] double canvasWidth = 2400;
    [ObservableProperty] double canvasHeight = 1600;
    [ObservableProperty] bool isEmpty;
    [ObservableProperty] BoardItem? focusItem;

    /// <summary>A story card was double-clicked (the Story tab opens it in its inspector).</summary>
    public event Action<StoryCardItem>? CardOpened;

    public string BoardTitle => CurrentBoard?.Title ?? (IsStory ? "Story flow" : "Board");
    public bool IsAuto => CurrentBoard?.AutoEntries == true;
    public bool HasManyBoards => Boards.Count > 1;
    public string EmptyTitle => IsStory ? "No story cards yet" : IsAuto ? "An empty board" : "Nothing on this board yet";
    public string EmptyText => IsStory
        ? "Cards from the outline appear here. Connect them to draw the choices and branches of your story; double-click empty space to add a card."
        : IsAuto
            ? "Entries of this project appear here as cards. Connect them to map relationships, or think out loud with sticky notes."
            : "Pull entries, pictures and story cards in from the tray on the right, drop files or scraps from the Scrambles, or double-click for a sticky note.";

    partial void OnShowLinksChanged(bool value) => Reload();
    partial void OnShowConnectionsChanged(bool value) => Reload();

    partial void OnCurrentBoardChanged(Board? value)
    {
        OnPropertyChanged(nameof(BoardTitle));
        OnPropertyChanged(nameof(IsAuto));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyText));
    }

    // ------------------------------------------------------------------ loading

    void AddKindFilter(KindInfo k)
    {
        var f = new OptionItem(k.Id, k.Plural, k.Glyph, k.Color) { IsSelected = k.Id != EntryKinds.Prompt };
        f.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(OptionItem.IsSelected)) Reload(); };
        KindFilters.Add(f);
    }

    /// <summary>The project's own sections come and go: their filters follow.</summary>
    void SyncKindFilters()
    {
        var kinds = EntryKinds.ForProject(Project.Id);
        for (int i = KindFilters.Count - 1; i >= 0; i--)
            if (kinds.All(k => k.Id != KindFilters[i].Id)) KindFilters.RemoveAt(i);
        foreach (var k in kinds)
            if (KindFilters.All(f => f.Id != k.Id)) AddKindFilter(k);
    }

    public void Reload()
    {
        SyncKindFilters();
        SavePositions();
        foreach (var e in Edges) e.Detach();
        Edges.Clear();
        Items.Clear();
        if (Ledger.GetProject(Project.Id) is { } fresh) Project = fresh;

        // Which board
        var boards = Ledger.GetBoards(Project.Id, Kind);
        if (boards.Count == 0)
        {
            IsEmpty = true;
            return;
        }
        Boards.Clear();
        foreach (var b in boards) Boards.Add(b);
        OnPropertyChanged(nameof(HasManyBoards));
        var board = boards.FirstOrDefault(b => b.Id == _boardId)
                    ?? (IsStory ? boards[0] : boards.OrderByDescending(b => b.OpenedAt).ThenBy(b => b.SortOrder).First());
        _boardId = board.Id;
        CurrentBoard = board;
        OnCurrentBoardChanged(board);

        var placements = Ledger.GetPlacements(board.Id).ToDictionary(p => p.ItemId);
        var visibleIds = new HashSet<string>();
        var byId = new Dictionary<string, BoardItem>();

        // Entries: every one on an automatic board (unless put back into the tray), otherwise only those pulled on.
        var kinds = KindFilters.Where(k => k.IsSelected).Select(k => k.Id).ToHashSet();
        var allEntries = Ledger.GetProjectEntries(Project.Id);
        var shownEntries = allEntries.Where(e => kinds.Contains(e.Kind) || IsStory).ToList();
        bool autoEntries = board.AutoEntries && !IsStory;
        var colOf = EntryKinds.ForProject(Project.Id).Select((k, i) => (k.Id, i)).ToDictionary(t => t.Id, t => t.i);
        var nextY = new Dictionary<string, double>();
        var onBoardEntries = new List<Entry>();
        foreach (var c in EntryCard.Build(shownEntries.Where(e => placements.TryGetValue(e.Id, out var p) ? !p.Hidden : autoEntries)))
        {
            var item = new BoardItem(this, c);
            if (placements.TryGetValue(c.Id, out var pos))
            {
                item.X = pos.X;
                item.Y = pos.Y;
            }
            else
            {
                double y = nextY.GetValueOrDefault(c.Kind, ColumnTop);
                nextY[c.Kind] = y + item.Height + RowGap;
                item.X = ColumnX(colOf.GetValueOrDefault(c.Kind));
                item.Y = y;
                _unsaved.Add(item);
            }
            Add(item);
            onBoardEntries.Add(c.Entry);
        }

        // Story cards: all of them on the story flow (unless put back), only pulled-on ones elsewhere.
        var lanes = Ledger.GetLanes(Project.Id);
        var laneTitles = lanes.ToDictionary(l => l.Id, l => l.Title);
        var laneIndex = lanes.Select((l, i) => (l.Id, i)).ToDictionary(t => t.Id, t => t.i);
        var cards = Ledger.GetCards(Project.Id);
        var cardY = new Dictionary<int, double>();
        foreach (var card in cards)
        {
            bool placed = placements.TryGetValue(card.Id, out var pos);
            if (placed ? pos!.Hidden : !(IsStory && board.AutoEntries)) continue;
            var item = new BoardItem(this, new StoryCardItem(card, LaneTitle(laneTitles, card.LaneId)));
            if (placed)
            {
                item.X = pos!.X;
                item.Y = pos.Y;
            }
            else
            {
                int col = card.LaneId != null && laneIndex.TryGetValue(card.LaneId, out var li) ? li : lanes.Count;
                double y = cardY.GetValueOrDefault(col, ColumnTop);
                cardY[col] = y + 120;
                item.X = 60 + col * 264;
                item.Y = y;
                _unsaved.Add(item);
            }
            Add(item);
        }

        // Pictures and files: only when pulled on.
        foreach (var p in placements.Values.Where(p => p.ItemType == ItemTypes.Asset && !p.Hidden))
        {
            var a = Ledger.GetAsset(p.ItemId);
            if (a == null || a.IsDiscarded) continue;
            var item = new BoardItem(this, a, Ledger.AssetPath(a)) { X = p.X, Y = p.Y };
            if (p.Width > 0) item.Width = p.Width;
            Add(item);
        }

        // Sticky notes of this board.
        foreach (var n in Ledger.GetBoardNotes(board.Id))
        {
            var item = new BoardItem(this, n) { X = n.X, Y = n.Y };
            Add(item);
        }

        if (ShowConnections)
        {
            foreach (var c in Ledger.GetConnectionsAmong(byId.Keys.ToList()))
                if (byId.TryGetValue(c.FromId, out var a) && byId.TryGetValue(c.ToId, out var b))
                    Edges.Add(new BoardEdge(this, a, b, c.Id, c.Label, isLink: false));
        }
        if (ShowLinks && onBoardEntries.Count > 1)
        {
            var connected = Edges.Select(e => (e.From.Id, e.To.Id)).ToHashSet();
            foreach (var (from, to) in Ledger.GetLinkEdgesAmong(onBoardEntries))
                if (byId.TryGetValue(from, out var a) && byId.TryGetValue(to, out var b) && !connected.Contains((from, to)) && !connected.Contains((to, from)))
                    Edges.Add(new BoardEdge(this, a, b, null, "", isLink: true));
        }
        IsEmpty = Items.Count == 0;
        UpdateExtent();
        LoadTray(allEntries.Where(e => kinds.Contains(e.Kind)).ToList(), cards, laneTitles, visibleIds);

        void Add(BoardItem item)
        {
            Items.Add(item);
            byId[item.Id] = item;
            visibleIds.Add(item.Id);
        }
    }

    static string LaneTitle(IReadOnlyDictionary<string, string> titles, string? laneId) =>
        laneId != null && titles.TryGetValue(laneId, out var t) ? t : "Unsorted";

    const double ColumnTop = 60, RowGap = 24;
    static double ColumnX(int column) => 60 + column * 232;

    public void UpdateExtent()
    {
        double w = 1600, h = 1000;
        foreach (var i in Items)
        {
            w = Math.Max(w, i.X + i.Width + 400);
            h = Math.Max(h, i.Y + i.Height + 400);
        }
        CanvasWidth = w;
        CanvasHeight = h;
    }

    // ------------------------------------------------------------------ boards

    public IMenuProvider BoardMenuSource => new LazyMenu(BoardMenu);

    IEnumerable<MenuEntry> BoardMenu()
    {
        foreach (var b in Boards.ToList())
            yield return MenuEntry.Item(b.Title, "", () => SwitchTo(b), isChecked: b.Id == _boardId);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("New board…", "", NewBoard);
        yield return MenuEntry.Async("Rename this board…", "", RenameBoard);
        yield return MenuEntry.Item("Duplicate this board", "", DuplicateBoard);
        yield return MenuEntry.Item("Show every entry automatically", "", ToggleAuto, isChecked: IsAuto);
        if (Boards.Count > 1)
        {
            yield return MenuEntry.Separator;
            yield return MenuEntry.Async("Delete this board…", "", DeleteBoard, danger: true);
        }
    }

    public void SwitchTo(Board b)
    {
        if (b.Id == _boardId) return;
        SavePositions();
        AppServices.Try(() => Ledger.MarkBoardOpened(b.Id), "Could not open the board");
        _boardId = b.Id;
        Reload();
    }

    [RelayCommand]
    async Task NewBoard()
    {
        var title = await AppServices.Dialogs.PromptAsync("New board", "Name", "", "e.g. Mood board, Act 1 cast, Villain lair", "Create",
            validator: s => string.IsNullOrWhiteSpace(s) ? "Give the board a name." : null);
        if (title == null) return;
        Board? b = null;
        if (!AppServices.Try(() => b = Ledger.CreateBoard(Project.Id, title), "Could not create the board") || b == null) return;
        SavePositions();
        _boardId = b.Id;
        Reload();
        if (!IsTrayOpen) IsTrayOpen = true;
        AppServices.Toasts.Info("Drag entries, pictures and cards from the tray onto the board.");
    }

    async Task RenameBoard()
    {
        if (CurrentBoard is not { } b) return;
        var title = await AppServices.Dialogs.PromptAsync("Rename board", "Name", b.Title, null, "Rename",
            validator: s => string.IsNullOrWhiteSpace(s) ? "Give the board a name." : null);
        if (title == null) return;
        var copy = b.Clone();
        copy.Title = title;
        if (AppServices.Try(() => Ledger.SaveBoard(copy), "Could not rename the board")) Reload();
    }

    void DuplicateBoard()
    {
        if (_boardId == null) return;
        SavePositions();
        Board? copy = null;
        if (!AppServices.Try(() => copy = Ledger.DuplicateBoard(_boardId), "Could not duplicate the board") || copy == null) return;
        _boardId = copy.Id;
        Reload();
        AppServices.Toasts.Success($"Made “{copy.Title}”");
    }

    void ToggleAuto()
    {
        if (CurrentBoard is not { } b) return;
        SavePositions();
        var copy = b.Clone();
        copy.AutoEntries = !b.AutoEntries;
        if (AppServices.Try(() => Ledger.SaveBoard(copy), "Could not change the board")) Reload();
    }

    async Task DeleteBoard()
    {
        if (CurrentBoard is not { } b || Boards.Count <= 1) return;
        if (!await AppServices.Dialogs.ConfirmAsync($"Delete “{b.Title}”?",
                "The board and its sticky notes are deleted. Entries, pictures and story cards on it stay where they are.", "Delete board", danger: true))
            return;
        _unsaved.Clear();
        _dirtyNotes.Clear();
        if (!AppServices.Try(() => Ledger.DeleteBoard(b.Id), "Could not delete the board")) return;
        _boardId = null;
        Reload();
    }

    // ------------------------------------------------------------------ saving

    public void ItemMoved(BoardItem item) => _unsaved.Add(item);

    public void SavePositions()
    {
        if (_unsaved.Count == 0 || _boardId == null) return;
        var items = _unsaved.ToList();
        _unsaved.Clear();
        var boardId = _boardId;
        AppServices.Try(() => Ledger.SavePlacements(boardId, items.Select(i => i.ToPlacement()).ToList()), "Could not save the board");
        foreach (var n in items.Where(i => i.IsNote)) _dirtyNotes.Add(n);
        SaveNotes();
    }

    public void NoteEdited(BoardItem item)
    {
        if (!item.IsNote) return;
        _dirtyNotes.Add(item);
        _noteTimer.Stop();
        _noteTimer.Start();
    }

    void SaveNotes()
    {
        foreach (var item in _dirtyNotes.ToList())
        {
            if (item.Note == null) continue;
            item.Note.Text = item.Text;
            item.Note.Color = item.Color;
            item.Note.X = item.X;
            item.Note.Y = item.Y;
            item.Note.Width = item.Width;
            AppServices.Try(() => Ledger.UpdateBoardNote(item.Note), "Could not save the note");
        }
        _dirtyNotes.Clear();
    }

    // ------------------------------------------------------------------ adding

    /// <summary>Double-click on empty space: a sticky note (a new story card on the story flow).</summary>
    public void AddAt(Point p)
    {
        if (IsStory) AddCardAt(p);
        else AddNote(p);
    }

    [RelayCommand]
    public void AddNote(Point? at) => AddNoteWithText(at, "");

    public void AddNoteWithText(Point? at, string text)
    {
        if (CurrentBoard is not { } board) return;
        var p = at ?? NextFreeSpot();
        BoardNote? note = null;
        if (!AppServices.Try(() => note = Ledger.CreateBoardNote(board, p.X, p.Y, text, NoteColors[0]), "Could not add a note") || note == null) return;
        var item = new BoardItem(this, note) { X = p.X, Y = p.Y };
        Items.Add(item);
        if (text.Length == 0) FocusItem = item;
        IsEmpty = false;
        UpdateExtent();
    }

    [RelayCommand]
    void AddCard() => AddCardAt(NextFreeSpot());

    /// <summary>A new story card placed right here (on the story flow it is opened for editing).</summary>
    public void AddCardAt(Point p)
    {
        StoryCard? card = null;
        var lane = Ledger.GetLanes(Project.Id).FirstOrDefault();
        if (!AppServices.Try(() => card = Ledger.CreateCard(Project.Id, lane?.Id, StoryCardKinds.Beat, "New beat"), "Could not add a card") || card == null) return;
        Place(card.Id, ItemTypes.Card, p);
        if (Items.FirstOrDefault(i => i.Id == card.Id)?.StoryCard is { } sc) OpenCard(sc);
    }

    /// <summary>Somewhere visible near the top-left that is not on top of another item.</summary>
    Point NextFreeSpot()
    {
        var p = new Point(80 + ViewportOrigin.X / Math.Max(0.1, Zoom), 80 + ViewportOrigin.Y / Math.Max(0.1, Zoom));
        for (int i = 0; i < 40 && Items.Any(it => Math.Abs(it.X - p.X) < 24 && Math.Abs(it.Y - p.Y) < 24); i++) p.Offset(28, 28);
        return p;
    }

    /// <summary>The scroll position of the canvas (set by the view), for placing new things in sight.</summary>
    public Point ViewportOrigin { get; set; }

    void Place(string itemId, string itemType, Point p, double width = 0)
    {
        if (_boardId == null) return;
        SavePositions();
        var boardId = _boardId;
        if (AppServices.Try(() => Ledger.PlaceOnBoard(boardId, itemId, itemType, Math.Max(0, p.X), Math.Max(0, p.Y), width), "Could not put it on the board"))
            Reload();
    }

    public bool CanPlace(object? item) => item switch
    {
        EntryCard c => c.Entry.ProjectId == Project.Id,
        AssetItem => true,
        StoryCardItem s => s.Card.ProjectId == Project.Id,
        ScrapItem => true,
        _ => false,
    };

    /// <summary>Something dragged in from the tray, a gallery or the Scrambles, let go at <paramref name="p"/>.</summary>
    public async Task PlaceDroppedAsync(object? item, Point p)
    {
        switch (item)
        {
            case EntryCard c when c.Entry.ProjectId == Project.Id:
                Place(c.Id, ItemTypes.Entry, p);
                break;
            case AssetItem a:
                // A selection lands as a little cascade.
                var group = a.Group;
                for (int i = 0; i < group.Count; i++) Place(group[i].Id, ItemTypes.Asset, new Point(p.X + i * 28, p.Y + i * 28));
                break;
            case StoryCardItem s:
                Place(s.Id, ItemTypes.Card, p);
                break;
            case ScrapItem s when s.IsText:
                AddNoteWithText(p, s.Owner.ReadText(s));
                s.Owner.OfferRemoval(s, "Pinned the snippet to the board");
                break;
            case ScrapItem s:
                var asset = await s.Owner.PullIntoAsync(s, AssetOwner.Of(Project), BoardFilesFolder, move: false);
                if (asset != null) Place(asset.Id, ItemTypes.Asset, p);
                break;
        }
    }

    /// <summary>Files dropped (or pasted) onto the board: copied into the project files, then pinned where they landed.</summary>
    public async Task ImportAndPlaceAsync(IReadOnlyList<string> paths, Point? at)
    {
        if (paths.Count == 0) return;
        var assets = await AppServices.Main.ImportAsync(AssetOwner.Of(Project), paths, BoardFilesFolder, quiet: true);
        if (assets.Count == 0 || _boardId == null) return;
        var p = at ?? NextFreeSpot();
        SavePositions();
        var boardId = _boardId;
        int i = 0;
        foreach (var a in assets)
        {
            double x = p.X + (i % 4) * (BoardItem.ImageWidth + 24), y = p.Y + (i / 4) * 220;
            AppServices.Try(() => Ledger.PlaceOnBoard(boardId, a.Id, ItemTypes.Asset, x, y), "Could not put a file on the board");
            i++;
        }
        Reload();
        AppServices.Toasts.Success(assets.Count == 1 ? $"Pinned {assets[0].FileName} (saved in the project files › {BoardFilesFolder})"
            : $"Pinned {assets.Count} files (saved in the project files › {BoardFilesFolder})");
    }

    // ------------------------------------------------------------------ removing

    /// <summary>Takes an item off this board (back into the tray). Sticky notes are deleted (with undo).</summary>
    public void RemoveFromBoard(BoardItem item)
    {
        if (item.IsNote)
        {
            DeleteNote(item);
            return;
        }
        if (_boardId == null) return;
        var boardId = _boardId;
        var back = item.ToPlacement();
        _unsaved.Remove(item);
        if (!AppServices.Try(() => Ledger.RemoveFromBoard(boardId, item.Id, item.Type), "Could not take it off the board")) return;
        Reload();
        AppServices.Toasts.Deleted($"Put “{TextUtil.Truncate(item.DisplayTitle, 40)}” back in the tray", () =>
        {
            if (AppServices.Try(() => Ledger.PlaceOnBoard(boardId, back.ItemId, back.ItemType, back.X, back.Y, back.Width), "Could not put it back"))
                Reload();
        });
    }

    public void DeleteNote(BoardItem item)
    {
        if (item.Note == null || CurrentBoard is not { } board) return;
        SaveNotes();
        var snapshot = item.Note;
        snapshot.Text = item.Text;
        snapshot.X = item.X;
        snapshot.Y = item.Y;
        snapshot.Width = item.Width;
        if (!AppServices.Try(() => Ledger.DeleteBoardNote(item.Note.Id), "Could not delete the note")) return;
        _dirtyNotes.Remove(item);
        _unsaved.Remove(item);
        foreach (var e in Edges.Where(e => e.From == item || e.To == item).ToList())
        {
            e.Detach();
            Edges.Remove(e);
        }
        Items.Remove(item);
        IsEmpty = Items.Count == 0;
        if (!string.IsNullOrWhiteSpace(snapshot.Text))
            AppServices.Toasts.Deleted("Sticky note deleted", () =>
            {
                if (AppServices.Try(() => Ledger.CreateBoardNote(board, snapshot.X, snapshot.Y, snapshot.Text, snapshot.Color, snapshot.Width), "Could not restore the note"))
                    Reload();
            });
    }

    public void SetNoteColor(BoardItem item, string color)
    {
        item.Color = color;
        _dirtyNotes.Add(item);
        SaveNotes();
    }

    // ------------------------------------------------------------------ connections

    public void Connect(BoardItem from, BoardItem to)
    {
        if (from == to) return;
        if (Edges.Any(e => !e.IsLink && ((e.From == from && e.To == to) || (e.From == to && e.To == from))))
        {
            AppServices.Toasts.Info("Those are already connected.");
            return;
        }
        Connection? c = null;
        if (!AppServices.Try(() => c = Ledger.Connect(from.Id, to.Id, null), "Could not connect") || c == null) return;
        var edge = new BoardEdge(this, from, to, c.Id, "", isLink: false);
        Edges.Add(edge);
        // From a choice, a connection is one of its options: ask what the player picks.
        if (from.StoryCard?.Kind == StoryCardKinds.Choice) _ = EditEdge(edge, "Option", "What does the player choose to get here?");
    }

    [RelayCommand]
    Task EditEdge(BoardEdge edge) => EditEdge(edge, "Connection label", null);

    async Task EditEdge(BoardEdge edge, string title, string? hint)
    {
        if (edge.ConnectionId == null) return;
        var label = await AppServices.Dialogs.PromptAsync(title, hint ?? $"{edge.From.DisplayTitle} → {edge.To.DisplayTitle}", edge.Label,
            edge.From.IsCard || edge.To.IsCard ? "e.g. Help her" : "e.g. rival of");
        if (label == null) return;
        if (AppServices.Try(() => Ledger.UpdateConnectionLabel(edge.ConnectionId, label), "Could not rename")) edge.Label = label;
    }

    public IEnumerable<MenuEntry> EdgeMenu(BoardEdge edge)
    {
        if (edge.ConnectionId == null)
        {
            yield return MenuEntry.Item("This is a [[link]] in the notes", "", () => AppServices.Main.OpenEntry(edge.From.Id));
            yield break;
        }
        yield return MenuEntry.Async("Edit label…", "", () => EditEdge(edge));
        yield return MenuEntry.Item("Remove connection", "", () =>
        {
            if (!AppServices.Try(() => Ledger.Disconnect(edge.ConnectionId), "Could not remove")) return;
            edge.Detach();
            Edges.Remove(edge);
        }, danger: true);
    }

    // ------------------------------------------------------------------ menus & actions

    public IEnumerable<MenuEntry> MenuFor(BoardItem item)
    {
        switch (item.Type)
        {
            case ItemTypes.BoardNote:
                yield return MenuEntry.Sub("Color", "", NoteColorNames.Select(c => MenuEntry.Item(c.Name, "", () => SetNoteColor(item, c.Hex), isChecked: c.Hex == item.Color)));
                yield return MenuEntry.Item("Turn into an entry", "", () => NoteToEntry(item));
                yield return MenuEntry.Item("Turn into a story card", "", () => NoteToCard(item));
                yield return MenuEntry.Item("Send to the Scrambles", "", () =>
                {
                    if (string.IsNullOrWhiteSpace(item.Text)) return;
                    AppServices.Main.Scrambles.AddSnippet(item.Text, toast: true);
                });
                yield return MenuEntry.Separator;
                yield return MenuEntry.Item("Delete note", "", () => DeleteNote(item), "Del", danger: true);
                yield break;
            case ItemTypes.Asset:
                if (item.IsImage) yield return MenuEntry.Item("View", "", () => Open(item));
                yield return MenuEntry.Item("Open with default app", "", () => Shell.Open(item.Path));
                yield return MenuEntry.Item("Show in Explorer", "", () => Shell.Reveal(item.Path));
                if (item.Asset?.EntryId is { } owner && Ledger.GetEntry(owner) is { } e)
                    yield return MenuEntry.Item($"Open “{TextUtil.Truncate(e.Title, 30)}”", "", () => AppServices.Main.OpenEntry(e.Id));
                if (item.IsImage) yield return MenuEntry.Item("Copy image", "", () => Shell.CopyImage(item.Path!));
                yield return MenuEntry.Item("Copy to the Scrambles", "", () =>
                {
                    if (item.Asset != null && AppServices.Try(() => Ledger.AssetToScrap(item.Asset), "Could not copy the file"))
                        AppServices.Toasts.Success($"Copied {item.FileName} to the Scrambles");
                });
                yield return MenuEntry.Item("Original size", "", () =>
                {
                    item.Width = item.IsImage ? BoardItem.ImageWidth : BoardItem.FileWidth;
                    ItemMoved(item);
                    SavePositions();
                });
                break;
            case ItemTypes.Card:
                foreach (var m in StoryActions.Menu(item.StoryCard!, open: () => OpenCard(item.StoryCard!))) yield return m;
                break;
            default:
                foreach (var m in EntryActions.Menu(item.Card!.Entry)) yield return m;
                break;
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item((IsAuto && item.IsEntry) || (IsStory && item.IsCard) ? "Hide from this board" : "Take off the board", "",
            () => RemoveFromBoard(item), "Del");
    }

    void NoteToEntry(BoardItem item)
    {
        var text = (item.Text ?? "").Trim();
        var lines = text.Split('\n', 2);
        var title = lines[0].Trim().Length > 0 ? TextUtil.Truncate(lines[0].Trim(), 80) : "Board note";
        Entry? e = null;
        if (!AppServices.Try(() => e = Ledger.CreateEntry(Project.Id, EntryKinds.Note, title, body: lines.Length > 1 ? lines[1].Trim() : "", applyDefaultTemplate: false), "Could not create") || e == null)
            return;
        var at = new Point(item.X, item.Y);
        ReplaceNote(item, e.Id, ItemTypes.Entry, at);
        AppServices.Toasts.Show($"Made the note “{TextUtil.Truncate(title, 40)}”", ToastKind.Success, "Open", () => AppServices.Main.OpenEntry(e.Id));
    }

    void NoteToCard(BoardItem item)
    {
        var text = (item.Text ?? "").Trim();
        var lines = text.Split('\n', 2);
        var title = lines[0].Trim().Length > 0 ? TextUtil.Truncate(lines[0].Trim(), 80) : "New beat";
        StoryCard? card = null;
        var lane = Ledger.GetLanes(Project.Id).FirstOrDefault();
        if (!AppServices.Try(() => card = Ledger.CreateCard(Project.Id, lane?.Id, StoryCardKinds.Beat, title, lines.Length > 1 ? lines[1].Trim() : null), "Could not create the card") || card == null)
            return;
        ReplaceNote(item, card.Id, ItemTypes.Card, new Point(item.X, item.Y));
        AppServices.Toasts.Success(lane != null ? $"Added a card to “{lane.Title}” in the story outline" : "Added a card to the story outline");
    }

    /// <summary>Puts the new item where the note was, keeps the note's connections, and removes the note.</summary>
    void ReplaceNote(BoardItem note, string newId, string newType, Point at)
    {
        if (_boardId == null || note.Note == null) return;
        var boardId = _boardId;
        AppServices.Try(() =>
        {
            Ledger.PlaceOnBoard(boardId, newId, newType, at.X, at.Y);
            foreach (var c in Ledger.GetConnectionsAmong(Items.Select(i => i.Id).ToList()).Where(c => c.FromId == note.Id || c.ToId == note.Id))
                Ledger.Connect(c.FromId == note.Id ? newId : c.FromId, c.ToId == note.Id ? newId : c.ToId, c.Label);
            Ledger.DeleteBoardNote(note.Note.Id);
        }, "Could not replace the note");
        _dirtyNotes.Remove(note);
        _unsaved.Remove(note);
        Reload();
    }

    void OpenCard(StoryCardItem card)
    {
        if (CardOpened != null) CardOpened(card);
        else StoryActions.OpenInStory(card.Card);
    }

    [RelayCommand]
    void Open(BoardItem item)
    {
        switch (item.Type)
        {
            case ItemTypes.Entry:
                AppServices.Main.OpenEntry(item.Id);
                break;
            case ItemTypes.Card:
                OpenCard(item.StoryCard!);
                break;
            case ItemTypes.Asset when item.IsImage && item.FileExists:
                var images = Items.Where(i => i.IsImage && i.FileExists).Select(i => new AssetItem(i.Asset!, i.Path!, null)).ToList();
                AppServices.Main.OpenLightbox(images, images.First(a => a.Id == item.Id));
                break;
            case ItemTypes.Asset:
                Shell.Open(item.Path);
                break;
        }
    }

    [RelayCommand] void ZoomIn() => Zoom = Math.Min(2, Math.Round(Zoom + 0.1, 2));
    [RelayCommand] void ZoomOut() => Zoom = Math.Max(0.3, Math.Round(Zoom - 0.1, 2));
    [RelayCommand] void ResetZoom() => Zoom = 1;

    [RelayCommand]
    async Task AutoArrange()
    {
        var what = IsStory ? "Cards are laid out in columns by act / lane." : "Cards are laid out in columns by section, pictures and story cards after them.";
        if (!await AppServices.Dialogs.ConfirmAsync("Arrange the board?", what + " Sticky notes stay where they are.", "Arrange"))
            return;
        var lanes = Ledger.GetLanes(Project.Id).Select((l, i) => (l.Id, i)).ToDictionary(t => t.Id, t => t.i);
        var nextY = new Dictionary<int, double>();
        var kindList = EntryKinds.ForProject(Project.Id);
        var colOf = kindList.Select((k, i) => (k.Id, i)).ToDictionary(t => t.Id, t => t.i);
        int assetCol = kindList.Count, cardCol = assetCol + 1;
        foreach (var item in Items.Where(i => !i.IsNote).OrderBy(i => i.Card?.Entry.SortOrder ?? i.StoryCard?.Card.SortOrder ?? 0))
        {
            int col;
            double x;
            if (IsStory && item.IsCard)
            {
                col = item.StoryCard!.Card.LaneId is { } lid && lanes.TryGetValue(lid, out var li) ? li : lanes.Count;
                x = 60 + col * 264;
            }
            else
            {
                col = item.Type switch { ItemTypes.Entry => colOf.GetValueOrDefault(item.Card!.Kind), ItemTypes.Asset => assetCol, _ => cardCol };
                x = col <= assetCol ? ColumnX(col) : ColumnX(assetCol) + BoardItem.ImageWidth + 40;
            }
            double y = nextY.GetValueOrDefault(col, ColumnTop);
            nextY[col] = y + Math.Max(item.Height, item.Card != null ? BoardItem.EstimatedHeight(item.Card) : 60) + RowGap;
            item.X = x;
            item.Y = y;
            _unsaved.Add(item);
        }
        SavePositions();
        UpdateExtent();
    }

    [RelayCommand]
    async Task NewEntry() => await AppServices.Main.NewEntryAsync(EntryKinds.Character, Project.Id);

    /// <summary>Highlights the item and its neighbours, dimming the rest.</summary>
    public void Spotlight(BoardItem? item)
    {
        if (item == null)
        {
            foreach (var i in Items) i.IsDimmed = false;
            return;
        }
        var near = Edges.Where(e => e.From == item || e.To == item).SelectMany(e => new[] { e.From, e.To }).ToHashSet();
        near.Add(item);
        foreach (var i in Items) i.IsDimmed = !near.Contains(i);
    }

    // ------------------------------------------------------------------ the tray

    public const string TrayEntriesTab = "entries", TrayFilesTab = "files", TrayCardsTab = "cards";

    [ObservableProperty] bool isTrayOpen;
    [ObservableProperty] string trayTab;
    [ObservableProperty] string trayFilter = "";
    /// <summary>An item of the board is being dragged over the tray (letting go puts it back).</summary>
    [ObservableProperty] bool isTrayDropTarget;
    [ObservableProperty] int trayEntryCount;
    [ObservableProperty] int trayFileCount;
    [ObservableProperty] int trayCardCount;
    public ObservableCollection<EntryCard> TrayEntries { get; } = [];
    public ObservableCollection<AssetItem> TrayFiles { get; } = [];
    public ObservableCollection<StoryCardItem> TrayCards { get; } = [];
    List<EntryCard> _trayEntries = [];
    List<AssetItem> _trayFiles = [];
    List<StoryCardItem> _trayCards = [];

    public bool IsTrayEmpty => TrayTab switch
    {
        TrayFilesTab => TrayFiles.Count == 0,
        TrayCardsTab => TrayCards.Count == 0,
        _ => TrayEntries.Count == 0,
    };

    public string TrayEmptyText => TrayFilter.Trim().Length > 0 ? "Nothing matches." : TrayTab switch
    {
        TrayFilesTab => "Every picture and file of this project is on the board. Add some to an entry or to the project files first.",
        TrayCardsTab => "No story cards left. Make some in the Story tab.",
        _ => IsAuto ? "Every entry is on the board. Take one off (drag it here) to keep it in the tray." : "Every entry of this project is already on the board.",
    };

    partial void OnIsTrayOpenChanged(bool value)
    {
        if (IsStory) return;
        AppServices.Settings.BoardTrayOpen = value;
        AppServices.SaveSettings();
    }

    partial void OnTrayTabChanged(string value) => ApplyTrayFilter();
    partial void OnTrayFilterChanged(string value) => ApplyTrayFilter();

    [RelayCommand] void ToggleTray() => IsTrayOpen = !IsTrayOpen;
    [RelayCommand] void ShowTrayTab(string? tab) { if (tab != null) TrayTab = tab; }

    void LoadTray(IReadOnlyList<Entry> entries, IReadOnlyList<StoryCard> cards, IReadOnlyDictionary<string, string> laneTitles, HashSet<string> onBoard)
    {
        _trayEntries = EntryCard.Build(entries.Where(e => !onBoard.Contains(e.Id))).ToList();
        _trayCards = cards.Where(c => !onBoard.Contains(c.Id)).Select(c => new StoryCardItem(c, LaneTitle(laneTitles, c.LaneId))).ToList();
        try
        {
            _trayFiles = Ledger.GetProjectFiles(Project.Id)
                .Where(f => !onBoard.Contains(f.Asset.Id))
                .OrderBy(f => f.Asset.IsImage ? 0 : 1)
                .Select(f => new AssetItem(f.Asset, f.Path, null))
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Warn($"The board tray could not list the project files: {ex.Message}");
            _trayFiles = [];
        }
        TrayEntryCount = _trayEntries.Count;
        TrayFileCount = _trayFiles.Count;
        TrayCardCount = _trayCards.Count;
        ApplyTrayFilter();
    }

    void ApplyTrayFilter()
    {
        var f = TrayFilter.Trim();
        bool Match(string? s) => f.Length == 0 || (s ?? "").Contains(f, StringComparison.CurrentCultureIgnoreCase);
        Fill(TrayEntries, _trayEntries.Where(e => Match(e.Title) || Match(e.KindName)));
        Fill(TrayFiles, _trayFiles.Where(a => Match(a.FileName) || Match(a.Caption) || Match(a.Asset.Folder)));
        Fill(TrayCards, _trayCards.Where(c => Match(c.Title) || Match(c.Text) || Match(c.LaneTitle) || Match(c.KindName)));
        OnPropertyChanged(nameof(IsTrayEmpty));
        OnPropertyChanged(nameof(TrayEmptyText));

        static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
        {
            target.Clear();
            foreach (var i in items) target.Add(i);
        }
    }

    /// <summary>Double-click in the tray: put the item on the board, in sight.</summary>
    [RelayCommand]
    async Task PullOut(object? item) => await PlaceDroppedAsync(item, NextFreeSpot());
}
