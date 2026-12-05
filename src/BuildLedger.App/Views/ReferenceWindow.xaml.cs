using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BuildLedger.App.Infrastructure;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core.Models;

namespace BuildLedger.App.Views;

/// <summary>
/// A picture (or an entry's sheet) pulled out of the app into its own window: it can stay on top of other apps,
/// be zoomed, panned, flipped, shown in grey or made see-through.
/// </summary>
public partial class ReferenceWindow : Window
{
    readonly ReferenceViewModel _vm;
    /// <summary>Screen pixels per picture pixel.</summary>
    double _zoom = 1;
    /// <summary>Where the middle of the picture is, in stage coordinates.</summary>
    Point _center;
    /// <summary>Following the window size (the whole picture visible).</summary>
    bool _fit = true;
    Point _panFrom, _panCenter;
    bool _panning;

    public ReferenceWindow(ReferenceViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        var menu = new LazyMenu(BuildMenu);
        MenuBehavior.SetSource(MoreButton, menu);
        MenuBehavior.SetSource(Stage, menu);
        vm.PropertyChanged += OnVmChanged;
        Stage.SizeChanged += (_, _) =>
        {
            if (_fit) Fit();
            else Apply();
        };
        PreviewKeyDown += OnKey;
        DragOver += OnDragOver;
        Drop += OnDrop;
        Closed += (_, _) =>
        {
            vm.PropertyChanged -= OnVmChanged;
            vm.Dispose();
        };
    }

    public ReferenceViewModel ViewModel => _vm;

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ReferenceViewModel.Image):
                // A new picture fits the window; the same picture in grey keeps the zoom.
                if (_vm.Image == null || _fit || !SameSize()) Fit();
                else Apply();
                _lastSize = PixelSize;
                break;
            case nameof(ReferenceViewModel.IsFlipped):
                Apply();
                break;
            case nameof(ReferenceViewModel.IsSheet) when !_vm.IsSheet:
                Dispatcher.BeginInvoke(() => { if (_fit) Fit(); Stage.Focus(); }, System.Windows.Threading.DispatcherPriority.Loaded);
                break;
        }
    }

    Size _lastSize = Size.Empty;
    bool SameSize() => PixelSize == _lastSize;

    Size PixelSize => _vm.Image is { } b ? new Size(b.PixelWidth, b.PixelHeight) : Size.Empty;

    // ---- zoom & pan ----------------------------------------------------------------------

    double FitZoom
    {
        get
        {
            var px = PixelSize;
            if (px.IsEmpty || px.Width < 1 || px.Height < 1 || Stage.ActualWidth < 1 || Stage.ActualHeight < 1) return 1;
            return Math.Min(Stage.ActualWidth / px.Width, Stage.ActualHeight / px.Height);
        }
    }

    void Fit()
    {
        _fit = true;
        _zoom = FitZoom;
        _center = new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2);
        Apply();
    }

    void ActualPixels(Point at)
    {
        ZoomAt(at, 1 / _zoom);
    }

    void ZoomAt(Point p, double factor)
    {
        if (PixelSize.IsEmpty) return;
        double z = Math.Clamp(_zoom * factor, Math.Min(FitZoom, 1) * 0.25, 32);
        factor = z / _zoom;
        _center = new Point(p.X + (_center.X - p.X) * factor, p.Y + (_center.Y - p.Y) * factor);
        _zoom = z;
        _fit = Math.Abs(_zoom - FitZoom) < 0.0005 && Math.Abs(_center.X - Stage.ActualWidth / 2) < 0.5 && Math.Abs(_center.Y - Stage.ActualHeight / 2) < 0.5;
        Apply();
        ShowZoom();
    }

    void Apply()
    {
        var px = PixelSize;
        if (px.IsEmpty) return;
        Pic.Width = px.Width;
        Pic.Height = px.Height;
        var m = Matrix.Identity;
        m.Translate(-px.Width / 2, -px.Height / 2);
        m.Scale(_vm.IsFlipped ? -_zoom : _zoom, _zoom);
        m.Translate(_center.X, _center.Y);
        Pic.RenderTransform = new MatrixTransform(m);
    }

    void ShowZoom()
    {
        ZoomText.Text = $"{Math.Round(_zoom * 100)}%";
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1300))));
        ZoomBadge.BeginAnimation(OpacityProperty, fade);
    }

    void OnStageWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            // Ctrl+wheel switches the picture.
            if (e.Delta > 0) _vm.PrevCommand.Execute(null);
            else _vm.NextCommand.Execute(null);
        }
        else ZoomAt(e.GetPosition(Stage), e.Delta > 0 ? 1.2 : 1 / 1.2);
        e.Handled = true;
    }

    void OnStageDown(object sender, MouseButtonEventArgs e)
    {
        Stage.Focus();
        if (e.ClickCount == 2)
        {
            // Double-click: the whole picture <-> its real pixels at the pointer.
            if (_fit) ActualPixels(e.GetPosition(Stage));
            else Fit();
            e.Handled = true;
            return;
        }
        if (_fit || PixelSize.IsEmpty)
        {
            // Nothing to pan: drag the window instead.
            try { DragMove(); }
            catch (InvalidOperationException) { }
            e.Handled = true;
            return;
        }
        _panning = true;
        _panFrom = e.GetPosition(Stage);
        _panCenter = _center;
        Stage.CaptureMouse();
        Stage.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    void OnStageMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        var p = e.GetPosition(Stage);
        _center = new Point(_panCenter.X + p.X - _panFrom.X, _panCenter.Y + p.Y - _panFrom.Y);
        Apply();
    }

    void OnStageUp(object sender, MouseButtonEventArgs e) => EndPan();
    void OnStageLostCapture(object sender, MouseEventArgs e) => EndPan();

    void EndPan()
    {
        if (!_panning) return;
        _panning = false;
        Stage.Cursor = null;
        if (Stage.IsMouseCaptured) Stage.ReleaseMouseCapture();
    }

    void OnBarDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            // Double-click on the bar: fit the window around the picture.
            SnugAroundPicture();
            return;
        }
        try { DragMove(); }
        catch (InvalidOperationException) { }
    }

    /// <summary>Resizes the window to the picture's shape (keeping its width).</summary>
    void SnugAroundPicture()
    {
        var px = PixelSize;
        if (px.IsEmpty || _vm.IsSheet) return;
        double chrome = ActualHeight - Stage.ActualHeight;
        double w = Math.Max(MinWidth, Stage.ActualWidth);
        Height = Math.Max(MinHeight, Math.Round(w * px.Height / px.Width + chrome));
        Dispatcher.BeginInvoke(Fit, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void OnSheetPictureDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && e.OriginalSource is not System.Windows.Controls.TextBlock)
        {
            _vm.ShowCommand.Execute(_vm.Current);
            e.Handled = true;
        }
    }

    void OnSheetThumbDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.Current != null) _vm.ShowCommand.Execute(_vm.Current);
    }

    void OnClose(object sender, RoutedEventArgs e) => Close();

    // ---- keys ----------------------------------------------------------------------------

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is DependencyObject d && Visuals.IsInsideTextInput(d)) return;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        switch (e.Key)
        {
            case Key.W when ctrl: Close(); break;
            case Key.C when ctrl: _vm.CopyCommand.Execute(null); break;
            case Key.Left or Key.PageUp: _vm.PrevCommand.Execute(null); break;
            case Key.Right or Key.PageDown: _vm.NextCommand.Execute(null); break;
            case Key.F when !ctrl: _vm.ToggleFlipCommand.Execute(null); break;
            case Key.G when !ctrl: _vm.ToggleGrayscaleCommand.Execute(null); break;
            case Key.T when !ctrl: _vm.ToggleTopmostCommand.Execute(null); break;
            case Key.B when !ctrl: _vm.ToggleStripCommand.Execute(null); break;
            case Key.S when !ctrl: _vm.ToggleSheetCommand.Execute(null); break;
            case Key.D0 or Key.NumPad0: Fit(); break;
            case Key.D1 or Key.NumPad1: ActualPixels(new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2)); break;
            case Key.OemPlus or Key.Add: ZoomAt(new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2), 1.25); break;
            case Key.OemMinus or Key.Subtract: ZoomAt(new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2), 1 / 1.25); break;
            case Key.OemOpenBrackets: _vm.NudgeOpacity(-0.1); break;
            case Key.OemCloseBrackets: _vm.NudgeOpacity(0.1); break;
            case Key.Escape when !_fit: Fit(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---- menu ----------------------------------------------------------------------------

    IEnumerable<MenuEntry> BuildMenu()
    {
        bool picture = !_vm.IsSheet && _vm.HasPictures;
        if (picture)
        {
            yield return MenuEntry.Item("Fit the window", "", Fit, "0");
            yield return MenuEntry.Item("Real pixels (100%)", "", () => ActualPixels(new Point(Stage.ActualWidth / 2, Stage.ActualHeight / 2)), "1");
            yield return MenuEntry.Item("Window to the picture's shape", "", SnugAroundPicture);
            yield return MenuEntry.Item("Flip", "", () => _vm.ToggleFlipCommand.Execute(null), "F", isChecked: _vm.IsFlipped);
            yield return MenuEntry.Item("Grey", "", () => _vm.ToggleGrayscaleCommand.Execute(null), "G", isChecked: _vm.IsGrayscale);
            if (_vm.HasMany) yield return MenuEntry.Item("Strip of pictures", "", () => _vm.ToggleStripCommand.Execute(null), "B", isChecked: _vm.ShowStrip);
        }
        if (_vm.HasEntry) yield return MenuEntry.Item("Sheet", "", () => _vm.ToggleSheetCommand.Execute(null), "S", isChecked: _vm.IsSheet);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Stay on top", "", () => _vm.ToggleTopmostCommand.Execute(null), "T", isChecked: _vm.IsTopmost);
        yield return MenuEntry.Sub("See-through", "", new[] { 1.0, 0.85, 0.7, 0.5, 0.3 }.Select(v =>
            MenuEntry.Item(v >= 1 ? "Solid" : $"{Math.Round(v * 100)}%", null, () => _vm.SetOpacityCommand.Execute(v), isChecked: Math.Abs(_vm.WindowOpacity - v) < 0.01)));
        yield return MenuEntry.Separator;
        if (_vm.HasEntry) yield return MenuEntry.Item("Open in Build Ledger", "", () => _vm.OpenInAppCommand.Execute(null));
        if (picture)
        {
            yield return MenuEntry.Item("Open with default app", "", () => _vm.OpenExternalCommand.Execute(null));
            yield return MenuEntry.Item("Show in Explorer", "", () => _vm.RevealCommand.Execute(null));
            yield return MenuEntry.Item("Copy image", "", () => _vm.CopyCommand.Execute(null), "Ctrl+C");
            if (!_vm.HasEntry || _vm.HasMany) yield return MenuEntry.Item("Take it out of this window", "", () => _vm.RemoveCurrentCommand.Execute(null));
        }
        yield return MenuEntry.Separator;
        yield return MenuEntry.Item("Close", "", Close, "Ctrl+W");
    }

    // ---- drops: pictures join the window --------------------------------------------------

    static List<RefPicture> PicturesIn(IDataObject data)
    {
        var list = new List<RefPicture>();
        object? item = data.GetDataPresent(DragReorder.Format) ? data.GetData(DragReorder.Format)
            : data.GetDataPresent(ReferenceWindows.PullOutFormat) ? data.GetData(ReferenceWindows.PullOutFormat) : null;
        switch (item)
        {
            case AssetItem a:
                list.AddRange(a.Group.Where(x => x.IsImage && x.Exists).Select(x => x.ToPicture()));
                break;
            case ScrapItem s when s.IsImage && File.Exists(s.Path):
                list.Add(new RefPicture(s.Path, s.FileName));
                break;
            case null when data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files:
                list.AddRange(files.Where(f => AssetKinds.IsImagePath(f) && File.Exists(f)).Select(f => new RefPicture(f, Path.GetFileName(f))));
                break;
        }
        return list;
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = PicturesIn(e.Data).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        var pictures = PicturesIn(e.Data);
        if (pictures.Count == 0) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        _vm.Add(pictures);
        Activate();
    }
}
