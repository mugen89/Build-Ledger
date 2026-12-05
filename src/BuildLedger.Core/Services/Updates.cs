using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace BuildLedger.Core;

/// <summary>A published release that is newer than the running app.</summary>
/// <param name="AssetName">The download that fits this build (null when the release has none, e.g. still uploading).</param>
/// <param name="ChecksumsUrl">The release's SHA256SUMS.txt, when it has one; the download is verified against it.</param>
public sealed record UpdateInfo(
    Version Version,
    string Tag,
    string Title,
    string Notes,
    string PageUrl,
    string? AssetName,
    string? DownloadUrl,
    long Size,
    string? ChecksumsUrl)
{
    public string VersionText => Version.ToString(3);
    public bool CanDownload => DownloadUrl != null;
}

/// <summary>Pure helpers for reading GitHub releases and comparing versions (no network).</summary>
public static class Updates
{
    public const string ChecksumsAsset = "SHA256SUMS.txt";

    /// <summary>Release notes end their "what changed" part here; the install help after it is for the web page only.</summary>
    public const string NotesEndMarker = "<!-- end of changes -->";

    public sealed record ReleaseAsset(string Name, string Url, long Size);

    public sealed record Release(string Tag, string Title, string Notes, string PageUrl, bool Draft, bool Prerelease, IReadOnlyList<ReleaseAsset> Assets);

    /// <summary>Reads the JSON of <c>GET /repos/{owner}/{repo}/releases/latest</c>.</summary>
    public static Release ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) throw new JsonException("Expected a release object.");
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

        var assets = new List<ReleaseAsset>();
        if (r.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in list.EnumerateArray())
            {
                long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                assets.Add(new ReleaseAsset(Str(a, "name"), Str(a, "browser_download_url"), size));
            }
        }
        var tag = Str(r, "tag_name");
        var title = Str(r, "name");
        return new Release(tag, string.IsNullOrWhiteSpace(title) ? tag : title, Str(r, "body").Replace("\r\n", "\n"), Str(r, "html_url"),
            Bool(r, "draft"), Bool(r, "prerelease"), assets);
    }

    /// <summary>"v1.2.3", "1.2" or "v1.2.3-beta.1" → 1.2.3 (a pre-release suffix is ignored).</summary>
    public static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var t = tag.Trim().TrimStart('v', 'V');
        int cut = t.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) t = t[..cut];
        if (!Version.TryParse(t.Contains('.') ? t : t + ".0", out var v)) return false;
        version = Normalize(v);
        return true;
    }

    /// <summary>Major.Minor.Patch with missing parts as 0, so 1.2 == 1.2.0 == 1.2.0.0.</summary>
    public static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    /// <summary>Reads <c>sha256sum</c> style lines ("hash  name" or "hash *name") into name → lowercase hash.</summary>
    public static Dictionary<string, string> ParseChecksums(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('﻿');
            var parts = line.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || parts[0].Length != 64 || !parts[0].All(Uri.IsHexDigit)) continue;
            map[parts[1].Trim().TrimStart('*')] = parts[0].ToLowerInvariant();
        }
        return map;
    }

    public static string Sha256Of(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>Turns a release into an <see cref="UpdateInfo"/> when it is newer than <paramref name="current"/>.</summary>
    public static UpdateInfo? ToUpdate(Release release, Version current, string assetName)
    {
        if (release.Draft || release.Prerelease) return null;
        if (!TryParseVersion(release.Tag, out var version) || !IsNewer(version, current)) return null;
        var asset = release.Assets.FirstOrDefault(a => a.Name.Equals(assetName, StringComparison.OrdinalIgnoreCase) && a.Url.Length > 0);
        var sums = release.Assets.FirstOrDefault(a => a.Name.Equals(ChecksumsAsset, StringComparison.OrdinalIgnoreCase) && a.Url.Length > 0);
        var notes = release.Notes;
        int cut = notes.IndexOf(NotesEndMarker, StringComparison.Ordinal);
        if (cut >= 0) notes = notes[..cut].TrimEnd();
        return new UpdateInfo(version, release.Tag, release.Title, notes, release.PageUrl,
            asset?.Name, asset?.Url, asset?.Size ?? 0, sums?.Url);
    }
}

/// <summary>Finds and downloads new versions published as GitHub releases.</summary>
/// <param name="apiBase">GitHub's API by default; a local feed with the same layout can stand in for testing.</param>
public sealed class UpdateClient(HttpClient http, string owner, string repo, string? apiBase = null)
{
    public string ReleasesPage => $"https://github.com/{owner}/{repo}/releases";
    public string ReleasePage(string tag) => $"{ReleasesPage}/tag/{Uri.EscapeDataString(tag)}";
    string LatestApi => $"{(string.IsNullOrWhiteSpace(apiBase) ? "https://api.github.com" : apiBase.TrimEnd('/'))}/repos/{owner}/{repo}/releases/latest";

    /// <summary>The newest release when it is newer than <paramref name="current"/>; null when up to date or nothing is published yet.</summary>
    public async Task<UpdateInfo?> FindUpdateAsync(Version current, string assetName, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestApi);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null; // nothing released yet
        if (resp.StatusCode == HttpStatusCode.Forbidden || (int)resp.StatusCode == 429)
            throw new HttpRequestException("GitHub is limiting update checks right now. Try again in an hour.");
        resp.EnsureSuccessStatusCode();
        var release = Updates.ParseRelease(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return Updates.ToUpdate(release, current, assetName);
    }

    /// <summary>
    /// Downloads the update to <paramref name="destination"/> and checks it: the size GitHub reported, the SHA-256 from
    /// the release's SHA256SUMS.txt (when it has one) and that it is a Windows program. Nothing is left behind
    /// at <paramref name="destination"/> unless every check passed.
    /// </summary>
    public async Task DownloadAsync(UpdateInfo info, string destination, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (info.DownloadUrl == null || info.AssetName == null) throw new InvalidOperationException("This release has no download for this build.");

        string? expectedHash = null;
        if (info.ChecksumsUrl != null)
        {
            var sums = Updates.ParseChecksums(await http.GetStringAsync(info.ChecksumsUrl, ct).ConfigureAwait(false));
            if (!sums.TryGetValue(info.AssetName, out expectedHash))
                throw new InvalidDataException($"The release's {Updates.ChecksumsAsset} doesn't list {info.AssetName}.");
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(destination));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var part = destination + ".part";
        try
        {
            using (var resp = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? info.Size;
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(part);
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    if (total > 0) progress?.Report(Math.Min(1, (double)done / total));
                }
            }

            var length = new FileInfo(part).Length;
            if (info.Size > 0 && length != info.Size)
                throw new InvalidDataException($"The download is incomplete ({length:N0} of {info.Size:N0} bytes).");
            using (var fs = File.OpenRead(part))
            {
                if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') throw new InvalidDataException("The download is not a Windows program.");
            }
            if (expectedHash != null && !string.Equals(Updates.Sha256Of(part), expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download doesn't match the release's checksum.");

            File.Move(part, destination, overwrite: true);
            progress?.Report(1);
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
        }
    }
}

/// <summary>
/// File steps of a self-update. Windows lets a running exe be renamed (not deleted), so the update renames
/// <c>BuildLedger.exe</c> to <c>BuildLedger.exe.old</c>, moves the verified download into its place and restarts;
/// the new process removes the leftovers once the old one has exited.
/// </summary>
public static class SelfUpdate
{
    /// <summary>Where the download waits next to the exe (same folder, so the final move is a rename).</summary>
    public static string StagingPath(string exe) => exe + ".new";

    /// <summary>Puts <paramref name="newExe"/> in place of <paramref name="exe"/>. Returns where the old exe went. Rolls back on failure.</summary>
    public static string Swap(string exe, string newExe)
    {
        if (!File.Exists(newExe)) throw new FileNotFoundException("The downloaded update is missing.", newExe);
        var old = exe + ".old";
        TryDelete(old);
        if (File.Exists(old)) old = $"{exe}.{DateTime.Now:yyyyMMddHHmmss}.old"; // the previous one is still in use
        File.Move(exe, old);
        try
        {
            File.Move(newExe, exe);
        }
        catch
        {
            File.Move(old, exe);
            throw;
        }
        return old;
    }

    /// <summary>Removes old exes and unfinished downloads from earlier updates. Returns how many files were removed.</summary>
    public static int Cleanup(string exe)
    {
        var dir = Path.GetDirectoryName(exe);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
        var name = Path.GetFileName(exe);
        int removed = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, name + ".*"))
            {
                var suffix = Path.GetFileName(f)[name.Length..];
                bool leftover = suffix.EndsWith(".old", StringComparison.OrdinalIgnoreCase)
                    || suffix.Equals(".new", StringComparison.OrdinalIgnoreCase)
                    || suffix.Equals(".new.part", StringComparison.OrdinalIgnoreCase);
                if (leftover && TryDelete(f)) removed++;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return removed;
    }

    /// <summary>True when the exe's folder accepts new files (not the case under Program Files).</summary>
    public static bool CanWriteNextTo(string exe)
    {
        try
        {
            var probe = Path.Combine(Path.GetDirectoryName(exe)!, $".update_probe_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static bool TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
