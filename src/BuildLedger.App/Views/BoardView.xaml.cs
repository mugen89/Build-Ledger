using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

/// <summary>Mouse handling for the board: move cards, connect them, pan, zoom and add notes.</summary>
public partial class BoardView : UserControl
{
    enum Mode { None, Move, Connect, Pan }

    Mode _mode;
    BoardItem? _item;
    Point _start;          // surface coordinates (move / connect) or viewport coordinates (pan)
    Point _itemStart;
    Point _scrollStart;
    bool _moved;
    BoardViewModel? _board;

    public BoardView()
    {
        InitializeComponent();
        Surface.PreviewMouseLeftButtonDown += OnDown;
        Surface.PreviewMouseMove += OnMove;
        Surface.PreviewMouseLeftButtonUp += OnUp;
        Surface.LostMouseCapture += (_, _) => EndInteraction(false);
        Scroller.PreviewMouseWheel += OnWheel;
        Scroller.PreviewMouseDown += OnMiddleDown;
        DataContextChanged += OnDataContextChanged;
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
            if (d is FrameworkElement { Tag: string t } && t is "handle" or "grip" or "edgelabel") return t;
            if (d is ContentPresenter) break;
        }
        return null;
    }

    static BoardEdge? EdgeFrom(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: BoardEdge edge }) return edge;
        return null;
    }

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
                _board.AddNote(new Point(Math.Max(0, pos.X - 20), Math.Max(0, pos.Y - 20)));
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
        if (item.IsNote && tag != "grip" && src != null && Visuals.IsInsideTextInput(src)) return;

        if (e.ClickCount == 2 && !item.IsNote)
        {
            _board.OpenCommand.Execute(item);
            e.Handled = true;
            return;
        }

        _item = item;
        _start = pos;
        _itemStart = new Point(item.X, item.Y);
        _moved = false;
        if (tag == "handle" && !item.IsNote)
        {
            _mode = Mode.Connect;
            item.IsLinkSource = true;
            TempLine.X1 = item.X + item.Width;
            TempLine.Y1 = item.Y + item.Height / 2;
            TempLine.X2 = pos.X;
            TempLine.Y2 = pos.Y;
            TempLine.Visibility = Visibility.Visible;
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
        if (_item == null) return;
        var pos = e.GetPosition(Surface);
        var delta = pos - _start;
        if (!_moved && Math.Abs(delta.X) < 3 && Math.Abs(delta.Y) < 3) return;
        _moved = true;
        if (_mode == Mode.Move)
        {
            // Snap to a 4px grid for tidy layouts.
            _item.X = Math.Max(0, Math.Round((_itemStart.X + delta.X) / 4) * 4);
            _item.Y = Math.Max(0, Math.Round((_itemStart.Y + delta.Y) / 4) * 4);
        }
        else if (_mode == Mode.Connect)
        {
            TempLine.X2 = pos.X;
            TempLine.Y2 = pos.Y;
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
            if (item != null && item != _item && !item.IsNote)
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
        _mode = Mode.None;
        _item = null;
        TempLine.Visibility = Visibility.Collapsed;
        Surface.Cursor = null;
        if (Mouse.Captured == Surface) Surface.ReleaseMouseCapture();
        if (item != null) item.IsLinkSource = false;
        if (!commit || _board == null) return;

        if (mode == Mode.Move && item != null)
        {
            if (_moved)
            {
                _board.ItemMoved(item);
                _board.SavePositions();
                _board.UpdateExtent();
            }
            else _board.Spotlight(item);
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
}
