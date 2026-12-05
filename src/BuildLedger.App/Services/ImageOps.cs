using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BuildLedger.App.Services;

public sealed record Adjustments(double Brightness = 0, double Contrast = 0, double Saturation = 0, double Warmth = 0,
    double Exposure = 0, double Vignette = 0, string Filter = "none")
{
    public bool IsIdentity => Brightness == 0 && Contrast == 0 && Saturation == 0 && Warmth == 0 && Exposure == 0 && Vignette == 0 && Filter == "none";
}

/// <summary>Basic, non-destructive-friendly bitmap operations (all results are frozen).</summary>
public static class ImageOps
{
    public static BitmapSource ToBgra(BitmapSource src)
    {
        if (src.Format == PixelFormats.Bgra32) return src;
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        // Materialize so later operations don't re-run the conversion.
        var wb = new WriteableBitmap(conv);
        wb.Freeze();
        return wb;
    }

    public static BitmapSource Crop(BitmapSource src, Int32Rect rect)
    {
        rect = Clamp(rect, src.PixelWidth, src.PixelHeight);
        var cb = new CroppedBitmap(src, rect);
        var wb = new WriteableBitmap(cb);
        wb.Freeze();
        return wb;
    }

    static Int32Rect Clamp(Int32Rect r, int w, int h)
    {
        int x = Math.Clamp(r.X, 0, w - 1), y = Math.Clamp(r.Y, 0, h - 1);
        int rw = Math.Clamp(r.Width, 1, w - x), rh = Math.Clamp(r.Height, 1, h - y);
        return new Int32Rect(x, y, rw, rh);
    }

    public static BitmapSource Rotate(BitmapSource src, int degrees)
    {
        var tb = new TransformedBitmap(src, new RotateTransform(((degrees % 360) + 360) % 360));
        var wb = new WriteableBitmap(tb);
        wb.Freeze();
        return wb;
    }

    public static BitmapSource Flip(BitmapSource src, bool horizontal)
    {
        var tb = new TransformedBitmap(src, new ScaleTransform(horizontal ? -1 : 1, horizontal ? 1 : -1));
        var wb = new WriteableBitmap(tb);
        wb.Freeze();
        return wb;
    }

    /// <summary>High quality resize (Fant scaling through the composition engine).</summary>
    public static BitmapSource Resize(BitmapSource src, int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.Fant);
        using (var dc = dv.RenderOpen()) dc.DrawImage(src, new Rect(0, 0, width, height));
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var conv = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        var wb = new WriteableBitmap(conv);
        wb.Freeze();
        return wb;
    }

    public static BitmapSource Downscale(BitmapSource src, int maxSide)
    {
        int w = src.PixelWidth, h = src.PixelHeight;
        if (Math.Max(w, h) <= maxSide) return src;
        double s = (double)maxSide / Math.Max(w, h);
        return Resize(src, (int)Math.Round(w * s), (int)Math.Round(h * s));
    }

    /// <summary>Applies tone / color adjustments. Input must be Bgra32.</summary>
    public static BitmapSource Apply(BitmapSource src, Adjustments a)
    {
        src = ToBgra(src);
        if (a.IsIdentity) return src;
        int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        src.CopyPixels(px, stride, 0);

        // Tone curve LUT: exposure → contrast → brightness.
        var lut = new byte[256];
        double exposure = Math.Pow(2, a.Exposure);
        double contrast = a.Contrast >= 0 ? 1 + a.Contrast / 100.0 * 1.5 : 1 + a.Contrast / 100.0;
        double brightness = a.Brightness / 100.0 * 0.35;
        for (int i = 0; i < 256; i++)
        {
            double v = i / 255.0 * exposure;
            v = (v - 0.5) * contrast + 0.5 + brightness;
            lut[i] = (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        }
        double sat = 1 + a.Saturation / 100.0;
        double warm = a.Warmth / 100.0 * 30;
        double vig = a.Vignette / 100.0;
        string filter = a.Filter;
        double cx = w / 2.0, cy = h / 2.0, maxD = Math.Sqrt(cx * cx + cy * cy);

        Parallel.For(0, h, y =>
        {
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                int i = row + x * 4;
                double b = lut[px[i]], g = lut[px[i + 1]], r = lut[px[i + 2]];
                if (sat != 1)
                {
                    double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    r = l + (r - l) * sat;
                    g = l + (g - l) * sat;
                    b = l + (b - l) * sat;
                }
                if (warm != 0)
                {
                    r += warm;
                    b -= warm;
                    g += warm * 0.15;
                }
                switch (filter)
                {
                    case "grayscale":
                    {
                        double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                        r = g = b = l;
                        break;
                    }
                    case "sepia":
                    {
                        double nr = 0.393 * r + 0.769 * g + 0.189 * b;
                        double ng = 0.349 * r + 0.686 * g + 0.168 * b;
                        double nb = 0.272 * r + 0.534 * g + 0.131 * b;
                        r = nr; g = ng; b = nb;
                        break;
                    }
                    case "invert":
                        r = 255 - r; g = 255 - g; b = 255 - b;
                        break;
                    case "noir":
                    {
                        double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                        l = (l / 255.0 - 0.5) * 1.6 + 0.5;
                        r = g = b = l * 255;
                        break;
                    }
                }
                if (vig != 0)
                {
                    double dx = x - cx, dy = y - cy;
                    double d = Math.Sqrt(dx * dx + dy * dy) / maxD;
                    double f = 1 - vig * Math.Pow(d, 2.2);
                    r *= f; g *= f; b *= f;
                }
                px[i] = (byte)Math.Clamp(b, 0, 255);
                px[i + 1] = (byte)Math.Clamp(g, 0, 255);
                px[i + 2] = (byte)Math.Clamp(r, 0, 255);
            }
        });

        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
        result.Freeze();
        return result;
    }
}
