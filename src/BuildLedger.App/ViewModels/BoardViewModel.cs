using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

public sealed partial class BoardItem : ObservableObject, IMenuProvider
{
    public BoardItem(BoardViewModel board, EntryCard card)
    {
        Board = board;
        Card = card;
        Id = card.Id;
        width = 184;
        height = EstimatedHeight(card);
    }

    /// <summary>Card height before layout measures it (cover strip + title block).</summary>
    public static double EstimatedHeight(EntryCard card) => card.HasCover ? 158 : 64;

    public BoardItem(BoardViewModel board, BoardNote note)
    {
        Board = board;
        Note = note;
        Id = note.Id;
        text = note.Text;
        color = string.IsNullOrEmpty(note.Color) ? "#FBBF24" : note.Color;
        width = note.Width <= 0 ? 220 : note.Width;
    }

    public BoardViewModel Board { get; }
    public string Id { get; }
    public EntryCard? Card { get; }
    public BoardNote? Note { get; }
    public bool IsNote => Note != null;

    [ObservableProperty] double x;
    [ObservableProperty] double y;
    [ObservableProperty] double width;
    [ObservableProperty] double height = 120;
    [ObservableProperty] string text = "";
    [ObservableProperty] string color = "";
    [ObservableProperty] bool isLinkSource;
    [ObservableProperty] bool isDimmed;

    partial void OnTextChanged(string value) => Board.NoteEdited(this);

    public Point Center => new(X + Width / 2, Y + Height / 2);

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

/// <summary>A canvas of a project's entries and sticky notes, with connections and [[links]] drawn between them.</summary>
public sealed partial class BoardViewModel : ObservableObject
{
    static Ledger Ledger => AppServices.Ledger;
    readonly DispatcherTimer _noteTimer;
    readonly HashSet<BoardItem> _dirtyNotes = [];

    public BoardViewModel(Project project)
    {
        Project = project;
        foreach (var k in EntryKinds.All)
            KindFilters.Add(new OptionItem(k.Id, k.Plural, k.Glyph, k.Color) { IsSelected = k.Id != EntryKinds.Prompt });
        foreach (var f in KindFilters) f.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(OptionItem.IsSelected)) Reload(); };
        _noteTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _noteTimer.Tick += (_, _) => { _noteTimer.Stop(); SaveNotes(); };
    }

    public Project Project { get; }
    public ObservableCollection<BoardItem> Items { get; } = [];
    public ObservableCollection<BoardEdge> Edges { get; } = [];
    public ObservableCollection<OptionItem> KindFilters { get; } = [];
    [ObservableProperty] double zoom = 1;
    [ObservableProperty] bool showLinks = true;
    [ObservableProperty] bool showConnections = true;
    [ObservableProperty] double canvasWidth = 2400;
    [ObservableProperty] double canvasHeight = 1600;
    [ObservableProperty] bool isEmpty;
    [ObservableProperty] BoardItem? focusItem;

    partial void OnShowLinksChanged(bool value) => Reload();
    partial void OnShowConnectionsChanged(bool value) => Reload();

    public void Reload()
    {
        SavePositions();
        foreach (var e in Edges) e.Detach();
        Edges.Clear();
        Items.Clear();

        var kinds = KindFilters.Where(k => k.IsSelected).Select(k => k.Id).ToHashSet();
        var entries = Ledger.GetProjectEntries(Project.Id).Where(e => kinds.Contains(e.Kind)).ToList();
        var positions = Ledger.GetBoardPositions(Project.Id);
        var cards = EntryCard.Build(entries);
        var byId = new Dictionary<string, BoardItem>();

        // Entries without a saved position are laid out in columns per kind, below any placed cards of that kind.
        var colOf = EntryKinds.All.Select((k, i) => (k.Id, i)).ToDictionary(t => t.Id, t => t.i);
        var nextY = new Dictionary<string, double>();
        foreach (var c in cards)
        {
            var item = new BoardItem(this, c);
            if (positions.TryGetValue(c.Id, out var pos))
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
            Items.Add(item);
            byId[c.Id] = item;
        }
        foreach (var n in Ledger.GetBoardNotes(Project.Id))
        {
            var item = new BoardItem(this, n) { X = n.X, Y = n.Y };
            Items.Add(item);
        }

        if (ShowConnections)
        {
            foreach (var c in Ledger.GetConnectionsAmong(byId.Keys.ToList()))
                if (byId.TryGetValue(c.FromId, out var a) && byId.TryGetValue(c.ToId, out var b))
                    Edges.Add(new BoardEdge(this, a, b, c.Id, c.Label, isLink: false));
        }
        if (ShowLinks)
        {
            var connected = Edges.Select(e => (e.From.Id, e.To.Id)).ToHashSet();
            foreach (var (from, to) in Ledger.GetLinkEdgesAmong(entries))
                if (byId.TryGetValue(from, out var a) && byId.TryGetValue(to, out var b) && !connected.Contains((from, to)) && !connected.Contains((to, from)))
                    Edges.Add(new BoardEdge(this, a, b, null, "", isLink: true));
        }
        IsEmpty = Items.Count == 0;
        UpdateExtent();
    }

    readonly HashSet<BoardItem> _unsaved = [];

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

    public void ItemMoved(BoardItem item) => _unsaved.Add(item);

    public void SavePositions()
    {
        if (_unsaved.Count == 0) return;
        var entries = _unsaved.Where(i => !i.IsNote).Select(i => (i.Id, i.X, i.Y)).ToList();
        var notes = _unsaved.Where(i => i.IsNote).ToList();
        _unsaved.Clear();
        if (entries.Count > 0) AppServices.Try(() => Ledger.SaveBoardPositions(Project.Id, entries), "Could not save the board");
        foreach (var n in notes) _dirtyNotes.Add(n);
        SaveNotes();
    }

    public void NoteEdited(BoardItem item)
    {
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

    [RelayCommand]
    public void AddNote(Point? at)
    {
        var p = at ?? new Point(80, 80);
        BoardNote? note = null;
        if (!AppServices.Try(() => note = Ledger.CreateBoardNote(Project.Id, p.X, p.Y, "", "#FBBF24"), "Could not add a note") || note == null) return;
        var item = new BoardItem(this, note) { X = p.X, Y = p.Y };
        Items.Add(item);
        FocusItem = item;
        IsEmpty = false;
        UpdateExtent();
    }

    public void SetNoteColor(BoardItem item, string color)
    {
        item.Color = color;
        NoteEdited(item);
    }

    public void DeleteNote(BoardItem item)
    {
        if (item.Note == null) return;
        if (!AppServices.Try(() => Ledger.DeleteBoardNote(item.Note.Id), "Could not delete the note")) return;
        _dirtyNotes.Remove(item);
        Items.Remove(item);
    }

    public void Connect(BoardItem from, BoardItem to)
    {
        if (from.IsNote || to.IsNote || from == to) return;
        if (Edges.Any(e => !e.IsLink && ((e.From == from && e.To == to) || (e.From == to && e.To == from))))
        {
            AppServices.Toasts.Info("Those are already connected.");
            return;
        }
        Connection? c = null;
        if (AppServices.Try(() => c = Ledger.Connect(from.Id, to.Id, null), "Could not connect") && c != null)
            Edges.Add(new BoardEdge(this, from, to, c.Id, "", isLink: false));
    }

    [RelayCommand]
    async Task EditEdge(BoardEdge edge)
    {
        if (edge.ConnectionId == null) return;
        var label = await AppServices.Dialogs.PromptAsync("Connection label", $"{edge.From.Card?.Title} → {edge.To.Card?.Title}", edge.Label, "e.g. rival of");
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

    public IEnumerable<MenuEntry> MenuFor(BoardItem item)
    {
        if (item.IsNote)
        {
            yield return MenuEntry.Sub("Color", "", new[] { "#FBBF24", "#4ADE80", "#60A5FA", "#F472B6", "#A78BFA", "#94A3B8" }
                .Select(c => MenuEntry.Item(c, "", () => SetNoteColor(item, c), isChecked: c == item.Color)));
            yield return MenuEntry.Item("Turn into an entry", "", () => NoteToEntry(item));
            yield return MenuEntry.Item("Delete note", "", () => DeleteNote(item), danger: true);
            yield break;
        }
        foreach (var m in EntryActions.Menu(item.Card!.Entry)) yield return m;
    }

    void NoteToEntry(BoardItem item)
    {
        var text = (item.Text ?? "").Trim();
        var lines = text.Split('\n', 2);
        var title = lines[0].Trim().Length > 0 ? TextUtil.Truncate(lines[0].Trim(), 80) : "Board note";
        Entry? e = null;
        if (!AppServices.Try(() => e = Ledger.CreateEntry(Project.Id, EntryKinds.Note, title, body: lines.Length > 1 ? lines[1].Trim() : "", applyDefaultTemplate: false), "Could not create") || e == null)
            return;
        AppServices.Try(() => Ledger.SaveBoardPositions(Project.Id, [(e.Id, item.X, item.Y)]), "Could not place the entry");
        DeleteNote(item);
        Reload();
    }

    [RelayCommand] void ZoomIn() => Zoom = Math.Min(2, Math.Round(Zoom + 0.1, 2));
    [RelayCommand] void ZoomOut() => Zoom = Math.Max(0.3, Math.Round(Zoom - 0.1, 2));
    [RelayCommand] void ResetZoom() => Zoom = 1;

    [RelayCommand]
    async Task AutoArrange()
    {
        if (!await AppServices.Dialogs.ConfirmAsync("Arrange the board?", "Cards are laid out in columns by section. Sticky notes stay where they are.", "Arrange"))
            return;
        var nextY = new Dictionary<string, double>();
        var colOf = EntryKinds.All.Select((k, i) => (k.Id, i)).ToDictionary(t => t.Id, t => t.i);
        foreach (var item in Items.Where(i => !i.IsNote).OrderBy(i => i.Card!.Entry.SortOrder))
        {
            var kind = item.Card!.Kind;
            double y = nextY.GetValueOrDefault(kind, ColumnTop);
            nextY[kind] = y + Math.Max(item.Height, BoardItem.EstimatedHeight(item.Card)) + RowGap;
            item.X = ColumnX(colOf.GetValueOrDefault(kind));
            item.Y = y;
            _unsaved.Add(item);
        }
        SavePositions();
        UpdateExtent();
    }

    [RelayCommand] void Open(BoardItem item) { if (item.Card != null) AppServices.Main.OpenEntry(item.Id); }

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
}
