using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

public partial class EntryView : UserControl
{
    public EntryView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyWidth(e.NewSize.Width);
        DataContextChanged += (_, _) => ApplyWidth(ActualWidth);
        PreviewMouseLeftButtonDown += OnPreviewDown;
    }

    /// <summary>On a narrow page the links panel floats over the content instead of squeezing it.</summary>
    void ApplyWidth(double width)
    {
        if (DataContext is not EntryViewModel vm || width <= 0) return;
        vm.IsNarrow = width < 860;
        Responsive.FloatWhenNarrow(SidePanel, vm.IsNarrow);
    }

    // ---- pictures from Explorer dropped on the cover: added to the gallery, the first one goes on top ----

    void OnCoverDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || e.Data.GetDataPresent(DragReorder.Format) || e.Data.GetDataPresent(ReferenceWindows.PullOutFormat)
            || !Shell.HasDroppableData(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        ItemDrop.SetIsOver(CoverBox, true);
    }

    void OnCoverDragLeave(object sender, DragEventArgs e) => ItemDrop.SetIsOver(CoverBox, false);

    async void OnCoverDrop(object sender, DragEventArgs e)
    {
        ItemDrop.SetIsOver(CoverBox, false);
        if (e.Handled || e.Data.GetDataPresent(DragReorder.Format) || e.Data.GetDataPresent(ReferenceWindows.PullOutFormat)
            || DataContext is not EntryViewModel vm || !Shell.HasDroppableData(e.Data)) return;
        e.Handled = true;
        try
        {
            var paths = await Shell.ResolveDropAsync(e.Data);
            if (paths.Count == 0) AppServices.Toasts.Warn("Nothing usable was dropped.");
            else await vm.CoverFromFilesAsync(paths);
        }
        catch (Exception ex)
        {
            BuildLedger.Core.Log.Error("Drop on the cover failed", ex);
            AppServices.Toasts.Error($"Could not add the dropped files: {ex.Message}");
        }
    }

    /// <summary>A click outside the floating panel puts it away.</summary>
    void OnPreviewDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is EntryViewModel { IsNarrow: true, IsFloatingPanelOpen: true } vm
            && e.OriginalSource is DependencyObject d && !Visuals.IsInside(d, SidePanel) && !Visuals.IsInside(d, PanelToggle))
            vm.IsFloatingPanelOpen = false;
    }
}
