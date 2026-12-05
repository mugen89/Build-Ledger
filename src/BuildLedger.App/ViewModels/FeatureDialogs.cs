using System.Collections.ObjectModel;
using System.ComponentModel;
using BuildLedger.App.Services;
using BuildLedger.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

/// <summary>One place that still mentions an old name after a rename.</summary>
public sealed partial class RenameHitItem : ObservableObject
{
    public RenameHitItem(RenameHit hit)
    {
        Hit = hit;
        isSelected = !hit.IsPartial;
    }

    public RenameHit Hit { get; }
    [ObservableProperty] bool isSelected;

    public string Owner => Hit.OwnerTitle;
    public string Where => Hit.Where;
    public string Snippet => Hit.Snippet;
    public bool IsPartial => Hit.IsPartial;
    public string CountText => Hit.Count > 1 ? $"  ×{Hit.Count}" : "";

    public string Glyph => Hit.Target switch
    {
        RenameTargets.EntryTitle => "",
        RenameTargets.EntryField => "",
        RenameTargets.BoardNote => "",
        RenameTargets.CardTitle or RenameTargets.CardText => "",
        RenameTargets.Panel => "",
        RenameTargets.Connection => "",
        RenameTargets.AssetCaption or RenameTargets.AssetFile => "",
        _ => "",
    };
}

/// <summary>
/// After renaming an entry: [[links]] are already updated; this lists plain-text mentions, titles of other
/// entries, captions and file names that still use the old name, so they can be renamed too.
/// </summary>
public sealed partial class RenameReferencesDialog : DialogViewModel
{
    public RenameReferencesDialog(string oldTitle, string newTitle, IReadOnlyList<RenameHit> hits)
    {
        OldTitle = oldTitle;
        NewTitle = newTitle;
        foreach (var h in hits)
        {
            var item = new RenameHitItem(h);
            item.PropertyChanged += OnItemChanged;
            Items.Add(item);
        }
        UpdateCount();
    }

    public string OldTitle { get; }
    public string NewTitle { get; }
    public ObservableCollection<RenameHitItem> Items { get; } = [];
    public bool HasPartial => Items.Any(i => i.IsPartial);
    [ObservableProperty] int selectedCount;

    public override string Title => $"Also rename “{OldTitle}” here?";
    public override string ConfirmText => SelectedCount == 0 ? "Done" : SelectedCount == 1 ? "Rename 1 place" : $"Rename {SelectedCount} places";
    public override string CancelText => "Skip";
    public override double Width => 660;

    public IReadOnlyList<RenameHit> Selected => Items.Where(i => i.IsSelected).Select(i => i.Hit).ToList();

    void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RenameHitItem.IsSelected)) UpdateCount();
    }

    void UpdateCount()
    {
        SelectedCount = Items.Count(i => i.IsSelected);
        OnPropertyChanged(nameof(ConfirmText));
    }

    [RelayCommand] void SelectAll() { foreach (var i in Items) i.IsSelected = true; }
    [RelayCommand] void SelectNone() { foreach (var i in Items) i.IsSelected = false; }
}
