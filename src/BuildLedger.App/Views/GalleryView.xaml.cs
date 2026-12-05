using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;

namespace BuildLedger.App.Views;

/// <summary>
/// A gallery: click a file to select it (Ctrl / Shift add more, or draw a box on the empty space), double-click to
/// open it; the selection is dragged, moved, renamed, pulled out or deleted together.
/// </summary>
public partial class GalleryView : UserControl
{
    public GalleryView()
    {
        InitializeComponent();
        _scrollTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        _scrollTimer.Tick += (_, _) => AutoScroll();
    }

    GalleryViewModel? Vm => DataContext as GalleryViewModel;

    void FocusRoot()
    {
        if (!Root.IsKeyboardFocusWithin || Keyboard.FocusedElement is not TextBox) Root.Focus();
    }

    static bool IsTyping => Keyboard.FocusedElement is DependencyObject d && Visuals.IsInsideTextInput(d);

    // ---- cards ---------------------------------------------------------------------------

    AssetItem? _pressItem;
    int _pressDrags;
    /// <summary>A press on a file that is already part of a selection: it may be the start of dragging all of them.</summary>
    bool _deferredClick;

    void OnCardDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is not { } vm || (sender as FrameworkElement)?.DataContext is not AssetItem item) return;
        if (e.OriginalSource is DependencyObject src && Visuals.IsInsideTextInput(src)) return; // clicking into the name box
        if (e.ClickCount >= 2)
        {
            // Double-click opens (only when both clicks were on this file).
            if (ReferenceEquals(_pressItem, item) && !item.IsRenaming) vm.OpenCommand.Execute(item);
            _deferredClick = false;
            e.Handled = true;
            return;
        }
        _pressItem = item;
        _pressDrags = DragReorder.DragCount;
        var mods = Keyboard.Modifiers;
        _deferredClick = mods == ModifierKeys.None && item.IsSelected && vm.SelectedCount > 1;
        if (!_deferredClick) vm.Click(item, mods);
        FocusRoot();
    }

    void OnCardUp(object sender, MouseButtonEventArgs e)
    {
        if (!_deferredClick) return;
        _deferredClick = false;
        // No drag happened: the click picks just this file.
        if (Vm is { } vm && (sender as FrameworkElement)?.DataContext is AssetItem item && ReferenceEquals(item, _pressItem)
            && DragReorder.DragCount == _pressDrags)
            vm.Click(item, ModifierKeys.None);
    }

    /// <summary>Right-click on a file outside the selection picks it, so its menu is about that file.</summary>
    void OnCardRightDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is not { } vm || (sender as FrameworkElement)?.DataContext is not AssetItem item) return;
        if (!item.IsSelected) vm.Click(item, ModifierKeys.None);
        FocusRoot();
    }

    void OnTickDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is not { } vm || (sender as FrameworkElement)?.DataContext is not AssetItem item) return;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) vm.Click(item, ModifierKeys.Shift | ModifierKeys.Control);
        else vm.Toggle(item);
        _pressItem = null;
        FocusRoot();
        e.Handled = true;
    }

    /// <summary>A folder opens with one click; the second click of a double-click must not open the folder under it.</summary>
    void OnTileDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1) e.Handled = true;
        _pressItem = null;
    }

    // ---- the box -------------------------------------------------------------------------

    readonly DispatcherTimer _scrollTimer;
    Point _boxStart;
    bool _boxPressed, _boxing;
    HashSet<AssetItem> _boxKeep = [];

    /// <summary>A press on the empty space between and around the files starts a box.</summary>
    void OnScrollerDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is null || e.OriginalSource is not DependencyObject src || !IsEmptySpace(src)) return;
        _boxStart = e.GetPosition(FilesPanel);
        _boxPressed = true;
        _boxing = false;
        var vm = Vm;
        _boxKeep = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0 ? vm.Selection.ToHashSet() : [];
        Scroller.CaptureMouse();
        FocusRoot();
        e.Handled = true;
    }

    bool IsEmptySpace(DependencyObject d)
    {
        while (d != null && !ReferenceEquals(d, Scroller))
        {
            if (d is ButtonBase or TextBoxBase or ScrollBar or Thumb) return false;
            if (d is FrameworkElement { DataContext: AssetItem or FolderItem } fe && !ReferenceEquals(fe.DataContext, DataContext)) return false;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return true;
    }

    void OnScrollerMove(object sender, MouseEventArgs e)
    {
        if (!_boxPressed) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndBox(click: false);
            return;
        }
        var p = e.GetPosition(FilesPanel);
        if (!_boxing)
        {
            if (Math.Abs(p.X - _boxStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - _boxStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _boxing = true;
            Box.Visibility = Visibility.Visible;
            _scrollTimer.Start();
        }
        UpdateBox(p);
    }

    void OnScrollerUp(object sender, MouseButtonEventArgs e)
    {
        if (!_boxPressed) return;
        EndBox(click: !_boxing);
        e.Handled = true;
    }

    void OnScrollerLostCapture(object sender, MouseEventArgs e)
    {
        if (_boxPressed) EndBox(click: false);
    }

    void EndBox(bool click)
    {
        _boxPressed = false;
        _boxing = false;
        _scrollTimer.Stop();
        Box.Visibility = Visibility.Collapsed;
        if (Scroller.IsMouseCaptured) Scroller.ReleaseMouseCapture();
        // A plain click on the empty space clears the selection (with Ctrl or Shift it keeps it).
        if (click && _boxKeep.Count == 0 && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0) Vm?.ClearSelection();
    }

    void UpdateBox(Point p)
    {
        if (Vm is not { } vm) return;
        var rect = new Rect(_boxStart, p);
        // Draw it over the list (in the layer's coordinates).
        var a = FilesPanel.TranslatePoint(rect.TopLeft, BoxLayer);
        Canvas.SetLeft(Box, a.X);
        Canvas.SetTop(Box, a.Y);
        Box.Width = Math.Max(1, rect.Width);
        Box.Height = Math.Max(1, rect.Height);
        // What it touches.
        var hits = new HashSet<AssetItem>();
        foreach (var item in vm.Items)
            if (CardBounds(item) is { } r && r.IntersectsWith(rect)) hits.Add(item);
        vm.SelectBox(hits, _boxKeep);
    }

    /// <summary>A card's bounds in the list's coordinates (without the gap around it).</summary>
    Rect? CardBounds(AssetItem item)
    {
        if (ItemsHost.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement container || !container.IsVisible) return null;
        var card = VisualTreeHelper.GetChildrenCount(container) > 0 ? VisualTreeHelper.GetChild(container, 0) as FrameworkElement : null;
        var el = card ?? container;
        try
        {
            return el.TransformToAncestor(FilesPanel).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>While the box is drawn near the top or bottom edge, the list scrolls.</summary>
    void AutoScroll()
    {
        if (!_boxing) { _scrollTimer.Stop(); return; }
        var p = Mouse.GetPosition(Scroller);
        const double edge = 36;
        double dy = p.Y < edge ? -(edge - p.Y) : p.Y > Scroller.ActualHeight - edge ? p.Y - (Scroller.ActualHeight - edge) : 0;
        if (dy == 0) return;
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + Math.Clamp(dy * 0.6, -28, 28));
        Scroller.UpdateLayout();
        UpdateBox(Mouse.GetPosition(FilesPanel));
    }

    // ---- keys ----------------------------------------------------------------------------

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || IsTyping) return;
        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.A when ctrl: vm.SelectAllCommand.Execute(null); break;
            case Key.C when ctrl && vm.HasSelection: vm.CopySelectionCommand.Execute(null); break;
            case Key.Escape when vm.HasSelection: vm.ClearSelection(); break;
            case Key.Delete when vm.HasSelection: vm.DeleteSelectionCommand.Execute(null); break;
            case Key.F2 when vm.HasSelection: vm.RenameSelectionCommand.Execute(null); break;
            case Key.Enter when vm.HasSelection: vm.OpenSelectionCommand.Execute(null); break;
            case Key.P when !ctrl && vm.HasSelection: vm.PullOutSelectionCommand.Execute(null); break;
            case Key.E when !ctrl && vm.HasSelection: vm.EditLeadCommand.Execute(null); break;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End when !ctrl:
                if (!Step(vm, e.Key, shift)) return;
                break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Arrow keys move through the files (Shift extends the selection); the file moved to scrolls into view.</summary>
    bool Step(GalleryViewModel vm, Key key, bool extend)
    {
        if (vm.Items.Count == 0) return false;
        var from = vm.Lead ?? vm.Selection.LastOrDefault();
        AssetItem? to;
        if (from == null) to = key is Key.End ? vm.Items[^1] : vm.Items[0];
        else
        {
            int i = vm.Items.IndexOf(from);
            to = key switch
            {
                Key.Left => i > 0 ? vm.Items[i - 1] : null,
                Key.Right => i < vm.Items.Count - 1 ? vm.Items[i + 1] : null,
                Key.Home => vm.Items[0],
                Key.End => vm.Items[^1],
                _ => RowNeighbour(vm, from, down: key == Key.Down),
            };
        }
        if (to == null) return true;
        vm.MoveTo(to, extend);
        if (ItemsHost.ItemContainerGenerator.ContainerFromItem(to) is FrameworkElement c) c.BringIntoView();
        return true;
    }

    /// <summary>The file above or below: in the next row, the one closest across.</summary>
    AssetItem? RowNeighbour(GalleryViewModel vm, AssetItem from, bool down)
    {
        if (CardBounds(from) is not { } r) return null;
        double cx = r.Left + r.Width / 2;
        AssetItem? best = null;
        double bestRow = double.MaxValue, bestDx = double.MaxValue;
        foreach (var item in vm.Items)
        {
            if (ReferenceEquals(item, from) || CardBounds(item) is not { } b) continue;
            bool beyond = down ? b.Top >= r.Bottom - 1 : b.Bottom <= r.Top + 1;
            if (!beyond) continue;
            double row = down ? b.Top - r.Bottom : r.Top - b.Bottom;
            double dx = Math.Abs(b.Left + b.Width / 2 - cx);
            if (row < bestRow - 1 || (Math.Abs(row - bestRow) <= 1 && dx < bestDx))
            {
                best = item;
                bestRow = row;
                bestDx = dx;
            }
        }
        return best;
    }

    // ---- folders: files from Explorer dropped on a folder are copied straight into it ----------
    // (Items from the app (files, folders, scraps) are handled by ItemDrop on the same element.)

    /// <summary>The folder a tile, chip or crumb stands for (null for "All files").</summary>
    static string? FolderOf(object sender) => (sender as FrameworkElement)?.DataContext switch
    {
        FolderItem f => f.Path,
        FolderChip c => c.Path,
        _ => null,
    };

    void OnFolderDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || e.Data.GetDataPresent(DragReorder.Format) || e.Data.GetDataPresent(ReferenceWindows.PullOutFormat)
            || FolderOf(sender) == null || !Shell.HasDroppableData(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        ItemDrop.SetIsOver((DependencyObject)sender, true);
    }

    void OnFolderDragLeave(object sender, DragEventArgs e) => ItemDrop.SetIsOver((DependencyObject)sender, false);

    async void OnFolderDrop(object sender, DragEventArgs e)
    {
        ItemDrop.SetIsOver((DependencyObject)sender, false);
        if (e.Handled || e.Data.GetDataPresent(DragReorder.Format) || e.Data.GetDataPresent(ReferenceWindows.PullOutFormat)
            || DataContext is not GalleryViewModel vm) return;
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
