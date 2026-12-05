using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using BuildLedger.App.Services;
using BuildLedger.Core;
using BuildLedger.Core.Models;
using BuildLedger.Core.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BuildLedger.App.ViewModels;

public sealed partial class ThemeChoice : ObservableObject
{
    public required ThemeDefinition Theme { get; init; }
    [ObservableProperty] bool isSelected;
}

public sealed class BackupInfo
{
    public required FileInfo File { get; init; }
    public string Name => File.Name;
    public string Size => BuildLedger.App.Infrastructure.BytesConverter.Format(File.Length);
    public DateTime When => File.LastWriteTime;
    public bool IsFull => File.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase);
}

public sealed record ShortcutInfo(string Keys, string Action);

public sealed partial class SettingsViewModel : PageViewModel
{
    readonly DispatcherTimer _saveTimer;
    bool _loading = true;

    public SettingsViewModel(string? section)
    {
        Title = "Settings";
        Crumbs.Add(new Crumb("Settings", null, ""));
        this.section = section is "appearance" or "general" or "stamps" or "data" or "about" ? section : "appearance";
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); AppServices.SaveSettings(); };

        var s = Settings;
        uiScale = s.UiScale;
        editorFont = s.EditorFont;
        editorFontSize = s.EditorFontSize;
        showCaptions = s.ShowCaptions;
        userName = s.UserName;
        dateFormat = s.DateFormat;
        timeFormat = s.TimeFormat;
        importNamePattern = s.ImportNamePattern;
        writeMarkdownMirror = s.WriteMarkdownMirror;
        autoBackupOnStart = s.AutoBackupOnStart;
        backupsToKeep = s.BackupsToKeep;
        revisionIntervalMinutes = s.RevisionIntervalMinutes;
        confirmPermanentDelete = s.ConfirmPermanentDelete;
        accentHex = s.AccentOverride ?? "";

        LoadThemes();
        LoadStamps();
        LoadBackups();
        Fonts = System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n).ToList();
        _loading = false;
        UpdatePreviews();
    }

    public override NavRoute Route => new(PageIds.Settings, null, Section);

    [ObservableProperty] string section;
    partial void OnSectionChanged(string value)
    {
        Main.RouteChanged();
        CheckWhenOpened();
    }

    protected override void OnActivated() => CheckWhenOpened();
    [RelayCommand] void SetSection(string s) => Section = s;

    void Changed()
    {
        if (_loading) return;
        _saveTimer.Stop();
        _saveTimer.Start();
        UpdatePreviews();
    }

    // ---- appearance -----------------------------------------------------------------
    public ObservableCollection<ThemeChoice> Themes { get; } = [];
    public IReadOnlyList<string> AccentColors => Palette.Colors;
    public IReadOnlyList<string> Fonts { get; }
    [ObservableProperty] string accentHex;
    [ObservableProperty] double uiScale;
    [ObservableProperty] string editorFont;
    [ObservableProperty] double editorFontSize;
    [ObservableProperty] bool showCaptions;

    void LoadThemes()
    {
        Themes.Clear();
        foreach (var t in AppServices.Theme.Themes)
            Themes.Add(new ThemeChoice { Theme = t, IsSelected = t.Id == AppServices.Theme.Current.Id });
    }

    [RelayCommand]
    void PickTheme(ThemeChoice t)
    {
        Main.SetTheme(t.Theme.Id);
        foreach (var x in Themes) x.IsSelected = x == t;
    }

    [RelayCommand]
    void PickAccent(string? hex)
    {
        AccentHex = hex ?? "";
    }

    partial void OnAccentHexChanged(string value)
    {
        if (_loading) return;
        var v = value?.Trim() ?? "";
        if (v.Length > 0 && !v.StartsWith('#')) v = "#" + v;
        if (v.Length > 0 && !ThemeService.TryParse(v, out _)) return;
        Settings.AccentOverride = v.Length == 0 ? null : v;
        AppServices.Theme.Apply(Settings.ThemeId, Settings.AccentOverride);
        Changed();
    }

    partial void OnUiScaleChanged(double value)
    {
        if (_loading) return;
        Main.UiScale = Math.Round(value, 2);
        Changed();
    }

    partial void OnEditorFontChanged(string value)
    {
        if (_loading || string.IsNullOrWhiteSpace(value)) return;
        Settings.EditorFont = value;
        AppServices.Theme.ApplyEditorFont(Settings);
        Changed();
    }

    partial void OnEditorFontSizeChanged(double value)
    {
        if (_loading) return;
        Settings.EditorFontSize = Math.Round(value);
        AppServices.Theme.ApplyEditorFont(Settings);
        Changed();
    }

    partial void OnShowCaptionsChanged(bool value) { Settings.ShowCaptions = value; Changed(); }

    [RelayCommand]
    void ExportTheme()
    {
        try
        {
            var path = AppServices.Theme.Export(AppServices.Theme.Current, AppServices.Paths.ThemesDir);
            Toasts.Show("Theme exported — edit the JSON, then reload themes", ToastKind.Success, "Show", () => Shell.Reveal(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toasts.Error($"Export failed: {ex.Message}");
        }
    }

    [RelayCommand]
    void ReloadThemes()
    {
        int n = AppServices.Theme.LoadCustomThemes(AppServices.Paths.ThemesDir);
        AppServices.Theme.Apply(Settings.ThemeId, Settings.AccentOverride);
        LoadThemes();
        Toasts.Info(n == 0 ? "No custom themes found in Data\\Themes" : $"Loaded {n} custom theme{(n == 1 ? "" : "s")}");
    }

    [RelayCommand] void OpenThemesFolder() { Directory.CreateDirectory(AppServices.Paths.ThemesDir); Shell.Reveal(AppServices.Paths.ThemesDir); }

    // ---- general ----------------------------------------------------------------------
    [ObservableProperty] string userName;
    [ObservableProperty] string dateFormat;
    [ObservableProperty] string timeFormat;
    [ObservableProperty] string importNamePattern;
    [ObservableProperty] bool writeMarkdownMirror;
    [ObservableProperty] bool autoBackupOnStart;
    [ObservableProperty] int backupsToKeep;
    [ObservableProperty] int revisionIntervalMinutes;
    [ObservableProperty] bool confirmPermanentDelete;
    [ObservableProperty] string datePreview = "";
    [ObservableProperty] string importPreview = "";
    public IReadOnlyList<TokenInfo> TokenHelp { get; } = TokenFormatter.Help.Select(h => new TokenInfo(h.Token, h.Description)).ToList();
    public IReadOnlyList<string> DateFormats { get; } = ["yyyy-MM-dd", "dd.MM.yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "d MMM yyyy", "MMM d, yyyy"];
    public IReadOnlyList<string> TimeFormats { get; } = ["HH:mm", "HH:mm:ss", "h:mm tt"];

    partial void OnUserNameChanged(string value) { Settings.UserName = value.Trim(); Changed(); }
    partial void OnDateFormatChanged(string value) { if (IsValidFormat(value)) { Settings.DateFormat = value; Changed(); } }
    partial void OnTimeFormatChanged(string value) { if (IsValidFormat(value)) { Settings.TimeFormat = value; Changed(); } }
    partial void OnImportNamePatternChanged(string value) { Settings.ImportNamePattern = string.IsNullOrWhiteSpace(value) ? "{original}" : value; Changed(); }
    partial void OnWriteMarkdownMirrorChanged(bool value) { Settings.WriteMarkdownMirror = value; Changed(); }
    partial void OnAutoBackupOnStartChanged(bool value) { Settings.AutoBackupOnStart = value; Changed(); }
    partial void OnBackupsToKeepChanged(int value) { Settings.BackupsToKeep = Math.Clamp(value, 1, 200); Changed(); }
    partial void OnRevisionIntervalMinutesChanged(int value) { Settings.RevisionIntervalMinutes = Math.Clamp(value, 0, 1440); Changed(); }
    partial void OnConfirmPermanentDeleteChanged(bool value) { Settings.ConfirmPermanentDelete = value; Changed(); }

    /// <summary>For switches that live on the main view model (quiet deleting).</summary>
    public MainViewModel MainVm => AppServices.Main;

    static bool IsValidFormat(string f)
    {
        if (string.IsNullOrWhiteSpace(f)) return false;
        try { _ = DateTime.Now.ToString(f); return true; }
        catch (FormatException) { return false; }
    }

    void UpdatePreviews()
    {
        var now = DateTime.Now;
        DatePreview = IsValidFormat(DateFormat) && IsValidFormat(TimeFormat) ? $"{now.ToString(DateFormat)}  {now.ToString(TimeFormat)}" : "Invalid format";
        ImportPreview = TokenFormatter.Format(Settings.ImportNamePattern, new TokenContext
        {
            Now = now, User = Settings.UserName, Project = "Ashen Crown", Entry = "Kael Varn", Kind = "Character",
            File = "IMG_2041.png", Original = "IMG_2041", Collection = "Art", Counter = 3, DateFormat = Settings.DateFormat, TimeFormat = Settings.TimeFormat,
        }) + ".png";
    }

    [RelayCommand] void InsertImportToken(string token) => ImportNamePattern = (ImportNamePattern == "{original}" ? "" : ImportNamePattern) + token;

    // ---- stamps -------------------------------------------------------------------------
    public ObservableCollection<StampTemplate> Stamps { get; } = [];

    void LoadStamps()
    {
        Stamps.Clear();
        foreach (var t in Ledger.GetStampTemplates()) Stamps.Add(t);
    }

    public override void Reload()
    {
        LoadStamps();
        LoadBackups();
    }

    protected override bool Affects(LedgerChange c) => c.Kind is ChangeKind.Stamps or ChangeKind.All;

    [RelayCommand]
    async Task NewStamp()
    {
        var t = new StampTemplate { Name = "", Template = "{date} · {user}", SortOrder = Stamps.Count };
        var dlg = new StampTemplateDialog(t, isNew: true);
        if (await Dialogs.ShowAsync(dlg)) AppServices.Try(() => Ledger.SaveStampTemplate(dlg.Template), "Could not save the stamp");
    }

    [RelayCommand]
    async Task EditStamp(StampTemplate t)
    {
        var dlg = new StampTemplateDialog(t.Clone(), isNew: false);
        if (await Dialogs.ShowAsync(dlg)) AppServices.Try(() => Ledger.SaveStampTemplate(dlg.Template), "Could not save the stamp");
    }

    [RelayCommand]
    async Task DeleteStamp(StampTemplate t)
    {
        if (!await Dialogs.ConfirmAsync($"Delete the “{t.Name}” stamp?", "Stamps already applied to items stay where they are.", "Delete", danger: true)) return;
        AppServices.Try(() => Ledger.DeleteStampTemplate(t.Id), "Could not delete the stamp");
    }

    [RelayCommand]
    void ReorderStamps(ReorderArgs? args)
    {
        if (args?.Item is not StampTemplate moved || args.Target is not StampTemplate target) return;
        var list = Stamps.ToList();
        list.Remove(moved);
        list.Insert(Math.Clamp(list.IndexOf(target) + (args.After ? 1 : 0), 0, list.Count), moved);
        for (int i = 0; i < list.Count; i++)
        {
            var t = list[i];
            if (t.SortOrder == i) continue;
            t.SortOrder = i;
            AppServices.Try(() => Ledger.SaveStampTemplate(t), "Could not reorder");
        }
    }

    public string StampPreview(StampTemplate t) => TokenFormatter.Format(t.Template, new TokenContext
    {
        Now = DateTime.Now, User = Settings.UserName, Project = "Project", Entry = "Entry", Counter = 1,
        DateFormat = Settings.DateFormat, TimeFormat = Settings.TimeFormat,
    });

    // ---- data ---------------------------------------------------------------------------------
    public string RootPath => AppServices.Paths.Root;
    public string DbPath => AppServices.Paths.DbPath;
    public string VaultPath => AppServices.Paths.VaultDir;
    public string BackupsPath => AppServices.Paths.BackupsDir;
    public bool IsFallback => AppServices.Paths.IsFallback;
    public ObservableCollection<BackupInfo> BackupFiles { get; } = [];
    [ObservableProperty] string dbSize = "";
    [ObservableProperty] string vaultSize = "";
    [ObservableProperty] string cacheSize = "";
    [ObservableProperty] LedgerStats? stats;

    void LoadBackups()
    {
        BackupFiles.Clear();
        foreach (var f in Backups.List(AppServices.Paths).Take(12)) BackupFiles.Add(new BackupInfo { File = f });
        try { DbSize = BuildLedger.App.Infrastructure.BytesConverter.Format(new FileInfo(DbPath).Length); } catch (IOException) { }
        CacheSize = BuildLedger.App.Infrastructure.BytesConverter.Format(AppServices.Thumbs.DiskCacheSize());
        Stats = Ledger.GetStats();
        _ = Task.Run(() =>
        {
            long size = 0;
            try { size = new DirectoryInfo(VaultPath).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return size;
        }).ContinueWith(t => VaultSize = BuildLedger.App.Infrastructure.BytesConverter.Format(t.Result), TaskScheduler.FromCurrentSynchronizationContext());
    }

    [RelayCommand] void OpenPath(string path) => Shell.Reveal(path);

    [RelayCommand]
    async Task BackupNow()
    {
        var path = await AppServices.RunAsync(() => Backups.BackupDatabase(Ledger, Settings.BackupsToKeep), "Backup failed");
        if (path == null) return;
        LoadBackups();
        Toasts.Show("Database backed up", ToastKind.Success, "Show", () => Shell.Reveal(path));
    }

    [RelayCommand]
    async Task FullBackup()
    {
        Main.BusyText = "Creating a full backup (database + vault)…";
        try
        {
            var path = await AppServices.RunAsync(() => Backups.CreateFullBackup(Ledger), "Full backup failed");
            if (path == null) return;
            LoadBackups();
            Toasts.Show("Full backup created", ToastKind.Success, "Show", () => Shell.Reveal(path));
        }
        finally { Main.BusyText = null; }
    }

    [RelayCommand]
    async Task RebuildMirrors()
    {
        Main.BusyText = "Rewriting Markdown files…";
        try
        {
            var n = await AppServices.RunAsync(() => Ledger.RebuildAllMirrors(), "Rebuild failed");
            Toasts.Success($"Rewrote {n} Markdown files");
        }
        finally { Main.BusyText = null; }
    }

    [RelayCommand]
    void ClearCache()
    {
        AppServices.Thumbs.ClearDisk();
        CacheSize = BuildLedger.App.Infrastructure.BytesConverter.Format(AppServices.Thumbs.DiskCacheSize());
        Toasts.Success("Thumbnail cache cleared");
    }

    // ---- about & updates -------------------------------------------------------------------------
    public string Version => AppInfo.VersionText;
    public string BuildKind => AppInfo.FlavorText;
    public UpdateService Updates => AppServices.Updates;

    public bool CheckForUpdates
    {
        get => Settings.CheckForUpdates;
        set
        {
            if (Settings.CheckForUpdates == value) return;
            Settings.CheckForUpdates = value;
            OnPropertyChanged();
            Changed();
        }
    }

    public string LastCheckedText => Settings.LastUpdateCheck <= 0
        ? "Not checked yet."
        : $"Last checked {Clock.ToLocal(Settings.LastUpdateCheck).ToString($"{Settings.DateFormat} {Settings.TimeFormat}", System.Globalization.CultureInfo.InvariantCulture)}.";

    /// <summary>Opening this section checks for updates once per session.</summary>
    void CheckWhenOpened()
    {
        if (Section != "about" || Updates.State != UpdateState.Idle) return;
        if (AppServices.Args.Screenshot != null && Environment.GetEnvironmentVariable("BL_UPDATE_API") == null) return;
        _ = CheckForUpdatesNow();
    }

    [RelayCommand]
    async Task CheckForUpdatesNow()
    {
        await Updates.CheckAsync();
        OnPropertyChanged(nameof(LastCheckedText));
    }

    [RelayCommand] Task InstallUpdate() => Updates.InstallAsync();
    [RelayCommand] void CancelUpdate() => Updates.Cancel();
    [RelayCommand] void SkipUpdate() => Updates.Skip();
    [RelayCommand] void OpenReleasePage() => Shell.OpenUrl(Updates.Available?.PageUrl is { Length: > 0 } url ? url : Updates.ReleasesPage);
    [RelayCommand] void OpenAllReleases() => Shell.OpenUrl(Updates.ReleasesPage);

    public IReadOnlyList<ShortcutInfo> Shortcuts { get; } =
    [
        new("Ctrl+K", "Search & commands"),
        new("Ctrl+N", "New entry"),
        new("Ctrl+Shift+N", "Quick note to Inbox"),
        new("Ctrl+Shift+P", "New project"),
        new("Ctrl+Shift+S", "Show / hide the Scrambles (your scratch pile)"),
        new("Ctrl+V", "Paste images / files into the current entry"),
        new("Alt+← / Alt+→", "Back / forward"),
        new("Ctrl+\\", "Toggle the sidebar"),
        new("Ctrl+,", "Settings"),
        new("Ctrl+1…9", "Jump to project 1…9"),
        new("[[", "Link to another entry while typing"),
        new("Ctrl+Click", "Open a [[link]] inside an editor"),
        new("← →  E  Del  I", "Lightbox: browse, edit, discard, info"),
        new("Esc", "Close dialogs and overlays"),
    ];
}
