using System.Text;

namespace BuildLedger.Core;

/// <summary>
/// File-system helpers for the folder database ("Vault"). Relative paths stored in the
/// database always use '/' as separator so the vault can move between machines.
/// </summary>
public static class Vault
{
    public const string Inbox = "_Inbox";
    public const string PromptLibrary = "_Prompt Library";
    public const string Discards = "_Discards";
    public const string ProjectFiles = "_Project Files";
    /// <summary>The global scratch pile, reachable from every page.</summary>
    public const string Scrambles = "_Scrambles";
    /// <summary>The Scrambles' second pile: prompt snippets kept at hand.</summary>
    public const string PromptSnippets = "_Prompt Snippets";

    /// <summary>
    /// Makes a nested folder path ("Scenes/Tavern fight") safe: every segment goes through <see cref="SafeName"/>,
    /// empty segments and "." / ".." are dropped. Returns "" for the top level.
    /// </summary>
    public static string SafeFolderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0 && s != "." && s != "..")
            .Select(s => SafeName(s));
        return string.Join('/', segments);
    }

    /// <summary>True when <paramref name="rel"/> is <paramref name="folder"/> itself or lies inside it ('/' paths, case-insensitive).</summary>
    public static bool IsInFolder(string rel, string folder)
    {
        if (folder.Length == 0) return true;
        rel = rel.Replace('\\', '/');
        return rel.Equals(folder, StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);
    }

    static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // Characters that are invalid in Windows file names (also used on other OSes so a vault stays portable).
    static readonly char[] InvalidChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>Makes a string safe to use as a file or folder name.</summary>
    public static string SafeName(string? name, int maxLength = 64)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Untitled";
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (ch < 32 || Array.IndexOf(InvalidChars, ch) >= 0) sb.Append('_');
            else sb.Append(ch);
        }
        var s = TextUtil.CollapseWhitespace(sb.ToString());
        if (s.Length > maxLength) s = s[..maxLength];
        s = s.Trim().TrimEnd('.', ' ');
        if (s.Length == 0 || s.All(c => c == '_' || c == '.')) s = "Untitled";
        var stem = s.Split('.')[0];
        if (ReservedNames.Contains(stem)) s = "_" + s;
        return s;
    }

    /// <summary>Returns a folder name that does not exist yet in <paramref name="parentDir"/>.</summary>
    /// <param name="allowSameAs">A full path that may be reused (the folder being renamed).</param>
    public static string UniqueDirectoryName(string parentDir, string name, string? allowSameAs = null)
    {
        var candidate = name;
        int i = 2;
        while (true)
        {
            var full = Path.Combine(parentDir, candidate);
            bool taken = Directory.Exists(full) || File.Exists(full);
            if (!taken) return candidate;
            if (allowSameAs != null && PathsEqual(full, allowSameAs)) return candidate;
            candidate = $"{name} ({i++})";
        }
    }

    /// <summary>Returns a file name that does not exist yet in <paramref name="dir"/>.</summary>
    public static string UniqueFileName(string dir, string fileName, string? allowSameAs = null)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var candidate = fileName;
        int i = 2;
        while (true)
        {
            var full = Path.Combine(dir, candidate);
            bool taken = File.Exists(full) || Directory.Exists(full);
            if (!taken) return candidate;
            if (allowSameAs != null && PathsEqual(full, allowSameAs)) return candidate;
            candidate = $"{stem} ({i++}){ext}";
        }
    }

    public static bool PathsEqual(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>Moves a directory, supporting case-only renames on Windows.</summary>
    public static void MoveDirectory(string from, string to)
    {
        var fullFrom = Path.GetFullPath(from).TrimEnd('\\', '/');
        var fullTo = Path.GetFullPath(to).TrimEnd('\\', '/');
        if (string.Equals(fullFrom, fullTo, StringComparison.Ordinal)) return;

        var parent = Path.GetDirectoryName(fullTo);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        if (!Directory.Exists(fullFrom))
        {
            Directory.CreateDirectory(fullTo);
            return;
        }

        if (string.Equals(fullFrom, fullTo, StringComparison.OrdinalIgnoreCase))
        {
            // Case-only rename: go through a temporary name.
            var temp = fullFrom + "~" + Guid.NewGuid().ToString("N")[..6];
            Directory.Move(fullFrom, temp);
            Directory.Move(temp, fullTo);
            return;
        }

        Directory.Move(fullFrom, fullTo);
    }

    public static void MoveFile(string from, string to)
    {
        if (PathsEqual(from, to) && string.Equals(from, to, StringComparison.Ordinal)) return;
        var parent = Path.GetDirectoryName(to);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        if (!File.Exists(from)) return;
        if (PathsEqual(from, to))
        {
            var temp = to + "~" + Guid.NewGuid().ToString("N")[..6];
            File.Move(from, temp);
            File.Move(temp, to);
            return;
        }
        File.Move(from, to);
    }

    /// <summary>Joins relative segments with '/'. Empty segments are skipped.</summary>
    public static string JoinRel(params string?[] parts) =>
        string.Join('/', parts.Where(p => !string.IsNullOrEmpty(p)).Select(p => p!.Trim('/', '\\').Replace('\\', '/')));

    /// <summary>Converts a stored relative path to the native separator.</summary>
    public static string Native(string rel) => rel.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);

    public static string ToRel(string root, string fullPath) =>
        Path.GetRelativePath(root, fullPath).Replace('\\', '/');

    public static string LastSegment(string rel)
    {
        var trimmed = rel.TrimEnd('/', '\\');
        int i = trimmed.LastIndexOfAny(['/', '\\']);
        return i < 0 ? trimmed : trimmed[(i + 1)..];
    }

    public static string ReplaceLastSegment(string rel, string newName)
    {
        var trimmed = rel.TrimEnd('/', '\\');
        int i = trimmed.LastIndexOfAny(['/', '\\']);
        return i < 0 ? newName : trimmed[..(i + 1)].Replace('\\', '/') + newName;
    }

    public static void TryDeleteEmptyDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
