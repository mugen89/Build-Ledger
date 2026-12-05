using System.Windows;
using System.Windows.Controls;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;

namespace BuildLedger.App.Views;

public partial class GalleryView : UserControl
{
    public GalleryView() => InitializeComponent();

    /// <summary>The folder a tile, chip or crumb stands for (null for "All files").</summary>
    static string? FolderOf(object sender) => (sender as FrameworkElement)?.DataContext switch
    {
        FolderItem f => f.Path,
        FolderChip c => c.Path,
        _ => null,
    };

    // Files from Explorer or a browser dropped on a folder are copied straight into it.
    // (Items from the app — files, folders, scraps — are handled by ItemDrop on the same element.)

    void OnFolderDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || e.Data.GetDataPresent(DragReorder.Format) || FolderOf(sender) == null || !Shell.HasDroppableData(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        ItemDrop.SetIsOver((DependencyObject)sender, true);
    }

    void OnFolderDragLeave(object sender, DragEventArgs e) => ItemDrop.SetIsOver((DependencyObject)sender, false);

    async void OnFolderDrop(object sender, DragEventArgs e)
    {
        ItemDrop.SetIsOver((DependencyObject)sender, false);
        if (e.Handled || e.Data.GetDataPresent(DragReorder.Format) || DataContext is not GalleryViewModel vm) return;
        var folder = FolderOf(sender);
        if (folder == null || !Shell.HasDroppableData(e.Data)) return;
        e.Handled = true;
        try
        {
            var paths = await Shell.ResolveDropAsync(e.Data);
            if (paths.Count == 0) AppServices.Toasts.Warn("Nothing usable was dropped.");
            else await vm.ImportIntoAsync(folder, paths);
        }
        catch (Exception ex)
        {
            Log.Error("Drop on a folder failed", ex);
            AppServices.Toasts.Error($"Could not add the dropped files: {ex.Message}");
        }
    }
}
