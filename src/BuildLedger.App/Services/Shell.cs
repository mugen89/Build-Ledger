using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using BuildLedger.Core;
using BuildLedger.Core.Models;

namespace BuildLedger.App.Services;

/// <summary>Explorer / shell integration.</summary>
public static partial class Shell
{
    public static void Open(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                AppServices.Toasts.Warn("That file no longer exists.");
                return;
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            AppServices.Toasts.Error($"Could not open: {ex.Message}");
        }
    }

    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppServices.Toasts.Error($"Could not open link: {ex.Message}");
        }
    }

    /// <summary>Opens Explorer with the file selected (or the folder opened).</summary>
    public static void Reveal(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
            else if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false });
            else
            {
                var parent = Path.GetDirectoryName(path);
                if (parent != null && Directory.Exists(parent)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{parent}\"") { UseShellExecute = false });
                else AppServices.Toasts.Warn("That location no longer exists.");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppServices.Toasts.Error($"Could not open Explorer: {ex.Message}");
        }
    }

    // ---- recycle bin ------------------------------------------------------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    const uint FO_DELETE = 3;
    const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

    /// <summary>Sends a file or folder to the Windows Recycle Bin; falls back to a plain delete.</summary>
    public static void DeleteToRecycleBin(string path, bool isDirectory)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        try
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = Path.GetFullPath(path) + "\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            };
            int rc = SHFileOperation(ref op);
            if (rc == 0 && !op.fAnyOperationsAborted && !File.Exists(path) && !Directory.Exists(path)) return;
            Log.Warn($"Recycle bin delete returned {rc} for '{path}', deleting directly.");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException)
        {
            Log.Warn($"Recycle bin unavailable: {ex.Message}");
        }
        if (isDirectory && Directory.Exists(path)) Directory.Delete(path, true);
        else if (File.Exists(path)) File.Delete(path);
    }

    // ---- clipboard ----------------------------------------------------------

    public static void CopyText(string? text, string? toast = "Copied to clipboard")
    {
        if (string.IsNullOrEmpty(text)) return;
        for (int i = 0; i < 5; i++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                if (toast != null) AppServices.Toasts.Success(toast);
                return;
            }
            catch (COMException) { Thread.Sleep(40); }
        }
        AppServices.Toasts.Error("The clipboard is busy; try again.");
    }

    public static void CopyImage(string path)
    {
        var bmp = ImageIO.Load(path);
        if (bmp == null) { AppServices.Toasts.Error("Could not read the image."); return; }
        try
        {
            var data = new DataObject();
            data.SetImage(bmp);
            data.SetFileDropList(new StringCollection { path });
            Clipboard.SetDataObject(data, true);
            AppServices.Toasts.Success("Image copied");
        }
        catch (COMException) { AppServices.Toasts.Error("The clipboard is busy; try again."); }
    }

    public static void CopyFiles(IEnumerable<string> paths)
    {
        var list = new StringCollection();
        foreach (var p in paths.Where(File.Exists)) list.Add(p);
        if (list.Count == 0) return;
        try
        {
            Clipboard.SetFileDropList(list);
            AppServices.Toasts.Success(list.Count == 1 ? "File copied" : $"{list.Count} files copied");
        }
        catch (COMException) { AppServices.Toasts.Error("The clipboard is busy; try again."); }
    }

    /// <summary>True when the clipboard holds files or an image that can be imported.</summary>
    public static bool ClipboardHasImportable()
    {
        try { return Clipboard.ContainsFileDropList() || Clipboard.ContainsImage(); }
        catch (COMException) { return false; }
    }

    /// <summary>Returns file paths from the clipboard, saving a bitmap to a temporary PNG when needed.</summary>
    public static IReadOnlyList<string> ReadClipboardFiles()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
                return Clipboard.GetFileDropList().Cast<string>().Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img != null)
                {
                    var fixedImg = FixClipboardAlpha(img);
                    return [ImageIO.SaveToIncoming(fixedImg, $"pasted {DateTime.Now:yyyy-MM-dd HHmmss}")];
                }
            }
        }
        catch (Exception ex) when (ex is COMException or IOException or ExternalException or InvalidOperationException)
        {
            Log.Warn($"Clipboard read failed: {ex.Message}");
        }
        return [];
    }

    /// <summary>Clipboard DIBs often arrive with a zeroed alpha channel; make them opaque.</summary>
    static BitmapSource FixClipboardAlpha(BitmapSource src)
    {
        if (src.Format != System.Windows.Media.PixelFormats.Bgra32 && src.Format != System.Windows.Media.PixelFormats.Pbgra32) return src;
        int stride = src.PixelWidth * 4;
        var px = new byte[stride * src.PixelHeight];
        src.CopyPixels(px, stride, 0);
        bool allZero = true;
        for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { allZero = false; break; }
        if (!allZero) return src;
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        var bmp = BitmapSource.Create(src.PixelWidth, src.PixelHeight, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, stride);
        bmp.Freeze();
        return bmp;
    }

    // ---- drag & drop ----------------------------------------------------------

    public static bool HasDroppableData(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) || ExtractUrl(data) != null || data.GetDataPresent(DataFormats.Bitmap);

    /// <summary>
    /// Resolves dropped data to local files: real files, bitmaps, or images dragged from a browser
    /// (downloaded with a generic client name into the incoming folder).
    /// </summary>
    public static async Task<IReadOnlyList<string>> ResolveDropAsync(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                return files;
            var url = ExtractUrl(data);
            if (url != null)
            {
                var downloaded = await DownloadAsync(url);
                if (downloaded != null) return [downloaded];
            }
            if (data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is BitmapSource bmp)
                return [ImageIO.SaveToIncoming(FixClipboardAlpha(bmp), $"dropped {DateTime.Now:yyyy-MM-dd HHmmss}")];
        }
        catch (Exception ex) when (ex is COMException or IOException or ExternalException or InvalidOperationException)
        {
            Log.Warn($"Drop failed: {ex.Message}");
        }
        return [];
    }

    [GeneratedRegex("<img[^>]+src\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase)]
    private static partial Regex ImgSrc();

    static string? ExtractUrl(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent(DataFormats.Html) && data.GetData(DataFormats.Html) is string html)
            {
                var m = ImgSrc().Match(html);
                if (m.Success && IsHttp(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value))) return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
            }
            foreach (var fmt in new[] { "UniformResourceLocatorW", "UniformResourceLocator", DataFormats.UnicodeText, DataFormats.Text })
            {
                if (!data.GetDataPresent(fmt)) continue;
                var raw = data.GetData(fmt) switch
                {
                    string s => s,
                    MemoryStream ms => fmt.EndsWith('W') ? System.Text.Encoding.Unicode.GetString(ms.ToArray()) : System.Text.Encoding.ASCII.GetString(ms.ToArray()),
                    _ => null,
                };
                raw = raw?.Trim('\0', ' ', '\r', '\n');
                if (raw != null && IsHttp(raw) && !raw.Contains('\n')) return raw;
            }
        }
        catch (Exception ex) when (ex is COMException or OutOfMemoryException or ExternalException) { }
        return null;
    }

    static bool IsHttp(string s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        // Generic client name: no user or machine details are sent.
        c.DefaultRequestHeaders.UserAgent.ParseAdd("BuildLedger/0.1");
        return c;
    }

    static async Task<string?> DownloadAsync(string url)
    {
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode) { AppServices.Toasts.Warn($"Download failed ({(int)resp.StatusCode})."); return null; }
            var media = resp.Content.Headers.ContentType?.MediaType ?? "";
            var len = resp.Content.Headers.ContentLength;
            if (len > 200L * 1024 * 1024) { AppServices.Toasts.Warn("That file is too large to download (200 MB max)."); return null; }

            var name = Path.GetFileName(Uri.UnescapeDataString(new Uri(url).AbsolutePath));
            if (string.IsNullOrWhiteSpace(name)) name = "download";
            var ext = Path.GetExtension(name);
            if (string.IsNullOrEmpty(ext) || ext.Length > 6)
            {
                ext = media switch
                {
                    "image/png" => ".png", "image/jpeg" => ".jpg", "image/webp" => ".webp", "image/gif" => ".gif",
                    "image/bmp" => ".bmp", "image/svg+xml" => ".svg", "image/avif" => ".avif", _ => ".bin",
                };
                name = Path.GetFileNameWithoutExtension(name) + ext;
            }
            if (!media.StartsWith("image/") && !AssetKinds.IsImagePath(name) && ext == ".bin")
            {
                AppServices.Toasts.Warn("The dropped link is not an image or file.");
                return null;
            }
            var dir = AppServices.Paths.IncomingDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, Vault.UniqueFileName(dir, Vault.SafeName(Path.GetFileNameWithoutExtension(name)) + ext));
            await using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                await resp.Content.CopyToAsync(fs);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UriFormatException)
        {
            AppServices.Toasts.Warn($"Could not download the dropped image: {ex.Message}");
            return null;
        }
    }

    /// <summary>Deletes temporary files we created in the incoming folder (after import copied them).</summary>
    public static void CleanupIncoming(IEnumerable<string> paths)
    {
        var dir = AppServices.Paths.IncomingDir;
        foreach (var p in paths)
        {
            try
            {
                if (Vault.PathsEqual(Path.GetDirectoryName(p) ?? "", dir) && File.Exists(p)) File.Delete(p);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
