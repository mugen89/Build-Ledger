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
public sealed partial class ScrapItem : ObservableObject, IDragPayload, IMenuProvider, IPullOut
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
    /// <summary>The section it is in ("" = none).</summary>
    public string Section => BuildLedger.Core.Ledger.ScrapSection(Scrap);

    /// <summary>Thumbnail height in the drawer: keeps the picture's shape, within limits.</summary>
    public double ThumbHeight => Scrap.Width > 0 && Scrap.Height > 0 ? Math.Clamp(262.0 * Scrap.Height / Scrap.Width, 64, 300) : 150;

    // Dragged out: the file for Explorer and pages, the words for text boxes.
    public string? DragFilePath => Path;
    public string? DragText => IsText ? Owner.ReadText(this) : null;

    public IEnumerable<MenuEntry> BuildMenu() => Owner.MenuFor(this);

    public string? PullOutPreview => IsImage && File.Exists(Path) ? Path : null;

    /// <summary>A picture of the pile in its own window (to keep in view while drawing).</summary>
    public void PullOut(Point? at)
    {
        if (!IsImage || !File.Exists(Path)) return;
        ReferenceWindows.OpenPictures([new RefPicture(Path, HasCaption ? Caption : FileName, null, Scrap.Width, Scrap.Height)], 0, "Scrambles", null, at);
    }
}

/// <summary>The header of a section of the pile: click to fold it, drop scraps, files or text on it to put them there.</summary>
public sealed partial class ScrapSectionRow : ObservableObject, IMenuProvider
{
    public ScrapSectionRow(ScramblesViewModel owner, string name, int count, bool collapsed)
    {
        Owner = owner;
        Name = name;
        Count = count;
        isCollapsed = collapsed;
        AcceptCommand = new RelayCommand<object?>(item => owner.DropOnSection(name, item), item => owner.CanDropOnSection(name, item));
    }

    public ScramblesViewModel Owner { get; }
    /// <summary>The section's folder ("" = the scraps that are in no section).</summary>
    public string Name { get; }
    public bool IsLoose => Name.Length == 0;
    public string Title => IsLoose ? "Unsorted" : Name;
    public int Count { get; }
    [ObservableProperty] bool isCollapsed;
    public IRelayCommand<object?> AcceptCommand { get; }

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
    /// <summary>What the drawer lists: the scraps, under the header of their section once there are sections.</summary>
    public ObservableCollection<object> Rows { get; } = [];
    List<string> _sections = [];
    public IReadOnlyList<string> Sections => _sections;
    public bool HasSections => _sections.Count > 0;
    [ObservableProperty] int count;
    [ObservableProperty] bool isEmpty = true;
    [ObservableProperty] string filter = "";
    [ObservableProperty] string newText = "";
    [ObservableProperty] bool isDropOver;
    [ObservableProperty] string dropLabel = "Drop into the Scrambles";
    /// <summary>A search that finds nothing.</summary>
    [ObservableProperty] bool noMatches;

    public string FolderPath => Ledger.ScramblesDir;

    partial void OnFilterChanged(string value) => ApplyFilter();

    public void Reload()
    {
        _all.Clear();
        try
        {
            _sections = Ledger.GetScrapSections().ToList();
            foreach (var s in Ledger.GetScraps())
                _all.Add(new ScrapItem(s, Ledger.ScrapPath(s), this, s.IsText ? PreviewOf(s) : ""));
        }
        catch (Exception ex)
        {
            Log.Error("Loading the Scrambles failed", ex);
        }
        Count = _all.Count;
        IsEmpty = _all.Count == 0 && _sections.Count == 0;
        OnPropertyChanged(nameof(HasSections));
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
        NoMatches = Items.Count == 0 && _all.Count > 0;
        BuildRows();
    }

    /// <summary>Headers and scraps: "Unsorted" first (when something is in no section), then the sections in their order.</summary>
    void BuildRows()
    {
        Rows.Clear();
        if (_sections.Count == 0)
        {
            foreach (var s in Items) Rows.Add(s);
            return;
        }
        bool filtering = !string.IsNullOrWhiteSpace(Filter);
        var known = new HashSet<string>(_sections, StringComparer.OrdinalIgnoreCase);
        var collapsed = new HashSet<string>(AppServices.Settings.CollapsedScrapSections, StringComparer.OrdinalIgnoreCase);
        foreach (var name in _sections.Prepend(""))
        {
            var members = Items.Where(i => name.Length == 0 ? !known.Contains(i.Section) : i.Section.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (members.Count == 0 && (name.Length == 0 || filtering)) continue;
            bool folded = !filtering && collapsed.Contains(name.Length == 0 ? LooseKey : name);
            Rows.Add(new ScrapSectionRow(this, name, members.Count, folded));
            if (!folded) foreach (var m in members) Rows.Add(m);
        }
    }

    const string LooseKey = "*";

    // ---- sections ------------------------------------------------------------------------

    [RelayCommand]
    async Task NewSection()
    {
        var name = await AppServices.Dialogs.PromptAsync("New section", "A section of the Scrambles (a folder in _Scrambles)", "", "e.g. Poses, Palettes, Ideas", "Add");
        if (string.IsNullOrWhiteSpace(name)) return;
        AppServices.Try(() => Ledger.AddScrapSection(name), "Could not add the section");
    }

    [RelayCommand]
    void ToggleSection(ScrapSectionRow? row)
    {
        if (row == null) return;
        var list = AppServices.Settings.CollapsedScrapSections;
        var key = row.IsLoose ? LooseKey : row.Name;
        if (list.RemoveAll(n => n.Equals(key, StringComparison.OrdinalIgnoreCase)) == 0) list.Add(key);
        AppServices.SaveSettingsSoon();
        BuildRows();
    }

    async Task RenameSection(ScrapSectionRow row)
    {
        var name = await AppServices.Dialogs.PromptAsync("Rename section", "Section name", row.Name, null, "Rename");
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == row.Name) return;
        string? renamed = null;
        if (!AppServices.Try(() => renamed = Ledger.RenameScrapSection(row.Name, name), "Could not rename the section (a file in it may be open)")) return;
        var list = AppServices.Settings.CollapsedScrapSections;
        if (renamed != null && list.RemoveAll(n => n.Equals(row.Name, StringComparison.OrdinalIgnoreCase)) > 0) list.Add(renamed);
    }

    /// <summary>The section goes; what was in it stays in the pile, unsorted (Undo puts it back).</summary>
    void DeleteSection(ScrapSectionRow row)
    {
        var ids = _all.Where(i => i.Section.Equals(row.Name, StringComparison.OrdinalIgnoreCase)).Select(i => i.Id).ToList();
        var name = row.Name;
        int place = _sections.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (!AppServices.Try(() => Ledger.DeleteScrapSection(name), "Could not delete the section")) return;
        AppServices.Toasts.Deleted(ids.Count == 0 ? $"Deleted the section \u201c{name}\u201d" : $"Deleted the section \u201c{name}\u201d: its {ids.Count} scraps are unsorted now", () =>
        {
            string? again = null;
            if (!AppServices.Try(() => again = Ledger.AddScrapSection(name), "Could not bring the section back") || again == null) return;
            // Back in its old place in the list, with what was in it.
            int now = Ledger.GetScrapSections().Count - 1;
            if (place >= 0 && place < now) AppServices.Try(() => Ledger.MoveScrapSection(again, place - now), "Could not move the section");
            foreach (var id in ids) AppServices.Try(() => Ledger.MoveScrapToSection(id, again), "Could not move a scrap back");
        });
    }

    /// <summary>A section header dragged onto another section (its header or one of its scraps) takes that section's place.</summary>
    void MoveSectionOnto(string name, object? target)
    {
        string? onto = target switch
        {
            ScrapSectionRow r => r.Name,
            ScrapItem s => s.Section,
            _ => null,
        };
        if (onto == null) return;
        int from = _sections.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        int to = onto.Length == 0 ? 0 : _sections.FindIndex(n => n.Equals(onto, StringComparison.OrdinalIgnoreCase));
        if (from < 0 || to < 0 || from == to) return;
        AppServices.Try(() => Ledger.MoveScrapSection(name, to - from), "Could not move the section");
    }

    public bool CanDropOnSection(string section, object? item) => item switch
    {
        ScrapItem s => !s.Section.Equals(section, StringComparison.OrdinalIgnoreCase),
        AssetItem => true,
        _ => false,
    };

    /// <summary>A scrap dropped on a section header moves there; files of entries are copied there.</summary>
    public void DropOnSection(string section, object? item)
    {
        switch (item)
        {
            case ScrapItem s:
                AppServices.Try(() => Ledger.MoveScrapToSection(s.Id, section), "Could not move it (the file may be open)");
                break;
            case AssetItem a:
            {
                int copied = 0;
                foreach (var x in a.Group)
                    if (Ledger.GetAsset(x.Id) is { } asset && AppServices.Try(() => Ledger.AssetToScrap(asset, section), "Could not copy the file")) copied++;
                var where = section.Length == 0 ? "the Scrambles" : $"\u201c{section}\u201d";
                if (copied > 0) AppServices.Toasts.Success(copied == 1 ? $"Copied {a.FileName} to {where}" : $"Copied {copied} files to {where}");
                break;
            }
        }
    }

    void MoveToSection(ScrapItem item, string section) =>
        AppServices.Try(() => Ledger.MoveScrapToSection(item.Id, section), "Could not move it (the file may be open)");

    async Task NewSectionFor(ScrapItem item)
    {
        var name = await AppServices.Dialogs.PromptAsync("New section", $"Make a section and put \u201c{TextUtil.Truncate(item.FileName, 36)}\u201d in it", "", "e.g. Poses, Palettes, Ideas", "Add");
        if (string.IsNullOrWhiteSpace(name)) return;
        string? made = null;
        if (AppServices.Try(() => made = Ledger.AddScrapSection(name), "Could not add the section") && made != null) MoveToSection(item, made);
    }

    async Task Rename(ScrapItem item)
    {
        var name = await AppServices.Dialogs.PromptAsync("Rename", "File name (the extension is kept)", System.IO.Path.GetFileNameWithoutExtension(item.FileName), null, "Rename");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Ledger.GetScrap(item.Id) is { } s) AppServices.Try(() => Ledger.RenameScrap(s, name), "Could not rename it (the file may be open)");
    }

    public IEnumerable<MenuEntry> MenuFor(ScrapSectionRow row)
    {
        yield return MenuEntry.Item(row.IsCollapsed ? "Unfold" : "Fold", row.IsCollapsed ? "\ue70d" : "\ue70e", () => ToggleSection(row));
        if (row.IsLoose)
        {
            yield return MenuEntry.Async("New section\u2026", "\ue8f4", NewSection);
            yield break;
        }
        yield return MenuEntry.Async("Rename\u2026", "\ue8ac", () => RenameSection(row));
        int i = _sections.FindIndex(n => n.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
        if (i > 0) yield return MenuEntry.Item("Move up", "\ue74a", () => AppServices.Try(() => Ledger.MoveScrapSection(row.Name, -1), "Could not move the section"));
        if (i >= 0 && i < _sections.Count - 1) yield return MenuEntry.Item("Move down", "\ue74b", () => AppServices.Try(() => Ledger.MoveScrapSection(row.Name, 1), "Could not move the section"));
        yield return MenuEntry.Item("Open its folder", "\ue838", () =>
        {
            var dir = System.IO.Path.Combine(FolderPath, row.Name);
            Directory.CreateDirectory(dir);
            Shell.Reveal(dir);
        });
        yield return MenuEntry.Async("New section\u2026", "\ue8f4", NewSection);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Delete section", "\ue74d", () => DeleteSection(row), danger: true);
    }

    IEnumerable<MenuEntry> SectionMenu(ScrapItem item)
    {
        if (item.Section.Length > 0) yield return MenuEntry.Item("Unsorted", "\ue7b8", () => MoveToSection(item, ""));
        foreach (var name in _sections.Where(n => !n.Equals(item.Section, StringComparison.OrdinalIgnoreCase)))
            yield return MenuEntry.Item(name, "\ue8b7", () => MoveToSection(item, name));
        if (_sections.Count > 0) yield return MenuEntry.Separator;
        yield return MenuEntry.Async("New section\u2026", "\ue8f4", () => NewSectionFor(item));
    }

    public string ReadText(ScrapItem item)
    {
        try { return Ledger.ReadScrapText(item.Scrap); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return item.Preview; }
    }

    // ---- adding ------------------------------------------------------------------

    /// <summary>Files dropped or pasted into the drawer are copied into the pile.</summary>
    public async Task AcceptFilesAsync(IReadOnlyList<string> paths, string section = "")
    {
        if (paths.Count == 0) return;
        var added = await AppServices.RunAsync(() => Ledger.AddScrapFiles(paths, section), "Could not add to the Scrambles");
        Shell.CleanupIncoming(paths);
        if (added == null) return;
        if (added.Count == 0) AppServices.Toasts.Warn("Nothing was added.");
        else
        {
            var where = section.Length == 0 ? "the Scrambles" : $"“{section}”";
            AppServices.Toasts.Success(added.Count == 1 ? $"Added {added[0].FileName} to {where}" : $"Added {added.Count} files to {where}");
        }
    }

    /// <summary>Items dragged in from the app: files of entries are copied, entries become a [[link]] note.</summary>
    public bool CanAcceptItem(object? item) => item is AssetItem or EntryCard or PromptCard;

    public void AcceptItem(object? item, string section = "")
    {
        switch (item)
        {
            case AssetItem a:
                // The whole selection is copied when one of its files is dragged in.
                DropOnSection(section, a);
                break;
            case EntryCard c:
                AddSnippet($"[[{c.Title}]]", section: section);
                break;
            case PromptCard p:
                AddSnippet($"[[{p.Title}]]", section: section);
                break;
        }
    }

    /// <summary>Saves words as a text scrap (a small .md file in the pile).</summary>
    public void AddSnippet(string text, bool toast = false, string section = "")
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (AppServices.Try(() => Ledger.AddScrapText(text.Trim(), section), "Could not save the snippet") && toast && !AppServices.Main.IsScramblesOpen)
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
        AppServices.Toasts.Deleted($"“{item.FileName}” moved to Discards", () => AppServices.Try(() => Ledger.RestoreScrap(item.Id), "Could not restore"));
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
        if (args == null || !string.IsNullOrWhiteSpace(Filter)) return;
        if (args.Item is ScrapSectionRow { IsLoose: false } section)
        {
            MoveSectionOnto(section.Name, args.Target);
            return;
        }
        if (args.Item is not ScrapItem moved) return;
        if (args.Target is ScrapSectionRow row)
        {
            DropOnSection(row.Name, moved);
            return;
        }
        if (args.Target is not ScrapItem target) return;
        // Dropped among the scraps of another section: it moves into that section too.
        if (!target.Section.Equals(moved.Section, StringComparison.OrdinalIgnoreCase)
            && !AppServices.Try(() => Ledger.MoveScrapToSection(moved.Id, target.Section), "Could not move it (the file may be open)")) return;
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
        yield return MenuEntry.Async("New section\u2026", "\ue8f4", NewSection);
        yield return MenuEntry.Item("Open the Scrambles folder", "", OpenFolder);
        yield return MenuEntry.Item("Rescan the folder", "", Rescan);
    }

    public IEnumerable<MenuEntry> MenuFor(ScrapItem item)
    {
        yield return MenuEntry.Async(item.IsText ? "Edit" : "Open", item.IsText ? "" : "", () => Open(item));
        if (!item.IsText) yield return MenuEntry.Item("Open with default app", "", () => Shell.Open(item.Path));
        yield return MenuEntry.Item("Show in Explorer", "", () => Shell.Reveal(item.Path));
        yield return MenuEntry.Async("Caption…", "", () => Caption(item));
        yield return MenuEntry.Async("Rename\u2026", "\ue8ac", () => Rename(item));
        yield return MenuEntry.Sub("Move to section", "\ue8de", SectionMenu(item));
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
        if (item.IsImage) yield return MenuEntry.Item("Pull out as a reference window", "", () => item.PullOut(null));
        else yield return MenuEntry.Item("Copy file", "", () => Shell.CopyFiles([item.Path]));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard", "", () => Discard(item), "Del", danger: true);
    }
}
