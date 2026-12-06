using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace BuildLedger.App.ViewModels;

public sealed partial class AssetItem : ObservableObject, IDragPayload, IMenuProvider, IPullOut
{
    public AssetItem(Asset asset, string path, GalleryViewModel? owner)
    {
        Asset = asset;
        Path = path;
        Owner = owner;
    }

    public Asset Asset { get; }
    public string Path { get; }
    public GalleryViewModel? Owner { get; }
    public string Id => Asset.Id;
    public string FileName => Asset.FileName;
    public bool IsImage => Asset.IsImage;
    public string Glyph => AssetKinds.Glyph(Asset.Kind);
    public string Extension => System.IO.Path.GetExtension(Asset.FileName).TrimStart('.').ToUpperInvariant();
    public string Caption => Asset.Caption;
    public string Collection => Asset.Collection;
    /// <summary>The folder the file sits in, for display ("Scenes / Tavern", or "Top level").</summary>
    public string FolderText => Asset.Folder.Length > 0 ? Asset.Folder.Replace("/", " / ") : "Top level";
    public string SizeText => BytesConverter.Format(Asset.SizeBytes);
    public string Dimensions => Asset.Width > 0 ? $"{Asset.Width} × {Asset.Height}" : "";
    public string Details => Dimensions.Length > 0 ? $"{Dimensions} · {SizeText}" : $"{Extension} · {SizeText}";
    public bool Exists => File.Exists(Path);
    public IReadOnlyList<Stamp> Stamps { get; init; } = [];
    public IReadOnlyList<Tag> Tags { get; init; } = [];
    public bool IsCover { get; init; }
    public string Display => string.IsNullOrWhiteSpace(Asset.Caption) ? Asset.FileName : Asset.Caption;

    /// <summary>Picked in its gallery (click, Ctrl+click, Shift+click or a box drawn around it).</summary>
    [ObservableProperty] bool isSelected;

    /// <summary>The name is being edited right on the card (F2).</summary>
    [ObservableProperty] bool isRenaming;
    [ObservableProperty] string renameText = "";

    /// <summary>The file name without its extension (what a rename edits).</summary>
    public string Stem => System.IO.Path.GetFileNameWithoutExtension(Asset.FileName);

    /// <summary>The files that go along with this one: its gallery's whole selection when it is part of it.</summary>
    public IReadOnlyList<AssetItem> Group => Owner?.GroupOf(this) ?? [this];

    public string? DragFilePath => Path;
    public string? DragText => string.Join(Environment.NewLine, Group.Select(a => $"![[{a.Asset.FileName}]]"));
    IReadOnlyList<string> IDragPayload.DragFilePaths => Group.Select(a => a.Path).ToList();
    IReadOnlyList<object> IDragPayload.DragGroup => Group;

    /// <summary>The picture as a reference window shows it.</summary>
    public RefPicture ToPicture() => new(Path, Display, Asset.Id, Asset.Width, Asset.Height);

    public string? PullOutPreview => IsImage && Exists ? Path : null;

    public void PullOut(System.Windows.Point? at)
    {
        if (Owner != null) Owner.PullOut(this, at: at);
        else if (IsImage && Exists) ReferenceWindows.OpenPictures([ToPicture()], 0, Display, Asset.EntryId, at);
    }

    public IEnumerable<MenuEntry> BuildMenu() => Owner?.MenuFor(this) ?? [];
}

/// <summary>A sub folder shown as a tile inside a folder: open it, drop files or folders on it.</summary>
public sealed partial class FolderItem : ObservableObject, IMenuProvider, IDragPayload
{
    public FolderItem(GalleryViewModel owner, string path, int count, int subfolders, IReadOnlyList<string> thumbs)
    {
        Owner = owner;
        Path = path;
        Count = count;
        Subfolders = subfolders;
        Thumbs = thumbs;
        AcceptCommand = new RelayCommand<object?>(item => owner.DropInto(path, item), item => owner.CanDropInto(path, item));
    }

    public GalleryViewModel Owner { get; }
    public string Path { get; }
    public string Name => Vault.LastSegment(Path);
    public int Count { get; }
    public int Subfolders { get; }
    public IReadOnlyList<string> Thumbs { get; }
    public bool HasThumbs => Thumbs.Count > 0;
    /// <summary>The first picture inside, shown on the tile.</summary>
    public string? Cover => Thumbs.Count > 0 ? Thumbs[0] : null;
    public string Summary => GalleryViewModel.Describe(Count, Subfolders);
    public IRelayCommand<object?> AcceptCommand { get; }

    public string? DragFilePath => null;
    public string? DragText => null;

    public IEnumerable<MenuEntry> BuildMenu() => Owner.MenuFor(this);
}

/// <summary>A chip of the folder strip ("All", top-level folders, "Top level") or a crumb of the folder path.</summary>
public sealed partial class FolderChip : ObservableObject, IMenuProvider
{
    readonly GalleryViewModel _owner;

    public FolderChip(GalleryViewModel owner, string? path, string label, int count, string? glyph = null)
    {
        _owner = owner;
        Path = path;
        Label = label;
        Count = count;
        Glyph = glyph;
        AcceptCommand = new RelayCommand<object?>(item => owner.DropInto(path!, item), item => path != null && owner.CanDropInto(path, item));
    }

    /// <summary>The folder ("" = top level); null for "All files".</summary>
    public string? Path { get; }
    /// <summary>For the chip strip's SelectedValuePath.</summary>
    public string Id => Path ?? "*";
    public string Label { get; }
    public int Count { get; }
    public string? Glyph { get; }
    public string? Color => null;
    [ObservableProperty] bool isSelected;
    public IRelayCommand<object?> AcceptCommand { get; }

    public IEnumerable<MenuEntry> BuildMenu() => _owner.MenuFor(this);
}

/// <summary>Files of an entry (gallery) or of a project (project files), in real, nestable folders.</summary>
public sealed partial class GalleryViewModel : ObservableObject
{
    static Ledger Ledger => AppServices.Ledger;
    const string TopLevelLabel = "Top level";

    public GalleryViewModel(AssetOwner owner)
    {
        Owner = owner;
        thumbSize = Math.Clamp(AppServices.Settings.GalleryThumbSize, 110, 320);
        Reload();
    }

    public AssetOwner Owner { get; private set; }
    /// <summary>The files shown: the current folder's (or all of them).</summary>
    public ObservableCollection<AssetItem> Items { get; } = [];
    /// <summary>Sub folders of the current folder.</summary>
    public ObservableCollection<FolderItem> Folders { get; } = [];
    /// <summary>"All" + the top-level folders (+ "Top level" when loose files exist).</summary>
    public ObservableCollection<FolderChip> Chips { get; } = [];
    /// <summary>The path to the current folder: All files › Scenes › Tavern.</summary>
    public ObservableCollection<FolderChip> Crumbs { get; } = [];
    [ObservableProperty] FolderChip? selectedChip;
    [ObservableProperty] double thumbSize;
    [ObservableProperty] int totalCount;
    [ObservableProperty] bool isEmpty = true;
    [ObservableProperty] bool isFolderEmpty;
    [ObservableProperty] bool noMatches;
    [ObservableProperty] string filter = "";
    /// <summary>The folder being looked at ("" = the top level); null shows every file.</summary>
    [ObservableProperty] string? currentFolder;
    [ObservableProperty] string folderSummary = "";
    [ObservableProperty] int selectedCount;
    readonly List<AssetItem> _all = [];
    IReadOnlyList<FolderInfo> _folders = [];
    /// <summary>Ids of the selected files, so the selection survives a reload.</summary>
    readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);
    /// <summary>Where Shift+click and Shift+arrows extend from, and the file the arrow keys move.</summary>
    AssetItem? _anchor, _lead;

    public IReadOnlyList<AssetItem> AllItems => _all;
    public bool HasSelection => SelectedCount > 0;
    public bool AllSelected => Items.Count > 0 && SelectedCount == Items.Count;
    public string SelectionText => SelectedCount == 1 ? "1 selected" : $"{SelectedCount} selected";
    /// <summary>The selected files, in the order they are shown.</summary>
    public IReadOnlyList<AssetItem> Selection => Items.Where(i => i.IsSelected).ToList();
    /// <summary>The file the keyboard is on (the last one clicked or reached with the arrow keys).</summary>
    public AssetItem? Lead => _lead != null && Items.Contains(_lead) ? _lead : null;
    public string OwnerTitle => Owner.Entry?.Title ?? Owner.Project?.Name ?? "Reference";
    public bool IsAll => CurrentFolder == null;
    public bool IsInFolder => CurrentFolder != null;
    public bool CanEditFolder => !string.IsNullOrEmpty(CurrentFolder);
    public string CurrentFolderName => CurrentFolder switch { null => "All files", "" => TopLevelLabel, var f => Vault.LastSegment(f) };
    public string EmptyTitle => CurrentFolder == null ? "No files yet" : $"“{CurrentFolderName}” is empty";
    public bool ShowCaptions => AppServices.Settings.ShowCaptions;
    public string OwnerDir => Ledger.OwnerDir(Owner);
    public string DropHelp => Owner.Entry != null
        ? "Images from Explorer or straight from your browser, paste with Ctrl+V, or click to pick files. They're copied into this entry's folder. Make folders (“Scenes/Tavern”) to keep them sorted."
        : "Drop moodboards, documents, audio or 3D files that belong to the whole project. They're copied into the project's “_Project Files” folder, sorted by type.";

    /// <summary>Folder new imports go to: the folder being looked at, or the default per file kind.</summary>
    public string? TargetCollection => string.IsNullOrEmpty(CurrentFolder) ? null : CurrentFolder;

    partial void OnThumbSizeChanged(double value) => AppServices.Settings.GalleryThumbSize = value;

    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(SelectionText));
    }

    bool _syncingChip;

    partial void OnSelectedChipChanged(FolderChip? value)
    {
        if (_syncingChip || value == null) return;
        CurrentFolder = value.Path;
    }

    partial void OnCurrentFolderChanged(string? value)
    {
        foreach (var a in _all) a.IsSelected = false;
        _selectedIds.Clear();
        _anchor = _lead = null;
        OnPropertyChanged(nameof(IsAll));
        OnPropertyChanged(nameof(IsInFolder));
        OnPropertyChanged(nameof(CanEditFolder));
        OnPropertyChanged(nameof(CurrentFolderName));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(TargetCollection));
        SyncChip();
        ApplyFilter();
    }

    partial void OnFilterChanged(string value) => ApplyFilter();

    public void Reload()
    {
        // Refresh the owner (its folder may have moved).
        if (Owner.Entry != null && Ledger.GetEntry(Owner.Entry.Id) is { } e) Owner = AssetOwner.Of(e);
        else if (Owner.Project != null && Ledger.GetProject(Owner.Project.Id) is { } p) Owner = AssetOwner.Of(p);

        var assets = Ledger.GetAssets(Owner);
        var dir = Ledger.OwnerDir(Owner);
        var ids = assets.Select(a => a.Id).ToList();
        var stamps = Ledger.GetStampsForMany(ids);
        var tags = Ledger.GetTagsForMany(ids);
        var coverId = Owner.Entry?.CoverAssetId ?? Owner.Project?.CoverAssetId;
        _all.Clear();
        foreach (var a in assets)
        {
            _all.Add(new AssetItem(a, Ledger.AssetPath(a, dir), this)
            {
                Stamps = stamps.GetValueOrDefault(a.Id) ?? [],
                Tags = tags.GetValueOrDefault(a.Id) ?? [],
                IsCover = a.Id == coverId,
                IsSelected = _selectedIds.Contains(a.Id),
            });
        }
        TotalCount = _all.Count;
        _anchor = _anchor == null ? null : _all.FirstOrDefault(a => a.Id == _anchor.Id);
        _lead = _lead == null ? null : _all.FirstOrDefault(a => a.Id == _lead.Id);
        _folders = Ledger.GetFolders(Owner, assets);

        // A folder that went away (renamed, moved or deleted elsewhere): show the nearest one left.
        var current = CurrentFolder;
        while (!string.IsNullOrEmpty(current) && !_folders.Any(f => string.Equals(f.Path, current, StringComparison.OrdinalIgnoreCase)))
            current = Ledger.ParentFolder(current);
        if (current == "" && !_all.Any(a => a.Asset.Folder.Length == 0)) current = null;
        if (current != null && current.Length > 0)
            current = _folders.First(f => string.Equals(f.Path, current, StringComparison.OrdinalIgnoreCase)).Path;

        _syncingChip = true;
        Chips.Clear();
        Chips.Add(new FolderChip(this, null, "All", _all.Count));
        foreach (var f in _folders.Where(f => f.Depth == 0))
            Chips.Add(new FolderChip(this, f.Path, f.Name, Ledger.CountInFolder(assets, f.Path)));
        var loose = _all.Count(a => a.Asset.Folder.Length == 0);
        if (loose > 0) Chips.Add(new FolderChip(this, "", TopLevelLabel, loose));
        _syncingChip = false;

        if (!string.Equals(current, CurrentFolder, StringComparison.Ordinal)) CurrentFolder = current; // applies the filter
        else
        {
            SyncChip();
            ApplyFilter();
        }
    }

    void SyncChip()
    {
        var top = CurrentFolder switch { null => null, "" => "", var f => f.Split('/')[0] };
        var chip = Chips.FirstOrDefault(c => string.Equals(c.Path, top, StringComparison.OrdinalIgnoreCase)) ?? Chips.FirstOrDefault();
        _syncingChip = true;
        foreach (var c in Chips) c.IsSelected = c == chip;
        SelectedChip = chip;
        _syncingChip = false;
    }

    public static string Describe(int files, int folders)
    {
        if (files == 0 && folders == 0) return "Empty";
        var parts = new List<string>();
        if (files > 0) parts.Add(files == 1 ? "1 file" : $"{files} files");
        if (folders > 0) parts.Add(folders == 1 ? "1 folder" : $"{folders} folders");
        return string.Join(" · ", parts);
    }

    void ApplyFilter()
    {
        var folder = CurrentFolder;
        var search = Filter.Trim();
        IEnumerable<AssetItem> q = _all;
        if (folder != null)
        {
            // Searching looks inside the sub folders too.
            q = search.Length > 0 && folder.Length > 0
                ? q.Where(a => Vault.IsInFolder(a.Asset.Folder, folder))
                : q.Where(a => string.Equals(a.Asset.Folder, folder, StringComparison.OrdinalIgnoreCase));
        }
        if (search.Length > 0)
        {
            q = q.Where(a => a.FileName.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                             || a.Caption.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                             || a.Asset.Folder.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                             || a.Tags.Any(t => t.Name.Contains(search.TrimStart('#'), StringComparison.CurrentCultureIgnoreCase)));
        }
        Items.Clear();
        foreach (var a in q) Items.Add(a);

        Folders.Clear();
        if (folder != null && search.Length == 0)
        {
            var assets = _all.Select(a => a.Asset).ToList();
            foreach (var f in ChildFolders(folder))
            {
                var thumbs = _all.Where(a => a.IsImage && Vault.IsInFolder(a.Asset.Folder, f.Path)).Take(3).Select(a => a.Path).ToList();
                Folders.Add(new FolderItem(this, f.Path, Ledger.CountInFolder(assets, f.Path), ChildFolders(f.Path).Count(), thumbs));
            }
        }

        Crumbs.Clear();
        if (folder == null) Crumbs.Add(new FolderChip(this, null, "All files", 0, ""));
        else
        {
            Crumbs.Add(new FolderChip(this, null, "All files", 0, ""));
            if (folder.Length == 0) Crumbs.Add(new FolderChip(this, "", TopLevelLabel, 0));
            else
            {
                var segments = folder.Split('/');
                for (int i = 0; i < segments.Length; i++)
                    Crumbs.Add(new FolderChip(this, string.Join('/', segments[..(i + 1)]), segments[i], 0));
            }
        }

        IsEmpty = _all.Count == 0 && !_folders.Any(f => f.Exists && !Ledger.DefaultFolders(Owner).Contains(f.Path, StringComparer.OrdinalIgnoreCase));
        IsFolderEmpty = search.Length == 0 && Items.Count == 0 && Folders.Count == 0;
        NoMatches = search.Length > 0 && Items.Count == 0;
        FolderSummary = folder == null ? Describe(Items.Count, _folders.Count(f => f.Path.Length > 0)) : Describe(Items.Count, Folders.Count);

        // Only what is shown can be selected: a hidden file must never be deleted by surprise.
        var shown = Items.ToHashSet();
        foreach (var a in _all)
        {
            if (!a.IsSelected || shown.Contains(a)) continue;
            a.IsSelected = false;
            _selectedIds.Remove(a.Id);
        }
        if (_anchor != null && !shown.Contains(_anchor)) _anchor = null;
        if (_lead != null && !shown.Contains(_lead)) _lead = null;
        SyncSelection();
    }

    // ---- selection -----------------------------------------------------------------------

    void SetSelected(AssetItem item, bool on)
    {
        item.IsSelected = on;
        if (on) _selectedIds.Add(item.Id);
        else _selectedIds.Remove(item.Id);
    }

    void SyncSelection()
    {
        SelectedCount = Items.Count(i => i.IsSelected);
        OnPropertyChanged(nameof(AllSelected));
    }

    /// <summary>The files an action on <paramref name="item"/> applies to: the whole selection when the item is part of it.</summary>
    public IReadOnlyList<AssetItem> GroupOf(AssetItem item) => item.IsSelected && SelectedCount > 1 ? Selection : [item];

    /// <summary>A click on a file: alone it selects just that file, Ctrl adds or removes it, Shift selects the run from the last one clicked.</summary>
    public void Click(AssetItem item, ModifierKeys mods)
    {
        if (!Items.Contains(item)) return;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
        if (shift && _anchor != null && Items.Contains(_anchor))
        {
            int a = Items.IndexOf(_anchor), b = Items.IndexOf(item);
            int lo = Math.Min(a, b), hi = Math.Max(a, b);
            for (int i = 0; i < Items.Count; i++)
            {
                if (i >= lo && i <= hi) SetSelected(Items[i], true);
                else if (!ctrl) SetSelected(Items[i], false);
            }
        }
        else if (ctrl)
        {
            SetSelected(item, !item.IsSelected);
            _anchor = item;
        }
        else
        {
            foreach (var i in Items) SetSelected(i, ReferenceEquals(i, item));
            _anchor = item;
        }
        _lead = item;
        SyncSelection();
    }

    /// <summary>The round tick on a card: adds or removes the file without touching the others.</summary>
    public void Toggle(AssetItem item) => Click(item, ModifierKeys.Control);

    /// <summary>A box drawn over the files: selects what it touches, plus <paramref name="keep"/> (held with Ctrl or Shift).</summary>
    public void SelectBox(IReadOnlyCollection<AssetItem> hits, IReadOnlyCollection<AssetItem> keep)
    {
        foreach (var i in Items) SetSelected(i, hits.Contains(i) || keep.Contains(i));
        if (hits.Count > 0) _anchor = _lead = Items.First(hits.Contains);
        SyncSelection();
    }

    /// <summary>The arrow keys: moves to another file and selects it (with Shift, the run from the anchor).</summary>
    public void MoveTo(AssetItem item, bool extend) => Click(item, extend && _anchor != null ? ModifierKeys.Shift : ModifierKeys.None);

    [RelayCommand]
    void SelectAll()
    {
        foreach (var i in Items) SetSelected(i, true);
        SyncSelection();
    }

    [RelayCommand]
    public void ClearSelection()
    {
        foreach (var i in _all) i.IsSelected = false;
        _selectedIds.Clear();
        SyncSelection();
    }

    IEnumerable<FolderInfo> ChildFolders(string folder) =>
        _folders.Where(f => string.Equals(Ledger.ParentFolder(f.Path), folder, StringComparison.OrdinalIgnoreCase) && f.Path.Length > 0);

    // ---- import --------------------------------------------------------------------------

    [RelayCommand]
    async Task Import()
    {
        var dlg = new OpenFileDialog
        {
            Title = CurrentFolder is { Length: > 0 } f ? $"Add files to “{Vault.LastSegment(f)}”" : "Add files",
            Multiselect = true,
            Filter = "All files|*.*|Images|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.tif;*.tiff;*.psd;*.kra;*.svg|Documents|*.pdf;*.txt;*.md;*.docx;*.rtf",
        };
        if (dlg.ShowDialog() == true) await AppServices.Main.ImportAsync(Owner, dlg.FileNames, TargetCollection);
    }

    [RelayCommand]
    async Task Paste()
    {
        var files = Shell.ReadClipboardFiles();
        if (files.Count == 0) { AppServices.Toasts.Info("Nothing to paste — copy an image or files first."); return; }
        await AppServices.Main.ImportAsync(Owner, files, TargetCollection);
    }

    /// <summary>Files from Explorer dropped on a folder tile or crumb go straight into that folder.</summary>
    public async Task ImportIntoAsync(string folder, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        await AppServices.Main.ImportAsync(Owner, paths, folder.Length > 0 ? folder : null);
    }

    // ---- files ---------------------------------------------------------------------------

    [RelayCommand]
    void Open(AssetItem? item)
    {
        if (item == null) return;
        if (item.IsImage && item.Exists) AppServices.Main.OpenLightbox(Items, item);
        else Shell.Open(item.Path);
    }

    [RelayCommand] void OpenExternal(AssetItem item) => Shell.Open(item.Path);
    [RelayCommand] void Reveal(AssetItem item) => Shell.Reveal(item.Path);
    [RelayCommand] void Edit(AssetItem item) => AppServices.Main.OpenEditor(item.Asset);

    /// <summary>Opens the folder being looked at (or the files' root) in Explorer, creating it if needed.</summary>
    [RelayCommand]
    void OpenFolder() => RevealFolder(CurrentFolder ?? "");

    void RevealFolder(string folder)
    {
        var dir = folder.Length == 0 && Owner.Entry == null ? Ledger.FilesRoot(Owner) : Ledger.FolderPath(Owner, folder);
        try { Directory.CreateDirectory(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Shell.Reveal(dir);
    }

    [RelayCommand]
    void SetCover(AssetItem item)
    {
        if (Owner.Entry != null) AppServices.Try(() => Ledger.SetEntryCover(Owner.Entry.Id, item.Id), "Could not set the cover");
        else if (Owner.Project != null) AppServices.Try(() => Ledger.SetProjectCover(Owner.Project.Id, item.Id), "Could not set the cover");
    }

    /// <summary>Deletes one file, or the selection it belongs to.</summary>
    [RelayCommand]
    void Discard(AssetItem item) => Delete(item.Group);

    [RelayCommand]
    void DeleteSelection() => Delete(Selection);

    /// <summary>Deletes files: they go to Discards (restorable from there), with one Undo for all of them.</summary>
    public void Delete(IReadOnlyList<AssetItem> items)
    {
        if (items.Count == 0) return;
        bool wasSelected = items.All(i => i.IsSelected);
        var next = wasSelected ? NextAfter(items) : null;
        var done = new List<string>();
        foreach (var item in items)
        {
            if (!AppServices.Try(() => Ledger.DiscardAsset(item.Id), "Could not delete a file")) break;
            done.Add(item.Id);
            SetSelected(item, false);
        }
        if (next != null && done.Count == items.Count)
        {
            // Cleaning up: the next file is picked, so Delete can simply be pressed again.
            SetSelected(next, true);
            _anchor = _lead = next;
        }
        SyncSelection();
        if (done.Count == 0) return;
        var what = done.Count == 1 ? $"“{items[0].FileName}”" : $"{done.Count} files";
        AppServices.Toasts.Deleted($"Deleted {what}. You can restore from Discards.", () =>
        {
            foreach (var id in done) AppServices.Try(() => Ledger.RestoreAsset(id), "Could not restore");
        });
    }

    /// <summary>The first file after <paramref name="gone"/> that stays (or the one before them), to pick after a delete.</summary>
    AssetItem? NextAfter(IReadOnlyList<AssetItem> gone)
    {
        var set = gone.ToHashSet();
        int last = gone.Select(g => Items.IndexOf(g)).DefaultIfEmpty(-1).Max();
        for (int i = last + 1; i < Items.Count; i++)
            if (!set.Contains(Items[i])) return Items[i];
        for (int i = Math.Min(last, Items.Count - 1); i >= 0; i--)
            if (!set.Contains(Items[i])) return Items[i];
        return null;
    }

    /// <summary>Renames a file: right on its card when it is shown, else in a small dialog.</summary>
    [RelayCommand]
    async Task Rename(AssetItem item)
    {
        if (Items.Contains(item) && item.Exists)
        {
            BeginRename(item);
            return;
        }
        var name = await AppServices.Dialogs.PromptAsync("Rename file", "File name (the extension is kept)", item.Stem, null, "Rename");
        if (name == null) return;
        AppServices.Try(() => Ledger.RenameAssetFile(Ledger.GetAsset(item.Id) ?? item.Asset, name), "Could not rename the file");
    }

    /// <summary>F2: the one selected file is renamed on its card; several get one name with a number each.</summary>
    [RelayCommand]
    async Task RenameSelection()
    {
        var items = Selection;
        if (items.Count == 0 && Lead is { } lead) items = [lead];
        if (items.Count == 1) await Rename(items[0]);
        else if (items.Count > 1) await RenameMany(items);
    }

    public void BeginRename(AssetItem item)
    {
        foreach (var other in _all.Where(a => a.IsRenaming && !ReferenceEquals(a, item))) other.IsRenaming = false;
        if (!item.IsSelected || SelectedCount != 1) Click(item, ModifierKeys.None);
        item.RenameText = item.Stem;
        item.IsRenaming = true;
    }

    [RelayCommand]
    public void CancelRename(AssetItem? item)
    {
        if (item != null) item.IsRenaming = false;
    }

    /// <summary>Enter or leaving the box: the file gets the new name (the extension stays).</summary>
    [RelayCommand]
    public void CommitRename(AssetItem? item)
    {
        if (item is not { IsRenaming: true }) return;
        item.IsRenaming = false;
        var name = (item.RenameText ?? "").Trim();
        if (name.Length == 0 || name == item.Stem) return;
        var ext = System.IO.Path.GetExtension(item.FileName);
        if (ext.Length > 0 && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name = name[..^ext.Length];
        if (name.Length == 0 || name == item.Stem) return;
        AppServices.Try(() => Ledger.RenameAssetFile(Ledger.GetAsset(item.Id) ?? item.Asset, name), "Could not rename the file");
    }

    /// <summary>Several files at once: one name, numbered in the order they are shown (tokens work too).</summary>
    async Task RenameMany(IReadOnlyList<AssetItem> items)
    {
        var start = CommonStem(items);
        var text = await AppServices.Dialogs.PromptAsync($"Rename {items.Count} files",
            "One name for all of them; each gets a number: \u201cKael sketch 01\u201d, \u201cKael sketch 02\u201d\u2026 (tokens work too: {entry} {date} {original} {n:00})",
            start, "e.g. Kael sketch", "Rename");
        if (string.IsNullOrWhiteSpace(text)) return;
        var pattern = text.Contains("{n") ? text.Trim() : text.Trim() + " {n:00}";
        int n = 1;
        foreach (var item in items.ToList())
        {
            int counter = n++;
            if (!AppServices.Try(() => Ledger.RenameAssetWithPattern(Ledger.GetAsset(item.Id) ?? item.Asset, pattern, counter), "Could not rename a file")) break;
        }
    }

    /// <summary>The start the names share ("Kael sketch" for "Kael sketch 1" and "Kael sketch final"), else the entry's name.</summary>
    string CommonStem(IReadOnlyList<AssetItem> items)
    {
        var stems = items.Select(i => i.Stem).ToList();
        var first = stems[0];
        int len = first.Length;
        foreach (var s in stems.Skip(1))
        {
            int i = 0;
            while (i < len && i < s.Length && char.ToLowerInvariant(s[i]) == char.ToLowerInvariant(first[i])) i++;
            len = i;
        }
        var common = first[..len].TrimEnd(' ', '_', '-', '.', '(', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9').Trim();
        return common.Length >= 3 ? common : OwnerTitle;
    }

    [RelayCommand]
    async Task EditCaption(AssetItem item)
    {
        var caption = await AppServices.Dialogs.PromptAsync("Caption", "Caption / notes for this file", item.Caption, "e.g. Final turnaround, v3", multiline: true);
        if (caption == null) return;
        var a = Ledger.GetAsset(item.Id);
        if (a == null) return;
        a.Caption = caption;
        AppServices.Try(() => Ledger.SaveAsset(a), "Could not save the caption");
    }

    /// <summary>Moves files into a folder ("" = the top level). The toast can put them back where they were.</summary>
    public void MoveToFolder(IReadOnlyList<AssetItem> items, string folder)
    {
        var moving = items.Where(i => !string.Equals(i.Asset.Folder, folder, StringComparison.OrdinalIgnoreCase)).ToList();
        if (moving.Count == 0) return;
        var undo = new List<(string Id, string From)>();
        foreach (var item in moving)
        {
            var from = item.Asset.Folder;
            if (!AppServices.Try(() => Ledger.MoveAssetToFolder(Ledger.GetAsset(item.Id) ?? item.Asset, folder), "Could not move a file")) break;
            undo.Add((item.Id, from));
        }
        if (undo.Count == 0) return;
        var where = folder.Length == 0 ? "the top level" : $"“{Vault.LastSegment(folder)}”";
        var what = undo.Count == 1 ? moving[0].FileName : $"{undo.Count} files";
        AppServices.Toasts.Show($"Moved {what} to {where}", ToastKind.Success, "Undo", () =>
        {
            foreach (var (id, from) in undo)
                if (Ledger.GetAsset(id) is { IsDiscarded: false } a) AppServices.Try(() => Ledger.MoveAssetToFolder(a, from), "Could not move a file back");
        });
    }

    async Task NewFolderFor(IReadOnlyList<AssetItem> items)
    {
        var path = await AskNewFolder(CurrentFolder ?? "");
        if (path != null) MoveToFolder(items, path);
    }

    async Task MoveToEntry(IReadOnlyList<AssetItem> items)
    {
        if (items.Count == 0) return;
        var title = items.Count == 1 ? $"Move “{items[0].FileName}” to…" : $"Move {items.Count} files to…";
        var dlg = new PickEntryDialog(title, "Move", Owner.Entry?.ProjectId ?? Owner.Project?.Id, Owner.Entry?.Id, withLabel: false);
        if (!await AppServices.Dialogs.ShowAsync(dlg) || dlg.Selected == null) return;
        int done = 0;
        foreach (var item in items)
        {
            if (!AppServices.Try(() => Ledger.MoveAssetToEntry(Ledger.GetAsset(item.Id) ?? item.Asset, dlg.Selected.Entry), "Could not move a file")) break;
            done++;
        }
        if (done > 0) AppServices.Toasts.Success(done == 1 ? $"Moved to “{dlg.Selected.Title}”" : $"Moved {done} files to “{dlg.Selected.Title}”");
    }

    async Task RenameWithPattern(IReadOnlyList<AssetItem> items)
    {
        if (items.Count == 0) return;
        var pattern = await AppServices.Dialogs.PromptAsync(items.Count == 1 ? "Rename with pattern" : $"Rename {items.Count} files with a pattern",
            "Pattern — tokens: {entry} {project} {original} {date} {n:00} {collection}", AppServices.Settings.ImportNamePattern == "{original}" ? "{entry}_{n:00}" : AppServices.Settings.ImportNamePattern);
        if (pattern == null) return;
        int n = items.Count == 1 ? Math.Max(1, Items.IndexOf(items[0]) + 1) : 1;
        foreach (var item in items.ToList())
        {
            int counter = n++;
            if (!AppServices.Try(() => Ledger.RenameAssetWithPattern(Ledger.GetAsset(item.Id) ?? item.Asset, pattern, counter), "Could not rename a file")) break;
        }
    }

    async Task TagAsync(IReadOnlyList<AssetItem> items)
    {
        var tag = await AppServices.Dialogs.PromptAsync(items.Count == 1 ? "Tag file" : $"Tag {items.Count} files", "Tags (comma separated)", "", "e.g. final, reference");
        if (tag == null) return;
        foreach (var t in tag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            foreach (var item in items)
                AppServices.Try(() => Ledger.AddTag(item.Id, ItemTypes.Asset, t), "Could not tag");
    }

    void CopyToScrambles(IReadOnlyList<AssetItem> items)
    {
        int done = 0;
        foreach (var item in items)
            if (Ledger.GetAsset(item.Id) is { } a && AppServices.Try(() => Ledger.AssetToScrap(a), "Could not copy the file")) done++;
        if (done > 0) AppServices.Toasts.Success(done == 1 ? $"Copied {items[0].FileName} to the Scrambles" : $"Copied {done} files to the Scrambles");
    }

    [RelayCommand] void CopySelectionToScrambles() => CopyToScrambles(Selection);

    /// <summary>"Save copies to…": copies the files out to a folder you pick (the originals stay here).</summary>
    public void SaveCopies(IReadOnlyList<AssetItem> items)
    {
        var files = items.Where(i => i.Exists).ToList();
        if (files.Count == 0) { AppServices.Toasts.Warn("Those files are missing from the vault folder."); return; }
        var dlg = new OpenFolderDialog { Title = files.Count == 1 ? $"Save a copy of {files[0].FileName} to…" : $"Save copies of {files.Count} files to…" };
        if (dlg.ShowDialog() != true) return;
        var dir = dlg.FolderName;
        int done = 0;
        foreach (var f in files)
        {
            try
            {
                File.Copy(f.Path, System.IO.Path.Combine(dir, Vault.UniqueFileName(dir, f.FileName)));
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppServices.Toasts.Error($"Could not copy {f.FileName}: {ex.Message}");
                break;
            }
        }
        if (done > 0) AppServices.Toasts.Show(done == 1 ? $"Saved a copy of {files[0].FileName}" : $"Saved copies of {done} files", ToastKind.Success, "Show", () => Shell.Reveal(dir));
    }

    [RelayCommand] void SaveSelectionCopies() => SaveCopies(Selection);

    /// <summary>
    /// Pulls pictures out into a floating reference window. One picture brings the others shown here along
    /// (the arrows switch between them); a selection brings just the selected pictures.
    /// </summary>
    /// <summary>Opens pictures in a reference window: <paramref name="only"/>, or the picture (with the selection it is part of).</summary>
    public void PullOut(AssetItem? start, IReadOnlyList<AssetItem>? only = null, System.Windows.Point? at = null)
    {
        var pictures = (only ?? start?.Group ?? Selection).Where(i => i.IsImage && i.Exists).ToList();
        if (start != null && start.IsImage && start.Exists && !pictures.Contains(start)) pictures.Insert(0, start);
        if (pictures.Count == 0)
        {
            AppServices.Toasts.Info("Only pictures can be pulled out.");
            return;
        }
        int index = start == null ? 0 : Math.Max(0, pictures.IndexOf(start));
        ReferenceWindows.OpenPictures(pictures.Select(p => p.ToPicture()).ToList(), index, OwnerTitle, Owner.Entry?.Id, at);
    }

    [RelayCommand] void PullOutSelection() => PullOut(null, Selection);

    /// <summary>Enter / the bar's View: the selected pictures in the viewer, from the one the keyboard is on.</summary>
    [RelayCommand]
    void OpenSelection()
    {
        var items = Selection;
        if (items.Count == 0) return;
        var pictures = items.Where(i => i.IsImage && i.Exists).ToList();
        var first = Lead is { IsSelected: true } l ? l : items[0];
        if (items.Count == 1 || pictures.Count == 0) { Open(first); return; }
        AppServices.Main.OpenLightbox(pictures, pictures.Contains(first) ? first : pictures[0]);
    }

    [RelayCommand] void CopySelection() => Shell.CopyFiles(Selection.Where(i => i.Exists).Select(i => i.Path));

    [RelayCommand]
    void EditLead()
    {
        if ((Lead ?? Selection.FirstOrDefault()) is { } item && AssetKinds.IsEditableImage(item.Path)) Edit(item);
    }

    [RelayCommand]
    async Task RenameAllWithPattern()
    {
        var pattern = await AppServices.Dialogs.PromptAsync(IsAll ? "Rename all files" : $"Rename the files in “{CurrentFolderName}”",
            "Pattern — tokens: {entry} {project} {original} {date} {n:00} {collection}", "{entry}_{n:00}");
        if (pattern == null) return;
        int n = 1;
        foreach (var item in Items.ToList())
        {
            var a = Ledger.GetAsset(item.Id);
            if (a == null) continue;
            int counter = n++;
            if (!AppServices.Try(() => Ledger.RenameAssetWithPattern(a, pattern, counter), "Could not rename a file")) break;
        }
    }

    [RelayCommand]
    void Rescan()
    {
        var r = Ledger.RescanFolder(Owner);
        AppServices.Toasts.Info(r.Added == 0 && r.Missing == 0 ? "Everything is in sync" : $"Rescan: {r.Added} new, {r.Missing} missing");
    }

    [RelayCommand]
    void Reorder(ReorderArgs? args)
    {
        if (args?.Item is not AssetItem moved || args.Target is not AssetItem target) return;
        // A selection moves as one block, keeping its order.
        var group = moved.Group;
        if (group.Contains(target)) return;
        var list = Items.Where(i => !group.Contains(i)).ToList();
        int idx = list.IndexOf(target) + (args.After ? 1 : 0);
        list.InsertRange(Math.Clamp(idx, 0, list.Count), group);
        // Keep the order of items hidden by the current filter.
        var hidden = _all.Where(a => !list.Contains(a)).Select(a => a.Id);
        AppServices.Try(() => Ledger.ReorderAssets(list.Select(a => a.Id).Concat(hidden).ToList()), "Could not reorder");
    }

    // ---- folders -------------------------------------------------------------------------

    [RelayCommand] void OpenSubfolder(FolderItem? f) { if (f != null) { Filter = ""; CurrentFolder = f.Path; } }
    [RelayCommand] void GoToCrumb(FolderChip? c) { if (c != null) CurrentFolder = c.Path; }

    [RelayCommand]
    void GoUp()
    {
        if (CurrentFolder == null) return;
        CurrentFolder = CurrentFolder.Length == 0 ? null : CurrentFolder.Contains('/') ? Ledger.ParentFolder(CurrentFolder) : null;
    }

    /// <summary>Asks for a folder name ("Tavern", or "Scenes/Tavern" for several levels) and creates it.</summary>
    async Task<string?> AskNewFolder(string parent)
    {
        var where = parent.Length == 0 ? "" : $" in “{Vault.LastSegment(parent)}”";
        var name = await AppServices.Dialogs.PromptAsync($"New folder{where}", "Name — use / to make folders inside folders", "",
            Owner.Entry?.Kind == EntryKinds.Character ? "e.g. Scenes/Tavern" : "e.g. Concepts/Round 2", "Create",
            validator: s => string.IsNullOrWhiteSpace(s.Replace("/", "")) ? "Give the folder a name." : null);
        if (name == null) return null;
        string? path = null;
        return AppServices.Try(() => path = Ledger.CreateFolder(Owner, parent, name), "Could not create the folder") ? path : null;
    }

    [RelayCommand]
    async Task NewFolder()
    {
        var path = await AskNewFolder(CurrentFolder ?? "");
        if (path == null) return;
        Reload();
        CurrentFolder = path;
    }

    async Task NewSubfolder(string parent)
    {
        var path = await AskNewFolder(parent);
        if (path == null) return;
        Reload();
        CurrentFolder = path;
    }

    async Task RenameFolder(string folder)
    {
        var name = await AppServices.Dialogs.PromptAsync("Rename folder", "Folder name", Vault.LastSegment(folder), null, "Rename",
            validator: s => string.IsNullOrWhiteSpace(s) ? "Give the folder a name." : s.Contains('/') ? "Use “Move to” to put it inside another folder." : null);
        if (name == null || name == Vault.LastSegment(folder)) return;
        string? newPath = null;
        if (!AppServices.Try(() => newPath = Ledger.RenameFolder(Owner, folder, name), "Could not rename the folder (a file inside may be open)") || newPath == null) return;
        FollowMovedFolder(folder, newPath);
    }

    void MoveFolder(string folder, string newParent)
    {
        string? newPath = null;
        try { newPath = Ledger.MoveFolder(Owner, folder, newParent); }
        catch (InvalidOperationException ex) { AppServices.Toasts.Warn(ex.Message); return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppServices.Toasts.Error($"Could not move the folder: {ex.Message}");
            return;
        }
        FollowMovedFolder(folder, newPath);
        AppServices.Toasts.Success($"Moved “{Vault.LastSegment(folder)}” to {(newParent.Length == 0 ? "the top level" : $"“{Vault.LastSegment(newParent)}”")}");
    }

    /// <summary>Keeps looking at the same folder after it (or one of its parents) moved.</summary>
    void FollowMovedFolder(string oldPath, string newPath)
    {
        if (CurrentFolder is { Length: > 0 } cur && Vault.IsInFolder(cur, oldPath))
        {
            Reload();
            CurrentFolder = newPath + cur[oldPath.Length..];
        }
        else Reload();
    }

    async Task DeleteFolder(string folder)
    {
        var ids = _all.Where(a => Vault.IsInFolder(a.Asset.Folder, folder)).Select(a => a.Id).ToList();
        var message = ids.Count == 0
            ? $"The folder “{Vault.LastSegment(folder)}” is empty and will be removed."
            : $"“{Vault.LastSegment(folder)}” and everything in it goes away. Its {(ids.Count == 1 ? "file goes" : $"{ids.Count} files go")} to Discards, where you can restore them.";
        if (!await AppServices.Dialogs.ConfirmDeleteAsync("Delete folder?", message, "Delete folder")) return;
        int discarded = 0;
        if (!AppServices.Try(() => discarded = Ledger.DeleteFolder(Owner, folder), "Could not delete the folder")) return;
        if (CurrentFolder is { Length: > 0 } cur && Vault.IsInFolder(cur, folder)) CurrentFolder = Ledger.ParentFolder(folder) is { Length: > 0 } p ? p : null;
        var owner = Owner;
        AppServices.Toasts.Deleted(discarded == 0 ? $"Deleted “{Vault.LastSegment(folder)}”" : $"Deleted “{Vault.LastSegment(folder)}” — {discarded} file(s) in Discards", () =>
        {
            try { Directory.CreateDirectory(Ledger.FolderPath(owner, folder)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            foreach (var id in ids) AppServices.Try(() => Ledger.RestoreAsset(id), "Could not restore a file");
            Reload();
        });
    }

    public bool CanDropInto(string folder, object? item) => item switch
    {
        AssetItem a => a.Owner == this && a.Group.Any(x => !string.Equals(x.Asset.Folder, folder, StringComparison.OrdinalIgnoreCase)),
        FolderItem f => f.Owner == this && !Vault.IsInFolder(folder, f.Path) && !string.Equals(Ledger.ParentFolder(f.Path), folder, StringComparison.OrdinalIgnoreCase),
        ScrapItem { IsPrompt: false } => true, // prompt snippets are words for text boxes, not files for a gallery
        _ => false,
    };

    /// <summary>Something dropped on a folder (tile, chip or crumb): files and folders move in, scraps are copied in.</summary>
    public void DropInto(string folder, object? item)
    {
        switch (item)
        {
            case AssetItem a when CanDropInto(folder, a):
                MoveToFolder(a.Group, folder);
                break;
            case FolderItem f when CanDropInto(folder, f):
                MoveFolder(f.Path, folder);
                break;
            case ScrapItem { IsPrompt: false } s:
                _ = s.Owner.PullIntoAsync(s, Owner, folder.Length > 0 ? folder : null, move: false);
                break;
        }
    }

    /// <summary>Every folder as "Scenes / Tavern", for move menus (optionally leaving out one folder and what's inside it).</summary>
    IEnumerable<FolderInfo> MoveTargets(string? except = null) =>
        _folders.Where(f => except == null || !Vault.IsInFolder(f.Path, except));

    static string Indented(FolderInfo f) => new string(' ', f.Depth * 4) + f.Name;

    // ---- menus ---------------------------------------------------------------------------

    public IMenuProvider MoreMenuSource => new LazyMenu(MoreMenu);
    public IMenuProvider FolderMenuSource => new LazyMenu(() => CurrentFolder switch
    {
        null => RootMenu(),
        "" => [MenuEntry.Item("Open in Explorer", "\ue838", () => RevealFolder(""))],
        var f => FolderMenu(f, isCurrent: true),
    });
    /// <summary>"Move to" on the selection bar.</summary>
    public IMenuProvider MoveMenuSource => new LazyMenu(() => MoveMenu(Selection, withEntries: true));
    /// <summary>"More" on the selection bar.</summary>
    public IMenuProvider SelectionMenuSource => new LazyMenu(() => GroupMenu(Selection, compact: true));

    IEnumerable<MenuEntry> MoreMenu()
    {
        yield return MenuEntry.Async("Import files\u2026", "\ue8e5", Import);
        yield return MenuEntry.Async("Paste from clipboard", "\ue77f", Paste, "Ctrl+V");
        yield return MenuEntry.Async(IsInFolder && CurrentFolder!.Length > 0 ? $"New folder in \u201c{CurrentFolderName}\u201d\u2026" : "New folder\u2026", "\ue8f4", NewFolder);
        yield return MenuEntry.Separator;
        if (Items.Count > 0) yield return MenuEntry.Item("Select all", "\ue8b3", SelectAll, "Ctrl+A");
        yield return MenuEntry.Async(IsAll ? "Rename all with pattern\u2026" : "Rename these with pattern\u2026", "\ue8ac", RenameAllWithPattern);
        yield return MenuEntry.Item("Rescan folder", "\ue72c", Rescan);
        yield return MenuEntry.Item("Open in Explorer", "\ue838", () => RevealFolder(CurrentFolder ?? ""));
    }

    /// <summary>The menu of "All files" (its tab or crumb).</summary>
    IEnumerable<MenuEntry> RootMenu()
    {
        yield return MenuEntry.Item("Open in Explorer", "\ue838", () => RevealFolder(""));
        yield return MenuEntry.Async("New folder\u2026", "\ue8f4", () => NewSubfolder(""));
        if (Items.Count > 0 && IsAll) yield return MenuEntry.Item("Select all", "\ue8b3", SelectAll, "Ctrl+A");
    }

    public IEnumerable<MenuEntry> MenuFor(FolderItem f) => FolderMenu(f.Path, isCurrent: false);

    /// <summary>A folder tab or crumb: open it, open it in Explorer, move the selection into it, rename\u2026</summary>
    public IEnumerable<MenuEntry> MenuFor(FolderChip c) => c.Path switch
    {
        null => RootMenu(),
        "" => TopLevelMenu(),
        var f => FolderMenu(f, isCurrent: string.Equals(f, CurrentFolder, StringComparison.OrdinalIgnoreCase)),
    };

    IEnumerable<MenuEntry> TopLevelMenu()
    {
        if (CurrentFolder != "") yield return MenuEntry.Item("Open", "\ue8b7", () => { Filter = ""; CurrentFolder = ""; });
        yield return MenuEntry.Item("Open in Explorer", "\ue838", () => RevealFolder(""));
        if (MoveHereEntry("") is { } here) yield return here;
    }

    /// <summary>"Move the 3 selected files here", when some of the selection is elsewhere.</summary>
    MenuEntry? MoveHereEntry(string folder)
    {
        var sel = Selection;
        var moving = sel.Count(i => !string.Equals(i.Asset.Folder, folder, StringComparison.OrdinalIgnoreCase));
        if (moving == 0) return null;
        return MenuEntry.Item(moving == 1 ? "Move the selected file here" : $"Move the {moving} selected files here", "\ue8de", () => MoveToFolder(sel, folder));
    }

    IEnumerable<MenuEntry> FolderMenu(string folder, bool isCurrent)
    {
        if (!isCurrent) yield return MenuEntry.Item("Open", "\ue8b7", () => { Filter = ""; CurrentFolder = folder; });
        yield return MenuEntry.Item("Open in Explorer", "\ue838", () => RevealFolder(folder));
        if (MoveHereEntry(folder) is { } here) yield return here;
        yield return MenuEntry.Async("New folder inside\u2026", "\ue8f4", () => NewSubfolder(folder));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Rename\u2026", "\ue8ac", () => RenameFolder(folder), "F2");
        var parent = Ledger.ParentFolder(folder);
        var targets = MoveTargets(except: folder).Where(t => !string.Equals(t.Path, parent, StringComparison.OrdinalIgnoreCase)).ToList();
        var moves = new List<MenuEntry>();
        if (parent.Length > 0) moves.Add(MenuEntry.Item(TopLevelLabel, "\ue8b7", () => MoveFolder(folder, "")));
        moves.AddRange(targets.Select(t => MenuEntry.Item(Indented(t), null, () => MoveFolder(folder, t.Path))));
        if (moves.Count > 0) yield return MenuEntry.Sub("Move to", "\ue8de", moves);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Delete folder\u2026", "\ue74d", () => DeleteFolder(folder), danger: true);
    }

    /// <summary>Folders the files can move to: the top level, every folder, a new one (and other entries).</summary>
    IEnumerable<MenuEntry> MoveMenu(IReadOnlyList<AssetItem> items, bool withEntries)
    {
        if (items.Count == 0) yield break;
        if (items.Any(i => i.Asset.Folder.Length > 0)) yield return MenuEntry.Item(TopLevelLabel, "\ue8b7", () => MoveToFolder(items, ""));
        foreach (var f in MoveTargets().Where(f => items.Any(i => !string.Equals(i.Asset.Folder, f.Path, StringComparison.OrdinalIgnoreCase))))
        {
            var path = f.Path;
            yield return MenuEntry.Item(Indented(f), null, () => MoveToFolder(items, path));
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("New folder\u2026", "\ue8f4", () => NewFolderFor(items));
        if (withEntries) yield return MenuEntry.Async(Owner.Entry != null ? "Another entry\u2026" : "An entry\u2026", "\ue8de", () => MoveToEntry(items));
    }

    public IEnumerable<MenuEntry> MenuFor(AssetItem item)
    {
        var group = GroupOf(item);
        return group.Count > 1 ? GroupMenu(group, compact: false) : SingleMenu(item);
    }

    /// <summary>The menu of several selected files.</summary>
    IEnumerable<MenuEntry> GroupMenu(IReadOnlyList<AssetItem> items, bool compact)
    {
        if (items.Count == 0) yield break;
        var pictures = items.Where(i => i.IsImage && i.Exists).ToList();
        if (!compact && pictures.Count > 0)
        {
            yield return MenuEntry.Item("View", "\ue890", () => AppServices.Main.OpenLightbox(pictures, pictures[0]), "Enter");
            yield return MenuEntry.Item(pictures.Count == 1 ? "Pull out the picture" : $"Pull out {pictures.Count} pictures", "\ue8a7", () => PullOut(null, items), "P");
            yield return MenuEntry.Separator;
        }
        if (!compact)
        {
            yield return MenuEntry.Sub($"Move {items.Count} files to", "\ue8de", MoveMenu(items, withEntries: false));
            yield return MenuEntry.Async("Move to another entry\u2026", "\ue8de", () => MoveToEntry(items));
            yield return MenuEntry.Item("Copy to the Scrambles", "\ue7b8", () => CopyToScrambles(items));
        }
        yield return MenuEntry.Item("Save copies to\u2026", "\ue74e", () => SaveCopies(items));
        yield return MenuEntry.Async("Tag\u2026", "\ue8ec", () => TagAsync(items));
        yield return MenuEntry.Async($"Rename {items.Count} files\u2026", "\ue8ac", () => RenameMany(items), "F2");
        yield return MenuEntry.Async("Rename with pattern\u2026", "\ue8ac", () => RenameWithPattern(items));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Copy files", "\ue8c8", () => Shell.CopyFiles(items.Where(i => i.Exists).Select(i => i.Path)), "Ctrl+C");
        yield return MenuEntry.Item("Copy embeds ![[\u2026]]", "\ue71b", () => Shell.CopyText(string.Join(Environment.NewLine, items.Select(i => $"![[{i.FileName}]]")), "Embed links copied"));
        yield return MenuEntry.Separator;
        if (!AllSelected) yield return MenuEntry.Item("Select all", "\ue8b3", SelectAll, "Ctrl+A");
        yield return MenuEntry.Item("Clear selection", "\ue711", ClearSelection, "Esc");
        if (!compact)
        {
            yield return MenuEntry.Separator;
            yield return MenuEntry.Item($"Delete {items.Count} files", "\ue74d", () => Delete(items), "Del", danger: true);
        }
    }

    IEnumerable<MenuEntry> SingleMenu(AssetItem item)
    {
        if (item.IsImage) yield return MenuEntry.Item("View", "\ue890", () => Open(item), "Enter");
        else yield return MenuEntry.Item("Open", "\ue8a7", () => Open(item), "Enter");
        if (item.IsImage && item.Exists) yield return MenuEntry.Item("Pull out as a reference window", "\ue8a7", () => PullOut(item), "P");
        if (item.IsImage) yield return MenuEntry.Item("Open with default app", "\ue8e5", () => OpenExternal(item));
        if (AssetKinds.IsEditableImage(item.Path)) yield return MenuEntry.Item("Edit image (crop, adjust)\u2026", "\ue70f", () => Edit(item), "E");
        yield return MenuEntry.Item("Show in Explorer", "\ue838", () => Reveal(item));
        if (IsAll && item.Asset.Folder.Length > 0) yield return MenuEntry.Item($"Go to \u201c{Vault.LastSegment(item.Asset.Folder)}\u201d", "\ue8b7", () => CurrentFolder = item.Asset.Folder);
        yield return MenuEntry.Separator;
        if (item.IsImage && !item.IsCover) yield return MenuEntry.Item(Owner.Entry != null ? "Set as cover" : "Set as project cover", "\ue8b9", () => SetCover(item));
        if (item.IsImage && Owner.Entry?.ProjectId is { } pid)
            yield return MenuEntry.Item("Set as project cover", "\ue8b9", () => AppServices.Try(() => Ledger.SetProjectCover(pid, item.Id), "Could not set the cover"));
        yield return MenuEntry.Async("Caption\u2026", "\ue8d2", () => EditCaption(item));
        yield return MenuEntry.Sub("Stamp", "\ue8ec", Menus.StampSubmenu(item.Id, ItemTypes.Asset));
        yield return MenuEntry.Async("Tag\u2026", "\ue8ec", () => TagAsync([item]));
        if (item.Stamps.Count > 0 || item.Tags.Count > 0)
        {
            yield return MenuEntry.Sub("Remove stamp / tag", "\ue711",
                item.Stamps.Select(s => MenuEntry.Item(s.Text, null, () => AppServices.Try(() => Ledger.RemoveStamp(s.Id), "Could not remove")))
                    .Concat(item.Tags.Select(t => MenuEntry.Item("#" + t.Name, null, () => AppServices.Try(() => Ledger.RemoveTag(item.Id, t.Id), "Could not remove")))));
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Rename\u2026", "\ue8ac", () => Rename(item), "F2");
        yield return MenuEntry.Async("Rename with pattern\u2026", "\ue8ac", () => RenameWithPattern([item]));
        yield return MenuEntry.Sub("Move to folder", "\ue8de", MoveMenu([item], withEntries: false));
        yield return MenuEntry.Async("Move to another entry\u2026", "\ue8de", () => MoveToEntry([item]));
        yield return MenuEntry.Item("Copy to the Scrambles", "\ue7b8", () => CopyToScrambles([item]));
        yield return MenuEntry.Item("Save a copy to\u2026", "\ue74e", () => SaveCopies([item]));
        yield return MenuEntry.Separator;
        if (item.IsImage) yield return MenuEntry.Item("Copy image", "\ue8c8", () => Shell.CopyImage(item.Path));
        yield return MenuEntry.Item("Copy file", "\ue8c8", () => Shell.CopyFiles([item.Path]), "Ctrl+C");
        yield return MenuEntry.Item("Copy embed ![[\u2026]]", "\ue71b", () => Shell.CopyText($"![[{item.FileName}]]", "Embed link copied"));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Delete", "\ue74d", () => Delete([item]), "Del", danger: true);
    }
}
