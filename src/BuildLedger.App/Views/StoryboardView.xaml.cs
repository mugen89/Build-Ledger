using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;
using BuildLedger.Core.Models;

namespace BuildLedger.App.Views;

public partial class StoryboardView : UserControl
{
    public StoryboardView()
    {
        InitializeComponent();
        Unloaded += (_, _) => Vm?.Flush();
    }

    StoryboardViewModel? Vm => DataContext as StoryboardViewModel;

    static PanelItem? PanelAt(object? source) => source switch
    {
        FrameworkElement fe => fe.DataContext as PanelItem,
        FrameworkContentElement fce => fce.DataContext as PanelItem,
        _ => null,
    };

    /// <summary>Clicking a panel selects it (new panels and pictures go after it); clicking empty space clears that.</summary>
    void OnRootMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is not { } vm) return;
        var source = e.OriginalSource as DependencyObject;
        if (PanelAt(e.OriginalSource) is { } p) vm.Selected = p;
        else if (e.OriginalSource is Grid or ScrollViewer or ItemsPresenter or WrapPanel) vm.Selected = null;
        // Outside the text fields the board takes the keys (Del removes the selected panel).
        if (source != null && !Visuals.IsInsideTextInput(source)) Root.Focus();
    }

    void OnRootKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { Selected: { } selected } vm || e.OriginalSource is not DependencyObject d || Visuals.IsInsideTextInput(d)) return;
        if (e.Key == Key.Delete)
        {
            vm.DeleteCommand.Execute(selected);
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ a picture dropped on a panel's picture

    /// <summary>What a drop on this panel's picture would do, or null to let the list handle it (reorder, insert).</summary>
    static string? DropAction(StoryboardViewModel vm, PanelItem panel, IDataObject data)
    {
        if (data.GetDataPresent(DragReorder.Format))
        {
            var item = data.GetData(DragReorder.Format);
            if (item is PanelItem || !vm.CanAcceptItem(item)) return null;
            return panel.HasImage ? "Replace the picture" : "Use this picture";
        }
        if (!Shell.HasDroppableData(data)) return null;
        if (data.GetData(DataFormats.FileDrop) is string[] files)
        {
            int pictures = files.Count(AssetKinds.IsImagePath);
            if (pictures == 0) return null;
            if (pictures > 1) return $"Add {pictures} panels after this one";
        }
        return panel.HasImage ? "Replace the picture" : "Use this picture";
    }

    static Border? HintOf(object sender) =>
        (sender as Panel)?.Children.OfType<Border>().FirstOrDefault(b => b.Name == "dropHint");

    void OnImageDragOver(object sender, DragEventArgs e)
    {
        if (Vm is not { } vm || PanelAt(sender) is not { } panel) return;
        var hint = HintOf(sender);
        var action = DropAction(vm, panel, e.Data);
        if (action == null)
        {
            if (hint != null) hint.Visibility = Visibility.Collapsed;
            return;
        }
        DragReorder.ClearIndicator(PanelList);
        if (hint is { Child: TextBlock text })
        {
            text.Text = action;
            hint.Visibility = Visibility.Visible;
        }
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    void OnImageDragLeave(object sender, DragEventArgs e)
    {
        if (HintOf(sender) is { } hint) hint.Visibility = Visibility.Collapsed;
    }

    async void OnImageDrop(object sender, DragEventArgs e)
    {
        if (HintOf(sender) is { } hint) hint.Visibility = Visibility.Collapsed;
        if (Vm is not { } vm || PanelAt(sender) is not { } panel || DropAction(vm, panel, e.Data) == null) return;
        e.Handled = true;
        DragReorder.ClearIndicator(PanelList);
        if (e.Data.GetDataPresent(DragReorder.Format))
        {
            await vm.SetImageFromItemAsync(panel, e.Data.GetData(DragReorder.Format));
            return;
        }
        try
        {
            var paths = await Shell.ResolveDropAsync(e.Data);
            var pictures = paths.Where(p => File.Exists(p) && AssetKinds.IsImagePath(p)).ToList();
            if (pictures.Count == 1) await vm.SetImageFromFileAsync(panel, pictures[0]);
            else if (pictures.Count > 1) await vm.AcceptFilesAsync(pictures, vm.Panels.IndexOf(panel) + 1);
            else AppServices.Toasts.Info("Only pictures can go on a panel.");
        }
        catch (Exception ex)
        {
            Log.Error("Panel drop failed", ex);
            AppServices.Toasts.Error($"Could not use the dropped picture: {ex.Message}");
        }
    }
}
