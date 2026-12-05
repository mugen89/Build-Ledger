using BuildLedger.Core.Models;

namespace BuildLedger.Core;

/// <summary>
/// Folders inside an entry (or a project's files): real sub folders of the vault ("Scenes/Tavern fight"),
/// so they look the same in Explorer and Obsidian. A file's folder is the directory part of its path.
/// </summary>
public sealed partial class Ledger
{
    /// <summary>The directory an owner's files (and folders) live in: the entry folder, or the project's _Project Files.</summary>
    public string FilesRoot(AssetOwner owner) =>
        owner.Entry != null ? EntryDir(owner.Entry) : Path.Combine(OwnerDir(owner), Vault.ProjectFiles);

    /// <summary>Full path of a folder of an owner ("" = the top level).</summary>
    public string FolderPath(AssetOwner owner, string? folder) =>
        Path.Combine(FilesRoot(owner), Vault.Native(Vault.SafeFolderPath(folder)));

    /// <summary>The folders every entry of this kind offers, even before they exist on disk.</summary>
    public static IReadOnlyList<string> DefaultFolders(AssetOwner owner) =>
        owner.Entry != null ? EntryKinds.Get(owner.Entry.Kind).Collections : [];

    /// <summary>
    /// All folders of an owner, parents before children: folders on disk, folders that only exist through
    /// (missing) files, and the kind's default folders.
    /// </summary>
    public IReadOnlyList<FolderInfo> GetFolders(AssetOwner owner, IReadOnlyList<Asset>? assets = null)
    {
        var root = FilesRoot(owner);
        var found = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(root))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
                {
                    var rel = Vault.ToRel(root, dir);
                    if (rel.Split('/').Any(s => s.StartsWith('.'))) continue;
                    found[rel] = true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Could not list folders in {root}: {ex.Message}");
            }
        }
        foreach (var a in assets ?? GetAssets(owner))
            for (var f = a.Folder; f.Length > 0; f = ParentFolder(f))
                found.TryAdd(f, false);
        foreach (var d in DefaultFolders(owner))
            found.TryAdd(Vault.SafeFolderPath(d), false);

        return found
            .OrderBy(kv => kv.Key.Replace('/', '\u0001'), StringComparer.OrdinalIgnoreCase)
            .Select(kv => new FolderInfo(kv.Key, Vault.LastSegment(kv.Key), kv.Key.Count(ch => ch == '/'), kv.Value))
            .ToList();
    }

    public static string ParentFolder(string folder)
    {
        int i = folder.LastIndexOf('/');
        return i < 0 ? "" : folder[..i];
    }

    /// <summary>
    /// Creates a folder inside <paramref name="parent"/> and returns its path. A name with slashes
    /// ("Scenes/Tavern") creates every level; the last level is made unique.
    /// </summary>
    public string CreateFolder(AssetOwner owner, string? parent, string name)
    {
        var sub = Vault.SafeFolderPath(name);
        if (sub.Length == 0) sub = "New folder";
        var full = Vault.JoinRel(Vault.SafeFolderPath(parent), sub);
        var holder = ParentFolder(full);
        var holderDir = FolderPath(owner, holder);
        Directory.CreateDirectory(holderDir);
        var unique = Vault.UniqueDirectoryName(holderDir, Vault.LastSegment(full));
        Directory.CreateDirectory(Path.Combine(holderDir, unique));
        RaiseFolders(owner);
        return Vault.JoinRel(holder, unique);
    }

    /// <summary>Renames a folder (its files follow). Returns the new path.</summary>
    public string RenameFolder(AssetOwner owner, string folder, string newName)
    {
        var path = Vault.SafeFolderPath(folder);
        if (path.Length == 0) throw new InvalidOperationException("The top level cannot be renamed.");
        var parentRel = ParentFolder(path);
        var newPath = MoveFolderTo(owner, path, parentRel, Vault.SafeName(newName));
        RaiseFolders(owner);
        return newPath;
    }

    /// <summary>Moves a folder (with everything inside) into another folder ("" = top level). Returns the new path.</summary>
    public string MoveFolder(AssetOwner owner, string folder, string? newParent)
    {
        var path = Vault.SafeFolderPath(folder);
        var target = Vault.SafeFolderPath(newParent);
        if (path.Length == 0) throw new InvalidOperationException("The top level cannot be moved.");
        if (Vault.IsInFolder(target, path)) throw new InvalidOperationException("A folder cannot be moved into itself.");
        if (string.Equals(ParentFolder(path), target, StringComparison.OrdinalIgnoreCase)) return path;
        var newPath = MoveFolderTo(owner, path, target, Vault.LastSegment(path));
        RaiseFolders(owner);
        return newPath;
    }

    string MoveFolderTo(AssetOwner owner, string path, string parentRel, string name)
    {
        var dir = FolderPath(owner, path);
        var parentDir = FolderPath(owner, parentRel);
        Directory.CreateDirectory(parentDir);
        var unique = Vault.UniqueDirectoryName(parentDir, name, allowSameAs: dir);
        var newPath = Vault.JoinRel(parentRel, unique);
        if (string.Equals(newPath, path, StringComparison.Ordinal)) return path;
        if (Directory.Exists(dir)) Vault.MoveDirectory(dir, Path.Combine(parentDir, unique));
        else Directory.CreateDirectory(Path.Combine(parentDir, unique));
        RewriteFolderPrefix(owner, path, newPath);
        return newPath;
    }

    /// <summary>Points the files of a moved folder (discarded ones too, for restoring) at its new path.</summary>
    void RewriteFolderPrefix(AssetOwner owner, string oldFolder, string newFolder)
    {
        var baseRel = owner.Entry == null ? Vault.ProjectFiles + "/" : "";
        var oldPrefix = baseRel + oldFolder + "/";
        var newPrefix = baseRel + newFolder + "/";
        foreach (var a in GetAssets(owner, includeDiscarded: true))
        {
            var rel = a.FileRel.Replace('\\', '/');
            if (!rel.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            a.FileRel = newPrefix + rel[oldPrefix.Length..];
            a.Collection = a.Folder.Length > 0 ? a.Folder : "Unsorted";
            UpdateAssetRow(a);
        }
        if (owner.Entry != null) WriteMirror(GetEntry(owner.Entry.Id));
    }

    /// <summary>
    /// Deletes a folder: every file inside goes to Discards (restorable to the same place), then the empty
    /// folders are removed. Returns the number of files discarded.
    /// </summary>
    public int DeleteFolder(AssetOwner owner, string folder)
    {
        var path = Vault.SafeFolderPath(folder);
        if (path.Length == 0) throw new InvalidOperationException("The top level cannot be deleted.");
        RescanFolder(owner); // files added in Explorer are discarded too, never just deleted
        var inside = GetAssets(owner).Where(a => Vault.IsInFolder(a.Folder, path)).ToList();
        foreach (var a in inside) DiscardAsset(a.Id, raise: false);

        var dir = FolderPath(owner, path);
        try
        {
            if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).All(IsJunkFile))
                Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Folder {dir} could not be removed: {ex.Message}");
        }
        if (owner.Entry != null) WriteMirror(GetEntry(owner.Entry.Id));
        RaiseFolders(owner);
        if (inside.Count > 0) Raise(ChangeKind.Discards);
        return inside.Count;
    }

    /// <summary>Number of files inside a folder and its sub folders.</summary>
    public static int CountInFolder(IEnumerable<Asset> assets, string folder) =>
        assets.Count(a => !a.IsDiscarded && Vault.IsInFolder(a.Folder, folder));

    void RaiseFolders(AssetOwner owner) =>
        Raise(ChangeKind.Assets, owner.OwnerId, owner.Entry?.ProjectId ?? owner.Project?.Id);
}
