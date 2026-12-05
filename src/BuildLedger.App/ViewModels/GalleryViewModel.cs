using System.Collections.ObjectModel;
using System.IO;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace BuildLedger.App.ViewModels;

public sealed partial class AssetItem : ObservableObject, IDragPayload, IMenuProvider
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

    public string? DragFilePath => Path;
    public string? DragText => $"![[{Asset.FileName}]]";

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
public sealed partial class FolderChip : ObservableObject
{
    public FolderChip(GalleryViewModel owner, string? path, string label, int count, string? glyph = null)
    {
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
    readonly List<AssetItem> _all = [];
    IReadOnlyList<FolderInfo> _folders = [];

    public IReadOnlyList<AssetItem> AllItems => _all;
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

    bool _syncingChip;

    partial void OnSelectedChipChanged(FolderChip? value)
    {
        if (_syncingChip || value == null) return;
        CurrentFolder = value.Path;
    }

    partial void OnCurrentFolderChanged(string? value)
    {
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
            });
        }
        TotalCount = _all.Count;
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
        if (folder != null)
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
        FolderSummary = folder == null ? "" : Describe(Items.Count, Folders.Count);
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

    [RelayCommand]
    void Discard(AssetItem item)
    {
        if (!AppServices.Try(() => Ledger.DiscardAsset(item.Id), "Could not discard the file")) return;
        AppServices.Toasts.Undoable($"“{item.FileName}” moved to Discards", () =>
            AppServices.Try(() => Ledger.RestoreAsset(item.Id), "Could not restore"));
    }

    [RelayCommand]
    async Task Rename(AssetItem item)
    {
        var name = await AppServices.Dialogs.PromptAsync("Rename file", "File name (the extension is kept)",
            System.IO.Path.GetFileNameWithoutExtension(item.FileName));
        if (name == null) return;
        AppServices.Try(() => Ledger.RenameAssetFile(Ledger.GetAsset(item.Id) ?? item.Asset, name), "Could not rename the file");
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

    void MoveToFolder(AssetItem item, string folder)
    {
        if (AppServices.Try(() => Ledger.MoveAssetToFolder(Ledger.GetAsset(item.Id) ?? item.Asset, folder), "Could not move the file"))
            AppServices.Toasts.Success($"Moved {item.FileName} to {(folder.Length == 0 ? "the top level" : $"“{Vault.LastSegment(folder)}”")}");
    }

    async Task NewFolderFor(AssetItem item)
    {
        var path = await AskNewFolder(CurrentFolder ?? "");
        if (path != null) MoveToFolder(item, path);
    }

    async Task MoveToEntry(AssetItem item)
    {
        var dlg = new PickEntryDialog($"Move “{item.FileName}” to…", "Move", Owner.Entry?.ProjectId ?? Owner.Project?.Id, Owner.Entry?.Id, withLabel: false);
        if (!await AppServices.Dialogs.ShowAsync(dlg) || dlg.Selected == null) return;
        if (AppServices.Try(() => Ledger.MoveAssetToEntry(Ledger.GetAsset(item.Id) ?? item.Asset, dlg.Selected.Entry), "Could not move the file"))
            AppServices.Toasts.Success($"Moved to “{dlg.Selected.Title}”");
    }

    async Task RenameWithPattern(AssetItem item)
    {
        var pattern = await AppServices.Dialogs.PromptAsync("Rename with pattern",
            "Pattern — tokens: {entry} {project} {original} {date} {n:00} {collection}", AppServices.Settings.ImportNamePattern == "{original}" ? "{entry}_{n:00}" : AppServices.Settings.ImportNamePattern);
        if (pattern == null) return;
        int n = Items.IndexOf(item) + 1;
        AppServices.Try(() => Ledger.RenameAssetWithPattern(Ledger.GetAsset(item.Id) ?? item.Asset, pattern, Math.Max(1, n)), "Could not rename the file");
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
        var list = Items.ToList();
        list.Remove(moved);
        int idx = list.IndexOf(target) + (args.After ? 1 : 0);
        list.Insert(Math.Clamp(idx, 0, list.Count), moved);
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
        if (!await AppServices.Dialogs.ConfirmAsync("Delete folder?", message, "Delete folder", danger: true)) return;
        int discarded = 0;
        if (!AppServices.Try(() => discarded = Ledger.DeleteFolder(Owner, folder), "Could not delete the folder")) return;
        if (CurrentFolder is { Length: > 0 } cur && Vault.IsInFolder(cur, folder)) CurrentFolder = Ledger.ParentFolder(folder) is { Length: > 0 } p ? p : null;
        var owner = Owner;
        AppServices.Toasts.Undoable(discarded == 0 ? $"Deleted “{Vault.LastSegment(folder)}”" : $"Deleted “{Vault.LastSegment(folder)}” — {discarded} file(s) in Discards", () =>
        {
            try { Directory.CreateDirectory(Ledger.FolderPath(owner, folder)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            foreach (var id in ids) AppServices.Try(() => Ledger.RestoreAsset(id), "Could not restore a file");
            Reload();
        });
    }

    public bool CanDropInto(string folder, object? item) => item switch
    {
        AssetItem a => a.Owner == this && !string.Equals(a.Asset.Folder, folder, StringComparison.OrdinalIgnoreCase),
        FolderItem f => f.Owner == this && !Vault.IsInFolder(folder, f.Path) && !string.Equals(Ledger.ParentFolder(f.Path), folder, StringComparison.OrdinalIgnoreCase),
        ScrapItem => true,
        _ => false,
    };

    /// <summary>Something dropped on a folder (tile, chip or crumb): files and folders move in, scraps are copied in.</summary>
    public void DropInto(string folder, object? item)
    {
        switch (item)
        {
            case AssetItem a when CanDropInto(folder, a):
                MoveToFolder(a, folder);
                break;
            case FolderItem f when CanDropInto(folder, f):
                MoveFolder(f.Path, folder);
                break;
            case ScrapItem s:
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
    public IMenuProvider FolderMenuSource => new LazyMenu(() => CurrentFolder is { Length: > 0 } f ? FolderMenu(f, isCurrent: true) : []);

    IEnumerable<MenuEntry> MoreMenu()
    {
        yield return MenuEntry.Async("Import files…", "", Import);
        yield return MenuEntry.Async("Paste from clipboard", "", Paste, "Ctrl+V");
        yield return MenuEntry.Async(IsInFolder && CurrentFolder!.Length > 0 ? $"New folder in “{CurrentFolderName}”…" : "New folder…", "", NewFolder);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async(IsAll ? "Rename all with pattern…" : "Rename these with pattern…", "", RenameAllWithPattern);
        yield return MenuEntry.Item("Rescan folder", "", Rescan);
        yield return MenuEntry.Item("Open in Explorer", "", () => RevealFolder(CurrentFolder ?? ""));
    }

    public IEnumerable<MenuEntry> MenuFor(FolderItem f) => FolderMenu(f.Path, isCurrent: false);

    IEnumerable<MenuEntry> FolderMenu(string folder, bool isCurrent)
    {
        if (!isCurrent) yield return MenuEntry.Item("Open", "", () => { Filter = ""; CurrentFolder = folder; });
        yield return MenuEntry.Item("Open in Explorer", "", () => RevealFolder(folder));
        yield return MenuEntry.Async("New folder inside…", "", () => NewSubfolder(folder));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Rename…", "", () => RenameFolder(folder), "F2");
        var parent = Ledger.ParentFolder(folder);
        var targets = MoveTargets(except: folder).Where(t => !string.Equals(t.Path, parent, StringComparison.OrdinalIgnoreCase)).ToList();
        var moves = new List<MenuEntry>();
        if (parent.Length > 0) moves.Add(MenuEntry.Item(TopLevelLabel, "", () => MoveFolder(folder, "")));
        moves.AddRange(targets.Select(t => MenuEntry.Item(Indented(t), null, () => MoveFolder(folder, t.Path))));
        if (moves.Count > 0) yield return MenuEntry.Sub("Move to", "", moves);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Delete folder…", "", () => DeleteFolder(folder), danger: true);
    }

    public IEnumerable<MenuEntry> MenuFor(AssetItem item)
    {
        if (item.IsImage) yield return MenuEntry.Item("View", "", () => Open(item), "Enter");
        yield return MenuEntry.Item("Open with default app", "", () => OpenExternal(item));
        if (AssetKinds.IsEditableImage(item.Path)) yield return MenuEntry.Item("Edit image (crop, adjust)…", "", () => Edit(item), "E");
        yield return MenuEntry.Item("Show in Explorer", "", () => Reveal(item));
        if (IsAll && item.Asset.Folder.Length > 0) yield return MenuEntry.Item($"Go to “{Vault.LastSegment(item.Asset.Folder)}”", "", () => CurrentFolder = item.Asset.Folder);
        yield return MenuEntry.Separator;
        if (item.IsImage && !item.IsCover) yield return MenuEntry.Item(Owner.Entry != null ? "Set as cover" : "Set as project cover", "", () => SetCover(item));
        if (item.IsImage && Owner.Entry?.ProjectId is { } pid)
            yield return MenuEntry.Item("Set as project cover", "", () => AppServices.Try(() => Ledger.SetProjectCover(pid, item.Id), "Could not set the cover"));
        yield return MenuEntry.Async("Caption…", "", () => EditCaption(item));
        yield return MenuEntry.Sub("Stamp", "", Menus.StampSubmenu(item.Id, ItemTypes.Asset));
        yield return MenuEntry.Async("Tag…", "", async () =>
        {
            var tag = await AppServices.Dialogs.PromptAsync("Tag file", "Tags (comma separated)", "", "e.g. final, reference");
            if (tag == null) return;
            foreach (var t in tag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                AppServices.Try(() => Ledger.AddTag(item.Id, ItemTypes.Asset, t), "Could not tag");
        });
        if (item.Stamps.Count > 0 || item.Tags.Count > 0)
        {
            yield return MenuEntry.Sub("Remove stamp / tag", "",
                item.Stamps.Select(s => MenuEntry.Item(s.Text, "", () => AppServices.Try(() => Ledger.RemoveStamp(s.Id), "Could not remove")))
                    .Concat(item.Tags.Select(t => MenuEntry.Item("#" + t.Name, "", () => AppServices.Try(() => Ledger.RemoveTag(item.Id, t.Id), "Could not remove")))));
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Rename…", "", () => Rename(item), "F2");
        yield return MenuEntry.Async("Rename with pattern…", "", () => RenameWithPattern(item));
        var moves = new List<MenuEntry>();
        if (item.Asset.Folder.Length > 0) moves.Add(MenuEntry.Item(TopLevelLabel, "", () => MoveToFolder(item, "")));
        moves.AddRange(MoveTargets().Where(f => !string.Equals(f.Path, item.Asset.Folder, StringComparison.OrdinalIgnoreCase))
            .Select(f => MenuEntry.Item(Indented(f), null, () => MoveToFolder(item, f.Path))));
        moves.Add(MenuEntry.Separator);
        moves.Add(MenuEntry.Async("New folder…", "", () => NewFolderFor(item)));
        yield return MenuEntry.Sub("Move to folder", "", moves);
        yield return MenuEntry.Async("Move to another entry…", "", () => MoveToEntry(item));
        yield return MenuEntry.Item("Copy to the Scrambles", "", () =>
        {
            if (Ledger.GetAsset(item.Id) is { } a && AppServices.Try(() => Ledger.AssetToScrap(a), "Could not copy the file"))
                AppServices.Toasts.Success($"Copied {item.FileName} to the Scrambles");
        });
        yield return MenuEntry.Separator;
        if (item.IsImage) yield return MenuEntry.Item("Copy image", "", () => Shell.CopyImage(item.Path));
        yield return MenuEntry.Item("Copy file", "", () => Shell.CopyFiles([item.Path]));
        yield return MenuEntry.Item("Copy embed ![[…]]", "", () => Shell.CopyText($"![[{item.FileName}]]", "Embed link copied"));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard", "", () => Discard(item), "Del", danger: true);
    }
}
