using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KoExplorer.Services;

/// <summary>
/// サムネイル生成サービスのインターフェース
/// </summary>
public interface IThumbnailService
{
    /// <summary>
    /// サムネイルを生成
    /// </summary>
    Task<ImageSource?> GenerateThumbnailAsync(string filePath, int size, long modifiedTicks, long fileSize);

    /// <summary>
    /// サムネイルキャッシュをクリア
    /// </summary>
    void ClearCache();
}

/// <summary>
/// サムネイル生成サービス
/// </summary>
public class ThumbnailService : IThumbnailService
{
    private const int CacheCapacity = 256;
    private readonly object _cacheLock = new();
    private readonly Dictionary<(string Path, int Size, long ModifiedTicks, long FileSize), LinkedListNode<CacheEntry>> _cache = new();
    private readonly LinkedList<CacheEntry> _cacheOrder = new();
    private readonly SemaphoreSlim _semaphore = new(4); // 同時生成数を制限
    private sealed record CacheEntry((string Path, int Size, long ModifiedTicks, long FileSize) Key, ImageSource Image);

    private static readonly string[] ImageExtensions = 
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tiff", ".tif", ".ico"
    };

    /// <summary>
    /// サムネイルを生成
    /// </summary>
    public async Task<ImageSource?> GenerateThumbnailAsync(string filePath, int size, long modifiedTicks, long fileSize)
    {
        var cacheKey = (filePath, size, modifiedTicks, fileSize);

        // キャッシュチェック
        if (TryGetCached(cacheKey, out var cachedImage))
            return cachedImage;

        await _semaphore.WaitAsync();
        try
        {
            // ダブルチェック
            if (TryGetCached(cacheKey, out cachedImage))
                return cachedImage;

            var thumbnail = await Task.Run(() => GenerateThumbnail(filePath, size));
            if (thumbnail != null)
            {
                lock (_cacheLock)
                {
                    if (!_cache.ContainsKey(cacheKey))
                    {
                        var entry = _cacheOrder.AddFirst(new CacheEntry(cacheKey, thumbnail));
                        _cache.Add(cacheKey, entry);
                        if (_cache.Count > CacheCapacity)
                        {
                            var oldest = _cacheOrder.Last!;
                            _cache.Remove(oldest.Value.Key);
                            _cacheOrder.RemoveLast();
                        }
                    }
                }
            }

            return thumbnail;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private bool TryGetCached((string Path, int Size, long ModifiedTicks, long FileSize) key, out ImageSource? image)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var entry))
            {
                _cacheOrder.Remove(entry);
                _cacheOrder.AddFirst(entry);
                image = entry.Value.Image;
                return true;
            }
        }
        image = null;
        return false;
    }

    /// <summary>
    /// サムネイル生成（同期版）
    /// </summary>
    private ImageSource? GenerateThumbnail(string filePath, int size)
    {
        try
        {
            var extension = Path.GetExtension(filePath).ToLowerInvariant();

            // 画像ファイルの場合は実際のサムネイルを生成
            if (ImageExtensions.Contains(extension))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = size;
                bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            else
            {
                // 画像以外のファイルはアイコンを生成
                return GenerateFileIcon(extension, size);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"サムネイル生成エラー: {filePath}, {ex.Message}");
            return GenerateFileIcon(Path.GetExtension(filePath).ToLowerInvariant(), size);
        }
    }

    /// <summary>
    /// ファイル拡張子に応じたアイコンを生成
    /// </summary>
    private ImageSource? GenerateFileIcon(string extension, int size)
    {
        try
        {
            var emoji = GetFileEmoji(extension);
            var visual = new System.Windows.Media.DrawingVisual();
            
            using (var context = visual.RenderOpen())
            {
                // 背景
                context.DrawRectangle(
                    new SolidColorBrush(Color.FromRgb(240, 240, 240)),
                    null,
                    new System.Windows.Rect(0, 0, size, size));

                // 絵文字またはテキスト
                var text = new System.Windows.Media.FormattedText(
                    emoji,
                    System.Globalization.CultureInfo.CurrentCulture,
                    System.Windows.FlowDirection.LeftToRight,
                    new System.Windows.Media.Typeface("Segoe UI Emoji"),
                    size * 0.5,
                    System.Windows.Media.Brushes.Black,
                    96);

                context.DrawText(text, new System.Windows.Point(
                    (size - text.Width) / 2,
                    (size - text.Height) / 2));

                // 拡張子テキスト
                if (!string.IsNullOrEmpty(extension))
                {
                    var extText = new System.Windows.Media.FormattedText(
                        extension.TrimStart('.').ToUpper(),
                        System.Globalization.CultureInfo.CurrentCulture,
                        System.Windows.FlowDirection.LeftToRight,
                        new System.Windows.Media.Typeface("Segoe UI"),
                        size * 0.15,
                        System.Windows.Media.Brushes.Gray,
                        96);

                    context.DrawText(extText, new System.Windows.Point(
                        (size - extText.Width) / 2,
                        size * 0.75));
                }
            }

            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// ファイル拡張子に応じた絵文字を取得
    /// </summary>
    private string GetFileEmoji(string extension)
    {
        return extension switch
        {
            ".txt" => "📄",
            ".pdf" => "📕",
            ".doc" or ".docx" => "📘",
            ".xls" or ".xlsx" => "📗",
            ".ppt" or ".pptx" => "📙",
            ".zip" or ".rar" or ".7z" => "📦",
            ".mp3" or ".wav" or ".flac" => "🎵",
            ".mp4" or ".avi" or ".mkv" => "🎬",
            ".exe" => "⚙️",
            ".html" or ".htm" => "🌐",
            ".css" => "🎨",
            ".js" or ".ts" => "📜",
            ".json" => "📋",
            ".xml" => "📰",
            ".cs" => "💻",
            ".py" => "🐍",
            ".java" => "☕",
            ".cpp" or ".c" or ".h" => "🔧",
            _ => "📄"
        };
    }

    /// <summary>
    /// サムネイルキャッシュをクリア
    /// </summary>
    public void ClearCache()
    {
        lock (_cacheLock)
        {
            _cache.Clear();
            _cacheOrder.Clear();
        }
    }
}
