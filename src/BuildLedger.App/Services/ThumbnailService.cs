using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;
using BuildLedger.Core;

namespace BuildLedger.App.Services;

/// <summary>
/// Asynchronous thumbnail loader with an in-memory LRU and a disk cache (Data\Cache\Thumbs) so large
/// artwork only gets decoded once.
/// </summary>
public sealed class ThumbnailService
{
    readonly string _cacheDir;
    readonly SemaphoreSlim _gate = new(Math.Clamp(Environment.ProcessorCount - 1, 2, 6));
    readonly object _lock = new();
    readonly Dictionary<string, LinkedListNode<(string Key, BitmapSource Bmp)>> _map = new();
    readonly LinkedList<(string Key, BitmapSource Bmp)> _lru = new();
    readonly Dictionary<string, Task<BitmapSource?>> _inflight = new();
    const int Capacity = 700;

    public ThumbnailService(string cacheDir)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(cacheDir);
    }

    static string KeyFor(string path, int size, FileInfo fi) =>
        $"{path.ToLowerInvariant()}|{size}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}";

    public BitmapSource? TryGetCached(string path, int size)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return null;
            lock (_lock)
            {
                if (_map.TryGetValue(KeyFor(path, size, fi), out var node))
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                    return node.Value.Bmp;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    public Task<BitmapSource?> GetAsync(string? path, int size)
    {
        if (string.IsNullOrEmpty(path)) return Task.FromResult<BitmapSource?>(null);
        FileInfo fi;
        try
        {
            fi = new FileInfo(path);
            if (!fi.Exists) return Task.FromResult<BitmapSource?>(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Task.FromResult<BitmapSource?>(null);
        }

        var key = KeyFor(path, size, fi);
        lock (_lock)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return Task.FromResult<BitmapSource?>(node.Value.Bmp);
            }
            if (_inflight.TryGetValue(key, out var running)) return running;
            var task = LoadAsync(path, size, key, fi);
            _inflight[key] = task;
            return task;
        }
    }

    async Task<BitmapSource?> LoadAsync(string path, int size, string key, FileInfo fi)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var bmp = await Task.Run(() => LoadCore(path, size, key, fi)).ConfigureAwait(false);
            lock (_lock)
            {
                if (bmp != null && !_map.ContainsKey(key))
                {
                    var node = _lru.AddFirst((key, bmp));
                    _map[key] = node;
                    while (_lru.Count > Capacity)
                    {
                        var last = _lru.Last!;
                        _lru.RemoveLast();
                        _map.Remove(last.Value.Key);
                    }
                }
            }
            return bmp;
        }
        finally
        {
            _gate.Release();
            lock (_lock) _inflight.Remove(key);
        }
    }

    BitmapSource? LoadCore(string path, int size, string key, FileInfo fi)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)));
        var cachePath = Path.Combine(_cacheDir, hash[..2], hash + ".png");
        if (File.Exists(cachePath))
        {
            var cached = ImageIO.Load(cachePath);
            if (cached != null) return cached;
        }

        var bmp = ImageIO.Load(path, size);
        if (bmp == null) return null;

        // Only worth caching when decoding the original is expensive.
        if (fi.Length > 256 * 1024)
        {
            try { ImageIO.Save(bmp, cachePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
            {
                Log.Warn($"Thumbnail cache write failed: {ex.Message}");
            }
        }
        return bmp;
    }

    public void ClearMemory()
    {
        lock (_lock)
        {
            _map.Clear();
            _lru.Clear();
        }
    }

    public long DiskCacheSize()
    {
        try
        {
            return Directory.Exists(_cacheDir)
                ? new DirectoryInfo(_cacheDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    public void ClearDisk()
    {
        ClearMemory();
        try
        {
            if (Directory.Exists(_cacheDir)) Directory.Delete(_cacheDir, true);
            Directory.CreateDirectory(_cacheDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not clear thumbnail cache: {ex.Message}");
        }
    }
}
