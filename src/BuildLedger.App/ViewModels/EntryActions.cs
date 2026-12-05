using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;

namespace BuildLedger.App.ViewModels;

/// <summary>Entry operations shared by every page (context menus, cards, palette).</summary>
public static class EntryActions
{
    static Ledger Ledger => AppServices.Ledger;
    static ToastService Toasts => AppServices.Toasts;

    public static IEnumerable<MenuEntry> Menu(Entry e, bool includeOpen = true)
    {
        if (includeOpen) yield return MenuEntry.Item("Open", "", () => AppServices.Main.OpenEntry(e.Id), "Enter");
        yield return MenuEntry.Item("Pull out as a reference window", "", () => ReferenceWindows.OpenEntry(e));
        yield return MenuEntry.Item(e.IsPinned ? "Unpin" : "Pin", e.IsPinned ? "" : "", () => TogglePin(e));
        yield return MenuEntry.Sub("Status", "", Menus.StatusSubmenu(e.Status, s => SetStatus(e, s)));
        yield return MenuEntry.Sub("Stamp", "", Menus.StampSubmenu(e.Id, ItemTypes.Entry));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Async("Move to…", "", () => MoveAsync(e));
        yield return MenuEntry.Item("Duplicate", "", () => Duplicate(e));
        yield return MenuEntry.Item("Copy [[link]]", "", () => Shell.CopyText($"[[{e.Title}]]", "Link copied"));
        yield return MenuEntry.Item("Open folder", "", () => Shell.Reveal(Ledger.EntryDir(e)));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Discard", "", () => Discard(e), "Del", danger: true);
    }

    public static void TogglePin(Entry e)
    {
        AppServices.Try(() => Ledger.SetEntryPinned(e.Id, !e.IsPinned), "Could not pin");
    }

    public static void SetStatus(Entry e, string status) =>
        AppServices.Try(() => Ledger.SetEntryStatus(e.Id, status), "Could not change the status");

    public static async Task MoveAsync(Entry e)
    {
        var dlg = new MoveEntryDialog(e);
        if (!await AppServices.Dialogs.ShowAsync(dlg)) return;
        var target = dlg.TargetProjectId;
        if (target == e.ProjectId && dlg.SelectedKind.Id == e.Kind) return;
        var fresh = Ledger.GetEntry(e.Id) ?? e;
        if (AppServices.Try(() => Ledger.MoveEntry(fresh, target, dlg.SelectedKind.Id), "Could not move the entry"))
            Toasts.Success($"Moved to {dlg.SelectedProject.Label} › {dlg.SelectedKind.Label}");
    }

    public static Entry? Duplicate(Entry e)
    {
        Entry? copy = null;
        if (AppServices.Try(() => copy = Ledger.DuplicateEntry(e.Id), "Could not duplicate") && copy != null)
        {
            var c = copy;
            Toasts.Show($"Created “{c.Title}”", ToastKind.Success, "Open", () => AppServices.Main.OpenEntry(c.Id));
        }
        return copy;
    }

    public static void Discard(Entry e)
    {
        if (!AppServices.Try(() => Ledger.DiscardEntry(e.Id), "Could not discard")) return;
        if (AppServices.Main.CurrentPage is EntryViewModel ev && ev.Entry.Id == e.Id) AppServices.Main.GoBackOrHome();
        Toasts.Deleted($"“{e.Title}” moved to Discards", () =>
            AppServices.Try(() => Ledger.RestoreEntry(e.Id), "Could not restore"));
    }
}
