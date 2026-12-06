using System.Text.Json;

namespace BuildLedger.Core;

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>User preferences stored in Data\settings.json.</summary>
public sealed class AppSettings
{
    // Appearance
    public string ThemeId { get; set; } = "verdant";
    public string? AccentOverride { get; set; }
    public double UiScale { get; set; } = 1.0;
    public string EditorFont { get; set; } = "Segoe UI";
    public double EditorFontSize { get; set; } = 14;
    public bool SidebarCollapsed { get; set; }
    public bool EntrySidePanel { get; set; } = true;
    public double GalleryThumbSize { get; set; } = 168;
    public bool ShowCaptions { get; set; } = true;
    /// <summary>The Scrambles drawer on the right of the window.</summary>
    public bool ScramblesOpen { get; set; }
    /// <summary>The pull-out tray of a board (entries, images and cards to drag onto it).</summary>
    public bool BoardTrayOpen { get; set; } = true;
    /// <summary>The brainstorm panel of the Story tab.</summary>
    public bool StoryBrainstormOpen { get; set; } = true;
    /// <summary>"outline" or "flow": how the Story tab shows the outline.</summary>
    public string StoryView { get; set; } = "outline";
    /// <summary>Frame shape of storyboard panels ("16:9", "2.39:1", …).</summary>
    public string StoryboardAspect { get; set; } = "16:9";
    /// <summary>Width of a storyboard panel card in pixels.</summary>
    public double StoryboardPanelWidth { get; set; } = 300;
    public bool AnimaticCaptions { get; set; } = true;
    /// <summary>After renaming an entry, offer to rename plain-text mentions too.</summary>
    public bool ReviewRenameReferences { get; set; } = true;
    /// <summary>
    /// Quiet deleting: no "are you sure?" for deletes that can be undone and no "Deleted…" notes.
    /// Ctrl+Z still brings back the last thing deleted.
    /// </summary>
    public bool QuietDeletes { get; set; }
    /// <summary>Folded sections of the Scrambles ("*" = Unsorted).</summary>
    public List<string> CollapsedScrapSections { get; set; } = [];
    /// <summary>The pile the Scrambles drawer shows: "" (scraps) or "prompts" (prompt snippets).</summary>
    public string ScramblesPile { get; set; } = "";
    /// <summary>Folded sections of the prompt snippets ("*" = Unsorted).</summary>
    public List<string> CollapsedPromptSections { get; set; } = [];
    /// <summary>How the Scrambles library page sorts each pile ("order", "newest", "name", "used", "lastused").</summary>
    public string ScrapsLibrarySort { get; set; } = "order";
    public string PromptsLibrarySort { get; set; } = "order";
    /// <summary>Reference windows (pictures pulled out of the app) stay on top of other windows.</summary>
    public bool ReferenceOnTop { get; set; } = true;
    /// <summary>Reference windows show a strip of the other pictures to switch between.</summary>
    public bool ReferenceStrip { get; set; } = true;
    /// <summary>Where the last reference window was (new ones open there).</summary>
    public WindowPlacement? ReferenceWindow { get; set; }

    // Identity & formats (used by stamps and file naming)
    public string UserName { get; set; } = Environment.UserName;
    public string DateFormat { get; set; } = "yyyy-MM-dd";
    public string TimeFormat { get; set; } = "HH:mm";

    // Files
    /// <summary>Template for imported file names, e.g. "{entry}_{n:000}". "{original}" keeps the original name.</summary>
    public string ImportNamePattern { get; set; } = "{original}";
    public bool WriteMarkdownMirror { get; set; } = true;

    // Safety
    public bool AutoBackupOnStart { get; set; } = true;
    public int BackupsToKeep { get; set; } = 10;
    public int RevisionIntervalMinutes { get; set; } = 10;
    public bool ConfirmPermanentDelete { get; set; } = true;

    // Updates
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Unix ms of the last automatic update check.</summary>
    public long LastUpdateCheck { get; set; }
    /// <summary>A version the user chose to skip ("1.4.0"); not offered again automatically.</summary>
    public string? SkippedVersion { get; set; }
    /// <summary>The version that last ran with this data; used to say "updated to …" once after an update.</summary>
    public string? LastRunVersion { get; set; }

    // Session
    public WindowPlacement? Window { get; set; }
    public string? LastPage { get; set; }
}

public static class SettingsStore
{
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            var json = File.ReadAllText(path);
            var s = JsonSerializer.Deserialize<AppSettings>(json, Json.Indented) ?? new AppSettings();
            Sanitize(s);
            return s;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the broken file for inspection and start with defaults.
            try { File.Copy(path, path + ".broken", overwrite: true); } catch { /* ignore */ }
            Log.Warn($"Settings could not be read, defaults used: {ex.Message}");
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json.Indented));
        File.Move(temp, path, overwrite: true);
    }

    static void Sanitize(AppSettings s)
    {
        s.UiScale = Math.Clamp(s.UiScale <= 0 ? 1 : s.UiScale, 0.7, 1.8);
        s.EditorFontSize = Math.Clamp(s.EditorFontSize <= 0 ? 14 : s.EditorFontSize, 9, 32);
        s.GalleryThumbSize = Math.Clamp(s.GalleryThumbSize <= 0 ? 168 : s.GalleryThumbSize, 96, 360);
        s.BackupsToKeep = Math.Clamp(s.BackupsToKeep, 1, 200);
        s.RevisionIntervalMinutes = Math.Clamp(s.RevisionIntervalMinutes, 1, 24 * 60);
        if (string.IsNullOrWhiteSpace(s.DateFormat)) s.DateFormat = "yyyy-MM-dd";
        if (string.IsNullOrWhiteSpace(s.TimeFormat)) s.TimeFormat = "HH:mm";
        if (string.IsNullOrWhiteSpace(s.ImportNamePattern)) s.ImportNamePattern = "{original}";
        if (string.IsNullOrWhiteSpace(s.ThemeId)) s.ThemeId = "verdant";
        if (string.IsNullOrWhiteSpace(s.EditorFont)) s.EditorFont = "Segoe UI";
        s.UserName ??= Environment.UserName;
        s.ScramblesPile = Models.ScrapPiles.Normalize(s.ScramblesPile);
        s.CollapsedScrapSections ??= [];
        s.CollapsedPromptSections ??= [];
        if (string.IsNullOrWhiteSpace(s.ScrapsLibrarySort)) s.ScrapsLibrarySort = "order";
        if (string.IsNullOrWhiteSpace(s.PromptsLibrarySort)) s.PromptsLibrarySort = "order";
    }
}
