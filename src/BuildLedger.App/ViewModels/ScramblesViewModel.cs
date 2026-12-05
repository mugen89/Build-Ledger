using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace BuildLedger.App.ViewModels;

/// <summary>A file or text snippet in the Scrambles pile.</summary>
public sealed partial class ScrapItem : ObservableObject, IDragPayload, IMenuProvider
{
    public ScrapItem(Scrap scrap, string path, ScramblesViewModel owner, string preview)
    {
        Scrap = scrap;
        Path = path;
        Owner = owner;
        Preview = preview;
    }

    public Scrap Scrap { get; }
    public ScramblesViewModel Owner { get; }
    public string Id => Scrap.Id;
    public string Path { get; }
    public string FileName => Scrap.FileName;
    public bool IsImage => Scrap.IsImage;
    public bool IsText => Scrap.IsText;
    public bool IsFile => !IsImage && !IsText;
    public string Caption => Scrap.Caption;
    public bool HasCaption => !string.IsNullOrWhiteSpace(Scrap.Caption);
    public string Preview { get; }
    public string Glyph => AssetKinds.Glyph(Scrap.Kind);
    public string Extension => System.IO.Path.GetExtension(FileName).TrimStart('.').ToUpperInvariant();
    public string SizeText => BytesConverter.Format(Scrap.SizeBytes);
    public long CreatedAt => Scrap.CreatedAt;
    public string Color => string.IsNullOrEmpty(Scrap.Color) ? "" : Scrap.Color;

    /// <summary>Thumbnail height in the drawer: keeps the picture's shape, within limits.</summary>
    public double ThumbHeight => Scrap.Width > 0 && Scrap.Height > 0 ? Math.Clamp(262.0 * Scrap.Height / Scrap.Width, 64, 300) : 150;

    // Dragged out: the file for Explorer and pages, the words for text boxes.
    public string? DragFilePath => Path;
    public string? DragText => IsText ? Owner.ReadText(this) : null;

    public IEnumerable<MenuEntry> BuildMenu() => Owner.MenuFor(this);
}

/// <summary>
/// The Scrambles pile: a scratch folder (Vault\_Scrambles) reachable from every page. Drop or paste
/// anything in, then drag it out onto entries, galleries, boards, storyboards and story lanes.
/// </summary>
public sealed partial class ScramblesViewModel : ObservableObject
{
    static Ledger Ledger => AppServices.Ledger;
    readonly List<ScrapItem> _all = [];
    readonly DispatcherTimer _reloadTimer;

    public ScramblesViewModel()
    {
        _reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _reloadTimer.Tick += (_, _) => { _reloadTimer.Stop(); Reload(); };
        AppServices.LedgerChanged += (_, c) =>
        {
            if (c.Kind is ChangeKind.Scraps or ChangeKind.Discards or ChangeKind.All)
            {
                _reloadTimer.Stop();
                _reloadTimer.Start();
            }
        };
    }

    public ObservableCollection<ScrapItem> Items { get; } = [];
    [ObservableProperty] int count;
    [ObservableProperty] bool isEmpty = true;
    [ObservableProperty] string filter = "";
    [ObservableProperty] string newText = "";
    [ObservableProperty] bool isDropOver;

    public string FolderPath => Ledger.ScramblesDir;

    partial void OnFilterChanged(string value) => ApplyFilter();

    public void Reload()
    {
        _all.Clear();
        try
        {
            foreach (var s in Ledger.GetScraps())
                _all.Add(new ScrapItem(s, Ledger.ScrapPath(s), this, s.IsText ? PreviewOf(s) : ""));
        }
        catch (Exception ex)
        {
            Log.Error("Loading the Scrambles failed", ex);
        }
        Count = _all.Count;
        IsEmpty = _all.Count == 0;
        ApplyFilter();
    }

    static string PreviewOf(Scrap s)
    {
        try { return TextUtil.Truncate(Ledger.ReadScrapText(s, 800).Trim(), 420); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    void ApplyFilter()
    {
        IEnumerable<ScrapItem> q = _all;
        if (!string.IsNullOrWhiteSpace(Filter))
        {
            var f = Filter.Trim();
            q = q.Where(s => s.FileName.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                             || s.Caption.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                             || s.Preview.Contains(f, StringComparison.CurrentCultureIgnoreCase));
        }
        Items.Clear();
        foreach (var s in q) Items.Add(s);
    }

    public string ReadText(ScrapItem item)
    {
        try { return Ledger.ReadScrapText(item.Scrap); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return item.Preview; }
    }

    // ---- adding ------------------------------------------------------------------

    /// <summary>Files dropped or pasted into the drawer are copied into the pile.</summary>
    public async Task AcceptFilesAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        var added = await AppServices.RunAsync(() => Ledger.AddScrapFiles(paths), "Could not add to the Scrambles");
        Shell.CleanupIncoming(paths);
        if (added == null) return;
        if (added.Count == 0) AppServices.Toasts.Warn("Nothing was added.");
        else AppServices.Toasts.Success(added.Count == 1 ? $"Added {added[0].FileName} to the Scrambles" : $"Added {added.Count} files to the Scrambles");
    }

    /// <summary>Items dragged in from the app: files of entries are copied, entries become a [[link]] note.</summary>
    public bool CanAcceptItem(object? item) => item is AssetItem or EntryCard or PromptCard;

    public void AcceptItem(object? item)
    {
        switch (item)
        {
            case AssetItem a when Ledger.GetAsset(a.Id) is { } asset:
                if (AppServices.Try(() => Ledger.AssetToScrap(asset), "Could not copy the file")) AppServices.Toasts.Success($"Copied {a.FileName} to the Scrambles");
                break;
            case EntryCard c:
                AddSnippet($"[[{c.Title}]]");
                break;
            case PromptCard p:
                AddSnippet($"[[{p.Title}]]");
                break;
        }
    }

    /// <summary>Saves words as a text scrap (a small .md file in the pile).</summary>
    public void AddSnippet(string text, bool toast = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (AppServices.Try(() => Ledger.AddScrapText(text.Trim()), "Could not save the snippet") && toast && !AppServices.Main.IsScramblesOpen)
            AppServices.Toasts.Show("Added a snippet to the Scrambles", ToastKind.Success, "Show", () => AppServices.Main.IsScramblesOpen = true);
    }

    [RelayCommand]
    void AddNewText()
    {
        if (string.IsNullOrWhiteSpace(NewText)) return;
        AddSnippet(NewText);
        NewText = "";
    }

    [RelayCommand]
    public async Task Write()
    {
        var text = await AppServices.Dialogs.PromptAsync("New snippet", "Jot it down — it goes to the Scrambles", "", "An idea, a line of dialogue, a link…",
            "Add", multiline: true);
        if (!string.IsNullOrWhiteSpace(text)) AddSnippet(text, toast: true);
    }

    [RelayCommand]
    async Task AddFiles()
    {
        var dlg = new OpenFileDialog { Title = "Add to the Scrambles", Multiselect = true, Filter = "All files|*.*" };
        if (dlg.ShowDialog() == true) await AcceptFilesAsync(dlg.FileNames);
    }

    [RelayCommand]
    async Task Paste()
    {
        if (Shell.ClipboardHasImportable())
        {
            var files = Shell.ReadClipboardFiles();
            if (files.Count > 0) { await AcceptFilesAsync(files); return; }
        }
        string? text = null;
        try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); }
        catch (System.Runtime.InteropServices.COMException) { }
        if (string.IsNullOrWhiteSpace(text))
        {
            AppServices.Toasts.Info("Nothing to paste — copy an image, files or text first.");
            return;
        }
        AddSnippet(text, toast: true);
    }

    [RelayCommand]
    void OpenFolder()
    {
        Directory.CreateDirectory(FolderPath);
        Shell.Reveal(FolderPath);
    }

    [RelayCommand]
    void Rescan()
    {
        var r = Ledger.RescanScraps();
        AppServices.Toasts.Info(r.Added == 0 && r.Missing == 0 ? "The Scrambles are in sync" : $"Rescan: {r.Added} new, {r.Missing} gone");
    }

    // ---- items -------------------------------------------------------------------------

    [RelayCommand]
    async Task Open(ScrapItem? item)
    {
        if (item == null) return;
        if (item.IsText) { await EditText(item); return; }
        if (item.IsImage && File.Exists(item.Path))
        {
            var images = Items.Where(i => i.IsImage).ToList();
            var assets = images.Select(i => new AssetItem(new Asset
            {
                Id = i.Id, FileRel = i.Scrap.FileRel, Kind = AssetKinds.Image, Width = i.Scrap.Width, Height = i.Scrap.Height,
                SizeBytes = i.Scrap.SizeBytes, Caption = i.Caption, OriginalName = i.FileName,
            }, i.Path, null)).ToList();
            AppServices.Main.OpenLightbox(assets, assets[images.IndexOf(item)], managed: false);
            return;
        }
        Shell.Open(item.Path);
    }

    async Task EditText(ScrapItem item)
    {
        var text = await AppServices.Dialogs.PromptAsync("Snippet", item.FileName, ReadText(item), null, "Save", multiline: true);
        if (text == null) return;
        if (string.IsNullOrWhiteSpace(text)) { Discard(item); return; }
        AppServices.Try(() => Ledger.SaveScrapText(item.Scrap, text), "Could not save the snippet");
    }

    [RelayCommand]
    void Discard(ScrapItem? item)
    {
        if (item == null) return;
        if (!AppServices.Try(() => Ledger.DiscardScrap(item.Id), "Could not discard")) return;
        AppServices.Toasts.Undoable($"“{item.FileName}” moved to Discards", () => AppServices.Try(() => Ledger.RestoreScrap(item.Id), "Could not restore"));
    }

    async Task Caption(ScrapItem item)
    {
        var caption = await AppServices.Dialogs.PromptAsync("Caption", "A note about this scrap", item.Caption, "e.g. armor idea for Kael");
        if (caption == null) return;
        var s = Ledger.GetScrap(item.Id);
        if (s == null) return;
        s.Caption = caption;
        AppServices.Try(() => Ledger.SaveScrap(s), "Could not save the caption");
    }

    async Task SendToEntry(ScrapItem item, bool move)
    {
        var dlg = new PickEntryDialog($"{(move ? "Move" : "Copy")} “{TextUtil.Truncate(item.FileName, 36)}” to…", move ? "Move" : "Copy",
            AppServices.Main.ActiveProjectId, null, withLabel: false);
        if (!await AppServices.Dialogs.ShowAsync(dlg) || dlg.Selected == null) return;
        var target = dlg.Selected.Entry;
        await PullIntoAsync(item, AssetOwner.Of(target), null, move);
    }

    /// <summary>Adds a scrap to an entry or project (copy, or move out of the pile).</summary>
    public async Task<Asset?> PullIntoAsync(ScrapItem item, AssetOwner owner, string? folder, bool move)
    {
        var s = Ledger.GetScrap(item.Id);
        if (s == null) return null;
        var asset = await AppServices.RunAsync(() => Ledger.ScrapToAsset(s, owner, folder, move), "Could not add the scrap");
        if (asset == null) return null;
        var where = owner.Entry?.Title ?? owner.Project?.Name ?? "";
        if (move) AppServices.Toasts.Success($"Moved {asset.FileName} to “{where}”");
        else OfferRemoval(item, $"Added {asset.FileName} to “{where}”");
        return asset;
    }

    /// <summary>After a scrap was used somewhere: a toast that can take it out of the pile.</summary>
    public void OfferRemoval(ScrapItem item, string message) =>
        AppServices.Toasts.Show(message, ToastKind.Success, "Remove from Scrambles", () =>
            AppServices.Try(() => Ledger.RemoveUsedScrap(item.Id), "Could not remove it"));

    [RelayCommand]
    void Reorder(ReorderArgs? args)
    {
        if (args?.Item is not ScrapItem moved || args.Target is not ScrapItem target || !string.IsNullOrWhiteSpace(Filter)) return;
        var list = _all.ToList();
        list.Remove(moved);
        int idx = list.IndexOf(target) + (args.After ? 1 : 0);
        list.Insert(Math.Clamp(idx, 0, list.Count), moved);
        AppServices.Try(() => Ledger.ReorderScraps(list.Select(s => s.Id).ToList()), "Could not reorder");
    }

    public IMenuProvider MoreMenuSource => new LazyMenu(MoreMenu);

    IEnumerable<MenuEntry> MoreMenu()
    {
        yield return MenuEntry.Async("Write a snippet…", "", Write);
        yield return MenuEntry.Async("Add files…", "", AddFiles);
        yield return MenuEntry.Async("Paste", "", Paste);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Open the Scrambles folder", "", OpenFolder);
        yield return MenuEntry.Item("Rescan the folder", "", Rescan);
    }

    public IEnumerable<MenuEntry> MenuFor(ScrapItem item)
    {
        yield return MenuEntry.Async(item.IsText ? "Edit" : "Open", item.IsText ? "" : "", () => Open(item));
        if (!item.IsText) yield return MenuEntry.Item("Open with default app", "", () => Shell.Open(item.Path));
        yield return MenuEntry.Item("Show in Explorer", "", () => Shell.Reveal(item.Path));
        yield return MenuEntry.Async("Caption…", "", () => Caption(item));
        yield return MenuEntry.Separator;
        if (!item.IsText)
        {
            yield return MenuEntry.Async("Copy to an entry…", "", () => SendToEntry(item, move: false));
            yield return MenuEntry.Async("Move to an entry…", "", () => SendToEntry(item, move: true));
        }
        if (item.IsText)
        {
            yield return MenuEntry.Item("Copy text", "", () => Shell.CopyText(ReadText(item), "Copied"));
            yield return MenuEntry.Item("Turn into an Inbox note", "", () =>
            {
                if (AppServices.Main.CaptureNote(ReadText(item)) != null) AppServices.Try(() => Ledger.RemoveUsedScrap(item.Id), "Could not remove it");
            });
        }
        else if (item.IsImage) yield return MenuEntry.Item("Copy image", "", () => Shell.CopyImage(item.Path));
        else yield return MenuEntry.Item("Copy file", "", () => Shell.CopyFiles([item.Path]));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard", "", () => Discard(item), "Del", danger: true);
    }
}
