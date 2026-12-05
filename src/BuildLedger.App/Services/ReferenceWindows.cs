using System.IO;
using System.Windows;
using BuildLedger.App.ViewModels;
using BuildLedger.App.Views;
using BuildLedger.Core.Models;
using BuildLedger.Core;

namespace BuildLedger.App.Services;

/// <summary>
/// The floating reference windows: pictures and entry sheets pulled out of the app to keep in view
/// (they stay open, and on top, while you work in other apps).
/// </summary>
public static class ReferenceWindows
{
    /// <summary>Drag format of a picture torn off its card: dropped nowhere, it opens as a reference window there.</summary>
    public const string PullOutFormat = "BuildLedger.PullOut";

    static readonly List<ReferenceWindow> _open = [];

    public static IReadOnlyList<ReferenceWindow> Open => _open;
    public static ReferenceWindow? Last => _open.Count > 0 ? _open[^1] : null;

    /// <summary>Opens pictures in a new window, starting at <paramref name="index"/>; <paramref name="at"/> is a screen point (DIPs).</summary>
    public static ReferenceWindow? OpenPictures(IReadOnlyList<RefPicture> pictures, int index = 0, string title = "Reference",
        string? entryId = null, Point? at = null)
    {
        var list = pictures.Where(p => File.Exists(p.Path)).ToList();
        if (list.Count == 0)
        {
            AppServices.Toasts.Info("Only pictures can be pulled out.");
            return null;
        }
        index = Math.Clamp(index, 0, list.Count - 1);
        var vm = new ReferenceViewModel(list, index, title, entryId, followEntry: false, showSheet: false);
        return Show(vm, list[index], at);
    }

    /// <summary>Pulls out an entry: its sheet (the picture on top, the fields, the notes) or its pictures.</summary>
    public static ReferenceWindow? OpenEntry(Entry e, Point? at = null, bool sheet = true, string? startAssetId = null)
    {
        var pictures = ReferenceViewModel.EntryPictures(e);
        int index = Math.Max(0, pictures.FindIndex(p => p.AssetId == startAssetId));
        bool showSheet = sheet || pictures.Count == 0;
        var vm = new ReferenceViewModel(pictures, index, e.Title, e.Id, followEntry: true, showSheet: showSheet);
        return Show(vm, showSheet ? null : pictures.ElementAtOrDefault(index), at);
    }

    static ReferenceWindow Show(ReferenceViewModel vm, RefPicture? first, Point? at)
    {
        var w = new ReferenceWindow(vm) { WindowStartupLocation = WindowStartupLocation.Manual };
        var size = InitialSize(vm, first);
        w.Width = size.Width;
        w.Height = size.Height;
        Point pos = at is { } p ? new Point(p.X - 60, p.Y - 18) : NextPosition(size);
        var area = SystemParameters.WorkArea;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (screen.IsEmpty || screen.Width < 100) screen = area;
        w.Left = Math.Clamp(pos.X, screen.Left, Math.Max(screen.Left, screen.Right - size.Width));
        w.Top = Math.Clamp(pos.Y, screen.Top, Math.Max(screen.Top, screen.Bottom - size.Height));

        if (AppServices.Args.Screenshot != null)
        {
            // Screenshot mode renders it off screen.
            w.Left = -30000;
            w.Top = -30000;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
            w.Topmost = false;
        }
        w.Closed += (_, _) =>
        {
            _open.Remove(w);
            Remember(w);
        };
        _open.Add(w);
        w.Show();
        if (AppServices.Args.Screenshot == null) w.Activate();
        return w;
    }

    /// <summary>A picture's own shape, within limits; a sheet is tall.</summary>
    static Size InitialSize(ReferenceViewModel vm, RefPicture? first)
    {
        const double bar = 36;
        double strip = vm.HasMany && vm.ShowStrip ? 64 : 0;
        if (vm.IsSheet || first == null) return new Size(420, 640);
        double pw = first.Width, ph = first.Height;
        if (pw <= 0 || ph <= 0) return new Size(460, 520);
        var remembered = AppServices.Settings.ReferenceWindow;
        double maxSide = Math.Clamp(Math.Max(remembered?.Width ?? 0, remembered?.Height ?? 0), 360, 760);
        if (remembered == null) maxSide = 520;
        double scale = Math.Min(maxSide / pw, maxSide / ph);
        double w = Math.Clamp(pw * scale, 220, 900);
        double h = Math.Clamp(ph * scale, 160, 900);
        return new Size(Math.Round(w + 2), Math.Round(h + bar + strip + 2));
    }

    /// <summary>Where the last window was closed, a step down and right for every window still open.</summary>
    static Point NextPosition(Size size)
    {
        var area = SystemParameters.WorkArea;
        var last = AppServices.Settings.ReferenceWindow;
        double x, y;
        if (last != null && last.Width > 0)
        {
            x = last.Left;
            y = last.Top;
        }
        else if (Application.Current.MainWindow is { IsVisible: true } main && main.WindowState != WindowState.Minimized)
        {
            // Beside the app, on its right side.
            x = main.Left + main.ActualWidth - size.Width - 40;
            y = main.Top + 90;
        }
        else
        {
            x = area.Right - size.Width - 40;
            y = area.Top + 80;
        }
        double step = 28 * _open.Count;
        return new Point(x + step, y + step);
    }

    static void Remember(ReferenceWindow w)
    {
        if (AppServices.Args.Screenshot != null || w.WindowState != WindowState.Normal || w.Left < -20000) return;
        AppServices.Settings.ReferenceWindow = new WindowPlacement { Left = w.Left, Top = w.Top, Width = w.ActualWidth, Height = w.ActualHeight };
        AppServices.SaveSettingsSoon();
    }

    /// <summary>Closes every reference window (when the app quits).</summary>
    public static void CloseAll()
    {
        foreach (var w in _open.ToList()) w.Close();
    }
}
