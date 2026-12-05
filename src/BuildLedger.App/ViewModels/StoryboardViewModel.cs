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
using Microsoft.Win32;

namespace BuildLedger.App.ViewModels;

/// <summary>One frame of a storyboard, editable in place.</summary>
public sealed partial class PanelItem : ObservableObject, IMenuProvider, IDragPayload
{
    readonly StoryboardViewModel _owner;
    readonly bool _ready;

    public PanelItem(StoryboardViewModel owner, StoryPanel panel, string? imagePath, int number)
    {
        _owner = owner;
        Panel = panel;
        ImagePath = imagePath;
        this.number = number;
        shot = panel.Shot;
        camera = panel.Camera;
        action = panel.Action;
        dialogue = panel.Dialogue;
        sound = panel.Sound;
        notes = panel.Notes;
        transition = panel.Transition;
        seconds = Math.Round(Math.Max(100, panel.DurationMs) / 1000.0, 1);
        _ready = true;
    }

    public StoryPanel Panel { get; }
    public string Id => Panel.Id;
    public string? ImagePath { get; }
    public bool HasImage => ImagePath != null;

    [ObservableProperty] int number;
    [ObservableProperty] string shot;
    [ObservableProperty] string camera;
    [ObservableProperty] string action;
    [ObservableProperty] string dialogue;
    [ObservableProperty] string sound;
    [ObservableProperty] string notes;
    [ObservableProperty] string transition;
    [ObservableProperty] double seconds;
    [ObservableProperty] bool isSelected;

    public int DurationMs => (int)Math.Round(Math.Clamp(double.IsFinite(Seconds) ? Seconds : 3, 0.2, 600) * 1000);
    public string DurationText => StoryTools.FormatSeconds(DurationMs);
    public string ShotLine => string.Join(" · ", new[] { Shot, Camera }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()));

    partial void OnShotChanged(string value) => Changed(nameof(ShotLine));
    partial void OnCameraChanged(string value) => Changed(nameof(ShotLine));
    partial void OnActionChanged(string value) => Changed();
    partial void OnDialogueChanged(string value) => Changed();
    partial void OnSoundChanged(string value) => Changed();
    partial void OnNotesChanged(string value) => Changed();
    partial void OnTransitionChanged(string value) => Changed();
    partial void OnSecondsChanged(double value) => Changed(nameof(DurationText));

    void Changed(string? also = null)
    {
        if (also != null) OnPropertyChanged(also);
        if (_ready) _owner.MarkDirty(this);
    }

    /// <summary>Copies the edits into <paramref name="p"/> (a fresh copy from the database).</summary>
    public void ApplyTo(StoryPanel p)
    {
        p.Shot = (Shot ?? "").Trim();
        p.Camera = (Camera ?? "").Trim();
        p.Action = Action ?? "";
        p.Dialogue = Dialogue ?? "";
        p.Sound = Sound ?? "";
        p.Notes = Notes ?? "";
        p.Transition = (Transition ?? "").Trim();
        p.DurationMs = DurationMs;
    }

    public string? DragFilePath => ImagePath;
    public string? DragText => null;
    public IEnumerable<MenuEntry> BuildMenu() => _owner.PanelMenu(this);
}

/// <summary>
/// The storyboard of an entry: panels (frames) with a picture, shot size, camera move, action, dialogue, sound,
/// timing and transition. Pictures live in the entry's "Panels" folder. Plays as an animatic; copies as a shot list.
/// </summary>
public sealed partial class StoryboardViewModel : ObservableObject
{
    static Ledger Ledger => AppServices.Ledger;
    static ToastService Toasts => AppServices.Toasts;

    readonly DispatcherTimer _saveTimer;
    readonly HashSet<PanelItem> _dirty = [];
    string _signature = "";

    public StoryboardViewModel(Entry entry)
    {
        Entry = entry;
        var s = AppServices.Settings;
        aspect = Shots.NormalizeAspect(s.StoryboardAspect) ?? Shots.Aspects[0];
        panelWidth = Math.Clamp(s.StoryboardPanelWidth, 200, 520);
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _saveTimer.Tick += (_, _) => Flush();
    }

    public Entry Entry { get; private set; }
    public ObservableCollection<PanelItem> Panels { get; } = [];

    /// <summary>Raised after the panels were rebuilt (the entry's tab shows how many there are).</summary>
    public event Action? PanelsChanged;
    [ObservableProperty] PanelItem? selected;
    [ObservableProperty] string aspect;
    [ObservableProperty] double panelWidth;
    [ObservableProperty] string totalText = "";
    [ObservableProperty] bool isEmpty = true;

    /// <summary>The picture sits inset in the card (1px border + 5px margin on each side).</summary>
    public double ImageHeight => Math.Round((PanelWidth - 12) / Shots.Ratio(Aspect));
    public IReadOnlyList<string> Aspects => Shots.Aspects;
    public IReadOnlyList<string> ShotSizes => Shots.Sizes;
    public IReadOnlyList<string> Moves => Shots.Moves;
    public IReadOnlyList<string> Transitions => Shots.Transitions;

    bool _syncingAspect;

    /// <summary>The frame shape was picked or typed here: the entry keeps it in its "Aspect ratio" field.</summary>
    public event Action<string>? AspectPicked;

    /// <summary>Takes the frame shape from the entry's "Aspect ratio" field (when it holds one).</summary>
    public void UseAspect(string? fieldValue)
    {
        var shape = Shots.NormalizeAspect(fieldValue);
        if (shape == null || shape == Aspect) return;
        _syncingAspect = true;
        try { Aspect = shape; }
        finally { _syncingAspect = false; }
    }

    partial void OnAspectChanged(string? oldValue, string newValue)
    {
        if (!_syncingAspect)
        {
            var shape = Shots.NormalizeAspect(newValue);
            if (shape == null)
            {
                Toasts.Info("Type a frame shape like 16:9 or 1.85:1.");
                _syncingAspect = true;
                try { Aspect = oldValue ?? Shots.Aspects[0]; }
                finally { _syncingAspect = false; }
                return;
            }
            if (shape != newValue)
            {
                Aspect = shape;
                return;
            }
            AppServices.Settings.StoryboardAspect = shape; // the default for storyboards that do not say
            AppServices.SaveSettings();
            AspectPicked?.Invoke(shape);
        }
        OnPropertyChanged(nameof(ImageHeight));
    }

    partial void OnPanelWidthChanged(double value)
    {
        OnPropertyChanged(nameof(ImageHeight));
        AppServices.Settings.StoryboardPanelWidth = value;
        AppServices.SaveSettingsSoon();
    }

    partial void OnSelectedChanged(PanelItem? oldValue, PanelItem? newValue)
    {
        if (oldValue != null) oldValue.IsSelected = false;
        if (newValue != null) newValue.IsSelected = true;
    }

    /// <summary>Rebuilds the panels when they (or their pictures) changed; keeps them while only the text was edited here.</summary>
    public void Reload(Entry? entry = null, bool force = false)
    {
        if (entry != null) Entry = entry;
        Flush(); // typed edits first, so the panels read below include them
        var panels = Ledger.GetPanels(Entry.Id);
        // Most entries have no storyboard: only look the pictures up when a panel has one.
        var assets = panels.Any(p => p.AssetId != null)
            ? Ledger.GetAssets(AssetOwner.Of(Entry)).ToDictionary(a => a.Id)
            : [];
        string? PathOf(StoryPanel p) =>
            p.AssetId != null && assets.TryGetValue(p.AssetId, out var a) && Ledger.AssetPath(a) is { } path && File.Exists(path) ? path : null;
        var paths = panels.Select(PathOf).ToList();
        var signature = string.Join("|", panels.Select((p, i) => $"{p.Id}:{paths[i]}"));
        if (!force && signature == _signature && Panels.Count == panels.Count)
        {
            UpdateTotal();
            return;
        }
        _signature = signature;
        var selectedId = Selected?.Id;
        Panels.Clear();
        for (int i = 0; i < panels.Count; i++) Panels.Add(new PanelItem(this, panels[i], paths[i], i + 1));
        Selected = selectedId == null ? null : Panels.FirstOrDefault(p => p.Id == selectedId);
        IsEmpty = Panels.Count == 0;
        UpdateTotal();
        PanelsChanged?.Invoke();
    }

    void UpdateTotal()
    {
        int ms = Panels.Sum(p => p.DurationMs);
        TotalText = Panels.Count == 0 ? "" : $"{Panels.Count} panel{(Panels.Count == 1 ? "" : "s")} · {StoryTools.FormatDuration(ms)}";
    }

    public void MarkDirty(PanelItem p)
    {
        _dirty.Add(p);
        _saveTimer.Stop();
        _saveTimer.Start();
        UpdateTotal();
    }

    /// <summary>Saves edited panels.</summary>
    public void Flush()
    {
        _saveTimer.Stop();
        if (_dirty.Count == 0) return;
        var items = _dirty.ToList();
        _dirty.Clear();
        AppServices.Try(() =>
        {
            foreach (var item in items)
            {
                if (Ledger.GetPanel(item.Id) is not { } fresh) continue;
                item.ApplyTo(fresh);
                Ledger.SavePanel(fresh);
            }
        }, "Could not save the storyboard");
    }

    // ------------------------------------------------------------------ adding panels

    int InsertIndex => Selected != null ? Panels.IndexOf(Selected) + 1 : Panels.Count;

    void AfterAdd(string? firstNewId)
    {
        Reload(force: true);
        if (firstNewId != null) Selected = Panels.FirstOrDefault(p => p.Id == firstNewId);
    }

    [RelayCommand]
    void AddPanel()
    {
        Flush();
        StoryPanel? panel = null;
        var template = Selected == null ? null : new StoryPanel { Shot = Selected.Shot, Camera = "", DurationMs = Selected.DurationMs };
        if (AppServices.Try(() => panel = Ledger.AddPanel(Entry.Id, InsertIndex, template: template), "Could not add a panel")) AfterAdd(panel?.Id);
    }

    void InsertAfter(PanelItem p)
    {
        Selected = p;
        AddPanel();
    }

    [RelayCommand]
    async Task AddImages()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Add pictures as panels",
            Multiselect = true,
            Filter = "Images|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.tif;*.tiff|All files|*.*",
        };
        if (dlg.ShowDialog() == true) await AcceptFilesAsync(dlg.FileNames, InsertIndex);
    }

    static List<string> ImagesOnly(IEnumerable<string> paths) =>
        paths.Where(p => File.Exists(p) && AssetKinds.FromPath(p) == AssetKinds.Image).ToList();

    /// <summary>Pictures dropped or picked: each becomes a panel (copied into the entry's Panels folder).</summary>
    public async Task AcceptFilesAsync(IReadOnlyList<string> paths, int? index = null)
    {
        var images = ImagesOnly(paths);
        if (images.Count == 0)
        {
            Toasts.Info("Only pictures become panels.");
            return;
        }
        Flush();
        var assets = await AppServices.Main.ImportAsync(AssetOwner.Of(Entry), images, Ledger.PanelsFolder, quiet: true);
        if (assets.Count == 0) return;
        int at = Math.Clamp(index ?? Panels.Count, 0, Panels.Count);
        string? first = null;
        AppServices.Try(() =>
        {
            foreach (var a in assets.Where(a => a.IsImage))
            {
                var p = Ledger.AddPanel(Entry.Id, at++, a.Id);
                first ??= p.Id;
            }
        }, "Could not add the panels");
        AfterAdd(first);
        Toasts.Success(assets.Count == 1 ? "Added a panel" : $"Added {assets.Count} panels");
    }

    public bool CanAcceptItem(object? item) => item switch
    {
        AssetItem a => a.IsImage && File.Exists(a.Path),
        ScrapItem s => s.IsImage,
        _ => false,
    };

    /// <summary>A picture dragged in from a gallery, the Scrambles or a board.</summary>
    public async Task AcceptItemAsync(object? item, int? index = null)
    {
        Flush();
        int at = Math.Clamp(index ?? Panels.Count, 0, Panels.Count);
        switch (item)
        {
            case AssetItem a when a.Group.All(x => x.Asset.EntryId == Entry.Id):
            {
                // A selection becomes one panel per picture, in the order they were shown.
                string? first = null;
                int added = 0;
                foreach (var picture in a.Group.Where(x => x.IsImage && x.Exists))
                {
                    StoryPanel? p = null;
                    if (!AppServices.Try(() => p = Ledger.AddPanel(Entry.Id, at + added, picture.Id), "Could not add a panel")) break;
                    first ??= p?.Id;
                    added++;
                }
                if (added > 0) AfterAdd(first);
                if (added > 1) Toasts.Success($"Added {added} panels");
                break;
            }
            case AssetItem a:
                await AcceptFilesAsync(a.Group.Where(x => x.IsImage && x.Exists).Select(x => x.Path).ToList(), at);
                break;
            case ScrapItem s when s.IsImage:
            {
                var asset = await s.Owner.PullIntoAsync(s, AssetOwner.Of(Entry), Ledger.PanelsFolder, move: false);
                if (asset == null) return;
                StoryPanel? p = null;
                if (AppServices.Try(() => p = Ledger.AddPanel(Entry.Id, at, asset.Id), "Could not add a panel")) AfterAdd(p?.Id);
                s.Owner.OfferRemoval(s, "Added a panel");
                break;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanDropItem))]
    async Task DropItem(object? item) => await AcceptItemAsync(item);

    bool CanDropItem(object? item) => CanAcceptItem(item);

    /// <summary>Reorders panels; a picture dropped between panels becomes a new panel there.</summary>
    [RelayCommand(CanExecute = nameof(CanReorder))]
    async Task Reorder(ReorderArgs? args)
    {
        if (args?.Target is not PanelItem target) return;
        if (args.Item is PanelItem moved)
        {
            Flush();
            var ids = Panels.Where(p => p != moved).Select(p => p.Id).ToList();
            int i = ids.IndexOf(target.Id) + (args.After ? 1 : 0);
            ids.Insert(Math.Clamp(i, 0, ids.Count), moved.Id);
            if (AppServices.Try(() => Ledger.ReorderPanels(Entry.Id, ids), "Could not reorder")) Reload(force: true);
            return;
        }
        await AcceptItemAsync(args.Item, Panels.IndexOf(target) + (args.After ? 1 : 0));
    }

    bool CanReorder(ReorderArgs? args) => args?.Target is PanelItem && (args.Item is PanelItem || CanAcceptItem(args.Item));

    // ------------------------------------------------------------------ one panel

    /// <summary>Replaces the picture of a panel with a file (copied into the Panels folder).</summary>
    public async Task SetImageFromFileAsync(PanelItem p, string path)
    {
        if (AssetKinds.FromPath(path) != AssetKinds.Image)
        {
            Toasts.Info("That is not a picture.");
            return;
        }
        Flush();
        var assets = await AppServices.Main.ImportAsync(AssetOwner.Of(Entry), [path], Ledger.PanelsFolder, quiet: true);
        if (assets.FirstOrDefault() is not { } asset) return;
        if (AppServices.Try(() => Ledger.SetPanelImage(p.Id, asset.Id), "Could not set the picture")) Reload(force: true);
    }

    public async Task SetImageFromItemAsync(PanelItem p, object? item)
    {
        Flush();
        switch (item)
        {
            case AssetItem a when a.Asset.EntryId == Entry.Id:
                if (AppServices.Try(() => Ledger.SetPanelImage(p.Id, a.Id), "Could not set the picture")) Reload(force: true);
                break;
            case AssetItem a:
                await SetImageFromFileAsync(p, a.Path);
                break;
            case ScrapItem s when s.IsImage:
                var asset = await s.Owner.PullIntoAsync(s, AssetOwner.Of(Entry), Ledger.PanelsFolder, move: false);
                if (asset != null && AppServices.Try(() => Ledger.SetPanelImage(p.Id, asset.Id), "Could not set the picture"))
                {
                    Reload(force: true);
                    s.Owner.OfferRemoval(s, "Set the panel picture");
                }
                break;
        }
    }

    async Task PickImageAsync(PanelItem p)
    {
        var dlg = new OpenFileDialog { Title = $"Picture for panel {p.Number}", Filter = "Images|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.tif;*.tiff" };
        if (dlg.ShowDialog() == true) await SetImageFromFileAsync(p, dlg.FileName);
    }

    void RemoveImage(PanelItem p)
    {
        Flush();
        if (AppServices.Try(() => Ledger.SetPanelImage(p.Id, null), "Could not remove the picture")) Reload(force: true);
    }

    [RelayCommand]
    void Duplicate(PanelItem? p)
    {
        if (p == null) return;
        Flush();
        StoryPanel? copy = null;
        if (AppServices.Try(() => copy = Ledger.DuplicatePanel(p.Id), "Could not duplicate the panel")) AfterAdd(copy?.Id);
    }

    [RelayCommand]
    void Delete(PanelItem? p)
    {
        if (p == null) return;
        Flush();
        StoryPanel? removed = null;
        if (!AppServices.Try(() => removed = Ledger.DeletePanel(p.Id), "Could not delete the panel") || removed == null) return;
        var backup = removed;
        if (Selected == p) Selected = null;
        Reload(force: true);
        Toasts.Deleted($"Deleted panel {p.Number}", () =>
        {
            if (AppServices.Try(() => Ledger.RestorePanel(backup), "Could not bring the panel back")) Reload(force: true);
        });
    }

    public IEnumerable<MenuEntry> PanelMenu(PanelItem p)
    {
        yield return MenuEntry.Item("Play from here", "", () => Play(p));
        yield return MenuEntry.Item("New panel after", "", () => InsertAfter(p));
        yield return MenuEntry.Item("Duplicate", "", () => Duplicate(p));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async(p.HasImage ? "Change picture…" : "Set picture…", "", () => PickImageAsync(p));
        if (p.HasImage)
        {
            yield return MenuEntry.Item("Open picture", "", () => Shell.Open(p.ImagePath));
            yield return MenuEntry.Item("Show in folder", "", () => Shell.Reveal(p.ImagePath));
            yield return MenuEntry.Item("Remove picture", "", () => RemoveImage(p));
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Delete panel", "", () => Delete(p), "Del", danger: true);
    }

    // ------------------------------------------------------------------ whole storyboard

    [RelayCommand]
    void Play(PanelItem? from)
    {
        Flush();
        if (Panels.Count == 0)
        {
            Toasts.Info("Add a panel first.");
            return;
        }
        var start = from ?? Selected;
        static string Plain(string? s) => StoryTools.StripLinks(s).Trim();
        var frames = Panels.Select(p => new AnimaticFrame(p.Number, p.ImagePath, p.ShotLine, Plain(p.Action), Plain(p.Dialogue), Plain(p.Sound), p.Transition.Trim(), p.DurationMs)).ToList();
        AppServices.Main.OpenAnimatic(new AnimaticViewModel(Entry.Title, frames, start == null ? 0 : Panels.IndexOf(start), Aspect));
    }

    [RelayCommand]
    void CopyShotList()
    {
        Flush();
        Shell.CopyText(StoryTools.ShotList(Entry.Title, Ledger.GetPanels(Entry.Id)), "Copied the shot list (a Markdown table)");
    }

    [RelayCommand] void OpenPanelsFolder() => Shell.Reveal(Path.Combine(Ledger.EntryDir(Entry), Ledger.PanelsFolder));
}

/// <summary>One frame of an animatic.</summary>
public sealed record AnimaticFrame(int Number, string? ImagePath, string ShotLine, string Action, string Dialogue, string Sound, string Transition, int DurationMs)
{
    public bool HasImage => ImagePath != null;
    public bool HasDialogue => !string.IsNullOrWhiteSpace(Dialogue);
    public bool HasAction => !string.IsNullOrWhiteSpace(Action);
    public bool HasSound => !string.IsNullOrWhiteSpace(Sound);
    public bool HasShot => !string.IsNullOrWhiteSpace(ShotLine);
    /// <summary>Without a picture the action is shown big in the middle instead.</summary>
    public bool ShowActionCaption => HasImage && HasAction;
    /// <summary>Fades and dissolves animate into this frame; everything else is a cut.</summary>
    public bool FadesIn => Transition.Contains("fade", StringComparison.OrdinalIgnoreCase) || Transition.Contains("dissolve", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Plays a storyboard: each panel for its duration, with captions; Space pauses, arrows step, Esc closes.</summary>
public sealed partial class AnimaticViewModel : ObservableObject
{
    readonly DispatcherTimer _timer;
    DateTime _frameStart;
    double _frameElapsedMs;
    readonly int _totalMs;

    public AnimaticViewModel(string title, IReadOnlyList<AnimaticFrame> frames, int start, string aspect)
    {
        Title = title;
        Frames = frames;
        Ratio = Shots.Ratio(aspect);
        _totalMs = frames.Sum(f => f.DurationMs);
        showCaptions = AppServices.Settings.AnimaticCaptions;
        index = Math.Clamp(start, 0, Math.Max(0, frames.Count - 1));
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
        _timer.Tick += (_, _) => Tick();
        _frameStart = DateTime.UtcNow;
        if (frames.Count > 0 && AppServices.Args.Screenshot == null) _timer.Start();
        else isPlaying = false;
        UpdateProgress();
    }

    public string Title { get; }
    public IReadOnlyList<AnimaticFrame> Frames { get; }
    public double Ratio { get; }
    /// <summary>The frame is laid out 1600 wide and scaled to the window.</summary>
    public double FrameHeight => Math.Round(1600 / Ratio);
    [ObservableProperty] int index;
    [ObservableProperty] bool isPlaying = true;
    [ObservableProperty] bool loop;
    [ObservableProperty] bool showCaptions;
    [ObservableProperty] double frameProgress;
    [ObservableProperty] double totalProgress;
    [ObservableProperty] string timeText = "";

    public AnimaticFrame? Current => Frames.Count == 0 ? null : Frames[Index];
    public string Counter => $"{Index + 1} / {Frames.Count}";

    /// <summary>Raised when a new frame shows: the view fades it in when its transition asks for it.</summary>
    public event Action<AnimaticFrame>? FrameShown;

    partial void OnIndexChanged(int value)
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Counter));
        _frameStart = DateTime.UtcNow;
        _frameElapsedMs = 0;
        UpdateProgress();
        if (Current != null) FrameShown?.Invoke(Current);
    }

    partial void OnIsPlayingChanged(bool value)
    {
        if (value)
        {
            if (Index == Frames.Count - 1 && _frameElapsedMs >= (Current?.DurationMs ?? 0))
            {
                // It had finished: play again from the start.
                if (Index > 0) Index = 0;
                else
                {
                    _frameElapsedMs = 0;
                    if (Current != null) FrameShown?.Invoke(Current);
                }
            }
            _frameStart = DateTime.UtcNow.AddMilliseconds(-_frameElapsedMs);
            _timer.Start();
        }
        else _timer.Stop();
    }

    partial void OnShowCaptionsChanged(bool value)
    {
        AppServices.Settings.AnimaticCaptions = value;
        AppServices.SaveSettings();
    }

    void Tick()
    {
        if (Current is not { } frame) return;
        _frameElapsedMs = (DateTime.UtcNow - _frameStart).TotalMilliseconds;
        if (_frameElapsedMs >= frame.DurationMs)
        {
            if (Index < Frames.Count - 1) Index++;
            else if (Loop) Index = 0;
            else
            {
                _frameElapsedMs = frame.DurationMs;
                IsPlaying = false;
            }
        }
        UpdateProgress();
    }

    void UpdateProgress()
    {
        var dur = Math.Max(1, Current?.DurationMs ?? 1);
        FrameProgress = Math.Clamp(_frameElapsedMs / dur, 0, 1);
        double before = Frames.Take(Index).Sum(f => f.DurationMs);
        double now = before + Math.Min(_frameElapsedMs, dur);
        TotalProgress = _totalMs == 0 ? 0 : now / _totalMs;
        TimeText = $"{StoryTools.FormatDuration((int)now)} / {StoryTools.FormatDuration(_totalMs)}";
    }

    [RelayCommand] void TogglePlay() => IsPlaying = !IsPlaying;

    [RelayCommand]
    void Next()
    {
        if (Index < Frames.Count - 1) Index++;
        else if (Loop) Index = 0;
    }

    [RelayCommand]
    void Prev()
    {
        // Back to the start of this frame first, like a player.
        if (_frameElapsedMs > 800 || Index == 0) { _frameStart = DateTime.UtcNow; _frameElapsedMs = 0; UpdateProgress(); if (Current != null) FrameShown?.Invoke(Current); }
        else Index--;
    }

    [RelayCommand]
    void Restart()
    {
        if (Index == 0) OnIndexChanged(0);
        else Index = 0;
        IsPlaying = true;
    }

    [RelayCommand] void ToggleCaptions() => ShowCaptions = !ShowCaptions;
    [RelayCommand] void ToggleLoop() => Loop = !Loop;

    [RelayCommand]
    void Close()
    {
        _timer.Stop();
        AppServices.Main.CloseAnimatic();
    }

    public void Stop() => _timer.Stop();
}
