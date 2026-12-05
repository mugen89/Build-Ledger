using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using BuildLedger.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BuildLedger.App.Services;

public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Installing, Failed }

/// <summary>
/// Keeps a portable install current from GitHub Releases: finds a newer version, downloads and verifies the
/// matching exe, backs up the database, swaps <c>BuildLedger.exe</c> and restarts. Data\, Vault\ and Backups\
/// are never touched; when the database format changes, the new version upgrades it on its first start.
/// </summary>
public sealed partial class UpdateService : ObservableObject
{
    /// <summary>
    /// Passed to the new exe after an update: <c>--after-update &lt;old process id&gt;</c>. Every future version must keep
    /// accepting it (older versions start their successor with it); it makes the new process wait for the old one.
    /// </summary>
    public const string AfterUpdateArg = "--after-update";

    readonly UpdateClient _client;
    CancellationTokenSource? _cts;

    public UpdateService()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        // BL_UPDATE_API points the updater at a local copy of the GitHub API for testing (see README).
        _client = new UpdateClient(http, AppInfo.RepoOwner, AppInfo.RepoName, Environment.GetEnvironmentVariable("BL_UPDATE_API"));
    }

    public string ReleasesPage => _client.ReleasesPage;

    [ObservableProperty] UpdateState state;
    [ObservableProperty] UpdateInfo? available;
    [ObservableProperty] double progress;
    [ObservableProperty] string status = "";

    public bool IsBusy => State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;
    public bool IsDownloading => State is UpdateState.Downloading or UpdateState.Installing;

    /// <summary>A newer version can be installed from inside the app right now.</summary>
    public bool CanInstall => Available is { CanDownload: true } && CannotSelfUpdateReason == null && !IsBusy;

    /// <summary>Shown in the sidebar: a newer version is ready (and wasn't skipped).</summary>
    public bool HasUpdate => Available is { CanDownload: true } a && a.VersionText != AppServices.Settings.SkippedVersion;

    /// <summary>Why this copy can't replace itself (null when it can).</summary>
    public string? CannotSelfUpdateReason
    {
        get
        {
            if (!AppInfo.IsReleaseBuild) return "This copy was built from source, so it can't replace itself. Pull the latest code and rebuild, or download the portable exe from the release page.";
            if (!AppInfo.IsX64) return "Releases are built for x64. Download the new version from the release page.";
            if (AppInfo.ExePath == null) return "Build Ledger couldn't find its own exe. Download the new version from the release page.";
            return null;
        }
    }

    partial void OnStateChanged(UpdateState value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(CanInstall));
    }

    partial void OnAvailableChanged(UpdateInfo? value)
    {
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(HasUpdate));
    }

    Task<UpdateInfo?>? _check;

    /// <summary>
    /// Asks GitHub for a newer release. Returns it (also kept in <see cref="Available"/>) or null.
    /// Callers that arrive while a check is running share its result.
    /// </summary>
    public Task<UpdateInfo?> CheckAsync()
    {
        if (_check is { IsCompleted: false }) return _check;
        if (IsDownloading) return Task.FromResult(Available);
        return _check = CheckCoreAsync();
    }

    async Task<UpdateInfo?> CheckCoreAsync()
    {
        State = UpdateState.Checking;
        Status = "Checking for updates…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var info = await _client.FindUpdateAsync(AppInfo.Version, AppInfo.ReleaseAsset, timeout.Token);
            Log.Info(info == null ? $"Update check: {AppInfo.VersionText} is the latest." : $"Update check: {info.VersionText} is available.");
            AppServices.Settings.LastUpdateCheck = Clock.NowMs();
            AppServices.SaveSettings();
            Available = info;
            if (info == null)
            {
                State = UpdateState.UpToDate;
                Status = $"You're up to date. {AppInfo.VersionText} is the latest version.";
            }
            else
            {
                State = UpdateState.Available;
                Status = !info.CanDownload
                    ? $"Version {info.VersionText} is out, but its download for this build isn't there yet. Try again in a few minutes."
                    : CannotSelfUpdateReason == null
                        ? $"Version {info.VersionText} is ready to install."
                        : $"Version {info.VersionText} is available.";
            }
            return info;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or System.Text.Json.JsonException)
        {
            Log.Warn($"Update check failed: {ex.Message}");
            State = UpdateState.Failed;
            Status = ex is OperationCanceledException
                ? "The update check timed out. Are you online?"
                : $"Couldn't check for updates: {ex.Message}";
            return null;
        }
    }

    /// <summary>The quiet daily check after startup; offers a new version with a toast.</summary>
    public async Task CheckOnStartupAsync()
    {
        var s = AppServices.Settings;
        if (!s.CheckForUpdates || AppServices.Args.Screenshot != null) return;
        if (Clock.NowMs() - s.LastUpdateCheck < TimeSpan.FromHours(20).TotalMilliseconds) return;
        await Task.Delay(TimeSpan.FromSeconds(8));
        var info = await CheckAsync();
        if (info is not { CanDownload: true } || info.VersionText == s.SkippedVersion) return;
        AppServices.Toasts.Show($"Build Ledger {info.VersionText} is available.", ToastKind.Info, "See what's new",
            () => AppServices.Main.Navigate(new ViewModels.NavRoute(ViewModels.PageIds.Settings, null, "about")), seconds: 15);
    }

    /// <summary><c>--update</c>: check now and install right away if there is something newer.</summary>
    public async Task UpdateNowAsync()
    {
        AppServices.Main.Navigate(new ViewModels.NavRoute(ViewModels.PageIds.Settings, null, "about"));
        var info = await CheckAsync();
        if (info is { CanDownload: true } && CannotSelfUpdateReason == null) await InstallAsync();
    }

    public void Skip()
    {
        if (Available == null) return;
        AppServices.Settings.SkippedVersion = Available.VersionText;
        AppServices.SaveSettings();
        OnPropertyChanged(nameof(HasUpdate));
        Status = $"Version {Available.VersionText} skipped. It won't be offered at startup; you can still install it here.";
    }

    public void Cancel() => _cts?.Cancel();

    /// <summary>Downloads, verifies, backs up the database, swaps the exe and restarts into the new version.</summary>
    public async Task InstallAsync()
    {
        if (Available is not { CanDownload: true } info || CannotSelfUpdateReason != null || IsBusy) return;
        var exe = AppInfo.ExePath!;
        if (!SelfUpdate.CanWriteNextTo(exe))
        {
            State = UpdateState.Failed;
            Status = $"Build Ledger's folder ({Path.GetDirectoryName(exe)}) is read-only, so it can't update itself. Download the new version from the release page.";
            return;
        }

        var staged = SelfUpdate.StagingPath(exe);
        bool swapped = false;
        _cts = new CancellationTokenSource();
        try
        {
            State = UpdateState.Downloading;
            Progress = 0;
            Status = $"Downloading {info.VersionText}…";
            await _client.DownloadAsync(info, staged, new Progress<double>(p => Progress = p), _cts.Token);

            State = UpdateState.Installing;
            Status = "Backing up your database…";
            AppServices.Main.CurrentPage?.Flush(); // save pending edits so the backup has them
            await Task.Run(() => Backups.BackupDatabase(AppServices.Ledger, AppServices.Settings.BackupsToKeep));

            Status = "Installing…";
            SelfUpdate.Swap(exe, staged);
            swapped = true;
            Log.Info($"Installed {info.VersionText} over {AppInfo.VersionText}; restarting.");

            var args = $"{AfterUpdateArg} {Environment.ProcessId}";
            if (AppServices.Args.Root is { Length: > 0 } root) args += $" --root \"{root.TrimEnd('\\')}\"";
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            State = UpdateState.Available;
            Status = "Download cancelled.";
        }
        catch (Exception ex) when (swapped)
        {
            // The new exe is in place; only the automatic restart failed.
            Log.Error("Restart after update failed", ex);
            State = UpdateState.Failed;
            Status = $"Version {info.VersionText} is installed, but Build Ledger couldn't restart itself. Close it and open it again to use the new version.";
        }
        catch (Exception ex)
        {
            Log.Error("Update failed", ex);
            State = UpdateState.Failed;
            Status = $"The update didn't go through and nothing was changed. {ex.Message}";
        }
        finally
        {
            try { if (File.Exists(staged)) File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            _cts?.Dispose();
            _cts = null;
        }
    }

    /// <summary>
    /// After a restart into a new version: waits for the previous process to end, then removes the old exe.
    /// Also tidies leftovers of an interrupted update. Runs in the background.
    /// </summary>
    public static Task CleanUpAsync(int? previousProcessId) => Task.Run(() =>
    {
        if (previousProcessId is { } pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.WaitForExit(30_000);
            }
            catch (ArgumentException) { /* already gone */ }
            catch (InvalidOperationException) { }
        }
        if (AppInfo.ExePath is { } exe && SelfUpdate.Cleanup(exe) is > 0 and var n)
            Log.Info($"Removed {n} leftover file(s) from an earlier update.");
    });
}
