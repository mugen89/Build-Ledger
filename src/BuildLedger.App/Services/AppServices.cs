using System.Windows;
using System.Windows.Threading;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;

namespace BuildLedger.App.Services;

public sealed class StartupArgs
{
    public string? Root { get; private set; }
    public string? Screenshot { get; private set; }
    public string? Page { get; private set; }
    public string? Theme { get; private set; }
    public bool Demo { get; private set; }
    /// <summary>Screenshot mode: an overlay to open before capturing (palette, newentry, newproject, lightbox, editor, confirm).</summary>
    public string? Overlay { get; private set; }
    /// <summary>Set when an update restarted the app: the id of the process that was replaced.</summary>
    public int? AfterUpdatePid { get; private set; }
    /// <summary><c>--update</c>: check for a new version and install it right away.</summary>
    public bool UpdateNow { get; private set; }
    public double Width { get; private set; } = 1440;
    public double Height { get; private set; } = 900;

    public static StartupArgs Parse(string[] args)
    {
        var a = new StartupArgs();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (args[i].ToLowerInvariant())
            {
                case "--root": a.Root = Next(); break;
                case "--screenshot": a.Screenshot = Next(); break;
                case "--page": a.Page = Next(); break;
                case "--theme": a.Theme = Next(); break;
                case "--demo": a.Demo = true; break;
                case "--overlay": a.Overlay = Next(); break;
                case UpdateService.AfterUpdateArg: a.AfterUpdatePid = int.TryParse(Next(), out var pid) ? pid : 0; break;
                case "--update": a.UpdateNow = true; break;
                case "--size":
                    var parts = Next().Split('x');
                    if (parts.Length == 2 && double.TryParse(parts[0], out var w) && double.TryParse(parts[1], out var h))
                    {
                        a.Width = w; a.Height = h;
                    }
                    break;
            }
        }
        return a;
    }
}

/// <summary>Application-wide services (a small service locator suits a single-window desktop app).</summary>
public static class AppServices
{
    public static AppPaths Paths { get; private set; } = null!;
    public static AppSettings Settings { get; private set; } = null!;
    public static Ledger Ledger { get; private set; } = null!;
    public static ThemeService Theme { get; } = new();
    public static ThumbnailService Thumbs { get; private set; } = null!;
    public static ToastService Toasts { get; } = new();
    public static DialogService Dialogs { get; } = new();
    public static UpdateService Updates { get; } = new();
    public static MainViewModel Main { get; private set; } = null!;
    public static StartupArgs Args { get; private set; } = new();

    /// <summary>Raised on the UI thread after the ledger changed.</summary>
    public static event EventHandler<LedgerChange>? LedgerChanged;

    static Dispatcher Dispatcher => Application.Current.Dispatcher;

    public static void Initialize(AppPaths paths, StartupArgs args)
    {
        Paths = paths;
        Args = args;
        Settings = SettingsStore.Load(paths.SettingsPath);
        if (args.Theme != null) Settings.ThemeId = args.Theme;

        Theme.LoadCustomThemes(paths.ThemesDir);
        Theme.Apply(Settings.ThemeId, Settings.AccentOverride);
        Theme.ApplyEditorFont(Settings);

        Thumbs = new ThumbnailService(paths.ThumbsDir);

        Ledger = new Ledger(paths, () => Settings, new WpfImageProbe())
        {
            DeletePathHandler = Shell.DeleteToRecycleBin,
        };
        Ledger.Changed += (_, change) =>
        {
            if (Dispatcher.CheckAccess()) Dispatcher.BeginInvoke(() => LedgerChanged?.Invoke(null, change), DispatcherPriority.DataBind);
            else Dispatcher.BeginInvoke(() => LedgerChanged?.Invoke(null, change));
        };
        Ledger.Initialize();

        if (args.Demo && Ledger.GetProjects().Count == 0)
            Ledger.CreateDemoProject(ImageIO.MakeDemoImage);

        if (Settings.AutoBackupOnStart && args.Screenshot == null)
        {
            Task.Run(() =>
            {
                try { Backups.BackupDatabase(Ledger, Settings.BackupsToKeep); }
                catch (Exception ex) { Log.Warn($"Startup backup failed: {ex.Message}"); }
            });
        }

        Main = new MainViewModel();
    }

    public static void SaveSettings()
    {
        _settingsTimer?.Stop();
        try { SettingsStore.Save(Paths.SettingsPath, Settings); }
        catch (Exception ex) { Log.Error("Saving settings failed", ex); }
    }

    static System.Windows.Threading.DispatcherTimer? _settingsTimer;

    /// <summary>Saves the settings once things settle (for sliders and other rapid changes).</summary>
    public static void SaveSettingsSoon()
    {
        if (_settingsTimer == null)
        {
            _settingsTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _settingsTimer.Tick += (_, _) => SaveSettings();
        }
        _settingsTimer.Stop();
        _settingsTimer.Start();
    }

    /// <summary>Runs work on a background thread and reports failures as a toast.</summary>
    public static async Task<T?> RunAsync<T>(Func<T> work, string failureMessage)
    {
        try { return await Task.Run(work); }
        catch (Exception ex)
        {
            Log.Error(failureMessage, ex);
            Toasts.Error($"{failureMessage}: {ex.Message}");
            return default;
        }
    }

    /// <summary>Runs a ledger action and reports failures as a toast instead of crashing.</summary>
    public static bool Try(Action action, string failureMessage)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(failureMessage, ex);
            Toasts.Error($"{failureMessage}: {ex.Message}");
            return false;
        }
    }
}
