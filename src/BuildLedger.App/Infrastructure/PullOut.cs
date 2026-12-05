using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Infrastructure;

/// <summary>Something that can be pulled out into a reference window.</summary>
public interface IPullOut
{
    /// <summary>Opens the reference window; <paramref name="at"/> is a screen point (DIPs), or null for the usual place.</summary>
    void PullOut(Point? at);

    /// <summary>The picture shown under the pointer while it is dragged out.</summary>
    string? PullOutPreview { get; }
}

/// <summary>
/// A pull-out handle: a click opens the item in a reference window; dragging it away and letting go
/// anywhere a drop is not taken (outside the app, on the desktop) opens the window right there.
/// </summary>
public static class PullOut
{
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.RegisterAttached("Item", typeof(IPullOut), typeof(PullOut), new PropertyMetadata(null, OnItemChanged));
    public static IPullOut? GetItem(DependencyObject d) => (IPullOut?)d.GetValue(ItemProperty);
    public static void SetItem(DependencyObject d, IPullOut? v) => d.SetValue(ItemProperty, v);

    static UIElement? _pressed;
    static Point _start;
    static bool _dragging;

    static void OnItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el || e.OldValue != null) return;
        DragReorder.SetIgnore(el, true);
        el.PreviewMouseLeftButtonDown += OnDown;
        el.PreviewMouseMove += OnMove;
        el.PreviewMouseLeftButtonUp += OnUp;
        el.LostMouseCapture += (_, _) => { if (!_dragging) _pressed = null; };
    }

    static void OnDown(object sender, MouseButtonEventArgs e)
    {
        var el = (UIElement)sender;
        _pressed = el;
        _start = e.GetPosition(el);
        el.CaptureMouse();
        e.Handled = true;
    }

    static void OnUp(object sender, MouseButtonEventArgs e)
    {
        var el = (UIElement)sender;
        bool click = ReferenceEquals(_pressed, el) && !_dragging;
        _pressed = null;
        if (el.IsMouseCaptured) el.ReleaseMouseCapture();
        e.Handled = true;
        if (click && el.IsMouseOver) GetItem(el)?.PullOut(null);
    }

    static void OnMove(object sender, MouseEventArgs e)
    {
        var el = (UIElement)sender;
        if (!ReferenceEquals(_pressed, el) || _dragging || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(el);
        if (Math.Abs(p.X - _start.X) < SystemParameters.MinimumHorizontalDragDistance * 2 &&
            Math.Abs(p.Y - _start.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
        if (GetItem(el) is not { } item) return;
        _pressed = null;
        if (el.IsMouseCaptured) el.ReleaseMouseCapture();
        e.Handled = true;
        TearOff(el, item);
    }

    /// <summary>Drags the item away; let go where nothing takes it and a reference window opens there.</summary>
    public static void TearOff(UIElement source, IPullOut item)
    {
        var data = new DataObject();
        data.SetData(ReferenceWindows.PullOutFormat, item);
        Ghost? ghost = item.PullOutPreview is { } preview ? new Ghost(preview) : null;
        void Follow(object? s, QueryContinueDragEventArgs a) => ghost?.MoveToCursor();
        void Feedback(object? s, GiveFeedbackEventArgs a)
        {
            if (a.Effects == DragDropEffects.None)
            {
                // Nothing here takes it: it will become a window.
                Mouse.SetCursor(Cursors.SizeAll);
                a.UseDefaultCursors = false;
                a.Handled = true;
            }
        }
        source.QueryContinueDrag += Follow;
        source.GiveFeedback += Feedback;
        _dragging = true;
        DragDropEffects result;
        try
        {
            ghost?.Show();
            ghost?.MoveToCursor();
            result = DragDrop.DoDragDrop(source, data, DragDropEffects.Copy);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            result = DragDropEffects.Copy; // treat as handled: no window
        }
        finally
        {
            _dragging = false;
            source.QueryContinueDrag -= Follow;
            source.GiveFeedback -= Feedback;
            ghost?.Close();
        }
        if (result == DragDropEffects.None) item.PullOut(CursorDip());
    }

    // ---- pointer position ------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT p);

    /// <summary>The pointer in screen DIPs (scaled by the main window's DPI).</summary>
    public static Point CursorDip()
    {
        if (!GetCursorPos(out var p)) return new Point(200, 200);
        var source = Application.Current.MainWindow is { } w ? PresentationSource.FromVisual(w) : null;
        var m = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        return m.Transform(new Point(p.X, p.Y));
    }

    /// <summary>A small see-through picture that follows the pointer during the drag (clicks go through it).</summary>
    sealed class Ghost : Window
    {
        const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x80000;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

        public Ghost(string path)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            IsHitTestVisible = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -30000;
            var image = new Image { Stretch = Stretch.Uniform, MaxWidth = 170, MaxHeight = 170 };
            Img.SetSize(image, 340);
            Img.SetPath(image, path);
            Content = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(3),
                Opacity = 0.82,
                Background = (Brush?)Application.Current.TryFindResource("B.Raised") ?? Brushes.Gray,
                BorderBrush = (Brush?)Application.Current.TryFindResource("B.Accent") ?? Brushes.White,
                BorderThickness = new Thickness(1.5),
                Child = image,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.35 },
            };
            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(style | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED));
            };
        }

        public void MoveToCursor()
        {
            var p = CursorDip();
            Left = p.X + 16;
            Top = p.Y + 14;
        }
    }
}
