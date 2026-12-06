using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;
using BuildLedger.Core.Models;

namespace BuildLedger.App.Views;

/// <summary>
/// What the Scrambles (the drawer and the page) do with a drop: app items (files of entries, prompts, entries),
/// files from Explorer, pictures from a browser, and text.
/// </summary>
static class ScrambleDrop
{
    public const int None = 0, AppItem = 1, Outside = 2;

    static bool HasText(IDataObject data)
    {
        try { return data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text); }
        catch (COMException) { return false; }
    }

    static string? ReadText(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent(DataFormats.UnicodeText)) return data.GetData(DataFormats.UnicodeText) as string;
            if (data.GetDataPresent(DataFormats.Text)) return data.GetData(DataFormats.Text) as string;
        }
        catch (Exception ex) when (ex is COMException or OutOfMemoryException) { }
        return null;
    }

    static string[] FileDrop(IDataObject data)
    {
        try { return data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] f ? f : []; }
        catch (COMException) { return []; }
    }

    /// <summary>Only a web address: what a browser gives along with a dragged picture (the picture is what is meant).</summary>
    static bool IsBareUrl(string? text)
    {
        var t = text?.Trim();
        return !string.IsNullOrEmpty(t) && !t.Any(char.IsWhiteSpace)
            && (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Words to keep as a prompt snippet (not a picture's address).</summary>
    static string? SnippetText(IDataObject data)
    {
        var text = ReadText(data);
        return string.IsNullOrWhiteSpace(text) || (IsBareUrl(text) && Shell.HasDroppableData(data)) ? null : text;
    }

    /// <summary>What a drop would bring: an app item, files / pictures / text from outside, or nothing usable.</summary>
    public static int Classify(DragEventArgs e, ScramblesViewModel vm)
    {
        if (AppServices.Dialogs.IsOpen) return None;
        if (e.Data.GetDataPresent(DragReorder.Format))
            return vm.CanAcceptItem(e.Data.GetData(DragReorder.Format)) ? AppItem : None;
        return Shell.HasDroppableData(e.Data) || HasText(e.Data) ? Outside : None;
    }

    /// <summary>The section under the pointer: a section header, or the section of the item under it (null = none).</summary>
    public static string? SectionAt(DragEventArgs e, DependencyObject stop)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            switch (d)
            {
                case FrameworkElement { DataContext: ScrapSectionRow row }: return row.Name;
                case FrameworkElement { DataContext: ScrapChip chip }: return chip.Section ?? "";
                case FrameworkElement { DataContext: ScrapGroup { Header: { } header } }: return header.Name;
                case FrameworkElement { DataContext: ScrapItem s }: return s.Section;
            }
            if (ReferenceEquals(d, stop)) break;
        }
        return null;
    }

    /// <summary>Whether (some of) a drop onto the prompts would go to the scraps instead: pictures and other files are not prompts.</summary>
    static bool GoesToScraps(DragEventArgs e, int kind)
    {
        if (kind == AppItem)
            return e.Data.GetData(DragReorder.Format) switch
            {
                AssetItem a => a.Group.Any(x => !Scraps.IsTextFile(x.Path)),
                EntryCard c => c.Kind != EntryKinds.Prompt,
                _ => false,
            };
        var files = FileDrop(e.Data);
        if (files.Length > 0) return files.Any(f => !Scraps.IsTextFile(f));
        return SnippetText(e.Data) == null && Shell.HasDroppableData(e.Data);
    }

    public static string Label(DragEventArgs e, int kind, string pile, string section, bool hasSections)
    {
        if (pile == ScrapPiles.Prompts && GoesToScraps(e, kind)) return "Prompt snippets are text: pictures and other files go to Scraps";
        if (section.Length > 0) return $"Drop into “{section}”";
        var label = pile == ScrapPiles.Prompts ? "Drop into Prompts" : "Drop into the Scrambles";
        return hasSections ? label + " (unsorted)" : label;
    }

    /// <summary>Adds what was dropped to a pile (and section).</summary>
    public static async Task DropAsync(DragEventArgs e, int kind, ScramblesViewModel vm, string pile, string section)
    {
        if (kind == AppItem)
        {
            vm.AcceptItem(e.Data.GetData(DragReorder.Format), section, pile);
            return;
        }
        if (kind != Outside) return;
        try
        {
            var text = ReadText(e.Data);
            // Prompts want the words: text dragged from a web page is a snippet, even when the page also offers a
            // picture. A picture dragged from a browser (its address is all the text there is) goes to Scraps.
            if (pile == ScrapPiles.Prompts && FileDrop(e.Data).Length == 0 && SnippetText(e.Data) is { } words)
            {
                vm.AddSnippet(words, section: section, pile: pile);
                return;
            }
            var paths = Shell.HasDroppableData(e.Data) ? await Shell.ResolveDropAsync(e.Data) : [];
            if (paths.Count > 0) await vm.AcceptFilesAsync(paths, section, pile);
            else if (!string.IsNullOrWhiteSpace(text)) vm.AddSnippet(text, section: section, pile: pile);
            else AppServices.Toasts.Warn("Nothing usable was dropped.");
        }
        catch (Exception ex)
        {
            Log.Error("Drop on the Scrambles failed", ex);
            AppServices.Toasts.Error($"Could not add that: {ex.Message}");
        }
    }
}
