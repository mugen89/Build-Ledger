using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;

namespace BuildLedger.App.Views;

/// <summary>
/// Mouse handling for a board: move, resize and connect items, pan and zoom, add notes; drops from the tray,
/// the Scrambles, galleries and Explorer; and letting go of an item over the tray takes it off the board.
/// </summary>
public partial class BoardView : UserControl
{
    enum Mode { None, Move, Resize, Connect, Pan }

    Mode _mode;
    BoardItem? _item;
    Point _start;          // surface coordinates (move / resize / connect) or viewport coordinates (pan)
    Point _itemStart;
    double _widthStart;
    Point _scrollStart;
    bool _moved;
    bool _overTray;
    BoardViewModel? _board;

    public BoardView()
    {
        InitializeComponent();
        Surface.PreviewMouseLeftButtonDown += OnDown;
        Surface.PreviewMouseMove += OnMove;
        Surface.PreviewMouseLeftButtonUp += OnUp;
        Surface.LostMouseCapture += (_, _) => EndInteraction(false);
        Surface.DragEnter += OnSurfaceDragOver;
        Surface.DragOver += OnSurfaceDragOver;
        Surface.Drop += OnSurfaceDrop;
        Scroller.PreviewMouseWheel += OnWheel;
        Scroller.PreviewMouseDown += OnMiddleDown;
        Scroller.ScrollChanged += (_, _) =>
        {
            if (_board != null) _board.ViewportOrigin = new Point(Scroller.HorizontalOffset, Scroller.VerticalOffset);
        };
        DataContextChanged += OnDataContextChanged;
        // Narrow window: the tray floats over the canvas instead of taking a column of its own.
        SizeChanged += (_, e) => Responsive.FloatWhenNarrow(Tray, e.NewSize.Width < 820);
    }

    void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_board != null) _board.PropertyChanged -= OnBoardChanged;
        _board = DataContext as BoardViewModel;
        if (_board != null) _board.PropertyChanged += OnBoardChanged;
    }

    void OnBoardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(BoardViewModel.FocusItem) || _board?.FocusItem is not { } item) return;
        // Focus the text of a freshly added sticky note.
        Dispatcher.BeginInvoke(() =>
        {
            if (ItemsLayer.ItemContainerGenerator.ContainerFromItem(item) is DependencyObject c &&
                Visuals.FindChild<TextBox>(c, "noteText") is { } tb)
            {
                tb.Focus();
                tb.BringIntoView();
            }
        }, DispatcherPriority.Loaded);
    }

    static BoardItem? ItemFrom(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: BoardItem item }) return item;
        return null;
    }

    static string? TagOf(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is FrameworkElement { Tag: string t } && t is "handle" or "grip" or "edgelabel" or "resize") return t;
            if (d is ContentPresenter { Content: BoardItem }) break;
        }
        return null;
    }

    static BoardEdge? EdgeFrom(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: BoardEdge edge }) return edge;
        return null;
    }

    // ------------------------------------------------------------------ mouse

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_board == null) return;
        var src = e.OriginalSource as DependencyObject;
        var pos = e.GetPosition(Surface);
        var item = ItemFrom(src);
        var tag = TagOf(src);

        if (item == null)
        {
            if (EdgeFrom(src) is { } edge)
            {
                if (e.ClickCount == 2 && edge.ConnectionId != null) _board.EditEdgeCommand.Execute(edge);
                e.Handled = true;
                return;
            }
            if (e.ClickCount == 2)
            {
                _board.AddAt(new Point(Math.Max(0, pos.X - 20), Math.Max(0, pos.Y - 20)));
                e.Handled = true;
                return;
            }
            // Empty space: clear the spotlight and pan.
            _board.Spotlight(null);
            Keyboard.ClearFocus();
            StartPan(e.GetPosition(Scroller));
            e.Handled = true;
            return;
        }

        // Typing inside a sticky note: leave the text box alone (the grip bar moves it).
        if (item.IsNote && tag is not ("grip" or "handle" or "resize") && src != null && Visuals.IsInsideTextInput(src)) return;

        if (e.ClickCount == 2 && !item.IsNote && tag != "handle")
        {
            _board.OpenCommand.Execute(item);
            e.Handled = true;
            return;
        }

        _item = item;
        _start = pos;
        _itemStart = new Point(item.X, item.Y);
        _widthStart = item.Width;
        _moved = false;
        _overTray = false;
        if (tag == "handle")
        {
            _mode = Mode.Connect;
            item.IsLinkSource = true;
            TempLine.X1 = item.X + item.Width;
            TempLine.Y1 = item.Y + item.Height / 2;
            TempLine.X2 = pos.X;
            TempLine.Y2 = pos.Y;
            TempLine.Visibility = Visibility.Visible;
        }
        else if (tag == "resize" && item.CanResize)
        {
            _mode = Mode.Resize;
        }
        else
        {
            _mode = Mode.Move;
        }
        Surface.CaptureMouse();
        e.Handled = true;
    }

    void StartPan(Point viewportPos)
    {
        _mode = Mode.Pan;
        _start = viewportPos;
        _scrollStart = new Point(Scroller.HorizontalOffset, Scroller.VerticalOffset);
        _moved = false;
        Surface.CaptureMouse();
        Surface.Cursor = Cursors.ScrollAll;
    }

    void OnMiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        StartPan(e.GetPosition(Scroller));
        e.Handled = true;
    }

    bool IsOverTray(MouseEventArgs e)
    {
        if (_board?.IsTrayOpen != true || Tray.ActualWidth <= 0) return false;
        var p = e.GetPosition(Tray);
        return p.X >= 0 && p.Y >= 0 && p.X <= Tray.ActualWidth && p.Y <= Tray.ActualHeight;
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (_mode == Mode.None) return;
        if (_mode == Mode.Pan)
        {
            var p = e.GetPosition(Scroller);
            Scroller.ScrollToHorizontalOffset(_scrollStart.X - (p.X - _start.X));
            Scroller.ScrollToVerticalOffset(_scrollStart.Y - (p.Y - _start.Y));
            _moved = true;
            return;
        }
        if (_item == null || _board == null) return;
        var pos = e.GetPosition(Surface);
        var delta = pos - _start;
        if (!_moved && Math.Abs(delta.X) < 3 && Math.Abs(delta.Y) < 3) return;
        _moved = true;
        switch (_mode)
        {
            case Mode.Move:
                // Snap to a 4px grid for tidy layouts.
                _item.X = Math.Max(0, Math.Round((_itemStart.X + delta.X) / 4) * 4);
                _item.Y = Math.Max(0, Math.Round((_itemStart.Y + delta.Y) / 4) * 4);
                _overTray = IsOverTray(e);
                _board.IsTrayDropTarget = _overTray;
                break;
            case Mode.Resize:
                _item.Width = Math.Clamp(Math.Round((_widthStart + delta.X) / 4) * 4, _item.MinWidth, _item.MaxWidth);
                break;
            case Mode.Connect:
                TempLine.X2 = pos.X;
                TempLine.Y2 = pos.Y;
                break;
        }
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_mode == Mode.None) return;
        if (_mode == Mode.Connect && _item != null && _board != null)
        {
            var target = HitItem(e.GetPosition(Surface));
            if (target != null && target != _item) _board.Connect(_item, target);
        }
        EndInteraction(true);
        e.Handled = true;
    }

    BoardItem? HitItem(Point surfacePoint)
    {
        BoardItem? found = null;
        VisualTreeHelper.HitTest(ItemsLayer, null, r =>
        {
            var item = ItemFrom(r.VisualHit);
            if (item != null && item != _item)
            {
                found = item;
                return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(Surface.TranslatePoint(surfacePoint, ItemsLayer)));
        return found;
    }

    void EndInteraction(bool commit)
    {
        var mode = _mode;
        var item = _item;
        var overTray = _overTray;
        _mode = Mode.None;
        _item = null;
        _overTray = false;
        TempLine.Visibility = Visibility.Collapsed;
        Surface.Cursor = null;
        if (Mouse.Captured == Surface) Surface.ReleaseMouseCapture();
        if (item != null) item.IsLinkSource = false;
        if (_board == null) return;
        _board.IsTrayDropTarget = false;
        if (!commit) return;

        if (mode == Mode.Move && item != null)
        {
            if (_moved && overTray)
            {
                // Let go over the tray: off the board (undo puts it back where it was).
                item.X = _itemStart.X;
                item.Y = _itemStart.Y;
                _board.RemoveFromBoard(item);
            }
            else if (_moved)
            {
                _board.ItemMoved(item);
                _board.SavePositions();
                _board.UpdateExtent();
            }
            else _board.Spotlight(item);
        }
        else if (mode == Mode.Resize && item != null && _moved)
        {
            _board.ItemMoved(item);
            _board.SavePositions();
            _board.UpdateExtent();
        }
    }

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_board == null || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        // Zoom around the mouse position.
        var mouse = e.GetPosition(Scroller);
        double oldZoom = _board.Zoom;
        if (e.Delta > 0) _board.ZoomInCommand.Execute(null); else _board.ZoomOutCommand.Execute(null);
        double factor = _board.Zoom / oldZoom;
        if (Math.Abs(factor - 1) > 0.001)
        {
            Surface.UpdateLayout();
            Scroller.ScrollToHorizontalOffset((Scroller.HorizontalOffset + mouse.X) * factor - mouse.X);
            Scroller.ScrollToVerticalOffset((Scroller.VerticalOffset + mouse.Y) * factor - mouse.Y);
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------------ drops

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

    void OnSurfaceDragOver(object sender, DragEventArgs e)
    {
        if (_board == null || e.Handled || AppServices.Dialogs.IsOpen) return;
        if (e.Data.GetDataPresent(DragReorder.Format))
        {
            if (!_board.CanPlace(e.Data.GetData(DragReorder.Format))) return;
        }
        else if (!Shell.HasDroppableData(e.Data) && !HasText(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    async void OnSurfaceDrop(object sender, DragEventArgs e)
    {
        if (_board == null || e.Handled || AppServices.Dialogs.IsOpen) return;
        var pos = e.GetPosition(Surface);
        var at = new Point(Math.Max(0, pos.X - 30), Math.Max(0, pos.Y - 20));
        try
        {
            if (e.Data.GetDataPresent(DragReorder.Format))
            {
                var item = e.Data.GetData(DragReorder.Format);
                if (!_board.CanPlace(item)) return;
                e.Handled = true;
                await _board.PlaceDroppedAsync(item, at);
                return;
            }
            if (Shell.HasDroppableData(e.Data))
            {
                e.Handled = true;
                var paths = await Shell.ResolveDropAsync(e.Data);
                if (paths.Count > 0)
                {
                    await _board.ImportAndPlaceAsync(paths, at);
                    return;
                }
            }
            if (ReadText(e.Data) is { Length: > 0 } text && !string.IsNullOrWhiteSpace(text))
            {
                e.Handled = true;
                _board.AddNoteWithText(at, text.Trim());
            }
        }
        catch (Exception ex)
        {
            Log.Error("Drop on the board failed", ex);
            AppServices.Toasts.Error($"Could not add that to the board: {ex.Message}");
        }
    }
}
