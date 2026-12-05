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
    public string SizeText => BytesConverter.Format(Asset.SizeBytes);
    public string Dimensions => Asset.Width > 0 ? $"{Asset.Width} × {Asset.Height}" : "";
    public bool Exists => File.Exists(Path);
    public IReadOnlyList<Stamp> Stamps { get; init; } = [];
    public IReadOnlyList<Tag> Tags { get; init; } = [];
    public bool IsCover { get; init; }
    public string Display => string.IsNullOrWhiteSpace(Asset.Caption) ? Asset.FileName : Asset.Caption;

    public string? DragFilePath => Path;
    public string? DragText => $"![[{Asset.FileName}]]";

    public IEnumerable<MenuEntry> BuildMenu() => Owner?.MenuFor(this) ?? [];
}

/// <summary>Files of an entry (gallery) or of a project (project files).</summary>
public sealed partial class GalleryViewModel : ObservableObject
{
    static Ledger Ledger => AppServices.Ledger;
    const string AllCollections = "";

    public GalleryViewModel(AssetOwner owner)
    {
        Owner = owner;
        thumbSize = Math.Clamp(AppServices.Settings.GalleryThumbSize, 110, 320);
        Reload();
    }

    public AssetOwner Owner { get; private set; }
    public ObservableCollection<AssetItem> Items { get; } = [];
    public ObservableCollection<OptionItem> Collections { get; } = [];
    [ObservableProperty] OptionItem? selectedCollection;
    [ObservableProperty] double thumbSize;
    [ObservableProperty] int totalCount;
    [ObservableProperty] bool isEmpty = true;
    [ObservableProperty] string filter = "";
    readonly List<AssetItem> _all = [];

    public bool ShowCaptions => AppServices.Settings.ShowCaptions;
    public string OwnerDir => Ledger.OwnerDir(Owner);
    public string DropHelp => Owner.Entry != null
        ? "Images from Explorer or straight from your browser, paste with Ctrl+V, or click to pick files. They're copied into this entry's folder and sorted into collections."
        : "Drop moodboards, documents, audio or 3D files that belong to the whole project. They're copied into the project's “_Project Files” folder, sorted by type.";

    /// <summary>Collection new imports go to: the selected one, or the default per file kind.</summary>
    public string? TargetCollection => string.IsNullOrEmpty(SelectedCollection?.Id) ? null : SelectedCollection.Id;

    public IReadOnlyList<string> DefaultCollections =>
        Owner.Entry != null ? EntryKinds.Get(Owner.Entry.Kind).Collections : ["Images", "Docs", "Audio", "Video", "Models"];

    partial void OnThumbSizeChanged(double value)
    {
        AppServices.Settings.GalleryThumbSize = value;
    }

    bool _rebuildingCollections;

    partial void OnSelectedCollectionChanged(OptionItem? value)
    {
        if (!_rebuildingCollections) ApplyFilter();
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

        var selected = SelectedCollection?.Id ?? AllCollections;
        _rebuildingCollections = true;
        Collections.Clear();
        Collections.Add(new OptionItem(AllCollections, "All", "", null, _all.Count));
        var names = DefaultCollections.Concat(_all.Select(a => a.Collection)).Where(c => !string.IsNullOrEmpty(c))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var c in names) Collections.Add(new OptionItem(c, c, "", null, _all.Count(a => string.Equals(a.Collection, c, StringComparison.OrdinalIgnoreCase))));
        var loose = _all.Count(a => string.IsNullOrEmpty(a.Collection));
        if (loose > 0) Collections.Add(new OptionItem("\u0000", "Unsorted", "", null, loose));
        SelectedCollection = Collections.FirstOrDefault(c => c.Id == selected) ?? Collections[0];
        _rebuildingCollections = false;
        ApplyFilter();
    }

    void ApplyFilter()
    {
        IEnumerable<AssetItem> q = _all;
        var c = SelectedCollection?.Id;
        if (c == "\u0000") q = q.Where(a => string.IsNullOrEmpty(a.Collection));
        else if (!string.IsNullOrEmpty(c)) q = q.Where(a => string.Equals(a.Collection, c, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(Filter))
        {
            var f = Filter.Trim();
            q = q.Where(a => a.FileName.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                             || a.Caption.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                             || a.Tags.Any(t => t.Name.Contains(f.TrimStart('#'), StringComparison.CurrentCultureIgnoreCase)));
        }
        Items.Clear();
        foreach (var a in q) Items.Add(a);
        IsEmpty = _all.Count == 0;
    }

    // ---- commands ----------------------------------------------------------------

    [RelayCommand]
    async Task Import()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Add files",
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
    [RelayCommand] void OpenFolder() => Shell.Reveal(Ledger.OwnerDir(Owner));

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

    [RelayCommand]
    void MoveToCollection(object? args)
    {
        if (args is not object[] { Length: 2 } pair || pair[0] is not AssetItem item || pair[1] is not string collection) return;
        AppServices.Try(() => Ledger.MoveAssetToCollection(Ledger.GetAsset(item.Id) ?? item.Asset, collection), "Could not move the file");
    }

    async Task NewCollectionFor(AssetItem item)
    {
        var name = await AppServices.Dialogs.PromptAsync("New collection", "Collection (folder) name", "", "e.g. Turnarounds");
        if (name == null) return;
        AppServices.Try(() => Ledger.MoveAssetToCollection(Ledger.GetAsset(item.Id) ?? item.Asset, Vault.SafeName(name)), "Could not move the file");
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
        var pattern = await AppServices.Dialogs.PromptAsync("Rename all files",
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

    public IMenuProvider MoreMenuSource => new LazyMenu(MoreMenu);

    IEnumerable<MenuEntry> MoreMenu()
    {
        yield return MenuEntry.Async("Import files…", "", Import);
        yield return MenuEntry.Async("Paste from clipboard", "", Paste, "Ctrl+V");
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Rename all with pattern…", "", RenameAllWithPattern);
        yield return MenuEntry.Item("Rescan folder", "", Rescan);
        yield return MenuEntry.Item("Open folder", "", OpenFolder);
    }

    public IEnumerable<MenuEntry> MenuFor(AssetItem item)
    {
        if (item.IsImage) yield return MenuEntry.Item("View", "", () => Open(item), "Enter");
        yield return MenuEntry.Item("Open with default app", "", () => OpenExternal(item));
        if (AssetKinds.IsEditableImage(item.Path)) yield return MenuEntry.Item("Edit image (crop, adjust)…", "", () => Edit(item), "E");
        yield return MenuEntry.Item("Show in Explorer", "", () => Reveal(item));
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
                item.Stamps.Select(s => MenuEntry.Item(s.Text, "", () => AppServices.Try(() => Ledger.RemoveStamp(s.Id), "Could not remove")))
                    .Concat(item.Tags.Select(t => MenuEntry.Item("#" + t.Name, "", () => AppServices.Try(() => Ledger.RemoveTag(item.Id, t.Id), "Could not remove")))));
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Rename…", "", () => Rename(item), "F2");
        yield return MenuEntry.Async("Rename with pattern…", "", () => RenameWithPattern(item));
        var collections = DefaultCollections.Concat(_all.Select(a => a.Collection)).Where(c => !string.IsNullOrEmpty(c))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(c => !string.Equals(c, item.Collection, StringComparison.OrdinalIgnoreCase)).ToList();
        yield return MenuEntry.Sub("Move to collection", "", collections.Select(c => MenuEntry.Item(c, "",
                () => AppServices.Try(() => Ledger.MoveAssetToCollection(Ledger.GetAsset(item.Id) ?? item.Asset, c), "Could not move the file")))
            .Append(MenuEntry.Separator)
            .Append(MenuEntry.Async("New collection…", "", () => NewCollectionFor(item))));
        yield return MenuEntry.Async("Move to another entry…", "", () => MoveToEntry(item));
        yield return MenuEntry.Separator;
        if (item.IsImage) yield return MenuEntry.Item("Copy image", "", () => Shell.CopyImage(item.Path));
        yield return MenuEntry.Item("Copy file", "", () => Shell.CopyFiles([item.Path]));
        yield return MenuEntry.Item("Copy embed ![[…]]", "", () => Shell.CopyText($"![[{item.FileName}]]", "Embed link copied"));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard", "", () => Discard(item), "Del", danger: true);
    }
}
