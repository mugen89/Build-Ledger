using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BuildLedger.App.ViewModels;

namespace BuildLedger.App.Views;

/// <summary>
/// The picture viewer. A picture shows whole (fitted to the space, never enlarged) until it is zoomed: Ctrl+wheel
/// zooms where the pointer is (so does a touchpad pinch), + / − / 1 / 0 / Z do it from the keyboard and a click
/// switches between the whole picture and 100%. A zoomed picture scrolls with the wheel (Shift+wheel sideways) and
/// moves when dragged. 100% is the file's own pixels, even while a smaller copy of it is shown.
/// </summary>
public partial class LightboxView : UserControl
{
    // The room kept around the whole picture: left and right, top, bottom.
    const double PadX = 28, PadTop = 8, PadBottom = 16;
    const double Step = 1.25, MaxZoom = 32;

    LightboxViewModel? _vm;
    /// <summary>Screen units per picture pixel.</summary>
    double _zoom = 1;
    /// <summary>Where the middle of the picture is, in stage coordinates.</summary>
    Point _center;
    /// <summary>Showing the whole picture (it follows the size of the space).</summary>
    bool _fit = true;
    /// <summary>The picture shown, and its size at 100%.</summary>
    AssetItem? _shown;
    Size _base = Size.Empty;
    // A press on the picture: a click, or a drag that moves a zoomed picture.
    bool _pressed, _moved;
    Point _pressAt, _pressCenter;

    public LightboxView()
    {
        InitializeComponent();
        Loaded += (_, _) => Attach(DataContext as LightboxViewModel);
        Unloaded += (_, _) => Attach(null);
        DataContextChanged += (_, _) => { if (IsLoaded) Attach(DataContext as LightboxViewModel); };
        Stage.SizeChanged += (_, _) =>
        {
            if (_fit) Fit();
            else Apply();
        };
    }

    void Attach(LightboxViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.ZoomRequested -= OnZoomRequested;
        }
        _vm = vm;
        _shown = null;
        _base = Size.Empty;
        if (vm == null) return;
        vm.PropertyChanged += OnVmChanged;
        vm.ZoomRequested += OnZoomRequested;
        Show();
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LightboxViewModel.Image) or nameof(LightboxViewModel.Current)) Show();
    }

    /// <summary>
    /// A new picture shows whole. The same picture in more detail (the file after its thumbnail, or at its own size
    /// after a screen-sized copy) keeps the zoom and the part shown.
    /// </summary>
    void Show()
    {
        if (_vm == null) return;
        var item = _vm.Current;
        var size = BaseSize();
        bool same = ReferenceEquals(item, _shown);
        _shown = item;
        if (same && !_fit && !size.IsEmpty && !_base.IsEmpty && Math.Abs(size.Width / size.Height - _base.Width / _base.Height) < 0.02)
        {
            _zoom *= _base.Width / size.Width;
            _base = size;
            Apply();
            return;
        }
        _base = size;
        Fit();
    }

    /// <summary>The picture's size at 100%: the file's own pixels (what is shown may be a smaller copy of it).</summary>
    Size BaseSize()
    {
        if (_vm?.Image is not { PixelWidth: > 0, PixelHeight: > 0 } img) return Size.Empty;
        double shown = (double)img.PixelWidth / img.PixelHeight;
        var a = _vm.Current.Asset;
        if (a.Width > 0 && a.Height > 0)
        {
            if (Math.Abs((double)a.Width / a.Height - shown) < 0.02 * shown) return new Size(a.Width, a.Height);
            if (Math.Abs((double)a.Height / a.Width - shown) < 0.02 * shown) return new Size(a.Height, a.Width); // turned by its EXIF
        }
        return new Size(img.PixelWidth, img.PixelHeight);
    }

    // ---- zoom ------------------------------------------------------------------------------

    double FitZoom
    {
        get
        {
            double w = Stage.ActualWidth - 2 * PadX, h = Stage.ActualHeight - PadTop - PadBottom;
            if (_base.IsEmpty || w < 1 || h < 1) return 1;
            return Math.Min(1, Math.Min(w / _base.Width, h / _base.Height));
        }
    }

    Point FitCenter => new(Stage.ActualWidth / 2, PadTop + (Stage.ActualHeight - PadTop - PadBottom) / 2);
    Point Middle => new(Stage.ActualWidth / 2, Stage.ActualHeight / 2);

    void Fit()
    {
        _fit = true;
        _zoom = FitZoom;
        _center = FitCenter;
        Apply();
    }

    /// <summary>Zooms to <paramref name="zoom"/>, keeping the picture's point under <paramref name="at"/> where it is.</summary>
    void ZoomAt(Point at, double zoom)
    {
        if (_base.IsEmpty) return;
        double fit = FitZoom;
        zoom = Math.Clamp(zoom, fit, MaxZoom);
        double f = zoom / _zoom;
        _center = new Point(at.X + (_center.X - at.X) * f, at.Y + (_center.Y - at.Y) * f);
        _zoom = zoom;
        _fit = Math.Abs(zoom - fit) < 0.0005;
        if (_fit) _center = FitCenter;
        Apply();
        ShowBadge();
    }

    /// <summary>The whole picture ↔ 100% (at the pointer when it is over the picture).</summary>
    void Toggle(Point at)
    {
        if (_fit && FitZoom < 0.999) ZoomAt(at, 1);
        else
        {
            Fit();
            ShowBadge();
        }
    }

    void Apply()
    {
        if (_base.IsEmpty) return;
        Pic.Width = _base.Width;
        Pic.Height = _base.Height;
        _center = Clamped(_center);
        var m = Matrix.Identity;
        m.Translate(-_base.Width / 2, -_base.Height / 2);
        m.Scale(_zoom, _zoom);
        m.Translate(_center.X, _center.Y);
        Pic.RenderTransform = new MatrixTransform(m);
        Pic.Cursor = _fit ? Cursors.Hand : Cursors.SizeAll;
        if (_vm == null) return;
        _vm.ZoomLabel = $"{Math.Round(_zoom * 100)}%";
        // Zoomed in further than the screen-sized copy goes: show the file at its own size.
        if (_vm.Image is { } img && _zoom * _base.Width > img.PixelWidth * 1.05) _vm.WantFullSize();
    }

    /// <summary>A picture smaller than the space stays in its middle; a bigger one never leaves an edge of the space empty.</summary>
    Point Clamped(Point c)
    {
        double w = _base.Width * _zoom, h = _base.Height * _zoom;
        double sw = Stage.ActualWidth, sh = Stage.ActualHeight;
        var fit = FitCenter;
        double x = w <= sw ? Math.Clamp(fit.X, w / 2, sw - w / 2) : Math.Clamp(c.X, sw - w / 2, w / 2);
        double y = h <= sh ? Math.Clamp(fit.Y, h / 2, sh - h / 2) : Math.Clamp(c.Y, sh - h / 2, h / 2);
        return new Point(x, y);
    }

    void ShowBadge()
    {
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1300))));
        ZoomBadge.BeginAnimation(OpacityProperty, fade);
    }

    void OnZoomRequested(string kind)
    {
        switch (kind)
        {
            case "fit":
                Fit();
                ShowBadge();
                break;
            case "actual": ZoomAt(Middle, 1); break;
            case "in": ZoomAt(Middle, _zoom * Step); break;
            case "out": ZoomAt(Middle, _zoom / Step); break;
            case "toggle": Toggle(Pic.IsMouseOver ? Mouse.GetPosition(Stage) : Middle); break;
        }
    }

    // ---- mouse -----------------------------------------------------------------------------

    void OnStageWheel(object sender, MouseWheelEventArgs e)
    {
        if (_base.IsEmpty) return;
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Control) != 0)
            ZoomAt(e.GetPosition(Stage), _zoom * Math.Pow(1.2, e.Delta / 120.0));
        else if (!_fit)
        {
            if ((mods & ModifierKeys.Shift) != 0) _center.X += e.Delta;
            else _center.Y += e.Delta;
            Apply();
        }
        else return;
        e.Handled = true;
    }

    void OnStageDown(object sender, MouseButtonEventArgs e)
    {
        // The dark space around the picture closes the viewer.
        if (ReferenceEquals(e.OriginalSource, Stage))
        {
            _vm?.CloseCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (!ReferenceEquals(e.OriginalSource, Pic)) return;
        _pressed = true;
        _moved = false;
        _pressAt = e.GetPosition(Stage);
        _pressCenter = _center;
        Stage.CaptureMouse();
        e.Handled = true;
    }

    void OnStageMove(object sender, MouseEventArgs e)
    {
        if (!_pressed) return;
        var p = e.GetPosition(Stage);
        if (!_moved)
        {
            if (Math.Abs(p.X - _pressAt.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - _pressAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _moved = true;
        }
        if (_fit) return; // the whole picture is in view: nothing to move
        _center = new Point(_pressCenter.X + p.X - _pressAt.X, _pressCenter.Y + p.Y - _pressAt.Y);
        Apply();
    }

    void OnStageUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        bool click = !_moved;
        EndPress();
        if (click) Toggle(e.GetPosition(Stage));
        e.Handled = true;
    }

    void OnStageLostCapture(object sender, MouseEventArgs e) => EndPress();

    void EndPress()
    {
        if (!_pressed) return;
        _pressed = false;
        _moved = false;
        if (Stage.IsMouseCaptured) Stage.ReleaseMouseCapture();
    }
}
