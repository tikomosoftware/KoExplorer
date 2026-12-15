using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KoExplorer.Models;

namespace KoExplorer.Services;

/// <summary>
/// 画像読み込みサービスのインターフェース
/// </summary>
public interface IImageLoaderService
{
    /// <summary>
    /// 画像を読み込む
    /// </summary>
    Task<BitmapSource?> LoadImageAsync(string filePath);

    /// <summary>
    /// 画像情報を取得
    /// </summary>
    Task<ImageFileInfo?> GetImageInfoAsync(string filePath);

    /// <summary>
    /// サポートされている拡張子かチェック
    /// </summary>
    bool IsSupportedFormat(string filePath);
}

/// <summary>
/// 画像読み込みサービス
/// </summary>
public class ImageLoaderService : IImageLoaderService
{
    private const long CacheLimitBytes = 96L * 1024 * 1024;
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _cacheOrder = new();
    private long _cacheBytes;
    private sealed record CacheEntry(string Path, long ModifiedTicks, long FileSize, long Bytes, BitmapSource Image);

    private static readonly string[] SupportedExtensions = 
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tiff", ".tif", ".ico", ".svg"
    };

    /// <summary>
    /// 画像を読み込む
    /// </summary>
    public async Task<BitmapSource?> LoadImageAsync(string filePath)
    {
        try
        {
            return await Task.Run(() =>
            {
                var fileInfo = new FileInfo(filePath);
                if (!fileInfo.Exists) return null;
                var modifiedTicks = fileInfo.LastWriteTimeUtc.Ticks;
                var fileSize = fileInfo.Length;
                lock (_cacheLock)
                {
                    if (_cache.TryGetValue(filePath, out var entry))
                    {
                        if (entry.Value.ModifiedTicks == modifiedTicks && entry.Value.FileSize == fileSize)
                        {
                            _cacheOrder.Remove(entry);
                            _cacheOrder.AddFirst(entry);
                            return entry.Value.Image;
                        }
                        RemoveCached(entry);
                    }
                }

                var extension = Path.GetExtension(filePath).ToLowerInvariant();
                var image = extension == ".svg" ? LoadSvgImage(filePath) : LoadBitmapImage(filePath);
                if (image == null) return null;

                // 読み込み中に更新されたファイルはキャッシュしない。
                fileInfo.Refresh();
                if (fileInfo.Exists && fileInfo.LastWriteTimeUtc.Ticks == modifiedTicks && fileInfo.Length == fileSize)
                {
                    var bytesPerPixel = Math.Max(4L, (image.Format.BitsPerPixel + 7L) / 8L);
                    var bytes = (long)image.PixelWidth * image.PixelHeight * bytesPerPixel;
                    if (bytes > 0 && bytes <= CacheLimitBytes)
                    {
                        lock (_cacheLock)
                        {
                            if (_cache.TryGetValue(filePath, out var previous)) RemoveCached(previous);
                            while (_cacheBytes + bytes > CacheLimitBytes && _cacheOrder.Last is { } oldest)
                                RemoveCached(oldest);
                            var entry = _cacheOrder.AddFirst(new CacheEntry(filePath, modifiedTicks, fileSize, bytes, image));
                            _cache.Add(filePath, entry);
                            _cacheBytes += bytes;
                        }
                    }
                }
                return image;
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"画像読み込みエラー: {filePath}, {ex.Message}");
            return null;
        }
    }

    private void RemoveCached(LinkedListNode<CacheEntry> entry)
    {
        _cache.Remove(entry.Value.Path);
        _cacheOrder.Remove(entry);
        _cacheBytes -= entry.Value.Bytes;
    }

    /// <summary>
    /// ビットマップ画像を読み込む
    /// </summary>
    private BitmapSource? LoadBitmapImage(string filePath)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// SVG画像を読み込む
    /// </summary>
    private BitmapSource? LoadSvgImage(string filePath)
    {
        try
        {
            // SVG読み込みはSkiaSharpを使用
            // ここでは簡易実装としてBitmapImageを返す
            // 実際の実装ではSvg.Skiaを使用
            return LoadBitmapImage(filePath);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 画像情報を取得
    /// </summary>
    public async Task<ImageFileInfo?> GetImageInfoAsync(string filePath)
    {
        try
        {
            return await Task.Run(() =>
            {
                var fileInfo = new FileInfo(filePath);
                if (!fileInfo.Exists)
                    return null;

                var imageInfo = new ImageFileInfo
                {
                    FilePath = filePath,
                    FileName = fileInfo.Name,
                    FileSize = fileInfo.Length,
                    Format = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant(),
                    ModifiedDate = fileInfo.LastWriteTime,
                    CreatedDate = fileInfo.CreationTime
                };

                // 画像サイズを取得
                try
                {
                    using var stream = File.OpenRead(filePath);
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    if (decoder.Frames.Count > 0)
                    {
                        var frame = decoder.Frames[0];
                        imageInfo.Width = frame.PixelWidth;
                        imageInfo.Height = frame.PixelHeight;
                    }
                }
                catch
                {
                    // サイズ取得失敗時はデフォルト値
                    imageInfo.Width = 0;
                    imageInfo.Height = 0;
                }

                return imageInfo;
            });
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// サポートされている拡張子かチェック
    /// </summary>
    public bool IsSupportedFormat(string filePath)
    {
        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        return SupportedExtensions.Contains(extension);
    }
}
