using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace BuildLedger.App.Controls;

/// <summary>
/// Crop selection drawn over an image. <see cref="CropRect"/> is normalized (0..1) to the image;
/// <see cref="AspectRatio"/> (width / height, 0 = free) constrains the selection.
/// Drag inside to move, drag corners / edges to resize, drag outside to draw a new selection.
/// </summary>
public sealed class CropOverlay : FrameworkElement
{
    const double MinSize = 12;
    const double Grab = 12;

    public static readonly DependencyProperty CropRectProperty = DependencyProperty.Register(nameof(CropRect), typeof(Rect), typeof(CropOverlay),
        new FrameworkPropertyMetadata(new Rect(0, 0, 1, 1), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    public Rect CropRect
    {
        get => (Rect)GetValue(CropRectProperty);
        set => SetValue(CropRectProperty, value);
    }

    public static readonly DependencyProperty AspectRatioProperty = DependencyProperty.Register(nameof(AspectRatio), typeof(double), typeof(CropOverlay),
        new FrameworkPropertyMetadata(0.0, (d, _) => ((CropOverlay)d).ApplyAspect()));

    public double AspectRatio
    {
        get => (double)GetValue(AspectRatioProperty);
        set => SetValue(AspectRatioProperty, value);
    }

    enum Hit { None, Move, N, S, E, W, NE, NW, SE, SW, New }

    static readonly Brush Mask = Freeze(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)));
    static readonly Pen Frame = Freeze(new Pen(Brushes.White, 1.5));
    static readonly Pen Thirds = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1));
    static readonly Pen Handle = Freeze(new Pen(Brushes.White, 3.5) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square });

    static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    Hit _hit;
    Point _start;
    Rect _startRect;

    public CropOverlay()
    {
        Focusable = false;
        Cursor = Cursors.Cross;
        SizeChanged += (_, _) => InvalidateVisual();
    }

    double W => Math.Max(1, ActualWidth);
    double H => Math.Max(1, ActualHeight);

    Rect PixelRect
    {
        get
        {
            var c = CropRect;
            return new Rect(c.X * W, c.Y * H, c.Width * W, c.Height * H);
        }
    }

    void SetPixelRect(Rect r)
    {
        r.Intersect(new Rect(0, 0, W, H));
        if (r.IsEmpty) return;
        CropRect = new Rect(r.X / W, r.Y / H, r.Width / W, r.Height / H);
    }

    void ApplyAspect()
    {
        double ratio = AspectRatio;
        if (ratio <= 0 || ActualWidth < 1) return;
        // Largest rectangle with the ratio that fits the image, centered.
        double w = W, h = w / ratio;
        if (h > H)
        {
            h = H;
            w = h * ratio;
        }
        SetPixelRect(new Rect((W - w) / 2, (H - h) / 2, w, h));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(Brushes.Transparent, null, bounds);
        var r = PixelRect;
        dc.DrawGeometry(Mask, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(bounds), new RectangleGeometry(r)));
        for (int i = 1; i <= 2; i++)
        {
            double x = r.X + r.Width * i / 3, y = r.Y + r.Height * i / 3;
            dc.DrawLine(Thirds, new Point(x, r.Top), new Point(x, r.Bottom));
            dc.DrawLine(Thirds, new Point(r.Left, y), new Point(r.Right, y));
        }
        dc.DrawRectangle(null, Frame, r);
        double l = Math.Min(18, Math.Min(r.Width, r.Height) / 3);
        void Corner(Point p, double dx, double dy)
        {
            dc.DrawLine(Handle, p, new Point(p.X + dx * l, p.Y));
            dc.DrawLine(Handle, p, new Point(p.X, p.Y + dy * l));
        }
        Corner(r.TopLeft, 1, 1);
        Corner(r.TopRight, -1, 1);
        Corner(r.BottomLeft, 1, -1);
        Corner(r.BottomRight, -1, -1);
    }

    Hit HitAt(Point p)
    {
        var r = PixelRect;
        bool nearL = Math.Abs(p.X - r.Left) <= Grab, nearR = Math.Abs(p.X - r.Right) <= Grab;
        bool nearT = Math.Abs(p.Y - r.Top) <= Grab, nearB = Math.Abs(p.Y - r.Bottom) <= Grab;
        bool inX = p.X > r.Left - Grab && p.X < r.Right + Grab, inY = p.Y > r.Top - Grab && p.Y < r.Bottom + Grab;
        if (nearT && nearL) return Hit.NW;
        if (nearT && nearR) return Hit.NE;
        if (nearB && nearL) return Hit.SW;
        if (nearB && nearR) return Hit.SE;
        if (nearT && inX) return Hit.N;
        if (nearB && inX) return Hit.S;
        if (nearL && inY) return Hit.W;
        if (nearR && inY) return Hit.E;
        if (r.Contains(p)) return Hit.Move;
        return Hit.New;
    }

    static Cursor CursorFor(Hit h) => h switch
    {
        Hit.NW or Hit.SE => Cursors.SizeNWSE,
        Hit.NE or Hit.SW => Cursors.SizeNESW,
        Hit.N or Hit.S => Cursors.SizeNS,
        Hit.E or Hit.W => Cursors.SizeWE,
        Hit.Move => Cursors.SizeAll,
        _ => Cursors.Cross,
    };

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _start = Clamp(e.GetPosition(this));
        _hit = HitAt(_start);
        _startRect = _hit == Hit.New ? new Rect(_start, new Size(0, 0)) : PixelRect;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
        _hit = Hit.None;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = Clamp(e.GetPosition(this));
        if (!IsMouseCaptured || _hit == Hit.None)
        {
            Cursor = CursorFor(HitAt(p));
            return;
        }
        var r = _startRect;
        switch (_hit)
        {
            case Hit.Move:
            {
                double x = Math.Clamp(r.X + p.X - _start.X, 0, W - r.Width);
                double y = Math.Clamp(r.Y + p.Y - _start.Y, 0, H - r.Height);
                SetPixelRect(new Rect(x, y, r.Width, r.Height));
                break;
            }
            case Hit.New:
                SetPixelRect(ResizeFrom(_start, p, p.X >= _start.X ? 1 : -1, p.Y >= _start.Y ? 1 : -1));
                break;
            case Hit.SE: SetPixelRect(ResizeFrom(r.TopLeft, p, 1, 1)); break;
            case Hit.SW: SetPixelRect(ResizeFrom(r.TopRight, p, -1, 1)); break;
            case Hit.NE: SetPixelRect(ResizeFrom(r.BottomLeft, p, 1, -1)); break;
            case Hit.NW: SetPixelRect(ResizeFrom(r.BottomRight, p, -1, -1)); break;
            case Hit.E or Hit.W or Hit.N or Hit.S:
                SetPixelRect(ResizeEdge(r, p));
                break;
        }
        e.Handled = true;
    }

    Point Clamp(Point p) => new(Math.Clamp(p.X, 0, W), Math.Clamp(p.Y, 0, H));

    /// <summary>Resizes from a fixed anchor corner towards <paramref name="p"/>.</summary>
    Rect ResizeFrom(Point anchor, Point p, int sx, int sy)
    {
        double w = Math.Max(MinSize, sx * (p.X - anchor.X));
        double h = Math.Max(MinSize, sy * (p.Y - anchor.Y));
        double maxW = sx > 0 ? W - anchor.X : anchor.X;
        double maxH = sy > 0 ? H - anchor.Y : anchor.Y;
        double ratio = AspectRatio;
        if (ratio > 0)
        {
            if (w / ratio > h) h = w / ratio; else w = h * ratio;
            if (h > maxH) { h = maxH; w = h * ratio; }
            if (w > maxW) { w = maxW; h = w / ratio; }
        }
        else
        {
            w = Math.Min(w, maxW);
            h = Math.Min(h, maxH);
        }
        double x = sx > 0 ? anchor.X : anchor.X - w;
        double y = sy > 0 ? anchor.Y : anchor.Y - h;
        return new Rect(x, y, Math.Max(1, w), Math.Max(1, h));
    }

    Rect ResizeEdge(Rect r, Point p)
    {
        double left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom;
        switch (_hit)
        {
            case Hit.E: right = Math.Max(left + MinSize, p.X); break;
            case Hit.W: left = Math.Min(right - MinSize, p.X); break;
            case Hit.S: bottom = Math.Max(top + MinSize, p.Y); break;
            case Hit.N: top = Math.Min(bottom - MinSize, p.Y); break;
        }
        var nr = new Rect(new Point(left, top), new Point(right, bottom));
        double ratio = AspectRatio;
        if (ratio <= 0) return nr;
        // Keep the ratio: derive the other dimension and keep it centered.
        if (_hit is Hit.E or Hit.W)
        {
            double h = nr.Width / ratio, cy = r.Y + r.Height / 2;
            if (h > H) { h = H; nr.Width = h * ratio; if (_hit == Hit.W) nr.X = right - nr.Width; }
            double y = Math.Clamp(cy - h / 2, 0, H - h);
            return new Rect(nr.X, y, nr.Width, h);
        }
        else
        {
            double w = nr.Height * ratio, cx = r.X + r.Width / 2;
            if (w > W) { w = W; nr.Height = w / ratio; if (_hit == Hit.N) nr.Y = bottom - nr.Height; }
            double x = Math.Clamp(cx - w / 2, 0, W - w);
            return new Rect(x, nr.Y, w, nr.Height);
        }
    }
}
