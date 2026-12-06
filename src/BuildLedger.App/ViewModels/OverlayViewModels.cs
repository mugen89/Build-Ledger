using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

// ============================================================================ lightbox

public sealed partial class LightboxViewModel : ObservableObject
{
    public LightboxViewModel(IReadOnlyList<AssetItem> items, int index)
    {
        _items = new ObservableCollection<AssetItem>(items);
        this.index = Math.Clamp(index, 0, items.Count - 1);
        _ = LoadAsync();
    }

    readonly ObservableCollection<AssetItem> _items;
    /// <summary>Set while a picture leaves or is replaced in the strip (its list briefly reports "nothing selected").</summary>
    bool _changingItems;
    public IReadOnlyList<AssetItem> Items => _items;
    /// <summary>False for pictures that are not files of an entry (e.g. the Scrambles): no edit, cover or discard.</summary>
    public bool IsManaged { get; init; } = true;
    [ObservableProperty] int index;
    [ObservableProperty] BitmapSource? image;
    [ObservableProperty] bool isLoading;
    [ObservableProperty] bool failed;
    [ObservableProperty] bool showInfo = true;

    /// <summary>
    /// Asks the view to change the zoom: "fit" (the whole picture), "actual" (100%), "in" / "out" (a step),
    /// "toggle" (the whole picture ↔ 100%). The view keeps the zoom and the part of the picture shown.
    /// </summary>
    public event Action<string>? ZoomRequested;
    /// <summary>The zoom as the top bar shows it ("100%"); kept up to date by the view.</summary>
    [ObservableProperty] string zoomLabel = "100%";

    public AssetItem Current => Items[Math.Clamp(Index, 0, Items.Count - 1)];
    public string Counter => $"{Index + 1} / {Items.Count}";
    public bool HasMany => Items.Count > 1;
    /// <summary>The file name is being edited in the top bar (F2, or a click on the name).</summary>
    [ObservableProperty] bool isRenaming;
    [ObservableProperty] string renameText = "";

    partial void OnIndexChanged(int value)
    {
        if (_changingItems || value < 0 || value >= _items.Count) return;
        IsRenaming = false;
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Counter));
        _ = LoadAsync();
    }

    /// <summary>The picture shown is the file at its own size (not a screen-sized copy).</summary>
    bool _fullSize;

    /// <summary>A zoomed-in picture needs more pixels than the screen-sized copy has: loads the file at its own size (once a picture).</summary>
    public void WantFullSize()
    {
        if (_fullSize || IsLoading || Image == null) return;
        _fullSize = true;
        _ = LoadFullSizeAsync();
    }

    async Task LoadFullSizeAsync()
    {
        var item = Current;
        var bmp = await Task.Run(() => ImageIO.Load(item.Path));
        if (item != Current || bmp == null || (Image != null && bmp.PixelWidth <= Image.PixelWidth)) return;
        Image = bmp;
    }

    async Task LoadAsync()
    {
        var item = Current;
        _fullSize = false;
        IsLoading = true;
        Failed = false;
        // Show the cached thumbnail immediately, then the full image.
        Image = AppServices.Thumbs.TryGetCached(item.Path, 400);
        int max = (int)Math.Max(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight) * 2;
        var bmp = await Task.Run(() => ImageIO.Load(item.Path, Math.Max(2048, max)));
        if (item != Current) return;
        IsLoading = false;
        if (bmp == null) { Failed = Image == null; return; }
        Image = bmp;
    }

    [RelayCommand] void Next() { if (Items.Count > 1) Index = (Index + 1) % Items.Count; }
    [RelayCommand] void Prev() { if (Items.Count > 1) Index = (Index - 1 + Items.Count) % Items.Count; }
    [RelayCommand] void Close() => AppServices.Main.Lightbox = null;
    [RelayCommand] void Edit() { if (IsManaged) AppServices.Main.OpenEditor(Current.Asset); }
    [RelayCommand] void OpenExternal() => Shell.Open(Current.Path);
    [RelayCommand] void Reveal() => Shell.Reveal(Current.Path);
    [RelayCommand] void Copy() => Shell.CopyImage(Current.Path);
    [RelayCommand] void ToggleInfo() => ShowInfo = !ShowInfo;
    [RelayCommand] void ToggleActualSize() => ZoomRequested?.Invoke("toggle");
    [RelayCommand] void ZoomIn() => ZoomRequested?.Invoke("in");
    [RelayCommand] void ZoomOut() => ZoomRequested?.Invoke("out");
    [RelayCommand] void ZoomFit() => ZoomRequested?.Invoke("fit");
    [RelayCommand] void ZoomActual() => ZoomRequested?.Invoke("actual");

    [RelayCommand]
    void SetCover()
    {
        if (!IsManaged) return;
        var a = Current.Asset;
        if (a.EntryId != null) AppServices.Try(() => AppServices.Ledger.SetEntryCover(a.EntryId, a.Id), "Could not set the cover");
        else if (a.ProjectId != null) AppServices.Try(() => AppServices.Ledger.SetProjectCover(a.ProjectId, a.Id), "Could not set the cover");
        AppServices.Toasts.Success("Cover updated");
    }

    /// <summary>Deletes the picture and shows the next one (the viewer closes after the last).</summary>
    [RelayCommand]
    void Discard()
    {
        if (!IsManaged) return;
        var item = Current;
        if (!AppServices.Try(() => AppServices.Ledger.DiscardAsset(item.Id), "Could not discard")) return;
        AppServices.Toasts.Deleted($"Deleted “{item.FileName}”. You can restore from Discards.", () =>
            AppServices.Try(() => AppServices.Ledger.RestoreAsset(item.Id), "Could not restore"));
        if (_items.Count <= 1)
        {
            Close();
            return;
        }
        int i = Index;
        ChangeItems(() => _items.RemoveAt(i));
        OnPropertyChanged(nameof(HasMany));
        ShowAt(Math.Min(i, _items.Count - 1));
    }

    void ChangeItems(Action change)
    {
        _changingItems = true;
        try { change(); }
        finally { _changingItems = false; }
    }

    void ShowAt(int i)
    {
        if (Index != i) Index = i;
        else OnIndexChanged(i);
    }

    /// <summary>Opens the picture in its own window, to keep in view while working elsewhere.</summary>
    [RelayCommand]
    void PullOut()
    {
        var item = Current;
        if (!item.Exists) return;
        var title = item.Owner?.OwnerTitle ?? (item.Asset.EntryId != null ? AppServices.Ledger.GetEntry(item.Asset.EntryId)?.Title : null) ?? "Reference";
        ReferenceWindows.OpenPictures([item.ToPicture()], 0, title, item.Asset.EntryId);
    }

    [RelayCommand]
    void BeginRename()
    {
        if (!IsManaged || !Current.Exists) return;
        RenameText = Current.Stem;
        IsRenaming = true;
    }

    [RelayCommand] void CancelRename() => IsRenaming = false;

    /// <summary>Gives the file its new name (the extension stays) and keeps showing it.</summary>
    [RelayCommand]
    void CommitRename()
    {
        if (!IsRenaming) return;
        IsRenaming = false;
        var item = Current;
        var name = (RenameText ?? "").Trim();
        var ext = System.IO.Path.GetExtension(item.FileName);
        if (ext.Length > 0 && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name = name[..^ext.Length];
        if (name.Length == 0 || name == item.Stem) return;
        var ledger = AppServices.Ledger;
        if (!AppServices.Try(() => ledger.RenameAssetFile(ledger.GetAsset(item.Id) ?? item.Asset, name), "Could not rename the file")) return;
        if (ledger.GetAsset(item.Id) is not { } fresh) return;
        int at = Index;
        ChangeItems(() => _items[at] = new AssetItem(fresh, ledger.AssetPath(fresh), item.Owner) { IsCover = item.IsCover, Stamps = item.Stamps, Tags = item.Tags });
        ShowAt(at);
    }
}

// ============================================================================ image editor

public sealed partial class ImageEditorViewModel : ObservableObject, IDisposable
{
    public static ImageEditorViewModel? TryCreate(Asset asset, string path)
    {
        var bmp = ImageIO.Load(path);
        return bmp == null ? null : new ImageEditorViewModel(asset, path, ImageOps.ToBgra(bmp));
    }

    readonly Stack<(BitmapSource Base, Adjustments Adjust)> _undo = new();
    readonly DispatcherTimer _previewTimer;
    BitmapSource _base;
    BitmapSource _previewBase;
    int _previewVersion;
    bool _suppress;

    ImageEditorViewModel(Asset asset, string path, BitmapSource bmp)
    {
        Asset = asset;
        Path = path;
        _base = bmp;
        _previewBase = ImageOps.Downscale(bmp, 1600);
        preview = _previewBase;
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); _ = RenderPreviewAsync(); };
        aspect = Aspects[0];
        UpdateSize();
    }

    public Asset Asset { get; }
    public string Path { get; }
    public string FileName => Asset.FileName;

    [ObservableProperty] BitmapSource preview;
    [ObservableProperty] int pixelWidth;
    [ObservableProperty] int pixelHeight;
    [ObservableProperty] bool hasChanges;
    [ObservableProperty] bool isBusy;
    [ObservableProperty] string panel = "crop";

    // adjustments
    [ObservableProperty] double brightness;
    [ObservableProperty] double contrast;
    [ObservableProperty] double saturation;
    [ObservableProperty] double warmth;
    [ObservableProperty] double exposure;
    [ObservableProperty] double vignette;
    [ObservableProperty] string filter = "none";

    public IReadOnlyList<OptionItem> Filters { get; } =
    [
        new("none", "Original"), new("grayscale", "Grayscale"), new("noir", "Noir"), new("sepia", "Sepia"), new("invert", "Invert"),
    ];

    // crop
    [ObservableProperty] bool isCropping = true; // the editor opens on the crop panel
    [ObservableProperty] Rect cropRect = new(0, 0, 1, 1);
    [ObservableProperty] OptionItem aspect;
    [ObservableProperty] double aspectRatio;

    public IReadOnlyList<OptionItem> Aspects { get; } =
    [
        new("free", "Free"), new("original", "Original"), new("1:1", "Square 1:1"), new("4:5", "Portrait 4:5"), new("2:3", "Portrait 2:3"),
        new("3:4", "Portrait 3:4"), new("9:16", "Tall 9:16"), new("3:2", "Landscape 3:2"), new("4:3", "Landscape 4:3"), new("16:9", "Wide 16:9"),
    ];

    // resize
    [ObservableProperty] int resizeWidth;
    [ObservableProperty] int resizeHeight;
    [ObservableProperty] bool lockRatio = true;

    public Adjustments CurrentAdjustments => new(Brightness, Contrast, Saturation, Warmth, Exposure, Vignette, Filter);
    public string SizeText => $"{PixelWidth} × {PixelHeight}";

    void UpdateSize()
    {
        PixelWidth = _base.PixelWidth;
        PixelHeight = _base.PixelHeight;
        _suppress = true;
        ResizeWidth = PixelWidth;
        ResizeHeight = PixelHeight;
        _suppress = false;
        OnPropertyChanged(nameof(SizeText));
        UpdateAspectRatio();
    }

    partial void OnBrightnessChanged(double value) => AdjustChanged();
    partial void OnContrastChanged(double value) => AdjustChanged();
    partial void OnSaturationChanged(double value) => AdjustChanged();
    partial void OnWarmthChanged(double value) => AdjustChanged();
    partial void OnExposureChanged(double value) => AdjustChanged();
    partial void OnVignetteChanged(double value) => AdjustChanged();
    partial void OnFilterChanged(string value) => AdjustChanged();

    void AdjustChanged()
    {
        if (_suppress) return;
        HasChanges = true;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    async Task RenderPreviewAsync()
    {
        int version = ++_previewVersion;
        var src = _previewBase;
        var adj = CurrentAdjustments;
        var result = await Task.Run(() => ImageOps.Apply(src, adj));
        if (version == _previewVersion) Preview = result;
    }

    partial void OnAspectChanged(OptionItem value) => UpdateAspectRatio();

    void UpdateAspectRatio()
    {
        AspectRatio = Aspect?.Id switch
        {
            "original" => (double)PixelWidth / Math.Max(1, PixelHeight),
            { } s when s.Contains(':') => double.Parse(s.Split(':')[0]) / double.Parse(s.Split(':')[1]),
            _ => 0,
        };
    }

    partial void OnResizeWidthChanged(int value)
    {
        if (_suppress || !LockRatio || PixelWidth == 0) return;
        _suppress = true;
        ResizeHeight = Math.Max(1, (int)Math.Round(value * (double)PixelHeight / PixelWidth));
        _suppress = false;
    }

    partial void OnResizeHeightChanged(int value)
    {
        if (_suppress || !LockRatio || PixelHeight == 0) return;
        _suppress = true;
        ResizeWidth = Math.Max(1, (int)Math.Round(value * (double)PixelWidth / PixelHeight));
        _suppress = false;
    }

    void PushUndo() => _undo.Push((_base, CurrentAdjustments));

    void SetBase(BitmapSource bmp)
    {
        _base = bmp;
        _previewBase = ImageOps.Downscale(bmp, 1600);
        HasChanges = true;
        UpdateSize();
        _ = RenderPreviewAsync();
        UndoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand] void SetPanel(string p) { Panel = p; IsCropping = p == "crop"; }
    [RelayCommand] void RotateLeft() { PushUndo(); SetBase(ImageOps.Rotate(_base, 270)); }
    [RelayCommand] void RotateRight() { PushUndo(); SetBase(ImageOps.Rotate(_base, 90)); }
    [RelayCommand] void FlipHorizontal() { PushUndo(); SetBase(ImageOps.Flip(_base, true)); }
    [RelayCommand] void FlipVertical() { PushUndo(); SetBase(ImageOps.Flip(_base, false)); }

    [RelayCommand]
    void ApplyCrop()
    {
        var r = CropRect;
        if (r.Width >= 0.999 && r.Height >= 0.999) return;
        var px = new Int32Rect((int)Math.Round(r.X * PixelWidth), (int)Math.Round(r.Y * PixelHeight),
            (int)Math.Round(r.Width * PixelWidth), (int)Math.Round(r.Height * PixelHeight));
        if (px.Width < 2 || px.Height < 2) return;
        PushUndo();
        SetBase(ImageOps.Crop(_base, px));
        CropRect = new Rect(0, 0, 1, 1);
    }

    /// <summary>A crop selection is on screen but not applied yet.</summary>
    bool HasPendingCrop => IsCropping && (CropRect.Width < 0.999 || CropRect.Height < 0.999);

    /// <summary>Saving keeps what is on screen: a crop that was drawn but not applied is applied first.</summary>
    void ApplyPendingCrop()
    {
        if (HasPendingCrop) ApplyCrop();
    }

    [RelayCommand] void ResetCrop() => CropRect = new Rect(0, 0, 1, 1);

    [RelayCommand]
    void ApplyResize()
    {
        if (ResizeWidth < 1 || ResizeHeight < 1 || (ResizeWidth == PixelWidth && ResizeHeight == PixelHeight)) return;
        if (ResizeWidth > 16384 || ResizeHeight > 16384) { AppServices.Toasts.Warn("That size is too large (max 16384 px)."); return; }
        PushUndo();
        SetBase(ImageOps.Resize(_base, ResizeWidth, ResizeHeight));
    }

    [RelayCommand]
    void ScaleBy(string percent)
    {
        if (!double.TryParse(percent, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var p)) return;
        _suppress = true;
        ResizeWidth = Math.Max(1, (int)Math.Round(PixelWidth * p / 100));
        ResizeHeight = Math.Max(1, (int)Math.Round(PixelHeight * p / 100));
        _suppress = false;
    }

    [RelayCommand]
    void ResetAdjustments()
    {
        _suppress = true;
        Brightness = Contrast = Saturation = Warmth = Exposure = Vignette = 0;
        Filter = "none";
        _suppress = false;
        _ = RenderPreviewAsync();
    }

    bool CanUndo() => _undo.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    void Undo()
    {
        if (_undo.Count == 0) return;
        var (b, a) = _undo.Pop();
        _suppress = true;
        Brightness = a.Brightness; Contrast = a.Contrast; Saturation = a.Saturation; Warmth = a.Warmth;
        Exposure = a.Exposure; Vignette = a.Vignette; Filter = a.Filter;
        _suppress = false;
        _base = b;
        _previewBase = ImageOps.Downscale(b, 1600);
        UpdateSize();
        _ = RenderPreviewAsync();
        UndoCommand.NotifyCanExecuteChanged();
    }

    async Task<string?> RenderToTempAsync()
    {
        var ext = ImageIO.EditableOutputExtension(System.IO.Path.GetExtension(Path));
        var dir = AppServices.Paths.IncomingDir;
        Directory.CreateDirectory(dir);
        var temp = System.IO.Path.Combine(dir, $"edit_{Ids.New()}{ext}");
        var b = _base;
        var adj = CurrentAdjustments;
        try
        {
            await Task.Run(() => ImageIO.Save(ImageOps.Apply(b, adj), temp));
            return temp;
        }
        catch (Exception ex)
        {
            Log.Error("Saving the edited image failed", ex);
            AppServices.Toasts.Error($"Could not save: {ex.Message}");
            return null;
        }
    }

    [RelayCommand]
    async Task SaveCopy()
    {
        ApplyPendingCrop();
        IsBusy = true;
        try
        {
            var temp = await RenderToTempAsync();
            if (temp == null) return;
            var name = System.IO.Path.GetFileNameWithoutExtension(Asset.FileName) + "_edit" + System.IO.Path.GetExtension(temp);
            var original = AppServices.Ledger.GetAsset(Asset.Id) ?? Asset;
            if (AppServices.Try(() => AppServices.Ledger.AddDerivedFile(original, temp, name), "Could not add the copy"))
            {
                AppServices.Toasts.Success($"Saved a copy as {name}");
                AppServices.Main.CloseEditor();
            }
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    async Task Replace()
    {
        if (!await AppServices.Dialogs.ConfirmAsync("Replace the original?",
                "The edited image takes the original's place. The original is kept in Discards, so you can restore it.", "Replace"))
            return;
        ApplyPendingCrop();
        IsBusy = true;
        try
        {
            var temp = await RenderToTempAsync();
            if (temp == null) return;
            var original = AppServices.Ledger.GetAsset(Asset.Id) ?? Asset;
            if (AppServices.Try(() => AppServices.Ledger.ReplaceWithEdited(original, temp), "Could not replace the image"))
            {
                AppServices.Toasts.Success("Image updated (original kept in Discards)");
                AppServices.Main.CloseEditor();
            }
        }
        finally { IsBusy = false; }
    }

    public async void RequestClose()
    {
        if ((HasChanges || HasPendingCrop) &&
            !await AppServices.Dialogs.ConfirmAsync("Discard your edits?", "Your changes to this image will be lost.", "Discard edits", danger: true))
            return;
        AppServices.Main.CloseEditor();
    }

    [RelayCommand] void Close() => RequestClose();

    public void Dispose() => _previewTimer.Stop();
}

// ============================================================================ command palette

public sealed class PaletteItem
{
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public string Glyph { get; init; } = "";
    public string? Color { get; init; }
    public string Group { get; init; } = "";
    public string? Snippet { get; init; }
    public required Action Run { get; init; }
}

public sealed partial class CommandPaletteViewModel : ObservableObject
{
    public CommandPaletteViewModel() => Build();

    public ObservableCollection<PaletteItem> Results { get; } = [];
    [ObservableProperty] string query = "";
    [ObservableProperty] PaletteItem? selected;

    partial void OnQueryChanged(string value) => Build();

    IEnumerable<PaletteItem> Commands()
    {
        var main = AppServices.Main;
        foreach (var k in EntryKinds.ForProject(main.ActiveProjectId))
            yield return new PaletteItem { Title = $"New {k.Singular.ToLowerInvariant()}", Glyph = k.Glyph, Color = k.Color, Group = "Create", Run = () => _ = main.NewEntryAsync(k.Id, main.ActiveProjectId) };
        if (main.ActiveProjectId is { } sectionProject)
            yield return new PaletteItem
            {
                Title = "Add a section to this project", Subtitle = "Scenes, quests, factions… with the parts you pick", Glyph = "\uE710", Group = "Create",
                Run = () => _ = SectionActions.AddAsync(sectionProject),
            };
        yield return new PaletteItem { Title = "New project", Glyph = "", Group = "Create", Run = () => main.NewProjectCommand.Execute(null) };
        yield return new PaletteItem { Title = "Quick note to Inbox", Glyph = "", Group = "Create", Subtitle = "Ctrl+Shift+N", Run = () => main.QuickNoteCommand.Execute(null) };
        yield return new PaletteItem { Title = "Go to Home", Glyph = "", Group = "Go to", Run = main.GoHome };
        yield return new PaletteItem { Title = "Go to Inbox", Glyph = "", Group = "Go to", Run = () => main.GoInboxCommand.Execute(null) };
        yield return new PaletteItem { Title = "Go to Prompt library", Glyph = "", Group = "Go to", Run = () => main.GoPromptsCommand.Execute(null) };
        yield return new PaletteItem { Title = "Go to Tags", Glyph = "", Group = "Go to", Run = () => main.GoTagsCommand.Execute(null) };
        yield return new PaletteItem { Title = "Go to Discards", Glyph = "", Group = "Go to", Run = () => main.GoDiscardsCommand.Execute(null) };
        yield return new PaletteItem { Title = "Settings", Glyph = "", Group = "Go to", Subtitle = "Ctrl+,", Run = () => main.GoSettingsCommand.Execute(null) };
        yield return new PaletteItem
        {
            Title = main.QuietDeletes ? "Turn quiet deleting off" : "Turn quiet deleting on", Glyph = "\uE708", Group = "View",
            Subtitle = main.QuietDeletes ? "Ask and show a note again when deleting" : "No questions or notes when deleting", Run = () => main.ToggleQuietDeletesCommand.Execute(null),
        };
        yield return new PaletteItem { Title = "Toggle sidebar", Glyph = "", Group = "View", Subtitle = "Ctrl+\\", Run = () => main.ToggleSidebarCommand.Execute(null) };
        yield return new PaletteItem { Title = main.IsScramblesOpen ? "Hide the Scrambles" : "Show the Scrambles", Glyph = "\uE7B8", Group = "View", Subtitle = "Ctrl+Shift+S", Run = () => main.ToggleScramblesCommand.Execute(null) };
        yield return new PaletteItem { Title = "Write a note to the Scrambles", Glyph = "\uE70B", Group = "Create", Run = () => _ = main.Scrambles.WriteIn(ScrapPiles.Scraps) };
        yield return new PaletteItem
        {
            Title = "Write a prompt snippet", Subtitle = "A bit of a prompt to keep at hand in the Scrambles", Glyph = "\uE945", Group = "Create",
            Run = () => _ = main.Scrambles.WriteIn(ScrapPiles.Prompts),
        };
        yield return new PaletteItem { Title = "Browse the Scrambles", Subtitle = "Scraps as a page", Glyph = "\uE7B8", Group = "Go to", Run = () => main.OpenScramblesPage(ScrapPiles.Scraps) };
        yield return new PaletteItem { Title = "Browse the prompt snippets", Subtitle = "The Scrambles' prompts as a page", Glyph = "\uE945", Group = "Go to", Run = () => main.OpenScramblesPage(ScrapPiles.Prompts) };
        yield return new PaletteItem { Title = "Open the Scrambles folder", Glyph = "\uE838", Group = "Data", Run = () => ScramblesViewModel.OpenPileFolder(ScrapPiles.Scraps) };
        yield return new PaletteItem { Title = "Open the Prompt Snippets folder", Glyph = "\uE838", Group = "Data", Run = () => ScramblesViewModel.OpenPileFolder(ScrapPiles.Prompts) };
        if (main.ActiveProjectId is { } pid && AppServices.Ledger.GetProject(pid) is { } project)
        {
            yield return new PaletteItem { Title = $"Open the story of {project.Name}", Subtitle = "Outline, flow and brainstorm", Glyph = "\uE736", Group = "Go to", Run = () => OpenProjectTab(pid, ProjectViewModel.StoryTab) };
            yield return new PaletteItem { Title = $"Open the board of {project.Name}", Glyph = "\uE81E", Group = "Go to", Run = () => OpenProjectTab(pid, ProjectViewModel.BoardTab) };
            foreach (var r in StoryTools.AiRequests)
                yield return new PaletteItem
                {
                    Title = $"Copy the story for an AI: {r.Name}", Subtitle = "Your outline and this request, ready to paste into a chat", Glyph = "\uE8C8", Group = "Story",
                    Run = () => CopyStoryPrompt(pid, r),
                };
        }
        if (main.CurrentPage is EntryViewModel { Storyboard.Panels.Count: > 0 } ev)
        {
            yield return new PaletteItem { Title = "Play the animatic", Subtitle = ev.Storyboard.TotalText, Glyph = "\uE786", Group = "Storyboard", Run = () => ev.Storyboard.PlayCommand.Execute(null) };
            yield return new PaletteItem { Title = "Copy the shot list", Subtitle = "A Markdown table of every panel", Glyph = "\uE8C8", Group = "Storyboard", Run = () => ev.Storyboard.CopyShotListCommand.Execute(null) };
        }
        foreach (var t in AppServices.Theme.Themes)
            yield return new PaletteItem { Title = $"Theme: {t.Name}", Subtitle = t.Description, Glyph = "", Color = t.Accent, Group = "Theme", Run = () => main.SetTheme(t.Id) };
        yield return new PaletteItem
        {
            Title = "Back up the database now", Glyph = "", Group = "Data",
            Run = () =>
            {
                try
                {
                    var path = Backups.BackupDatabase(AppServices.Ledger, AppServices.Settings.BackupsToKeep);
                    AppServices.Toasts.Show("Backup saved", ToastKind.Success, "Show", () => Shell.Reveal(path));
                }
                catch (Exception ex) { AppServices.Toasts.Error($"Backup failed: {ex.Message}"); }
            },
        };
        yield return new PaletteItem { Title = "Open the data folder", Glyph = "", Group = "Data", Run = () => Shell.Reveal(AppServices.Paths.Root) };
    }

    static void OpenProjectTab(string projectId, string tab)
    {
        var main = AppServices.Main;
        if (main.CurrentPage is ProjectViewModel pv && pv.Project.Id == projectId) pv.Tab = tab;
        else main.Navigate(new NavRoute(PageIds.Project, projectId, tab));
    }

    static void CopyStoryPrompt(string projectId, StoryTools.AiRequest request)
    {
        AppServices.Main.CurrentPage?.Flush(); // the card being typed goes in too
        string? prompt = null;
        if (AppServices.Try(() => prompt = AppServices.Ledger.BuildStoryPrompt(projectId, request.Instruction, null), "Could not build the prompt") && prompt != null)
            Shell.CopyText(prompt, $"Copied the prompt for “{request.Name}”: paste it into your AI chat");
    }

    void Build()
    {
        Results.Clear();
        var q = Query.Trim();
        var main = AppServices.Main;
        if (q.Length == 0)
        {
            foreach (var e in AppServices.Ledger.GetRecentEntries(6))
            {
                var kind = EntryKinds.Get(e.Kind);
                var id = e.Id;
                Results.Add(new PaletteItem
                {
                    Title = e.Title, Subtitle = AppServices.Ledger.LocationLabel(e), Glyph = kind.Glyph, Color = kind.Color, Group = "Recent",
                    Run = () => main.OpenEntry(id),
                });
            }
            foreach (var c in Commands().Where(c => c.Group != "Theme")) Results.Add(c);
        }
        else
        {
            foreach (var hit in AppServices.Ledger.Search(q, 24))
            {
                var h = hit;
                Results.Add(new PaletteItem
                {
                    Title = h.Title, Subtitle = h.Subtitle, Snippet = h.Snippet,
                    Glyph = h.Type switch { "project" => "", "tag" => "", _ => EntryKinds.Get(h.Kind).Glyph },
                    Color = h.Type == "entry" ? EntryKinds.Get(h.Kind).Color : null,
                    Group = h.Type switch { "project" => "Projects", "tag" => "Tags", _ => "Entries" },
                    Run = h.Type switch
                    {
                        "project" => () => main.OpenProject(h.Id),
                        "tag" => () => main.Navigate(new NavRoute(PageIds.Tags, h.Id)),
                        _ => () => main.OpenEntry(h.Id),
                    },
                });
            }
            foreach (var c in Commands().Where(c => c.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase))) Results.Add(c);
            Results.Add(new PaletteItem
            {
                Title = $"Create note “{q}”", Glyph = "", Group = "Create",
                Run = () => { if (main.CaptureNote(q) is { } e) main.OpenEntry(e.Id); },
            });
            Results.Add(new PaletteItem
            {
                Title = $"Create character “{q}”", Glyph = "", Color = EntryKinds.Get(EntryKinds.Character).Color, Group = "Create",
                Run = () =>
                {
                    Entry? e = null;
                    if (AppServices.Try(() => e = AppServices.Ledger.CreateEntry(main.ActiveProjectId, EntryKinds.Character, q), "Could not create") && e != null)
                        main.OpenEntry(e.Id);
                },
            });
        }
        Selected = Results.FirstOrDefault();
    }

    public void Move(int delta)
    {
        if (Results.Count == 0) return;
        int i = Selected == null ? 0 : Results.IndexOf(Selected);
        Selected = Results[(i + delta + Results.Count) % Results.Count];
    }

    [RelayCommand]
    public void Execute(PaletteItem? item)
    {
        item ??= Selected;
        if (item == null) return;
        AppServices.Main.ClosePalette();
        try { item.Run(); }
        catch (Exception ex) { AppServices.Toasts.Error(ex.Message); }
    }

    [RelayCommand] void Close() => AppServices.Main.ClosePalette();
}
