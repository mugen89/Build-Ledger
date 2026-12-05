using System.Collections.ObjectModel;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

public sealed partial class InspirationRoll : ObservableObject
{
    public required string Category { get; init; }
    [ObservableProperty] string value = "";
}

public sealed class RecentImage
{
    public required Asset Asset { get; init; }
    public required string Path { get; init; }
    public string Name => Asset.FileName;
}

public sealed partial class HomeViewModel : PageViewModel
{
    public override NavRoute Route => new(PageIds.Home);

    public HomeViewModel()
    {
        Title = "Home";
        Crumbs.Add(new Crumb("Home", null, ""));
        Reload();
        foreach (var c in Inspiration.Categories) Rolls.Add(new InspirationRoll { Category = c, Value = Inspiration.Roll(c) });
        GenerateNames();
    }

    public string Greeting
    {
        get
        {
            var part = DateTime.Now.Hour switch
            {
                < 5 => "Burning the midnight oil",
                < 12 => "Good morning",
                < 18 => "Good afternoon",
                _ => "Good evening",
            };
            var name = Settings.UserName?.Trim();
            return string.IsNullOrEmpty(name) ? part : $"{part}, {name}";
        }
    }

    public string DateLine => DateTime.Now.ToString("dddd, MMMM d", System.Globalization.CultureInfo.InvariantCulture);

    [ObservableProperty] string captureText = "";
    [ObservableProperty] LedgerStats? stats;
    [ObservableProperty] bool hasProjects;
    [ObservableProperty] bool hasRecent;

    public ObservableCollection<ProjectCard> Projects { get; } = [];
    public ObservableCollection<EntryCard> Recent { get; } = [];
    public ObservableCollection<EntryCard> Pinned { get; } = [];
    public ObservableCollection<RecentImage> Images { get; } = [];

    public IReadOnlyList<string> NameStyles => NameGenerator.Styles;
    [ObservableProperty] string nameStyle = "Fantasy";
    public ObservableCollection<string> Names { get; } = [];
    public ObservableCollection<InspirationRoll> Rolls { get; } = [];

    partial void OnNameStyleChanged(string value) => GenerateNames();

    public override void Reload()
    {
        Stats = Ledger.GetStats();

        Projects.Clear();
        foreach (var p in Ledger.GetProjects())
        {
            var counts = Ledger.GetKindCounts(p.Id);
            var parts = EntryKinds.ForProject(p.Id).Where(k => counts.GetValueOrDefault(k.Id) > 0)
                .Select(k => $"{counts[k.Id]} {(counts[k.Id] == 1 ? k.Singular : k.Plural).ToLowerInvariant()}").Take(3);
            Projects.Add(new ProjectCard
            {
                Project = p,
                CoverPath = Ledger.GetProjectCoverPath(p),
                EntryCount = counts.Values.Sum(),
                Breakdown = string.Join(" · ", parts),
            });
        }
        HasProjects = Projects.Count > 0;

        Recent.Clear();
        foreach (var c in EntryCard.Build(Ledger.GetRecentEntries(8), withProject: true)) Recent.Add(c);
        HasRecent = Recent.Count > 0;

        Pinned.Clear();
        foreach (var c in EntryCard.Build(Ledger.GetPinnedEntries(), withProject: true)) Pinned.Add(c);

        Images.Clear();
        foreach (var (asset, path) in Ledger.GetRecentImages(14)) Images.Add(new RecentImage { Asset = asset, Path = path });
    }

    [RelayCommand]
    void Capture()
    {
        if (string.IsNullOrWhiteSpace(CaptureText)) return;
        if (Main.CaptureNote(CaptureText) != null) CaptureText = "";
    }

    [RelayCommand]
    void GenerateNames()
    {
        Names.Clear();
        for (int i = 0; i < 6; i++) Names.Add(NameGenerator.Generate(NameStyle));
    }

    [RelayCommand] void CopyName(string name) => Shell.CopyText(name, $"Copied “{name}”");

    [RelayCommand]
    async Task UseName(string name)
    {
        var dlg = new NewEntryDialog(EntryKinds.Character, Main.ActiveProjectId ?? Projects.FirstOrDefault()?.Id, name);
        if (await Dialogs.ShowAsync(dlg) && dlg.Create() is { } e) Main.OpenEntry(e.Id);
    }

    [RelayCommand] void Reroll(InspirationRoll r) => r.Value = Inspiration.Roll(r.Category);

    [RelayCommand]
    void RollAll()
    {
        foreach (var r in Rolls) r.Value = Inspiration.Roll(r.Category);
    }

    [RelayCommand]
    void CopyRolls() => Shell.CopyText(string.Join(Environment.NewLine, Rolls.Select(r => $"- **{r.Category}:** {r.Value}")), "Sparks copied");

    [RelayCommand]
    void SparkNote()
    {
        var body = string.Join("\n", Rolls.Select(r => $"- **{r.Category}:** {r.Value}"));
        Entry? e = null;
        if (AppServices.Try(() => e = Ledger.CreateEntry(null, EntryKinds.Note, $"Spark {DateTime.Now:MMM d HH:mm}", body: body, applyDefaultTemplate: false), "Could not save")
            && e != null)
            Main.OpenEntry(e.Id);
    }

    [RelayCommand]
    void LoadDemo()
    {
        Project? p = null;
        if (AppServices.Try(() => p = Ledger.CreateDemoProject(ImageIO.MakeDemoImage), "Could not create the demo") && p != null)
        {
            Main.RefreshSidebar();
            Main.OpenProject(p.Id);
        }
    }

    [RelayCommand] void OpenProjectCard(ProjectCard c) => Main.OpenProject(c.Id);

    [RelayCommand]
    void OpenImage(RecentImage img)
    {
        if (img.Asset.EntryId != null) Main.OpenEntry(img.Asset.EntryId);
        else if (img.Asset.ProjectId != null) Main.Navigate(new NavRoute(PageIds.Project, img.Asset.ProjectId, "files"));
    }

    public override string? DropHint => "Drop files to create an Inbox note for each";

    public override async Task AcceptFilesAsync(IReadOnlyList<string> paths) =>
        await Main.CreateEntriesFromFilesAsync(null, EntryKinds.Note, paths);
}

public sealed partial class InboxViewModel : PageViewModel
{
    public override NavRoute Route => new(PageIds.Inbox);

    public InboxViewModel()
    {
        Title = "Inbox";
        Crumbs.Add(new Crumb("Inbox", null, ""));
        Reload();
    }

    public ObservableCollection<EntryCard> Items { get; } = [];
    [ObservableProperty] string captureText = "";
    [ObservableProperty] string filter = "";
    [ObservableProperty] bool isEmpty;

    partial void OnFilterChanged(string value) => Reload();

    public override void Reload()
    {
        var all = Ledger.GetInbox().Where(e => !e.IsPrompt);
        if (!string.IsNullOrWhiteSpace(Filter))
        {
            var f = Filter.Trim();
            all = all.Where(e => e.Title.Contains(f, StringComparison.CurrentCultureIgnoreCase) ||
                                 e.Body.Contains(f, StringComparison.CurrentCultureIgnoreCase));
        }
        Items.Clear();
        foreach (var c in EntryCard.Build(all)) Items.Add(c);
        IsEmpty = Items.Count == 0;
    }

    [RelayCommand]
    void Capture()
    {
        if (string.IsNullOrWhiteSpace(CaptureText)) return;
        if (Main.CaptureNote(CaptureText) != null) CaptureText = "";
    }

    [RelayCommand] async Task Move(EntryCard c) => await EntryActions.MoveAsync(c.Entry);
    [RelayCommand] void Discard(EntryCard c) => EntryActions.Discard(c.Entry);

    [RelayCommand]
    async Task NewEntry() => await Main.NewEntryAsync(EntryKinds.Note, null);

    public override string? DropHint => "Drop files to create an Inbox note for each";

    public override async Task AcceptFilesAsync(IReadOnlyList<string> paths) =>
        await Main.CreateEntriesFromFilesAsync(null, EntryKinds.Note, paths);
}
