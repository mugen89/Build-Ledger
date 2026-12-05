using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using BuildLedger.App.Services;

namespace BuildLedger.App.Infrastructure;

/// <summary>
/// Asynchronous, cached image loading for <see cref="Image"/>: <c>i:Img.Path="{Binding CoverPath}"</c>.
/// <c>Size</c> is the decode size (longest side in pixels). <c>Failed</c> turns true when the file cannot be read.
/// </summary>
public static class Img
{
    public static readonly DependencyProperty PathProperty =
        DependencyProperty.RegisterAttached("Path", typeof(string), typeof(Img), new PropertyMetadata(null, OnChanged));
    public static string? GetPath(DependencyObject d) => (string?)d.GetValue(PathProperty);
    public static void SetPath(DependencyObject d, string? v) => d.SetValue(PathProperty, v);

    public static readonly DependencyProperty SizeProperty =
        DependencyProperty.RegisterAttached("Size", typeof(int), typeof(Img), new PropertyMetadata(400, OnChanged));
    public static int GetSize(DependencyObject d) => (int)d.GetValue(SizeProperty);
    public static void SetSize(DependencyObject d, int v) => d.SetValue(SizeProperty, v);

    public static readonly DependencyProperty FailedProperty =
        DependencyProperty.RegisterAttached("Failed", typeof(bool), typeof(Img), new PropertyMetadata(false));
    public static bool GetFailed(DependencyObject d) => (bool)d.GetValue(FailedProperty);
    public static void SetFailed(DependencyObject d, bool v) => d.SetValue(FailedProperty, v);

    static readonly DependencyProperty PendingProperty =
        DependencyProperty.RegisterAttached("Pending", typeof(bool), typeof(Img), new PropertyMetadata(false));

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image img) return;
        // Coalesce Path + Size changes made in the same pass.
        if ((bool)img.GetValue(PendingProperty)) return;
        img.SetValue(PendingProperty, true);
        img.Dispatcher.BeginInvoke(() =>
        {
            img.SetValue(PendingProperty, false);
            _ = LoadAsync(img);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    static async Task LoadAsync(Image img)
    {
        var path = GetPath(img);
        int size = GetSize(img);
        SetFailed(img, false);
        if (string.IsNullOrEmpty(path))
        {
            img.Source = null;
            return;
        }
        var cached = AppServices.Thumbs.TryGetCached(path, size);
        if (cached != null)
        {
            img.BeginAnimation(UIElement.OpacityProperty, null);
            img.Opacity = 1;
            img.Source = cached;
            return;
        }
        img.Source = null;
        var bmp = await AppServices.Thumbs.GetAsync(path, size);
        if (!string.Equals(GetPath(img), path, StringComparison.Ordinal) || GetSize(img) != size) return;
        if (bmp == null)
        {
            SetFailed(img, true);
            return;
        }
        img.Source = bmp;
        img.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }
}
