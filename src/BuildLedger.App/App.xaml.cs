using System.IO;
using System.Windows;
using System.Windows.Threading;
using BuildLedger.App.Services;
using BuildLedger.Core;

namespace BuildLedger.App;

public partial class App : Application
{
    Mutex? _instanceMutex;
    EventWaitHandle? _activateSignal;
    RegisteredWaitHandle? _activateWait;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = StartupArgs.Parse(e.Args);

        AppPaths paths;
        try
        {
            paths = AppPaths.ResolvePortable(args.Root);
            paths.EnsureCreated();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Build Ledger cannot create its data folders:\n\n{ex.Message}", "Build Ledger",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        Log.Init(paths.LogsDir);
        Log.Info($"Starting Build Ledger {AppInfo.VersionText} ({AppInfo.Flavor}; root: {paths.Root}{(paths.IsFallback ? ", fallback" : "")})");

        if (args.Screenshot == null && !AcquireSingleInstance(paths, waitForPrevious: args.AfterUpdatePid != null))
        {
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => Log.Error("Unhandled exception", ev.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ev) =>
        {
            Log.Error("Unobserved task exception", ev.Exception);
            ev.SetObserved();
        };

        System.Windows.Controls.ToolTipService.InitialShowDelayProperty.OverrideMetadata(
            typeof(FrameworkElement), new FrameworkPropertyMetadata(450));

        try
        {
            AppServices.Initialize(paths, args);
        }
        catch (Exception ex) when (args.Screenshot != null)
        {
            // Unattended dev runs report to a file instead of blocking on a dialog.
            Log.Error("Startup failed", ex);
            File.WriteAllText(Path.GetFullPath(args.Screenshot) + ".error.txt", ex.ToString());
            Shutdown(1);
            return;
        }
        catch (BuildLedger.Core.Data.DatabaseTooNewException ex)
        {
            Log.Error("Startup refused: the database is newer than this app", ex);
            var open = MessageBox.Show($"{ex.Message}\n\nOpen the download page now?", "Build Ledger",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (open == MessageBoxResult.Yes) Shell.OpenUrl(AppServices.Updates.ReleasesPage);
            Shutdown(1);
            return;
        }
        catch (Exception ex)
        {
            Log.Error("Startup failed", ex);
            MessageBox.Show($"Build Ledger could not open its database:\n\n{ex.Message}\n\nDetails were written to {paths.LogsDir}.",
                "Build Ledger", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (args.Screenshot != null) DevTools.TraceBindings(args.Screenshot);
        var window = new MainWindow();
        MainWindow = window;
        if (args.Screenshot != null)
        {
            DevTools.RunScreenshot(window, args);
            return;
        }
        window.Show();
        if (paths.IsFallback)
            AppServices.Toasts.Warn($"The program folder is read-only, so your data lives in {paths.Root}.");
        AfterStart(args);
    }

    /// <summary>Update housekeeping once the window is up: leftovers, "what changed" notes and the daily check.</summary>
    static void AfterStart(StartupArgs args)
    {
        _ = UpdateService.CleanUpAsync(args.AfterUpdatePid);

        var settings = AppServices.Settings;
        var last = settings.LastRunVersion;
        if (last != AppInfo.VersionText)
        {
            if (Updates.TryParseVersion(last, out var previous) && Updates.IsNewer(AppInfo.Version, previous))
            {
                var page = $"https://github.com/{AppInfo.RepoOwner}/{AppInfo.RepoName}/releases/tag/v{AppInfo.VersionText}";
                AppServices.Toasts.Show($"Updated to Build Ledger {AppInfo.VersionText}.", ToastKind.Success, "What's new",
                    () => Shell.OpenUrl(page), seconds: 12);
            }
            settings.LastRunVersion = AppInfo.VersionText;
            AppServices.SaveSettings();
        }

        if (AppServices.Ledger.LastMigration is { Upgraded: true } m)
        {
            AppServices.Toasts.Show($"Your ledger was upgraded to the new format (v{m.From} → v{m.To}). A copy of the old database is in Backups.",
                ToastKind.Info, m.BackupPath != null ? "Show" : null, m.BackupPath is { } b ? () => Shell.Reveal(b) : null, seconds: 12);
        }

        if (args.UpdateNow) _ = AppServices.Updates.UpdateNowAsync();
        else _ = AppServices.Updates.CheckOnStartupAsync();
    }

    bool AcquireSingleInstance(AppPaths paths, bool waitForPrevious)
    {
        var id = "BuildLedger_" + TextUtil.StableHash(paths.Root.ToLowerInvariant()).ToString("x8");
        _instanceMutex = new Mutex(true, id, out bool created);
        if (!created && waitForPrevious)
        {
            // Restarted by an update: the old version is still closing. Take over once it has.
            try { created = _instanceMutex.WaitOne(TimeSpan.FromSeconds(30)); }
            catch (AbandonedMutexException) { created = true; }
        }
        if (!created)
        {
            // Another window is using this data folder: bring it to the front instead.
            try
            {
                using var signal = EventWaitHandle.OpenExisting(id + "_activate");
                signal.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
            return false;
        }
        _activateSignal = new EventWaitHandle(false, EventResetMode.AutoReset, id + "_activate");
        _activateWait = ThreadPool.RegisterWaitForSingleObject(_activateSignal, (_, _) =>
            Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.BringToFront()), null, -1, false);
        return true;
    }

    void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("UI exception", e.Exception);
        e.Handled = true;
        try
        {
            AppServices.Toasts.Error($"Something went wrong: {e.Exception.Message}");
        }
        catch
        {
            MessageBox.Show(e.Exception.Message, "Build Ledger", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            AppServices.Main?.Shutdown();
            AppServices.SaveSettings();
            CleanIncoming();
            BuildLedger.Core.Data.Database.ReleaseAll();
        }
        catch (Exception ex)
        {
            Log.Error("Shutdown failed", ex);
        }
        _activateWait?.Unregister(null);
        _activateSignal?.Dispose();
        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch (ApplicationException) { }
            _instanceMutex.Dispose();
        }
        base.OnExit(e);
    }

    static void CleanIncoming()
    {
        var dir = AppServices.Paths?.IncomingDir;
        if (dir == null || !Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) File.Delete(f);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
