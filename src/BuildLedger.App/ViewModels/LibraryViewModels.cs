using System.Collections.ObjectModel;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

// ============================================================================ prompt library

public sealed class PromptCard : IMenuProvider, IDragPayload
{
    public required EntryCard Card { get; init; }
    public required PromptProps Props { get; init; }
    public string? ParentTitle { get; init; }
    public string Id => Card.Id;
    public string Title => Card.Title;
    public string Text => Card.Entry.Body;
    public string Preview => TextUtil.Truncate(Card.Entry.Body.Replace('\n', ' '), 320);
    public string Model => Props.Model;
    public bool HasModel => !string.IsNullOrWhiteSpace(Props.Model);
    public bool HasNegative => !string.IsNullOrWhiteSpace(Props.Negative);
    public int Uses => Props.Uses;
    public IReadOnlyList<string> Variables => PromptTools.Variables(Card.Entry.Body);
    public bool HasVariables => Variables.Count > 0;
    public string Where => Card.ProjectName ?? "Library";

    public string? DragFilePath => null;
    public string? DragText => Card.Entry.Body;

    public IEnumerable<MenuEntry> BuildMenu() => EntryActions.Menu(Card.Entry);
}

public sealed partial class PromptLibraryViewModel : PageViewModel
{
    public override NavRoute Route => new(PageIds.Prompts);

    public PromptLibraryViewModel()
    {
        Title = "Prompt library";
        Crumbs.Add(new Crumb("Prompt library", null, ""));
        sort = SortOptions[0];
        Reload();
    }

    public ObservableCollection<PromptCard> Items { get; } = [];
    public ObservableCollection<OptionItem> Models { get; } = [];
    [ObservableProperty] OptionItem? modelFilter;
    [ObservableProperty] string filter = "";
    [ObservableProperty] OptionItem sort;
    [ObservableProperty] bool isEmpty;
    [ObservableProperty] int total;
    bool _loading;

    public IReadOnlyList<OptionItem> SortOptions { get; } =
        [new("recent", "Recently edited"), new("used", "Most used"), new("lastused", "Recently used"), new("name", "Name")];

    partial void OnFilterChanged(string value) { if (!_loading) Reload(); }
    partial void OnModelFilterChanged(OptionItem? value) { if (!_loading) Reload(); }
    partial void OnSortChanged(OptionItem value) { if (!_loading) Reload(); }

    public override void Reload()
    {
        var prompts = Ledger.GetAllPrompts();
        var cards = EntryCard.Build(prompts, withProject: true);
        var parents = Ledger.GetEntries(prompts.Where(p => p.ParentId != null).Select(p => p.ParentId!).Distinct()).ToDictionary(e => e.Id, e => e.Title);
        var all = cards.Select(c => new PromptCard
        {
            Card = c,
            Props = Json.ReadOrNew<PromptProps>(c.Entry.PropsJson),
            ParentTitle = c.Entry.ParentId != null ? parents.GetValueOrDefault(c.Entry.ParentId) : null,
        }).ToList();
        Total = all.Count;

        _loading = true;
        var selectedModel = ModelFilter?.Id ?? "";
        Models.Clear();
        Models.Add(new OptionItem("", "All models"));
        foreach (var g in all.Where(p => p.HasModel).GroupBy(p => p.Model.Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()))
            Models.Add(new OptionItem(g.Key, g.Key, null, null, g.Count()));
        ModelFilter = Models.FirstOrDefault(m => m.Id == selectedModel) ?? Models[0];
        _loading = false;

        IEnumerable<PromptCard> q = all;
        if (!string.IsNullOrEmpty(ModelFilter?.Id)) q = q.Where(p => string.Equals(p.Model.Trim(), ModelFilter.Id, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(Filter))
        {
            var f = Filter.Trim();
            q = q.Where(p => p.Title.Contains(f, StringComparison.CurrentCultureIgnoreCase) || p.Text.Contains(f, StringComparison.CurrentCultureIgnoreCase)
                             || p.Card.Tags.Any(t => t.Name.Contains(f.TrimStart('#'), StringComparison.CurrentCultureIgnoreCase)));
        }
        q = Sort.Id switch
        {
            "used" => q.OrderByDescending(p => p.Uses).ThenByDescending(p => p.Card.UpdatedAt),
            "lastused" => q.OrderByDescending(p => p.Props.LastUsedAt ?? 0),
            "name" => q.OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => q.OrderByDescending(p => p.Card.UpdatedAt),
        };
        Items.Clear();
        foreach (var p in q) Items.Add(p);
        IsEmpty = Total == 0;
    }

    [RelayCommand]
    void NewPrompt()
    {
        Entry? e = null;
        if (AppServices.Try(() => e = Ledger.CreateEntry(null, EntryKinds.Prompt, "New prompt", applyDefaultTemplate: false), "Could not create the prompt") && e != null)
            Main.OpenEntry(e.Id);
    }

    [RelayCommand]
    void Copy(PromptCard p)
    {
        var text = p.Text.Trim();
        if (!string.IsNullOrWhiteSpace(p.Props.Parameters)) text += " " + p.Props.Parameters.Trim();
        Shell.CopyText(text, p.HasVariables ? "Copied (open it to fill the {{variables}})" : "Prompt copied");
        AppServices.Try(() => Ledger.MarkPromptUsed(p.Id), "Could not update usage");
    }

    [RelayCommand] void CopyNegative(PromptCard p) => Shell.CopyText(p.Props.Negative, "Negative prompt copied");
    [RelayCommand] void Open(PromptCard p) => Main.OpenEntry(p.Id);

    public override string? DropHint => "Drop text files to turn them into prompts";

    public override Task AcceptFilesAsync(IReadOnlyList<string> paths)
    {
        int n = 0;
        foreach (var path in paths.Where(p => p.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".md", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var text = System.IO.File.ReadAllText(path);
                var title = System.IO.Path.GetFileNameWithoutExtension(path);
                if (AppServices.Try(() => Ledger.CreateEntry(null, EntryKinds.Prompt, title, body: text, applyDefaultTemplate: false), "Could not create a prompt")) n++;
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Toasts.Warn($"Could not read {path}"); }
        }
        if (n > 0) Toasts.Success($"Created {n} prompt{(n == 1 ? "" : "s")}");
        else Toasts.Info("Only .txt and .md files can become prompts here.");
        return Task.CompletedTask;
    }
}

// ============================================================================ tags

public sealed partial class TagItem : ObservableObject, IMenuProvider
{
    public required Tag Tag { get; init; }
    public required TagsViewModel Owner { get; init; }
    public string Id => Tag.Id;
    public string Name => Tag.Name;
    public string Color => string.IsNullOrEmpty(Tag.Color) ? Palette.ForName(Tag.Name) : Tag.Color;
    public int Usage => Tag.Usage;
    public IEnumerable<MenuEntry> BuildMenu() => Owner.MenuFor(this);
}

public sealed class TaggedRow
{
    public required TaggedItem Item { get; init; }
    public string Glyph => Item.Type switch
    {
        ItemTypes.Project => "",
        ItemTypes.Asset => AssetKinds.Glyph(AssetKinds.FromPath(Item.Title)),
        _ => EntryKinds.Get(Item.Kind).Glyph,
    };
    public string? Color => Item.Type == ItemTypes.Entry ? EntryKinds.Get(Item.Kind).Color : null;
    public string? ThumbPath => Item.Type == ItemTypes.Asset && AssetKinds.IsImagePath(Item.FilePath) ? Item.FilePath : null;
    public string TypeLabel => Item.Type switch
    {
        ItemTypes.Project => "Project",
        ItemTypes.Asset => "File",
        _ => EntryKinds.Get(Item.Kind).Singular,
    };
}

public sealed partial class TagsViewModel : PageViewModel
{
    public override NavRoute Route => new(PageIds.Tags, SelectedTag?.Id);

    public TagsViewModel(string? selectId)
    {
        Title = "Tags";
        Crumbs.Add(new Crumb("Tags", null, ""));
        _selectId = selectId;
        Reload();
    }

    string? _selectId;
    public ObservableCollection<TagItem> Tags { get; } = [];
    public ObservableCollection<TaggedRow> Items { get; } = [];
    [ObservableProperty] TagItem? selectedTag;
    [ObservableProperty] string filter = "";
    [ObservableProperty] bool isEmpty;
    readonly List<TagItem> _all = [];

    partial void OnFilterChanged(string value) => ApplyFilter();

    partial void OnSelectedTagChanged(TagItem? value)
    {
        Items.Clear();
        if (value != null)
            foreach (var i in Ledger.GetItemsWithTag(value.Id)) Items.Add(new TaggedRow { Item = i });
        _selectId = value?.Id;
        Main.RouteChanged();
    }

    public override void Reload()
    {
        var keep = SelectedTag?.Id ?? _selectId;
        _all.Clear();
        foreach (var t in Ledger.GetTags()) _all.Add(new TagItem { Tag = t, Owner = this });
        IsEmpty = _all.Count == 0;
        ApplyFilter();
        SelectedTag = Tags.FirstOrDefault(t => t.Id == keep) ?? Tags.FirstOrDefault();
        if (SelectedTag != null && SelectedTag.Id == keep) OnSelectedTagChanged(SelectedTag);
    }

    void ApplyFilter()
    {
        var keep = SelectedTag?.Id;
        Tags.Clear();
        foreach (var t in _all.Where(t => string.IsNullOrWhiteSpace(Filter) || t.Name.Contains(Filter.Trim().TrimStart('#'), StringComparison.CurrentCultureIgnoreCase)))
            Tags.Add(t);
        if (keep != null) SelectedTag = Tags.FirstOrDefault(t => t.Id == keep);
    }

    [RelayCommand]
    void OpenItem(TaggedRow row)
    {
        var i = row.Item;
        switch (i.Type)
        {
            case ItemTypes.Project: Main.OpenProject(i.Id); break;
            case ItemTypes.Entry: Main.OpenEntry(i.Id); break;
            case ItemTypes.Asset:
                if (i.EntryId != null) Main.Navigate(new NavRoute(PageIds.Entry, i.EntryId, "gallery"));
                else if (i.ProjectId != null) Main.Navigate(new NavRoute(PageIds.Project, i.ProjectId, "files"));
                break;
        }
    }

    [RelayCommand]
    async Task Rename(TagItem t)
    {
        var name = await Dialogs.PromptAsync("Rename tag", "Name (renaming to an existing tag merges them)", t.Name);
        if (name != null) AppServices.Try(() => Ledger.RenameTag(t.Id, name), "Could not rename the tag");
    }

    [RelayCommand]
    async Task Delete(TagItem t)
    {
        if (!await Dialogs.ConfirmAsync($"Delete #{t.Name}?", $"The tag is removed from {t.Usage} item{(t.Usage == 1 ? "" : "s")}. The items themselves are kept.", "Delete tag", danger: true))
            return;
        AppServices.Try(() => Ledger.DeleteTag(t.Id), "Could not delete the tag");
    }

    public IEnumerable<MenuEntry> MenuFor(TagItem t)
    {
        yield return MenuEntry.Async("Rename…", "", () => Rename(t));
        yield return MenuEntry.Sub("Color", "", Palette.Colors.Select(c => MenuEntry.Item(c, "",
            () => AppServices.Try(() => Ledger.SetTagColor(t.Id, c), "Could not change the color"), isChecked: c == t.Tag.Color)));
        var others = _all.Where(o => o.Id != t.Id).ToList();
        if (others.Count > 0)
            yield return MenuEntry.Sub("Merge into", "", others.Select(o => MenuEntry.Item("#" + o.Name, "",
                () => AppServices.Try(() => Ledger.MergeTags(t.Id, o.Id), "Could not merge the tags"))));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Delete tag", "", () => Delete(t), danger: true);
    }
}

// ============================================================================ discards

public sealed class DiscardRow : IMenuProvider
{
    public required DiscardItem Item { get; init; }
    public required DiscardsViewModel Owner { get; init; }
    public string Title => Item.Title;
    public string Origin => Item.Origin;
    public long DiscardedAt => Item.DiscardedAt;
    public string Glyph => Item.Type switch
    {
        ItemTypes.Project => "",
        ItemTypes.Asset => AssetKinds.Glyph(AssetKinds.FromPath(Item.Title)),
        _ => EntryKinds.Get(Item.Kind).Glyph,
    };
    public string? Color => Item.Type == ItemTypes.Entry ? EntryKinds.Get(Item.Kind).Color : null;
    public string? ThumbPath => Item.Type == ItemTypes.Asset && AssetKinds.IsImagePath(Item.FilePath) ? Item.FilePath : null;
    public string TypeLabel => Item.Type switch
    {
        ItemTypes.Project => "Project",
        ItemTypes.Asset => "File",
        _ => EntryKinds.Get(Item.Kind).Singular,
    };
    public IEnumerable<MenuEntry> BuildMenu()
    {
        yield return MenuEntry.Item("Restore", "", () => Owner.Restore(this));
        if (Item.FilePath != null) yield return MenuEntry.Item("Show in Explorer", "", () => Shell.Reveal(Item.FilePath));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Delete forever", "", () => Owner.DeleteAsync(this), danger: true);
    }
}

public sealed partial class DiscardsViewModel : PageViewModel
{
    public override NavRoute Route => new(PageIds.Discards);

    public DiscardsViewModel()
    {
        Title = "Discards";
        Crumbs.Add(new Crumb("Discards", null, ""));
        typeFilter = Types[0];
        Reload();
    }

    public ObservableCollection<DiscardRow> Items { get; } = [];
    [ObservableProperty] string filter = "";
    [ObservableProperty] OptionItem typeFilter;
    [ObservableProperty] bool isEmpty;
    [ObservableProperty] int total;

    public IReadOnlyList<OptionItem> Types { get; } =
        [new("", "Everything", ""), new(ItemTypes.Entry, "Entries", ""), new(ItemTypes.Asset, "Files", ""), new(ItemTypes.Project, "Projects", "")];

    partial void OnFilterChanged(string value) => Reload();
    partial void OnTypeFilterChanged(OptionItem value) => Reload();

    public override void Reload()
    {
        var all = Ledger.GetDiscards();
        Total = all.Count;
        IEnumerable<DiscardItem> q = all;
        if (!string.IsNullOrEmpty(TypeFilter?.Id)) q = q.Where(d => d.Type == TypeFilter.Id);
        if (!string.IsNullOrWhiteSpace(Filter)) q = q.Where(d => d.Title.Contains(Filter.Trim(), StringComparison.CurrentCultureIgnoreCase) || d.Origin.Contains(Filter.Trim(), StringComparison.CurrentCultureIgnoreCase));
        Items.Clear();
        foreach (var d in q) Items.Add(new DiscardRow { Item = d, Owner = this });
        IsEmpty = Total == 0;
        foreach (var t in Types) t.Count = t.Id == "" ? all.Count : all.Count(d => d.Type == t.Id);
    }

    [RelayCommand]
    public void Restore(DiscardRow row)
    {
        if (AppServices.Try(() => Ledger.RestoreItem(row.Item.Type, row.Item.Id), "Could not restore"))
        {
            var r = row.Item;
            Toasts.Show($"Restored “{r.Title}”", ToastKind.Success, "Open", () =>
            {
                if (r.Type == ItemTypes.Project) Main.OpenProject(r.Id);
                else if (r.Type == ItemTypes.Entry) Main.OpenEntry(r.Id);
                else if (Ledger.GetAsset(r.Id) is { } a)
                {
                    if (a.EntryId != null) Main.Navigate(new NavRoute(PageIds.Entry, a.EntryId, "gallery"));
                    else if (a.ProjectId != null) Main.Navigate(new NavRoute(PageIds.Project, a.ProjectId, "files"));
                }
            });
        }
    }

    [RelayCommand]
    public async Task DeleteAsync(DiscardRow row)
    {
        if (Settings.ConfirmPermanentDelete && !await Dialogs.ConfirmAsync("Delete forever?",
                $"“{row.Title}” will be removed from Build Ledger. Its files go to the Windows Recycle Bin.", "Delete forever", danger: true))
            return;
        AppServices.Try(() => Ledger.DeleteItemPermanently(row.Item.Type, row.Item.Id), "Could not delete");
    }

    [RelayCommand]
    async Task Empty()
    {
        if (Total == 0) return;
        if (!await Dialogs.ConfirmAsync("Empty discards?",
                $"All {Total} discarded item{(Total == 1 ? "" : "s")} will be removed. Files go to the Windows Recycle Bin.", "Empty discards", danger: true))
            return;
        int n = 0;
        if (AppServices.Try(() => n = Ledger.EmptyDiscards(), "Could not empty the discards")) Toasts.Success($"Deleted {n} item{(n == 1 ? "" : "s")}");
    }

    [RelayCommand] void OpenFolder() => Shell.Reveal(System.IO.Path.Combine(Ledger.VaultRoot, Vault.Discards));
}
