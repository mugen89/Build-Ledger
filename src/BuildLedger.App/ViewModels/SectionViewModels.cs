using System.Collections.ObjectModel;
using System.IO;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

/// <summary>One field of a section's spec sheet, in the section editor.</summary>
public sealed partial class SectionFieldRow : ObservableObject
{
    public SectionFieldRow(string label = "", bool isLong = false)
    {
        this.label = label;
        this.isLong = isLong;
    }

    [ObservableProperty] string label;
    [ObservableProperty] bool isLong;
}

/// <summary>A part (tab) its entries can have, switched on or off in the section editor.</summary>
public sealed partial class SectionPartRow : ObservableObject
{
    public SectionPartRow(SectionParts.PartInfo info, bool on)
    {
        Info = info;
        isOn = on;
    }

    public SectionParts.PartInfo Info { get; }
    public string Id => Info.Id;
    public string Name => Info.Name;
    public string Glyph => Info.Glyph;
    public string Hint => Info.Hint;
    [ObservableProperty] bool isOn;
}

/// <summary>Something to start a new section from: a ready-made one, or a section of another project.</summary>
public sealed record SectionStart(string Label, string Glyph, string Color, string Hint, IRelayCommand Apply);

/// <summary>Adds a section to a project, or changes one: name, icon, color, the parts of its entries, its fields.</summary>
public sealed partial class SectionEditorDialog : DialogViewModel
{
    readonly ProjectSection? _existing;
    bool _settingSingular;
    bool _singularTouched;

    public SectionEditorDialog(string projectId, ProjectSection? existing = null)
    {
        ProjectId = projectId;
        _existing = existing;
        Parts = SectionParts.All.Select(p => new SectionPartRow(p, false)).ToList();
        foreach (var p in Parts) p.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SectionPartRow.IsOn)) UpdateOpensOn(); };
        if (existing != null)
        {
            Load(existing.Singular, existing.Plural, existing.Glyph, existing.Color, existing.Description, existing.Parts, existing.Fields, existing.Collections);
            _singularTouched = true;
        }
        else
        {
            glyph = SectionPresets.Glyphs[0];
            color = Palette.Colors[5];
            foreach (var p in Parts) p.IsOn = SectionParts.Default.Contains(p.Id);
            UpdateOpensOn();
            Starts = BuildStarts();
        }
    }

    public string ProjectId { get; }
    public bool IsNew => _existing == null;
    public override string Title => IsNew ? "New section" : $"Edit “{_existing!.Plural}”";
    public override string ConfirmText => IsNew ? "Add section" : "Save";
    public override double Width => 600;

    public IReadOnlyList<SectionStart> Starts { get; } = [];
    public bool HasStarts => Starts.Count > 0;
    public IReadOnlyList<string> Glyphs => SectionPresets.Glyphs;
    public IReadOnlyList<string> Colors => Palette.Colors;
    public IReadOnlyList<SectionPartRow> Parts { get; }
    public ObservableCollection<SectionPartRow> OpenParts { get; } = [];
    public ObservableCollection<SectionFieldRow> Fields { get; } = [];

    [ObservableProperty] string name = "";
    [ObservableProperty] string singular = "";
    [ObservableProperty] string glyph = "";
    [ObservableProperty] string color = "";
    [ObservableProperty] string description = "";
    [ObservableProperty] string folders = "";
    [ObservableProperty] SectionPartRow? opensOn;
    [ObservableProperty] string? startedFrom;

    /// <summary>One entry is a… (the singular follows the name until it is typed in).</summary>
    partial void OnNameChanged(string value)
    {
        if (_singularTouched) return;
        _settingSingular = true;
        Singular = Ledger.SingularOf(value);
        _settingSingular = false;
    }

    partial void OnSingularChanged(string value)
    {
        if (!_settingSingular) _singularTouched = !string.IsNullOrWhiteSpace(value);
    }

    void Load(string singularName, string plural, string glyphText, string colorText, string text, IReadOnlyList<string> parts,
        IReadOnlyList<FieldDef> fields, IReadOnlyList<string> collections)
    {
        _settingSingular = true;
        Name = plural;
        Singular = singularName;
        _settingSingular = false;
        Glyph = string.IsNullOrEmpty(glyphText) ? SectionPresets.Glyphs[0] : glyphText;
        Color = string.IsNullOrEmpty(colorText) ? Palette.Colors[5] : colorText;
        Description = text;
        foreach (var p in Parts) p.IsOn = parts.Contains(p.Id);
        UpdateOpensOn();
        OpensOn = OpenParts.FirstOrDefault(p => p.Id == parts.FirstOrDefault()) ?? OpenParts.FirstOrDefault();
        Fields.Clear();
        foreach (var f in fields) Fields.Add(new SectionFieldRow(f.Label, f.IsMultiline));
        Folders = string.Join(", ", collections);
    }

    IReadOnlyList<SectionStart> BuildStarts()
    {
        var list = new List<SectionStart>();
        foreach (var p in SectionPresets.All)
        {
            var preset = p;
            list.Add(new SectionStart(p.Plural, p.Glyph, p.Color, p.Description, new RelayCommand(() =>
            {
                _singularTouched = true;
                Load(preset.Singular, preset.Plural, preset.Glyph, preset.Color, preset.Description, preset.Parts, preset.Fields, preset.Collections);
                StartedFrom = preset.Plural;
            })));
        }
        // Sections of the other projects, to use again here (once per name).
        var ledger = AppServices.Ledger;
        var projects = ledger.GetProjects().ToDictionary(p => p.Id, p => p.Name);
        foreach (var s in ledger.GetSections().Where(s => s.ProjectId != ProjectId && projects.ContainsKey(s.ProjectId))
                     .GroupBy(s => s.Plural, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
        {
            var source = s;
            list.Add(new SectionStart(s.Plural, s.Glyph, s.Color, $"From {projects[s.ProjectId]}: {s.Description}".TrimEnd(' ', ':'), new RelayCommand(() =>
            {
                _singularTouched = true;
                Load(source.Singular, source.Plural, source.Glyph, source.Color, source.Description, source.Parts, source.Fields, source.Collections);
                StartedFrom = source.Plural;
            })));
        }
        return list;
    }

    void UpdateOpensOn()
    {
        var keep = OpensOn;
        OpenParts.Clear();
        foreach (var p in Parts.Where(p => p.IsOn)) OpenParts.Add(p);
        OpensOn = keep != null && OpenParts.Contains(keep) ? keep : OpenParts.FirstOrDefault();
    }

    [RelayCommand]
    void AddField() => Fields.Add(new SectionFieldRow());

    [RelayCommand]
    void RemoveField(SectionFieldRow? row)
    {
        if (row != null) Fields.Remove(row);
    }

    [RelayCommand]
    void ReorderFields(ReorderArgs? args)
    {
        if (args?.Item is not SectionFieldRow moved || args.Target is not SectionFieldRow target || moved == target) return;
        Fields.Remove(moved);
        int to = Fields.IndexOf(target) + (args.After ? 1 : 0);
        Fields.Insert(Math.Clamp(to, 0, Fields.Count), moved);
    }

    protected override string? Validate()
    {
        var plural = (Name ?? "").Trim();
        if (plural.Length == 0) return "Give the section a name, like Scenes or Quests.";
        if (!Parts.Any(p => p.IsOn)) return "Pick at least one part for its entries.";
        if (EntryKinds.ForProject(ProjectId).Any(k => k.Id != _existing?.Id
                && (string.Equals(k.Plural, plural, StringComparison.CurrentCultureIgnoreCase) || string.Equals(k.Singular, plural, StringComparison.CurrentCultureIgnoreCase))))
            return $"This project already has a section called “{plural}”.";
        return null;
    }

    /// <summary>What was set, as a section to add or save.</summary>
    public ProjectSection ToSection()
    {
        var s = _existing?.Clone() ?? new ProjectSection { ProjectId = ProjectId };
        s.Plural = Name.Trim();
        s.Singular = string.IsNullOrWhiteSpace(Singular) ? Ledger.SingularOf(s.Plural) : Singular.Trim();
        s.Glyph = Glyph;
        s.Color = Color;
        s.Description = Description.Trim();
        var on = Parts.Where(p => p.IsOn).Select(p => p.Id).ToList();
        if (OpensOn != null && on.Remove(OpensOn.Id)) on.Insert(0, OpensOn.Id);
        s.Parts = on;
        s.Fields = Fields.Where(f => !string.IsNullOrWhiteSpace(f.Label)).Select(f => new FieldDef(f.Label.Trim(), f.IsLong)).ToList();
        s.Collections = (Folders ?? "").Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        return s;
    }
}

/// <summary>The "add a section" card at the end of a project's sections.</summary>
public sealed class AddSectionCard
{
    public AddSectionCard(string projectId) => ProjectId = projectId;
    public string ProjectId { get; }
}

/// <summary>Section operations shared by the sidebar, the project page and the palette.</summary>
public static class SectionActions
{
    static Ledger Ledger => AppServices.Ledger;

    /// <summary>What a section looks like in a list (to tell when lists need rebuilding).</summary>
    public static string Look(KindInfo k) => $"{k.Id}|{k.Plural}|{k.Glyph}|{k.Color}";

    public static async Task AddAsync(string projectId)
    {
        var dlg = new SectionEditorDialog(projectId);
        if (!await AppServices.Dialogs.ShowAsync(dlg)) return;
        ProjectSection? s = null;
        if (!AppServices.Try(() => s = Ledger.AddSection(projectId, dlg.ToSection()), "Could not add the section") || s == null) return;
        AppServices.Toasts.Success($"Added the section “{s.Plural}”");
        AppServices.Main.Navigate(new NavRoute(PageIds.Project, projectId, s.Id));
    }

    public static async Task EditAsync(string sectionId)
    {
        var existing = Ledger.GetSection(sectionId);
        if (existing == null) return;
        var dlg = new SectionEditorDialog(existing.ProjectId, existing);
        if (!await AppServices.Dialogs.ShowAsync(dlg)) return;
        AppServices.Try(() => Ledger.SaveSection(dlg.ToSection()), "Could not save the section (a file in its folder may be open)");
    }

    /// <summary>Deletes a section; its entries stay in the project as notes (Undo brings both back).</summary>
    public static async Task DeleteAsync(string sectionId)
    {
        var s = Ledger.GetSection(sectionId);
        if (s == null) return;
        int count = Ledger.GetProjectEntries(s.ProjectId, s.Id).Count;
        var what = count == 0 ? "Nothing is in it." : count == 1
            ? $"Its {s.Singular.ToLowerInvariant()} stays in the project, as a note (with its fields, notes and files)."
            : $"Its {count} {s.Plural.ToLowerInvariant()} stay in the project, as notes (with their fields, notes and files).";
        if (!await AppServices.Dialogs.ConfirmDeleteAsync("Delete section?", $"“{s.Plural}” goes. {what}", "Delete section")) return;
        SectionRemoval? removal = null;
        if (!AppServices.Try(() => removal = Ledger.DeleteSection(sectionId), "Could not delete the section (a file in it may be open)") || removal == null) return;
        var moved = removal.MovedEntryIds.Count;
        AppServices.Toasts.Deleted(moved == 0 ? $"Deleted the section “{s.Plural}”" : $"Deleted the section “{s.Plural}”: {moved} {(moved == 1 ? "entry is a note" : "entries are notes")} now",
            () => AppServices.Try(() => Ledger.RestoreSection(removal), "Could not bring the section back"));
    }

    public static void Move(string sectionId, int delta) =>
        AppServices.Try(() => Ledger.MoveSection(sectionId, delta), "Could not move the section");

    static void OpenFolder(KindInfo kind, string projectId)
    {
        var project = Ledger.GetProject(projectId);
        if (project == null) return;
        var dir = Path.Combine(Ledger.ProjectDir(project), Vault.Native(kind.Folder));
        Directory.CreateDirectory(dir);
        Shell.Reveal(dir);
    }

    /// <summary>The menu of a section (sidebar row, overview card, section page).</summary>
    public static IEnumerable<MenuEntry> Menu(KindInfo kind, string projectId)
    {
        yield return MenuEntry.Async($"New {kind.Singular.ToLowerInvariant()}…", kind.Glyph, () => AppServices.Main.NewEntryAsync(kind.Id, projectId));
        yield return MenuEntry.Item("Open its folder", "", () => OpenFolder(kind, projectId));
        if (kind.IsCustom)
        {
            yield return MenuEntry.Separator;
            yield return MenuEntry.Async("Edit section…", "", () => EditAsync(kind.Id));
            var own = EntryKinds.ForProject(projectId).Where(k => k.IsCustom).ToList();
            int i = own.FindIndex(k => k.Id == kind.Id);
            if (i > 0) yield return MenuEntry.Item("Move up", "", () => Move(kind.Id, -1));
            if (i >= 0 && i < own.Count - 1) yield return MenuEntry.Item("Move down", "", () => Move(kind.Id, 1));
        }
        yield return MenuEntry.Async("Add a section…", "", () => AddAsync(projectId));
        if (kind.IsCustom)
        {
            yield return MenuEntry.Separator;
            yield return MenuEntry.Async("Delete section…", "", () => DeleteAsync(kind.Id), danger: true);
        }
    }
}
