using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;

namespace BuildLedger.App.Views;

/// <summary>The Scrambles drawer: takes anything dropped on it (files, browser images, text, app items).</summary>
public partial class ScramblesView : UserControl
{
    readonly DispatcherTimer _leaveTimer;

    public ScramblesView()
    {
        InitializeComponent();
        _leaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        _leaveTimer.Tick += (_, _) =>
        {
            _leaveTimer.Stop();
            if (Vm != null) Vm.IsDropOver = false;
        };
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => _leaveTimer.Start();
        Drop += OnDrop;
    }

    ScramblesViewModel? Vm => DataContext as ScramblesViewModel;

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

    /// <summary>What a drop would do: 1 = an app item, 2 = files / pictures / text from outside, 0 = nothing.</summary>
    int Classify(DragEventArgs e)
    {
        if (Vm == null || AppServices.Dialogs.IsOpen) return 0;
        if (e.Data.GetDataPresent(DragReorder.Format))
            return Vm.CanAcceptItem(e.Data.GetData(DragReorder.Format)) ? 1 : 0;
        return Shell.HasDroppableData(e.Data) || HasText(e.Data) ? 2 : 0;
    }

    /// <summary>The section under the pointer: its header, or one of its scraps ("" = Unsorted).</summary>
    static string SectionAt(DragEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is FrameworkElement { DataContext: ScrapSectionRow row }) return row.Name;
            if (d is FrameworkElement { DataContext: ScrapItem s }) return s.Section;
            if (d is ScramblesView) break;
        }
        return "";
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled) return;
        var kind = Classify(e);
        // Anything else stays here: a scrap let go over the drawer must not land on the page behind it.
        e.Handled = true;
        if (kind == 0)
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        _leaveTimer.Stop();
        var section = Vm!.HasSections ? SectionAt(e) : "";
        Vm.DropLabel = section.Length == 0 ? (Vm.HasSections ? "Drop into the Scrambles (unsorted)" : "Drop into the Scrambles") : $"Drop into \u201c{section}\u201d";
        Vm.IsDropOver = true;
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        _leaveTimer.Stop();
        if (Vm is not { } vm) return;
        vm.IsDropOver = false;
        if (e.Handled) return;
        var kind = Classify(e);
        e.Handled = true;
        var section = vm.HasSections ? SectionAt(e) : "";
        if (kind == 1)
        {
            vm.AcceptItem(e.Data.GetData(DragReorder.Format), section);
            return;
        }
        if (kind != 2) return;
        try
        {
            var text = ReadText(e.Data);
            var paths = Shell.HasDroppableData(e.Data) ? await Shell.ResolveDropAsync(e.Data) : [];
            if (paths.Count > 0) await vm.AcceptFilesAsync(paths, section);
            else if (!string.IsNullOrWhiteSpace(text)) vm.AddSnippet(text, section: section);
            else AppServices.Toasts.Warn("Nothing usable was dropped.");
        }
        catch (Exception ex)
        {
            Log.Error("Drop on the Scrambles failed", ex);
            AppServices.Toasts.Error($"Could not add that: {ex.Message}");
        }
    }
}
