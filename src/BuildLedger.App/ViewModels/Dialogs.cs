using System.Collections.ObjectModel;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

public static class Glyphs
{
    /// <summary>Icons offered for projects.</summary>
    public static readonly IReadOnlyList<string> ProjectIcons =
    [
        "", "", "", "", "", "", "", "", "", "",
        "", "", "", "", "", "", "", "", "", "",
    ];

    /// <summary>Icons offered for stamps.</summary>
    public static readonly IReadOnlyList<string> StampIcons =
    [
        "", "", "", "", "", "", "", "", "", "",
        "", "", "", "", "", "",
    ];
}

public sealed record TokenInfo(string Token, string Description);

public sealed partial class NewProjectDialog : DialogViewModel
{
    public override string Title => "New project";
    public override string ConfirmText => "Create project";

    [ObservableProperty] string name = "";
    [ObservableProperty] string description = "";
    [ObservableProperty] string color = Palette.Colors[0];
    [ObservableProperty] string icon = Glyphs.ProjectIcons[0];

    public IReadOnlyList<string> Colors => Palette.Colors;
    public IReadOnlyList<string> Icons => Glyphs.ProjectIcons;

    [RelayCommand] void PickColor(string c) => Color = c;
    [RelayCommand] void PickIcon(string g) => Icon = g;

    protected override string? Validate() =>
        string.IsNullOrWhiteSpace(Name) ? "Give the project a name." : null;
}

public sealed partial class NewEntryDialog : DialogViewModel
{
    public NewEntryDialog(string? kind, string? projectId, string? title = null)
    {
        Projects = [new OptionItem("", "Inbox (no project)", ""), .. AppServices.Ledger.GetProjects()
            .Select(p => new OptionItem(p.Id, p.Name, string.IsNullOrEmpty(p.Icon) ? "" : p.Icon, p.Color))];
        selectedProject = Projects.FirstOrDefault(p => p.Id == (projectId ?? "")) ?? Projects[0];
        Kinds = new(KindOptions.Entries(string.IsNullOrEmpty(selectedProject.Id) ? null : selectedProject.Id));
        selectedKind = Kinds.FirstOrDefault(k => k.Id == kind) ?? Kinds[0];
        entryTitle = title ?? "";
        LoadTemplates();
    }

    public override string Title => "New entry";
    public override string ConfirmText => "Create";
    public override double Width => 500;

    /// <summary>The built-in kinds, and the sections of the chosen project.</summary>
    public ObservableCollection<OptionItem> Kinds { get; }
    public IReadOnlyList<OptionItem> Projects { get; }
    public ObservableCollection<FieldTemplate> Templates { get; } = [];

    [ObservableProperty] OptionItem selectedKind;
    [ObservableProperty] OptionItem selectedProject;
    [ObservableProperty] FieldTemplate? selectedTemplate;
    [ObservableProperty] string entryTitle;

    public string TitleHint => $"{SelectedKind?.Label ?? "Entry"} name";

    partial void OnSelectedKindChanged(OptionItem value)
    {
        if (value == null) return;
        LoadTemplates();
        OnPropertyChanged(nameof(TitleHint));
    }

    partial void OnSelectedProjectChanged(OptionItem value) =>
        KindOptions.Follow(Kinds, string.IsNullOrEmpty(value?.Id) ? null : value.Id, () => SelectedKind, k => SelectedKind = k);

    [RelayCommand] void PickKind(OptionItem k) => SelectedKind = k;

    void LoadTemplates()
    {
        Templates.Clear();
        foreach (var t in AppServices.Ledger.GetFieldTemplates(SelectedKind.Id)) Templates.Add(t);
        SelectedTemplate = Templates.FirstOrDefault();
    }

    [RelayCommand]
    void RandomName()
    {
        EntryTitle = SelectedKind.Id == EntryKinds.Character ? NameGenerator.Generate() : NameGenerator.Generate(withSurname: false);
    }

    protected override string? Validate() =>
        string.IsNullOrWhiteSpace(EntryTitle) ? "Give it a title." : null;

    public Entry? Create()
    {
        var projectId = string.IsNullOrEmpty(SelectedProject.Id) ? null : SelectedProject.Id;
        var fields = SelectedTemplate != null ? BuiltInTemplates.Parse(SelectedTemplate) : null;
        Entry? created = null;
        AppServices.Try(() => created = AppServices.Ledger.CreateEntry(projectId, SelectedKind.Id, EntryTitle.Trim(), fields: fields,
            applyDefaultTemplate: fields == null), "Could not create the entry");
        return created;
    }
}

/// <summary>Choose a project (or the inbox) and a section to move an entry to.</summary>
public sealed partial class MoveEntryDialog : DialogViewModel
{
    public MoveEntryDialog(Entry e)
    {
        Entry = e;
        Projects = [new OptionItem("", e.IsPrompt ? "Prompt library / Inbox" : "Inbox (no project)", ""), .. AppServices.Ledger.GetProjects()
            .Select(p => new OptionItem(p.Id, p.Name, string.IsNullOrEmpty(p.Icon) ? "" : p.Icon, p.Color))];
        selectedProject = Projects.FirstOrDefault(p => p.Id == (e.ProjectId ?? "")) ?? Projects[0];
        Kinds = new(KindOptions.Entries(string.IsNullOrEmpty(selectedProject.Id) ? null : selectedProject.Id));
        selectedKind = Kinds.FirstOrDefault(k => k.Id == e.Kind) ?? Kinds[0];
    }

    partial void OnSelectedProjectChanged(OptionItem value) =>
        KindOptions.Follow(Kinds, string.IsNullOrEmpty(value?.Id) ? null : value.Id, () => SelectedKind, k => SelectedKind = k);

    public Entry Entry { get; }
    public override string Title => $"Move “{TextUtil.Truncate(Entry.Title, 40)}”";
    public override string ConfirmText => "Move";
    public ObservableCollection<OptionItem> Kinds { get; }
    public IReadOnlyList<OptionItem> Projects { get; }
    [ObservableProperty] OptionItem selectedKind;
    [ObservableProperty] OptionItem selectedProject;

    [RelayCommand] void PickKind(OptionItem k) => SelectedKind = k;

    public string? TargetProjectId => string.IsNullOrEmpty(SelectedProject.Id) ? null : SelectedProject.Id;
}

/// <summary>Search for an entry (connect, move a file to, link...).</summary>
public sealed partial class PickEntryDialog : DialogViewModel
{
    readonly string? _projectId;
    readonly string? _excludeId;

    public PickEntryDialog(string title, string confirm, string? projectId, string? excludeId, bool withLabel)
    {
        _title = title; _confirm = confirm; _projectId = projectId; _excludeId = excludeId; WithLabel = withLabel;
        Search();
    }

    readonly string _title, _confirm;
    public override string Title => _title;
    public override string ConfirmText => _confirm;
    public override double Width => 520;
    public bool WithLabel { get; }

    public ObservableCollection<EntryCard> Results { get; } = [];
    [ObservableProperty] string query = "";
    [ObservableProperty] EntryCard? selected;
    [ObservableProperty] string label = "";

    public IReadOnlyList<string> LabelSuggestions { get; } =
        ["ally of", "rival of", "family", "mentor of", "loves", "fears", "owns", "lives in", "appears in", "inspired by", "variant of", "located in"];

    partial void OnQueryChanged(string value) => Search();

    void Search()
    {
        Results.Clear();
        var hits = AppServices.Ledger.SuggestEntries(Query, _projectId, 30, _excludeId);
        foreach (var c in EntryCard.Build(hits, withProject: true)) Results.Add(c);
        Selected = Results.FirstOrDefault();
    }

    [RelayCommand] void PickLabel(string l) => Label = l;

    [RelayCommand]
    void Choose(EntryCard c)
    {
        Selected = c;
        Confirm();
    }

    protected override string? Validate() => Selected == null ? "Pick an entry." : null;
}

/// <summary>Edit a stamp template (also used for new ones).</summary>
public sealed partial class StampTemplateDialog : DialogViewModel
{
    public StampTemplateDialog(StampTemplate t, bool isNew)
    {
        Template = t;
        name = t.Name;
        text = t.Template;
        color = string.IsNullOrEmpty(t.Color) ? Palette.Colors[0] : t.Color;
        icon = string.IsNullOrEmpty(t.Icon) ? Glyphs.StampIcons[0] : t.Icon;
        _isNew = isNew;
        UpdatePreview();
    }

    readonly bool _isNew;
    public StampTemplate Template { get; }
    public override string Title => _isNew ? "New stamp" : "Edit stamp";
    public override string ConfirmText => "Save stamp";
    public override double Width => 540;
    public IReadOnlyList<string> Colors => Palette.Colors;
    public IReadOnlyList<string> Icons => Glyphs.StampIcons;
    public IReadOnlyList<TokenInfo> TokenHelp { get; } = TokenFormatter.Help.Select(h => new TokenInfo(h.Token, h.Description)).ToList();

    [ObservableProperty] string name;
    [ObservableProperty] string text;
    [ObservableProperty] string color;
    [ObservableProperty] string icon;
    [ObservableProperty] string preview = "";

    partial void OnTextChanged(string value) => UpdatePreview();

    void UpdatePreview()
    {
        var s = AppServices.Settings;
        Preview = TokenFormatter.Format(Text, new TokenContext
        {
            Now = DateTime.Now, User = s.UserName, Project = "Ashen Crown", Entry = "Kael Varn", Kind = "Character",
            File = "kael_portrait.png", Original = "kael_portrait", Collection = "Art", Counter = 3,
            DateFormat = s.DateFormat, TimeFormat = s.TimeFormat,
        });
    }

    [RelayCommand] void PickColor(string c) => Color = c;
    [RelayCommand] void PickIcon(string g) => Icon = g;
    [RelayCommand] void InsertToken(string token) => Text = (Text ?? "") + token;

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Name the stamp.";
        if (string.IsNullOrWhiteSpace(Text)) return "The stamp needs some text.";
        Template.Name = Name.Trim();
        Template.Template = Text.Trim();
        Template.Color = Color;
        Template.Icon = Icon;
        return null;
    }
}
