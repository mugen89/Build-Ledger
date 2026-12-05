using System.Collections.ObjectModel;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BuildLedger.App.ViewModels;

public static class PageIds
{
    public const string Home = "home";
    public const string Inbox = "inbox";
    public const string Project = "project";
    public const string Entry = "entry";
    public const string Prompts = "prompts";
    public const string Tags = "tags";
    public const string Discards = "discards";
    public const string Settings = "settings";
}

/// <summary>Where a page lives; used for history and for restoring the last page.</summary>
public sealed record NavRoute(string Page, string? Id = null, string? Tab = null)
{
    public override string ToString() => Id == null ? Page : Tab == null ? $"{Page}:{Id}" : $"{Page}:{Id}:{Tab}";

    public static NavRoute? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var p = s.Split(':');
        return new NavRoute(p[0], p.Length > 1 ? p[1] : null, p.Length > 2 ? p[2] : null);
    }
}

public sealed record Crumb(string Text, NavRoute? Route, string? Glyph = null, string? Color = null);

public abstract partial class PageViewModel : ObservableObject
{
    protected static Ledger Ledger => AppServices.Ledger;
    protected static AppSettings Settings => AppServices.Settings;
    protected static ToastService Toasts => AppServices.Toasts;
    protected static DialogService Dialogs => AppServices.Dialogs;
    protected static MainViewModel Main => AppServices.Main;

    public abstract NavRoute Route { get; }

    [ObservableProperty] string title = "";
    public ObservableCollection<Crumb> Crumbs { get; } = [];

    bool _active;
    DispatcherTimer? _reloadTimer;

    public bool IsActive => _active;

    public void Activate()
    {
        if (_active) return;
        _active = true;
        AppServices.LedgerChanged += OnLedgerChangedInternal;
        OnActivated();
    }

    public void Deactivate()
    {
        if (!_active) return;
        _active = false;
        AppServices.LedgerChanged -= OnLedgerChangedInternal;
        _reloadTimer?.Stop();
        OnDeactivated();
    }

    protected virtual void OnActivated() { }
    protected virtual void OnDeactivated() { }

    /// <summary>Saves pending edits (called before navigating away and on exit).</summary>
    public virtual void Flush() { }

    void OnLedgerChangedInternal(object? sender, LedgerChange change)
    {
        if (_active && Affects(change)) ScheduleReload();
    }

    /// <summary>
    /// Whether a change calls for a reload. The Scrambles drawer and storyboard panels keep themselves up to date,
    /// so by default their changes do not reload the page underneath.
    /// </summary>
    protected virtual bool Affects(LedgerChange change) => change.Kind is not (ChangeKind.Scraps or ChangeKind.Panels);

    protected void ScheduleReload(int ms = 140)
    {
        if (_reloadTimer == null)
        {
            _reloadTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
            _reloadTimer.Tick += (_, _) =>
            {
                _reloadTimer.Stop();
                if (_active) Reload();
            };
        }
        _reloadTimer.Stop();
        _reloadTimer.Start();
    }

    public virtual void Reload() { }

    // ---- files dropped or pasted onto the page ------------------------------

    /// <summary>Text shown in the drop overlay; null means the page does not accept files.</summary>
    public virtual string? DropHint => null;

    public virtual Task AcceptFilesAsync(IReadOnlyList<string> paths) => Task.CompletedTask;
}

/// <summary>An entry as shown in grids and lists.</summary>
public sealed partial class EntryCard : ObservableObject, IMenuProvider, IDragPayload
{
    public EntryCard(Entry entry) => Entry = entry;

    public IEnumerable<MenuEntry> BuildMenu() => EntryActions.Menu(Entry);
    public string? DragFilePath => null;
    public string? DragText => $"[[{Entry.Title}]]";

    public Entry Entry { get; }
    public string Id => Entry.Id;
    public string Title => Entry.Title;
    public string Kind => Entry.Kind;
    public string Status => Entry.Status;
    public int Rating => Entry.Rating;
    public bool IsPinned => Entry.IsPinned;
    public long UpdatedAt => Entry.UpdatedAt;
    public long CreatedAt => Entry.CreatedAt;
    public string KindColor => EntryKinds.Get(Entry.Kind).Color;
    public string KindName => EntryKinds.Get(Entry.Kind).Singular;

    public string? CoverPath { get; init; }
    public IReadOnlyList<Tag> Tags { get; init; } = [];
    public IReadOnlyList<Stamp> Stamps { get; init; } = [];
    public int AssetCount { get; init; }
    public string? ProjectName { get; init; }
    public string? ProjectColor { get; init; }
    public string? Location { get; init; }

    public bool HasCover => CoverPath != null;
    public bool HasTags => Tags.Count > 0;

    /// <summary>Summary, or the first meaningful line of the notes.</summary>
    public string Snippet
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Entry.Summary)) return Entry.Summary;
            foreach (var raw in (Entry.Body ?? "").Split('\n'))
            {
                var line = raw.Trim().TrimStart('#', '>', '-', '*', ' ').Trim();
                if (line.Length > 0) return TextUtil.Truncate(line, 160);
            }
            return "";
        }
    }

    public static IReadOnlyList<EntryCard> Build(IEnumerable<Entry> entries, bool withProject = false, bool withStamps = false)
    {
        var list = entries.ToList();
        if (list.Count == 0) return [];
        var ledger = AppServices.Ledger;
        var covers = ledger.GetCoverPaths(list);
        var tags = ledger.GetTagsForMany(list.Select(e => e.Id));
        var counts = ledger.CountAssets(list.Select(e => e.Id));
        var stamps = withStamps ? ledger.GetStampsForMany(list.Select(e => e.Id)) : null;
        var projects = withProject ? ledger.GetProjects(includeDiscarded: true).ToDictionary(p => p.Id) : null;
        return list.Select(e =>
        {
            Project? p = null;
            if (projects != null && e.ProjectId != null) projects.TryGetValue(e.ProjectId, out p);
            return new EntryCard(e)
            {
                CoverPath = covers.TryGetValue(e.Id, out var c) ? c : null,
                Tags = tags.TryGetValue(e.Id, out var t) ? t : [],
                Stamps = stamps != null && stamps.TryGetValue(e.Id, out var s) ? s : [],
                AssetCount = counts.TryGetValue(e.Id, out var n) ? n : 0,
                ProjectName = withProject ? p?.Name ?? (e.IsPrompt ? "Prompt library" : "Inbox") : null,
                ProjectColor = p?.Color,
            };
        }).ToList();
    }
}

/// <summary>A project as shown on the home page.</summary>
public sealed class ProjectCard : IMenuProvider
{
    public IEnumerable<MenuEntry> BuildMenu() => AppServices.Main.ProjectMenu(Id);

    public required Project Project { get; init; }
    public string Id => Project.Id;
    public string Name => Project.Name;
    public string Color => string.IsNullOrEmpty(Project.Color) ? Palette.ForName(Project.Name) : Project.Color;
    public string Description => Project.Description;
    public string? CoverPath { get; init; }
    public int EntryCount { get; init; }
    public string Breakdown { get; init; } = "";
    public long UpdatedAt => Project.UpdatedAt;
    public bool HasCover => CoverPath != null;
}

/// <summary>A selectable option (kind, status, collection, filter...).</summary>
public sealed partial class OptionItem : ObservableObject
{
    public OptionItem(string id, string label, string? glyph = null, string? color = null, int count = 0)
    {
        Id = id; Label = label; Glyph = glyph; Color = color; this.count = count;
    }

    public string Id { get; }
    public string Label { get; }
    public string? Glyph { get; }
    public string? Color { get; }
    [ObservableProperty] int count;
    [ObservableProperty] bool isSelected;

    public override string ToString() => Label;
}

public static class KindOptions
{
    /// <summary>The kinds an entry can have: the built-in ones, and the project's own sections.</summary>
    public static IReadOnlyList<OptionItem> Entries(string? projectId = null, bool includePrompt = true) =>
        EntryKinds.ForProject(projectId).Where(k => includePrompt || k.Id != EntryKinds.Prompt)
            .Select(k => new OptionItem(k.Id, k.Singular, k.Glyph, k.Color)).ToList();

    /// <summary>
    /// Brings a kind list in line with a project (its own sections come and go). The selection moves to Note first
    /// when its kind is going away, so the list never pushes an empty selection.
    /// </summary>
    public static void Follow(System.Collections.ObjectModel.ObservableCollection<OptionItem> kinds, string? projectId,
        Func<OptionItem?> selected, Action<OptionItem> select)
    {
        var want = Entries(projectId);
        if (want.Select(k => k.Id).SequenceEqual(kinds.Select(k => k.Id))) return;
        var wanted = want.Select(k => k.Id).ToHashSet();
        if (selected() is not { } current || !wanted.Contains(current.Id)) select(kinds.First(k => k.Id == EntryKinds.Note));
        for (int i = kinds.Count - 1; i >= 0; i--)
            if (!wanted.Contains(kinds[i].Id)) kinds.RemoveAt(i);
        foreach (var k in want)
            if (kinds.All(x => x.Id != k.Id)) kinds.Add(k);
    }

    public static IReadOnlyList<OptionItem> StatusList() =>
        Statuses.All.Select(s => new OptionItem(s.Id, s.Name, null, s.Color)).ToList();
}

/// <summary>Menu helpers shared by pages.</summary>
public static class Menus
{
    public static IEnumerable<MenuEntry> StatusSubmenu(string current, Action<string> set) =>
        Statuses.All.Select(s => MenuEntry.Item(s.Name, "", () => set(s.Id), isChecked: s.Id == current));

    public static IEnumerable<MenuEntry> StampSubmenu(string itemId, string itemType)
    {
        var ledger = AppServices.Ledger;
        foreach (var t in ledger.GetStampTemplates())
        {
            var template = t;
            yield return MenuEntry.Item(t.Name, string.IsNullOrEmpty(t.Icon) ? "" : t.Icon, () =>
            {
                if (AppServices.Try(() => ledger.ApplyStamp(itemId, itemType, template), "Could not stamp"))
                    AppServices.Toasts.Success($"Stamped “{template.Name}”");
            });
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Custom stamp…", "", async () =>
        {
            var text = await AppServices.Dialogs.PromptAsync("Custom stamp", "Text (tokens like {date}, {time}, {user} work here)",
                "{date} · ", "e.g. Approved {date} by {user}", "Stamp");
            if (text != null) AppServices.Try(() => ledger.AddCustomStamp(itemId, itemType, TokenFormatterBridge.Format(text, itemId, itemType)), "Could not stamp");
        });
        yield return MenuEntry.Item("Manage stamp templates…", "", () => AppServices.Main.Navigate(new NavRoute(PageIds.Settings, null, "stamps")));
    }
}

/// <summary>Formats a custom stamp text with the same tokens templates use.</summary>
public static class TokenFormatterBridge
{
    public static string Format(string text, string itemId, string itemType) =>
        BuildLedger.Core.Text.TokenFormatter.Format(text, AppServices.Ledger.BuildTokenContext(itemId, itemType));
}
