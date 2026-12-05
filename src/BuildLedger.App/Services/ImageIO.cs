using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BuildLedger.Core;
using BuildLedger.Core.Models;

namespace BuildLedger.App.Services;

/// <summary>
/// Image decoding that never locks files, honours EXIF orientation and can decode at a reduced size.
/// </summary>
public static class ImageIO
{
    const BitmapCreateOptions Options = BitmapCreateOptions.IgnoreColorProfile;

    static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

    /// <summary>Pixel size as displayed (orientation applied), or null if the file is not a readable image.</summary>
    public static (int Width, int Height)? Probe(string path)
    {
        try
        {
            using var fs = OpenShared(path);
            var decoder = BitmapDecoder.Create(fs, Options | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            int o = ReadOrientation(frame);
            return o >= 5 ? (frame.PixelHeight, frame.PixelWidth) : (frame.PixelWidth, frame.PixelHeight);
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Decodes an image. With <paramref name="maxSide"/> &gt; 0 the decoder scales it down so its
    /// longest side fits. Returns a frozen bitmap or null when it cannot be decoded.
    /// </summary>
    public static BitmapSource? Load(string path, int maxSide = 0)
    {
        try
        {
            using var fs = OpenShared(path);
            var decoder = BitmapDecoder.Create(fs, Options | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            int orientation = ReadOrientation(frame);

            fs.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = Options;
            bi.StreamSource = fs;
            if (maxSide > 0 && Math.Max(w, h) > maxSide)
            {
                if (w >= h) bi.DecodePixelWidth = maxSide;
                else bi.DecodePixelHeight = maxSide;
            }
            bi.EndInit();
            bi.Freeze();

            BitmapSource result = bi;
            if (orientation > 1) result = ApplyOrientation(bi, orientation);
            return Normalize96(result);
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            Log.Warn($"Cannot decode image '{path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>Some files carry odd DPI values; normalize to 96 so WPF lays them out at pixel size.</summary>
    static BitmapSource Normalize96(BitmapSource src)
    {
        if (Math.Abs(src.DpiX - 96) < 0.5 && Math.Abs(src.DpiY - 96) < 0.5) return src;
        try
        {
            var fmt = src.Format;
            int stride = (src.PixelWidth * fmt.BitsPerPixel + 7) / 8;
            var pixels = new byte[stride * src.PixelHeight];
            src.CopyPixels(pixels, stride, 0);
            var copy = BitmapSource.Create(src.PixelWidth, src.PixelHeight, 96, 96, fmt, src.Palette, pixels, stride);
            copy.Freeze();
            return copy;
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            return src;
        }
    }

    public static bool IsDecodeError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException
            or ArgumentException or InvalidOperationException or OverflowException or OutOfMemoryException
            or System.Runtime.InteropServices.COMException;

    static int ReadOrientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is not BitmapMetadata md) return 1;
            object? value = null;
            try { if (md.ContainsQuery("/app1/ifd/{ushort=274}")) value = md.GetQuery("/app1/ifd/{ushort=274}"); }
            catch (Exception ex) when (IsDecodeError(ex)) { }
            if (value == null)
            {
                try { if (md.ContainsQuery("System.Photo.Orientation")) value = md.GetQuery("System.Photo.Orientation"); }
                catch (Exception ex) when (IsDecodeError(ex)) { }
            }
            return value switch { ushort u => u, short s => s, int i => i, _ => 1 };
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            return 1;
        }
    }

    static BitmapSource ApplyOrientation(BitmapSource src, int o)
    {
        Transform t = o switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
            8 => new RotateTransform(270),
            _ => Transform.Identity,
        };
        var tb = new TransformedBitmap(src, t);
        tb.Freeze();
        return tb;
    }

    // ---- saving -----------------------------------------------------------

    /// <summary>Extension that edits of a file with <paramref name="ext"/> should be saved as.</summary>
    public static string EditableOutputExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".jfif" => ".jpg",
        ".bmp" => ".bmp",
        ".tif" or ".tiff" => ".tif",
        _ => ".png", // png, gif, webp (no encoder) → png
    };

    public static void Save(BitmapSource bmp, string path, int jpegQuality = 92)
    {
        BitmapEncoder enc = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".jfif" => new JpegBitmapEncoder { QualityLevel = jpegQuality },
            ".bmp" => new BmpBitmapEncoder(),
            ".tif" or ".tiff" => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
            ".gif" => new GifBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        BitmapSource frame = bmp;
        if (enc is JpegBitmapEncoder or BmpBitmapEncoder && bmp.Format != PixelFormats.Bgr24 && bmp.Format != PixelFormats.Bgr32)
            frame = FlattenOn(bmp, Colors.White);
        enc.Frames.Add(BitmapFrame.Create(frame));
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        enc.Save(fs);
    }

    /// <summary>Composites transparent pixels onto a solid color (for JPEG output).</summary>
    public static BitmapSource FlattenOn(BitmapSource src, Color background)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var rect = new Rect(0, 0, src.PixelWidth, src.PixelHeight);
            dc.DrawRectangle(new SolidColorBrush(background), null, rect);
            dc.DrawImage(src, rect);
        }
        var rtb = new RenderTargetBitmap(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var conv = new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0);
        conv.Freeze();
        return conv;
    }

    /// <summary>Saves a bitmap (e.g. from the clipboard) as a PNG in the incoming folder and returns the path.</summary>
    public static string SaveToIncoming(BitmapSource bmp, string baseName)
    {
        var dir = AppServices.Paths.IncomingDir;
        Directory.CreateDirectory(dir);
        var name = Vault.UniqueFileName(dir, Vault.SafeName(baseName) + ".png");
        var path = Path.Combine(dir, name);
        Save(bmp, path);
        return path;
    }

    /// <summary>Renders a simple gradient placeholder "artwork" (used for the demo project).</summary>
    public static string? MakeDemoImage(string title, string hexColor)
    {
        try
        {
            var color = ThemeService.TryParse(hexColor, out var c) ? c : Colors.SeaGreen;
            const int w = 640, h = 800;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var bg = new LinearGradientBrush(ThemeService.Mix(color, Colors.Black, 0.55), ThemeService.Mix(color, Colors.Black, 0.88), 90);
                dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
                var glow = new RadialGradientBrush(ThemeService.Alpha(color, 0.75), ThemeService.Alpha(color, 0))
                {
                    Center = new Point(0.5, 0.38), GradientOrigin = new Point(0.5, 0.38), RadiusX = 0.55, RadiusY = 0.45,
                };
                dc.DrawRectangle(glow, null, new Rect(0, 0, w, h));
                // A stylised silhouette: head + shoulders.
                var fill = new SolidColorBrush(ThemeService.Mix(color, Colors.Black, 0.8));
                dc.DrawEllipse(fill, null, new Point(w / 2.0, h * 0.40), 92, 108);
                var body = new StreamGeometry();
                using (var g = body.Open())
                {
                    g.BeginFigure(new Point(w * 0.14, h), true, true);
                    g.BezierTo(new Point(w * 0.16, h * 0.66), new Point(w * 0.36, h * 0.58), new Point(w * 0.5, h * 0.58), true, true);
                    g.BezierTo(new Point(w * 0.64, h * 0.58), new Point(w * 0.84, h * 0.66), new Point(w * 0.86, h), true, true);
                }
                body.Freeze();
                dc.DrawGeometry(fill, null, body);
                var ft = new FormattedText(title.ToUpperInvariant(), System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 34, new SolidColorBrush(ThemeService.Mix(color, Colors.White, 0.75)), 1.0)
                { MaxTextWidth = w - 80, TextAlignment = TextAlignment.Center };
                dc.DrawText(ft, new Point(40, h - 110));
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return SaveToIncoming(rtb, title);
        }
        catch (Exception ex) when (IsDecodeError(ex))
        {
            Log.Warn($"Demo image failed: {ex.Message}");
            return null;
        }
    }
}

/// <summary>Lets the core read image dimensions on import.</summary>
public sealed class WpfImageProbe : IImageProbe
{
    public (int Width, int Height)? Probe(string path) =>
        AssetKinds.IsImagePath(path) ? ImageIO.Probe(path) : null;
}
