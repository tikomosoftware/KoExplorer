using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KoExplorer.Models;
using KoExplorer.Services;

namespace KoExplorer.ViewModels;

/// <summary>
/// メインビューモデル
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly IImageLoaderService _imageLoader;
    private readonly IThumbnailService _thumbnailService;
    private readonly IFileSystemService _fileSystemService;
    private readonly ISettingsService _settingsService;
    private readonly IFileOpenService _fileOpenService;
    private readonly IClipboardService _clipboardService;
    private readonly IRecycleBinService _recycleBinService;

    private List<string> _imageFiles = new();
    private int _internalImageIndex = -1; // 内部用インデックス（0始まり）
    private AppSettings _settings = new();
    private string _currentFolderPath = string.Empty; // 現在のフォルダパス
    public string RequestedFolderPath { get; private set; } = string.Empty;
    private bool _isUpdatingSelection = false; // 選択更新中フラグ
    private bool _isApplyingSettings;
    private int _folderLoadVersion;
    private int _imageLoadVersion;
    private (string Path, int Version)? _pendingPrefetch;
    private bool _prefetchRunning;
    private Action<IReadOnlyList<ThumbnailItem>>? _prioritizeThumbnails;

    public void PrioritizeVisibleThumbnails(IReadOnlyList<ThumbnailItem> items)
    {
        _prioritizeThumbnails?.Invoke(items);
    }

    /// <summary>現在のフォルダパス（アドレスバー用）</summary>
    [ObservableProperty]
    private string _addressBarPath = string.Empty;
    
    // ビューポートサイズ（ScrollViewerのサイズ）
    private double _viewportWidth = 800.0;
    private double _viewportHeight = 600.0;
    
    // 現在のズームモード（Fit, Width, Height, Manual）
    private string _currentZoomMode = "Manual";
    
    public double ViewportWidth
    {
        get => _viewportWidth;
        set
        {
            if (SetProperty(ref _viewportWidth, value))
            {
                OnViewportSizeChanged();
            }
        }
    }
    
    public double ViewportHeight
    {
        get => _viewportHeight;
        set
        {
            if (SetProperty(ref _viewportHeight, value))
            {
                OnViewportSizeChanged();
            }
        }
    }
    
    /// <summary>
    /// ビューポートサイズ変更時の処理
    /// </summary>
    private void OnViewportSizeChanged()
    {
        // ウィンドウにフィット系のモードの場合は自動的に再計算
        if (_currentZoomMode == "Fit")
        {
            FitToWindow();
        }
        else if (_currentZoomMode == "Width")
        {
            FitToWidth();
        }
        else if (_currentZoomMode == "Height")
        {
            FitToHeight();
        }
    }

    #region Properties

    [ObservableProperty]
    private ObservableCollection<FolderTreeNode> _folderTree = new();

    [ObservableProperty]
    private ObservableCollection<ThumbnailItem> _thumbnailItems = new();

    [ObservableProperty]
    private ThumbnailItem? _selectedThumbnail;

    // 複数選択されたアイテム
    private ObservableCollection<ThumbnailItem> _selectedItems = new();
    public ObservableCollection<ThumbnailItem> SelectedItems
    {
        get => _selectedItems;
        set => SetProperty(ref _selectedItems, value);
    }

    [ObservableProperty]
    private BitmapSource? _currentImageSource;

    [ObservableProperty]
    private ImageFileInfo? _currentImageInfo;

    [ObservableProperty]
    private string _statusText = "準備完了";

    [ObservableProperty]
    private int _currentImageIndex = 1; // 表示用インデックス（1始まり）

    [ObservableProperty]
    private int _totalImages = 0;

    [ObservableProperty]
    private double _zoomScale = 1.0;

    [ObservableProperty]
    private double _zoomPercentage = 100.0;

    [ObservableProperty]
    private double _imageDisplayWidth = double.NaN; // NaNで自動サイズ

    [ObservableProperty]
    private double _imageDisplayHeight = double.NaN; // NaNで自動サイズ

    [ObservableProperty]
    private int _thumbnailSize = 128;

    [ObservableProperty]
    private bool _isFolderTreeVisible = true;

    [ObservableProperty]
    private bool _isThumbnailPanelVisible = true;

    [ObservableProperty]
    private bool _isFullScreen = false;

    [ObservableProperty]
    private bool _showImageInfo = true;

    [ObservableProperty]
    private bool _isDarkMode;

    [ObservableProperty]
    private bool _hasError = false;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private Brush _previewBackground = new SolidColorBrush(Color.FromRgb(128, 128, 128));

    // 背景色チェック用
    [ObservableProperty]
    private bool _isBackgroundWhite = false;

    [ObservableProperty]
    private bool _isBackgroundGray = true;

    [ObservableProperty]
    private bool _isBackgroundBlack = false;

    [ObservableProperty]
    private bool _isBackgroundChecker = false;

    // 表示モード
    [ObservableProperty]
    private bool _isDetailViewMode = true; // デフォルトは詳細表示

    [ObservableProperty]
    private bool _isThumbnailViewMode = false;

    [ObservableProperty]
    private bool _isPreviewVisible = true; // プレビューエリアの表示状態

    /// <summary>
    /// デバッグモードかどうか
    /// </summary>
    public bool IsDebugMode
    {
        get
        {
#if DEBUG
            return true;
#else
            return false;
#endif
        }
    }

    #endregion

    public MainViewModel(
        IImageLoaderService imageLoader,
        IThumbnailService thumbnailService,
        IFileSystemService fileSystemService,
        ISettingsService settingsService,
        IFileOpenService? fileOpenService = null,
        IClipboardService? clipboardService = null,
        IRecycleBinService? recycleBinService = null)
    {
        _imageLoader = imageLoader;
        _thumbnailService = thumbnailService;
        _fileSystemService = fileSystemService;
        _settingsService = settingsService;
        _fileOpenService = fileOpenService ?? new FileOpenService();
        _clipboardService = clipboardService ?? new ClipboardService();
        _recycleBinService = recycleBinService ?? new RecycleBinService();

        InitializeAsync();
    }

    /// <summary>
    /// 初期化
    /// </summary>
    private async void InitializeAsync()
    {
        try
        {
            // 設定読み込み
            _settings = await _settingsService.LoadSettingsAsync();
            ApplySettings();

            // フォルダツリー構築（非同期で実行、UIをブロックしない）
            await Task.Run(async () =>
            {
                try
                {
                    var tree = _fileSystemService.GetFolderTree();
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        FolderTree = tree;
                    });
                }
                catch
                {
                    // エラーは無視
                }
            });

            // 前回開いたフォルダを復元
            if (_folderLoadVersion == 0 && !string.IsNullOrEmpty(_settings.LastOpenedFolder))
            {
                var restorePath = _settings.LastOpenedFolder;
                var restoreVersion = _folderLoadVersion + 1;
                await LoadFolderAsync(restorePath);
                if (restoreVersion != _folderLoadVersion ||
                    !string.Equals(_currentFolderPath, restorePath, StringComparison.OrdinalIgnoreCase)) return;
                StatusText = $"前回のフォルダを開きました: {restorePath}";

                // ツリーを該当フォルダまで展開（UIスレッドで実行）
                OnRestoreTreeRequested?.Invoke(restorePath);
            }
            else if (_folderLoadVersion == 0)
            {
                StatusText = "準備完了";
            }
        }
        catch (Exception ex)
        {
            StatusText = $"初期化エラー: {ex.Message}";
        }
    }

    /// <summary>
    /// 起動時のツリー展開要求イベント（MainWindowが購読する）
    /// </summary>
    public event Action<string>? OnRestoreTreeRequested;

    /// <summary>
    /// 設定を適用
    /// </summary>
    private void ApplySettings()
    {
        _isApplyingSettings = true;
        IsDarkMode = _settings.IsDarkMode;
        _isApplyingSettings = false;
        ThemeService.Apply(IsDarkMode);
        ThumbnailSize = _settings.ThumbnailSize;
        IsFolderTreeVisible = _settings.ShowFolderTree;
        IsThumbnailPanelVisible = _settings.ShowThumbnailPanel;
        ShowImageInfo = _settings.ShowImageInfo;

        // 背景色を直接設定
        SetBackground(_settings.BackgroundColor);
    }

    partial void OnIsDarkModeChanged(bool value)
    {
        ThemeService.Apply(value);
        if (_isApplyingSettings) return;
        _settings.IsDarkMode = value;
        _ = _settingsService.SaveSettingsAsync(_settings);
    }

    /// <summary>
    /// フォルダを読み込む
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadFolderAsync(object? parameter)
    {
        string folderPath;

        if (parameter is FolderTreeNode node)
        {
            folderPath = node.FullPath;
        }
        else if (parameter is string path)
        {
            folderPath = path;
        }
        else if (parameter is ThumbnailItem item && item.IsFolder)
        {
            // サムネイルアイテムからフォルダを開く
            folderPath = item.FilePath;
        }
        else
        {
            // フォルダ選択ダイアログ
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "フォルダを選択",
                CheckFileExists = false,
                CheckPathExists = true,
                FileName = "フォルダ選択"
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            folderPath = Path.GetDirectoryName(dialog.FileName) ?? string.Empty;
        }

        if (string.IsNullOrEmpty(folderPath)) return;

        var folderLoadVersion = ++_folderLoadVersion;
        RequestedFolderPath = folderPath;
        _prioritizeThumbnails = null;
        _pendingPrefetch = null;
        ++_imageLoadVersion;
        StatusText = "フォルダを確認中...";
        var folderExists = await Task.Run(() => Directory.Exists(folderPath));
        if (folderLoadVersion != _folderLoadVersion) return;
        if (!folderExists)
        {
            RequestedFolderPath = _currentFolderPath;
            StatusText = $"フォルダが見つかりません: {folderPath}";
            return;
        }
        _currentFolderPath = folderPath;
        AddressBarPath = folderPath;
        StatusText = "ファイルを読み込み中...";

        // ファイル一覧は一度だけ取得し、画像一覧とサムネイル一覧で共有する。
        var subFoldersTask = _fileSystemService.GetSubFoldersAsync(folderPath);
        var allFiles = await _fileSystemService.GetAllFilesAsync(folderPath);
        if (folderLoadVersion != _folderLoadVersion) return;
        var imageFiles = await Task.Run(() => allFiles.Where(_imageLoader.IsSupportedFormat).ToList());
        if (folderLoadVersion != _folderLoadVersion) return;
        _imageFiles = imageFiles;
        TotalImages = _imageFiles.Count;

        // サムネイルの生成を待たずに最初の画像を表示する。
        ThumbnailItems.Clear();
        if (_imageFiles.Count > 0)
        {
            _internalImageIndex = 0;
            await LoadCurrentImageAsync();
            if (folderLoadVersion != _folderLoadVersion) return;
        }
        else
        {
            _internalImageIndex = -1;
            CurrentImageSource = null;
            CurrentImageInfo = null;
        }

        // サブフォルダとファイルを取得
        var subFolders = await subFoldersTask;
        if (folderLoadVersion != _folderLoadVersion) return;

        // サムネイルアイテムを生成（フォルダ + ファイル）
        await GenerateFolderAndFileThumbnailsAsync(subFolders, allFiles, folderLoadVersion);
        if (folderLoadVersion != _folderLoadVersion) return;

        // 画像がある場合は最初の画像を表示
        if (_imageFiles.Count > 0)
        {
            StatusText = $"{subFolders.Count}個のフォルダ、{_imageFiles.Count}個の画像、{allFiles.Count}個のファイル";
        }
        else
        {
            CurrentImageSource = null;
            CurrentImageInfo = null;
            StatusText = $"{subFolders.Count}個のフォルダ、{allFiles.Count}個のファイル（画像ファイルなし）";
        }

        // 設定を保存
        _settings.LastOpenedFolder = folderPath;
        await _settingsService.SaveSettingsAsync(_settings);
    }

    /// <summary>
    /// フォルダとファイルのサムネイル生成
    /// </summary>
    private async Task GenerateFolderAndFileThumbnailsAsync(List<string> folders, List<string> files, int folderLoadVersion)
    {
        ThumbnailItems.Clear();

        // 親フォルダへのナビゲーション（ルートでない場合）
        if (!string.IsNullOrEmpty(_currentFolderPath))
        {
            var parentPath = Directory.GetParent(_currentFolderPath)?.FullName;
            if (!string.IsNullOrEmpty(parentPath))
            {
                var parentItem = new ThumbnailItem
                {
                    FilePath = parentPath,
                    FileName = "..",
                    IsFolder = true,
                    ModifiedDate = DateTime.MinValue
                };
                ThumbnailItems.Add(parentItem);
            }
        }

        // ディスクへの問い合わせは UI スレッドで行わない。
        var folderItems = await Task.Run(() =>
        {
            var result = new List<ThumbnailItem>(folders.Count);
            foreach (var folder in folders)
            {
                try
                {
                    var info = new DirectoryInfo(folder);
                    result.Add(new ThumbnailItem
                    {
                        FilePath = folder,
                        FileName = info.Name,
                        IsFolder = true,
                        ModifiedDate = info.LastWriteTime
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Debug.WriteLine($"フォルダ情報取得エラー: {folder}, {ex.Message}");
                }
            }
            return result;
        });
        if (folderLoadVersion != _folderLoadVersion) return;
        for (var index = 0; index < folderItems.Count; index++)
        {
            if (folderLoadVersion != _folderLoadVersion) return;
            ThumbnailItems.Add(folderItems[index]);
            if (index % 100 == 99)
                await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        }

        // 一覧の追加とサムネイル生成を並行し、先頭の画像から表示する。
        var queue = Channel.CreateUnbounded<ThumbnailItem>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = false
        });
        var priority = new Queue<ThumbnailItem>();
        var claimed = new HashSet<ThumbnailItem>();
        Action<IReadOnlyList<ThumbnailItem>> prioritize = visibleItems =>
        {
            priority.Clear();
            foreach (var item in visibleItems)
            {
                if (!item.IsFolder && item.IsLoading && !claimed.Contains(item))
                    priority.Enqueue(item);
            }
        };
        _prioritizeThumbnails = prioritize;

        async Task LoadThumbnailsAsync()
        {
            while (await queue.Reader.WaitToReadAsync())
            {
                if (folderLoadVersion != _folderLoadVersion) return;
                ThumbnailItem? item = null;
                while (priority.Count > 0 && item == null)
                {
                    var candidate = priority.Dequeue();
                    if (claimed.Add(candidate)) item = candidate;
                }
                if (item == null)
                {
                    if (!queue.Reader.TryRead(out item)) continue;
                    if (!claimed.Add(item)) continue;
                }
                try
                {
                    var thumbnail = await _thumbnailService.GenerateThumbnailAsync(
                        item.FilePath, ThumbnailSize, item.ModifiedDate.Ticks, item.FileSize);
                    if (folderLoadVersion != _folderLoadVersion) return;
                    item.ThumbnailSource = thumbnail;
                    item.IsLoading = false;
                    item.HasError = thumbnail == null;
                }
                catch
                {
                    if (folderLoadVersion != _folderLoadVersion) return;
                    item.IsLoading = false;
                    item.HasError = true;
                }
                // キャッシュから連続取得する場合も画面操作を妨げない。
                await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        var workers = Enumerable.Range(0, Math.Min(4, files.Count)).Select(_ => LoadThumbnailsAsync()).ToArray();
        try
        {
            const int batchSize = 100;
            for (var start = 0; start < files.Count; start += batchSize)
            {
                if (folderLoadVersion != _folderLoadVersion) break;
                var batchStart = start;
                var batch = await Task.Run(() =>
                {
                    var result = new List<ThumbnailItem>(batchSize);
                    for (var index = batchStart; index < Math.Min(batchStart + batchSize, files.Count); index++)
                    {
                        var path = files[index];
                        try
                        {
                            var info = new FileInfo(path);
                            result.Add(new ThumbnailItem
                            {
                                FilePath = path,
                                FileName = info.Name,
                                Index = index,
                                IsLoading = true,
                                FileSize = info.Length,
                                ModifiedDate = info.LastWriteTime
                            });
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            System.Diagnostics.Debug.WriteLine($"ファイル情報取得エラー: {path}, {ex.Message}");
                        }
                    }
                    return result;
                });
                if (folderLoadVersion != _folderLoadVersion) break;
                foreach (var item in batch)
                {
                    ThumbnailItems.Add(item);
                    if (_internalImageIndex >= 0 && _internalImageIndex < _imageFiles.Count &&
                        item.FilePath == _imageFiles[_internalImageIndex])
                    {
                        _isUpdatingSelection = true;
                        SelectedThumbnail = item;
                        _isUpdatingSelection = false;
                    }
                    queue.Writer.TryWrite(item);
                }
                await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        finally
        {
            queue.Writer.TryComplete();
            await Task.WhenAll(workers);
            if (_prioritizeThumbnails == prioritize)
                _prioritizeThumbnails = null;
        }
    }

    /// <summary>
    /// 現在の画像を読み込む
    /// </summary>
    private async Task LoadCurrentImageAsync()
    {
        if (_internalImageIndex < 0 || _internalImageIndex >= _imageFiles.Count)
            return;

        HasError = false;
        ErrorMessage = string.Empty;

        var filePath = _imageFiles[_internalImageIndex];
        var imageLoadVersion = ++_imageLoadVersion;

        try
        {
            // 画像読み込み
            var imageSource = await _imageLoader.LoadImageAsync(filePath);
            if (imageLoadVersion != _imageLoadVersion) return;
            if (imageSource == null)
            {
                HasError = true;
                ErrorMessage = "画像の読み込みに失敗しました";
                return;
            }

            CurrentImageSource = imageSource;

            // 画像情報取得
            var imageInfo = await _imageLoader.GetImageInfoAsync(filePath);
            if (imageLoadVersion != _imageLoadVersion) return;
            CurrentImageInfo = imageInfo;

            // インデックス更新（表示用は1始まり）
            CurrentImageIndex = _internalImageIndex + 1;

            // サムネイル選択（ファイルパスで検索）
            var thumbnailItem = ThumbnailItems.FirstOrDefault(t => t.FilePath == filePath);
            if (thumbnailItem != null)
            {
                _isUpdatingSelection = true;
                SelectedThumbnail = thumbnailItem;
                _isUpdatingSelection = false;
            }

            // デフォルトズームモード適用
            if (_settings.DefaultZoomMode == "Fit")
            {
                FitToWindowCommand.Execute(null);
            }
            else
            {
                ActualSizeCommand.Execute(null);
            }

            StatusText = $"{Path.GetFileName(filePath)} を表示中";
            QueueNextImagePrefetch(imageLoadVersion);
        }
        catch (Exception ex)
        {
            if (imageLoadVersion != _imageLoadVersion) return;
            HasError = true;
            ErrorMessage = $"エラー: {ex.Message}";
        }
    }

    private void QueueNextImagePrefetch(int imageLoadVersion)
    {
        _pendingPrefetch = _internalImageIndex + 1 < _imageFiles.Count
            ? (_imageFiles[_internalImageIndex + 1], imageLoadVersion)
            : null;
        if (!_prefetchRunning && _pendingPrefetch != null)
            _ = PrefetchNextImageAsync();
    }

    private async Task PrefetchNextImageAsync()
    {
        _prefetchRunning = true;
        try
        {
            while (_pendingPrefetch is { } request)
            {
                _pendingPrefetch = null;
                try
                {
                    var info = await _imageLoader.GetImageInfoAsync(request.Path);
                    // 大きすぎる画像は先読みせず、選択されたときに読み込む。
                    if (request.Version == _imageLoadVersion && info != null &&
                        info.Width > 0 && info.Height > 0 &&
                        (long)info.Width * info.Height * 4 <= 48L * 1024 * 1024)
                    {
                        await _imageLoader.LoadImageAsync(request.Path);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"画像の先読みエラー: {request.Path}, {ex.Message}");
                }
            }
        }
        finally
        {
            _prefetchRunning = false;
        }
    }

    #region Navigation Commands

    [RelayCommand]
    private async Task NextImageAsync()
    {
        if (_internalImageIndex < _imageFiles.Count - 1)
        {
            _internalImageIndex++;
            await LoadCurrentImageAsync();
        }
    }

    [RelayCommand]
    private async Task PreviousImageAsync()
    {
        if (_internalImageIndex > 0)
        {
            _internalImageIndex--;
            await LoadCurrentImageAsync();
        }
    }

    [RelayCommand]
    private async Task FirstImageAsync()
    {
        if (_imageFiles.Count > 0)
        {
            _internalImageIndex = 0;
            await LoadCurrentImageAsync();
        }
    }

    [RelayCommand]
    private async Task LastImageAsync()
    {
        if (_imageFiles.Count > 0)
        {
            _internalImageIndex = _imageFiles.Count - 1;
            await LoadCurrentImageAsync();
        }
    }

    #endregion

    #region Zoom Commands

    [RelayCommand]
    private void ZoomIn()
    {
        _currentZoomMode = "Manual";
        ZoomScale = Math.Min(ZoomScale * 1.25, 16.0);
        ZoomPercentage = ZoomScale * 100;
        UpdateImageDisplaySize();
    }

    [RelayCommand]
    private void ZoomOut()
    {
        _currentZoomMode = "Manual";
        ZoomScale = Math.Max(ZoomScale / 1.25, 0.1);
        ZoomPercentage = ZoomScale * 100;
        UpdateImageDisplaySize();
    }

    [RelayCommand]
    private void ActualSize()
    {
        _currentZoomMode = "Manual";
        ZoomScale = 1.0;
        ZoomPercentage = 100.0;
        UpdateImageDisplaySize();
        StatusText = "実寸表示 (100%)";
    }

    [RelayCommand]
    private void FitToWindow()
    {
        _currentZoomMode = "Fit";
        
        // ウィンドウにフィット（スクロールバーが表示されないように）
        if (CurrentImageSource == null)
        {
            StatusText = "画像が読み込まれていません";
            return;
        }

        var imageWidth = CurrentImageSource.PixelWidth;
        var imageHeight = CurrentImageSource.PixelHeight;
        
        if (imageWidth > 0 && imageHeight > 0 && ViewportWidth > 0 && ViewportHeight > 0)
        {
            var scaleX = ViewportWidth / imageWidth;
            var scaleY = ViewportHeight / imageHeight;
            var scale = Math.Min(scaleX, scaleY);
            
            ZoomScale = Math.Max(scale, 0.1);
            ZoomPercentage = ZoomScale * 100;
            UpdateImageDisplaySize();
            StatusText = $"ウィンドウにフィット ({ZoomPercentage:F0}%)";
        }
        else
        {
            StatusText = $"フィット計算エラー: 画像={imageWidth}x{imageHeight}, ビューポート={ViewportWidth:F0}x{ViewportHeight:F0}";
        }
    }

    [RelayCommand]
    private void FitToWidth()
    {
        _currentZoomMode = "Width";
        
        // 幅にフィット（横スクロールバーが表示されないように）
        if (CurrentImageSource == null)
        {
            StatusText = "画像が読み込まれていません";
            return;
        }

        var imageWidth = CurrentImageSource.PixelWidth;
        
        if (imageWidth > 0 && ViewportWidth > 0)
        {
            var scale = ViewportWidth / imageWidth;
            ZoomScale = Math.Max(scale, 0.1);
            ZoomPercentage = ZoomScale * 100;
            UpdateImageDisplaySize();
            StatusText = $"幅に合わせる ({ZoomPercentage:F0}%)";
        }
        else
        {
            StatusText = $"幅フィット計算エラー: 画像幅={imageWidth}, ビューポート幅={ViewportWidth:F0}";
        }
    }

    [RelayCommand]
    private void FitToHeight()
    {
        _currentZoomMode = "Height";
        
        // 高さにフィット（縦スクロールバーが表示されないように）
        if (CurrentImageSource == null) return;

        var imageHeight = CurrentImageSource.PixelHeight;
        
        if (imageHeight > 0 && ViewportHeight > 0)
        {
            var scale = ViewportHeight / imageHeight;
            ZoomScale = Math.Max(scale, 0.1);
            ZoomPercentage = ZoomScale * 100;
            UpdateImageDisplaySize();
            StatusText = $"高さに合わせる ({ZoomPercentage:F0}%)";
        }
    }

    /// <summary>
    /// 画像の表示サイズを更新
    /// </summary>
    private void UpdateImageDisplaySize()
    {
        if (CurrentImageSource == null)
        {
            ImageDisplayWidth = double.NaN;
            ImageDisplayHeight = double.NaN;
            return;
        }

        ImageDisplayWidth = CurrentImageSource.PixelWidth * ZoomScale;
        ImageDisplayHeight = CurrentImageSource.PixelHeight * ZoomScale;
    }

    #endregion

    #region View Commands

    [RelayCommand]
    private void ToggleFullScreen()
    {
        IsFullScreen = !IsFullScreen;
        StatusText = IsFullScreen ? "フルスクリーンモード" : "通常モード";
    }

    [RelayCommand]
    private void ToggleFolderTree()
    {
        IsFolderTreeVisible = !IsFolderTreeVisible;
    }

    [RelayCommand]
    private void ToggleThumbnailPanel()
    {
        IsThumbnailPanelVisible = !IsThumbnailPanelVisible;
        if (!IsThumbnailPanelVisible && !IsPreviewVisible)
            IsPreviewVisible = true;
    }

    [RelayCommand]
    private void TogglePreview()
    {
        IsPreviewVisible = !IsPreviewVisible;
        if (!IsPreviewVisible && !IsThumbnailPanelVisible)
            IsThumbnailPanelVisible = true;
    }

    [RelayCommand]
    private void SwitchToDetailView()
    {
        IsDetailViewMode = true;
        IsThumbnailViewMode = false;
    }

    [RelayCommand]
    private void SwitchToThumbnailView()
    {
        IsDetailViewMode = false;
        IsThumbnailViewMode = true;
    }

    [RelayCommand]
    private void SetBackground(string color)
    {
        IsBackgroundWhite = false;
        IsBackgroundGray = false;
        IsBackgroundBlack = false;
        IsBackgroundChecker = false;

        switch (color)
        {
            case "White":
                PreviewBackground = new SolidColorBrush(Colors.White);
                IsBackgroundWhite = true;
                break;
            case "Gray":
                PreviewBackground = new SolidColorBrush(Color.FromRgb(128, 128, 128));
                IsBackgroundGray = true;
                break;
            case "Black":
                PreviewBackground = new SolidColorBrush(Colors.Black);
                IsBackgroundBlack = true;
                break;
            case "Checker":
                // チェッカーボード（実装は簡易版）
                PreviewBackground = new SolidColorBrush(Color.FromRgb(192, 192, 192));
                IsBackgroundChecker = true;
                break;
        }

        _settings.BackgroundColor = color;
    }

    #endregion

    #region File Commands

    /// <summary>チェック済みアイテムを取得</summary>
    public IReadOnlyList<ThumbnailItem> CheckedItems =>
        ThumbnailItems.Where(i => i.IsChecked).ToList();

    /// <summary>全アイテムをチェック</summary>
    [RelayCommand]
    private void CheckAll()
    {
        foreach (var item in ThumbnailItems.Where(i => i.FileName != ".."))
            item.IsChecked = true;
    }

    /// <summary>全アイテムのチェックを解除</summary>
    [RelayCommand]
    private void UncheckAll()
    {
        foreach (var item in ThumbnailItems)
            item.IsChecked = false;
    }

    /// <summary>チェック済みアイテムを削除</summary>
    [RelayCommand]
    private void DeleteCheckedItems()
    {
        var targets = CheckedItems.Where(i => !i.IsFolder).ToList();
        if (targets.Count == 0)
        {
            StatusText = "削除対象のファイルがチェックされていません";
            return;
        }

        var message = targets.Count == 1
            ? $"'{targets[0].FileName}' をゴミ箱に移動しますか?"
            : $"チェックした {targets.Count} 個のファイルをゴミ箱に移動しますか?\n\n" +
              string.Join("\n", targets.Take(5).Select(f => f.FileName)) +
              (targets.Count > 5 ? $"\n... 他 {targets.Count - 5}個" : "");

        if (MessageBox.Show(message, "削除確認", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var failed = new List<string>();
        foreach (var item in targets)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    item.FilePath,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                _imageFiles.Remove(item.FilePath);
                ThumbnailItems.Remove(item);
            }
            catch (Exception ex) { failed.Add($"{item.FileName}: {ex.Message}"); }
        }

        TotalImages = _imageFiles.Count;
        StatusText = failed.Count > 0
            ? $"{targets.Count - failed.Count}個削除、{failed.Count}個失敗"
            : $"{targets.Count}個のファイルを削除しました";

        if (_imageFiles.Count == 0) { CurrentImageSource = null; CurrentImageInfo = null; }
        else if (_internalImageIndex >= _imageFiles.Count) { _internalImageIndex = _imageFiles.Count - 1; _ = LoadCurrentImageAsync(); }
    }

    /// <summary>チェック済みアイテムをフォルダ選択ダイアログで移動</summary>
    [RelayCommand]
    private async Task MoveCheckedItemsAsync()
    {
        var targets = CheckedItems.Where(i => i.FileName != "..").ToList();
        if (targets.Count == 0)
        {
            StatusText = "移動対象のアイテムがチェックされていません";
            return;
        }

        // フォルダ選択ダイアログ
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "移動先フォルダを選択",
            CheckFileExists = false,
            CheckPathExists = true,
            FileName = "フォルダ選択"
        };
        if (dialog.ShowDialog() != true) return;

        var destFolder = Path.GetDirectoryName(dialog.FileName) ?? string.Empty;
        if (string.IsNullOrEmpty(destFolder) || !Directory.Exists(destFolder)) return;
        if (string.Equals(destFolder, _currentFolderPath, StringComparison.OrdinalIgnoreCase))
        {
            StatusText = "移動先が現在のフォルダと同じです";
            return;
        }

        await MoveItemsToFolderAsync(targets, destFolder);
    }

    /// <summary>指定アイテムリストを指定フォルダに移動（内部共通処理）</summary>
    private async Task MoveItemsToFolderAsync(List<ThumbnailItem> items, string destinationFolder)
    {
        var failed = new List<string>();
        foreach (var item in items)
        {
            try
            {
                var destPath = Path.Combine(destinationFolder, item.FileName);
                if (item.IsFolder) Directory.Move(item.FilePath, destPath);
                else File.Move(item.FilePath, destPath);
                _imageFiles.Remove(item.FilePath);
                await Application.Current.Dispatcher.InvokeAsync(() => ThumbnailItems.Remove(item));
            }
            catch (Exception ex) { failed.Add($"{item.FileName}: {ex.Message}"); }
        }

        TotalImages = _imageFiles.Count;
        if (failed.Count > 0)
            MessageBox.Show($"以下のアイテムの移動に失敗しました:\n{string.Join("\n", failed)}", "移動エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            StatusText = $"{items.Count - failed.Count}個のアイテムを移動しました";

        if (_internalImageIndex >= _imageFiles.Count)
        {
            _internalImageIndex = _imageFiles.Count - 1;
            if (_internalImageIndex >= 0) await LoadCurrentImageAsync();
            else { CurrentImageSource = null; CurrentImageInfo = null; }
        }
    }

    [RelayCommand]
    private void CopyImage()
    {
        if (CurrentImageSource != null)
        {
            Clipboard.SetImage(CurrentImageSource);
            StatusText = "画像をクリップボードにコピーしました";
        }
    }

    public void CopyItemsToClipboard(IReadOnlyList<ThumbnailItem> items, bool cut)
    {
        var paths = items.Where(item => item.FileName != "..").Select(item => item.FilePath).ToArray();
        if (paths.Length == 0) return;
        try
        {
            _clipboardService.SetFiles(paths, cut);
            StatusText = $"{paths.Length}個のアイテムを{(cut ? "切り取り" : "コピー")}しました";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"クリップボードに保存できませんでした: {ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void CopyItemPathsToClipboard(IReadOnlyList<ThumbnailItem> items)
    {
        if (items.Count == 0) return;
        try
        {
            _clipboardService.SetText(string.Join(Environment.NewLine, items.Select(item => item.FilePath)));
            StatusText = "パスをクリップボードにコピーしました";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"パスをコピーできませんでした: {ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void CopyPath()
    {
        if (_internalImageIndex >= 0 && _internalImageIndex < _imageFiles.Count)
        {
            Clipboard.SetText(_imageFiles[_internalImageIndex]);
            StatusText = "パスをクリップボードにコピーしました";
        }
    }

    [RelayCommand]
    private void DeleteImage()
    {
        // チェック済みアイテムがあればそちらを優先
        if (CheckedItems.Count > 0)
        {
            DeleteCheckedItems();
            return;
        }

        // 選択されたアイテムがある場合は複数削除
        if (SelectedItems.Count > 0)
        {
            DeleteSelectedItems();
            return;
        }

        // 選択がない場合は現在表示中の画像を削除（従来の動作）
        if (_internalImageIndex < 0 || _internalImageIndex >= _imageFiles.Count)
            return;

        var filePath = _imageFiles[_internalImageIndex];
        var result = MessageBox.Show(
            $"'{Path.GetFileName(filePath)}' をゴミ箱に移動しますか?",
            "削除確認",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    filePath,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

                _imageFiles.RemoveAt(_internalImageIndex);
                var thumbnailItem = ThumbnailItems.FirstOrDefault(t => t.FilePath == filePath);
                if (thumbnailItem != null)
                {
                    ThumbnailItems.Remove(thumbnailItem);
                }
                TotalImages = _imageFiles.Count;

                if (_imageFiles.Count > 0)
                {
                    if (_internalImageIndex >= _imageFiles.Count)
                        _internalImageIndex = _imageFiles.Count - 1;

                    _ = LoadCurrentImageAsync();
                }
                else
                {
                    CurrentImageSource = null;
                    CurrentImageInfo = null;
                    StatusText = "画像がありません";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"削除に失敗しました: {ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    /// <summary>
    /// 選択されたアイテムを削除
    /// </summary>
    private void DeleteSelectedItems()
    {
        if (SelectedItems.Count == 0)
            return;

        // フォルダを除外
        var filesToDelete = SelectedItems.Where(item => !item.IsFolder).ToList();
        
        if (filesToDelete.Count == 0)
        {
            MessageBox.Show(
                "削除可能なファイルが選択されていません。",
                "情報",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        // 確認ダイアログ
        var message = filesToDelete.Count == 1
            ? $"'{filesToDelete[0].FileName}' をゴミ箱に移動しますか?"
            : $"{filesToDelete.Count}個のファイルをゴミ箱に移動しますか?\n\n" +
              string.Join("\n", filesToDelete.Take(5).Select(f => f.FileName)) +
              (filesToDelete.Count > 5 ? $"\n... 他 {filesToDelete.Count - 5}個" : "");

        var result = MessageBox.Show(
            message,
            "削除確認",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
            return;

        // 削除処理
        var successCount = 0;
        var failedFiles = new List<string>();

        foreach (var item in filesToDelete)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    item.FilePath,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

                // リストから削除
                _imageFiles.Remove(item.FilePath);
                ThumbnailItems.Remove(item);
                successCount++;
            }
            catch (Exception ex)
            {
                failedFiles.Add($"{item.FileName}: {ex.Message}");
            }
        }

        // 結果表示
        TotalImages = _imageFiles.Count;
        
        if (failedFiles.Count > 0)
        {
            var errorMessage = $"{successCount}個のファイルを削除しました。\n\n" +
                             $"以下の{failedFiles.Count}個のファイルの削除に失敗しました:\n" +
                             string.Join("\n", failedFiles.Take(5)) +
                             (failedFiles.Count > 5 ? $"\n... 他 {failedFiles.Count - 5}個" : "");
            MessageBox.Show(errorMessage, "削除結果", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else
        {
            StatusText = $"{successCount}個のファイルを削除しました";
        }

        // 選択をクリア
        SelectedItems.Clear();

        // 画像表示を更新
        if (_imageFiles.Count > 0)
        {
            if (_internalImageIndex >= _imageFiles.Count)
                _internalImageIndex = _imageFiles.Count - 1;
            
            if (_internalImageIndex >= 0)
                _ = LoadCurrentImageAsync();
        }
        else
        {
            CurrentImageSource = null;
            CurrentImageInfo = null;
            StatusText = "画像がありません";
        }
    }

    [RelayCommand]
    private void OpenInExplorer()
    {
        if (_internalImageIndex >= 0 && _internalImageIndex < _imageFiles.Count)
        {
            var filePath = _imageFiles[_internalImageIndex];
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{filePath}\"");
        }
    }

    public void OpenItemInExplorer(ThumbnailItem item)
    {
        try
        {
            _fileOpenService.ShowInExplorer(item.FilePath, item.IsFolder);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"エクスプローラーで開けませんでした: {ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void RenameItem()
    {
        var items = SelectedItems.Count > 0 ? SelectedItems.ToList()
                  : SelectedThumbnail != null ? new List<ThumbnailItem> { SelectedThumbnail }
                  : new List<ThumbnailItem>();

        if (items.Count != 1)
        {
            StatusText = "名前の変更は1つのファイルを選択してください";
            return;
        }

        RenameSingleItem(items[0]);
    }

    public void RenameSingleItem(ThumbnailItem item)
    {
        if (item.FileName == "..")
        {
            StatusText = "親フォルダーの名前は変更できません";
            return;
        }
        var dialog = new RenameDialog(item.FileName);
        if (dialog.ShowDialog() == true)
        {
            var newName = dialog.NewName;
            if (newName is "." or ".." || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !string.Equals(Path.GetFileName(newName), newName, StringComparison.Ordinal))
            {
                MessageBox.Show("ファイル名に使用できない文字が含まれています。", "エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var dir = Path.GetDirectoryName(item.FilePath) ?? string.Empty;
            var newPath = Path.Combine(dir, newName);
            try
            {
                if (item.IsFolder)
                    Directory.Move(item.FilePath, newPath);
                else
                    File.Move(item.FilePath, newPath);

                // リスト更新
                var idx = _imageFiles.IndexOf(item.FilePath);
                if (idx >= 0) _imageFiles[idx] = newPath;
                if (item.IsFolder)
                    UpdateFolderTreeAfterRename(FolderTree, item.FilePath, newPath, newName);
                item.FilePath = newPath;
                item.FileName = newName;
                StatusText = $"名前を変更しました: {newName}";
                if (idx >= 0 && idx == _internalImageIndex)
                    _ = LoadCurrentImageAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"名前の変更に失敗しました: {ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    public void DeleteItemsToRecycleBin(IReadOnlyList<ThumbnailItem> selectedItems)
    {
        var targets = selectedItems.Where(item => item.FileName != ".." && ThumbnailItems.Contains(item))
            .Distinct().ToList();
        if (targets.Count == 0)
        {
            StatusText = "削除対象の項目がありません";
            return;
        }

        if (!_recycleBinService.Confirm(targets)) return;

        var currentPath = _internalImageIndex >= 0 && _internalImageIndex < _imageFiles.Count
            ? _imageFiles[_internalImageIndex] : null;
        var errors = new List<string>();
        var removed = 0;
        foreach (var item in targets)
        {
            try
            {
                _recycleBinService.MoveToRecycleBin(item);
                _imageFiles.Remove(item.FilePath);
                ThumbnailItems.Remove(item);
                if (item.IsFolder) RemoveFolderFromTree(FolderTree, item.FilePath);
                removed++;
            }
            catch (Exception ex) { errors.Add($"{item.FileName}: {ex.Message}"); }
        }

        TotalImages = _imageFiles.Count;
        var currentIndex = currentPath == null ? -1 : _imageFiles.IndexOf(currentPath);
        if (currentIndex >= 0)
            _internalImageIndex = currentIndex;
        else if (currentPath != null)
        {
            ++_imageLoadVersion;
            _internalImageIndex = Math.Min(_internalImageIndex, _imageFiles.Count - 1);
            if (_internalImageIndex >= 0) _ = LoadCurrentImageAsync();
            else { CurrentImageSource = null; CurrentImageInfo = null; }
        }

        StatusText = $"{removed}個の項目をゴミ箱に移動しました";
        if (errors.Count > 0)
            MessageBox.Show($"以下の項目を移動できませんでした:\n{string.Join("\n", errors)}",
                "削除結果", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static void RemoveFolderFromTree(ObservableCollection<FolderTreeNode> nodes, string path)
    {
        foreach (var node in nodes.ToArray())
        {
            if (string.Equals(node.FullPath, path, StringComparison.OrdinalIgnoreCase))
                nodes.Remove(node);
            else
                RemoveFolderFromTree(node.Children, path);
        }
    }

    private static void UpdateFolderTreeAfterRename(IEnumerable<FolderTreeNode> nodes, string oldPath, string newPath, string newName)
    {
        var oldPrefix = oldPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var node in nodes)
        {
            if (string.Equals(node.FullPath, oldPath, StringComparison.OrdinalIgnoreCase))
            {
                node.FullPath = newPath;
                node.Name = newName;
            }
            else if (node.FullPath.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase))
            {
                node.FullPath = Path.Combine(newPath, node.FullPath[oldPrefix.Length..]);
            }
            UpdateFolderTreeAfterRename(node.Children, oldPath, newPath, newName);
        }
    }

    /// <summary>
    /// 選択ファイルを指定フォルダに移動（D&Dから呼ばれる）
    /// </summary>
    public async Task MoveSelectedItemsToFolderAsync(string destinationFolder)
    {
        // チェック済みがあればそちらを優先、なければ選択アイテム
        var items = CheckedItems.Count > 0 ? CheckedItems.ToList()
                  : SelectedItems.Count > 0 ? SelectedItems.ToList()
                  : SelectedThumbnail != null ? new List<ThumbnailItem> { SelectedThumbnail }
                  : new List<ThumbnailItem>();

        var filesToMove = items.Where(i => i.FileName != "..").ToList();
        if (filesToMove.Count == 0) return;

        var message = filesToMove.Count == 1
            ? $"'{filesToMove[0].FileName}' を '{Path.GetFileName(destinationFolder)}' に移動しますか?"
            : $"{filesToMove.Count}個のアイテムを '{Path.GetFileName(destinationFolder)}' に移動しますか?";

        if (MessageBox.Show(message, "移動確認", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        await MoveItemsToFolderAsync(filesToMove, destinationFolder);
    }

    [RelayCommand]
    private void OpenWithDefaultApp()
    {
        if (SelectedThumbnail is { IsFolder: false } selected)
            OpenFileWithDefaultApp(selected.FilePath);
        else if (_internalImageIndex >= 0 && _internalImageIndex < _imageFiles.Count)
            OpenFileWithDefaultApp(_imageFiles[_internalImageIndex]);
    }

    public static bool IsVideoFile(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" or ".mov" or ".mkv" or ".avi" or ".wmv" or ".webm" or
        ".mpg" or ".mpeg" or ".mts" or ".m2ts" => true,
        _ => false
    };

    public void OpenFileWithDefaultApp(string filePath)
    {
        try
        {
            _fileOpenService.Open(filePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"ファイルを開けませんでした。既定のアプリとファイルの場所を確認してください。\n\n{ex.Message}",
                "ファイルを開けません", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        LoadFolderCommand.Execute(null);
    }

    /// <summary>アドレスバーからパスを入力してナビゲート</summary>
    [RelayCommand]
    private async Task NavigateToAddressAsync()
    {
        var path = AddressBarPath.Trim();
        if (string.IsNullOrEmpty(path)) return;

        var previousVersion = _folderLoadVersion;
        var exists = await Task.Run(() => Directory.Exists(path));
        if (previousVersion != _folderLoadVersion) return;
        if (!exists)
        {
            StatusText = $"フォルダが見つかりません: {path}";
            AddressBarPath = _currentFolderPath; // 元のパスに戻す
            return;
        }

        var requestedVersion = _folderLoadVersion + 1;
        await LoadFolderAsync(path);
        if (requestedVersion == _folderLoadVersion &&
            string.Equals(_currentFolderPath, path, StringComparison.OrdinalIgnoreCase))
            OnRestoreTreeRequested?.Invoke(path);
    }

    #endregion

    #region Sort Commands

    [RelayCommand]
    private async Task SortAsync(string sortMode)
    {
        // 現在のフォルダを再読み込み
        if (!string.IsNullOrEmpty(_currentFolderPath))
        {
            await LoadFolderAsync(_currentFolderPath);
            
            // ソート適用
            var items = ThumbnailItems.ToList();
            var folders = items.Where(i => i.IsFolder && i.FileName != "..").ToList();
            var files = items.Where(i => !i.IsFolder).ToList();

            switch (sortMode)
            {
                case "NameAsc":
                    folders = folders.OrderBy(f => f.FileName).ToList();
                    files = files.OrderBy(f => f.FileName).ToList();
                    break;
                case "NameDesc":
                    folders = folders.OrderByDescending(f => f.FileName).ToList();
                    files = files.OrderByDescending(f => f.FileName).ToList();
                    break;
                case "DateAsc":
                    folders = folders.OrderBy(f => f.ModifiedDate).ToList();
                    files = files.OrderBy(f => f.ModifiedDate).ToList();
                    break;
                case "DateDesc":
                    folders = folders.OrderByDescending(f => f.ModifiedDate).ToList();
                    files = files.OrderByDescending(f => f.ModifiedDate).ToList();
                    break;
                case "SizeAsc":
                    folders = folders.OrderBy(f => f.FileName).ToList();
                    files = files.OrderBy(f => f.FileSize).ToList();
                    break;
                case "SizeDesc":
                    folders = folders.OrderByDescending(f => f.FileName).ToList();
                    files = files.OrderByDescending(f => f.FileSize).ToList();
                    break;
            }

            ThumbnailItems.Clear();
            
            // 親フォルダ
            var parentItem = items.FirstOrDefault(i => i.FileName == "..");
            if (parentItem != null)
                ThumbnailItems.Add(parentItem);
            
            // フォルダ
            foreach (var folder in folders)
                ThumbnailItems.Add(folder);
            
            // ファイル
            foreach (var file in files)
                ThumbnailItems.Add(file);
        }
    }

    #endregion

    #region Other Commands

    /// <summary>
    /// フォルダツリーをリフレッシュ
    /// </summary>
    [RelayCommand]
    private async Task RefreshFolderTreeAsync()
    {
        StatusText = "フォルダツリーを更新中...";
        try
        {
            var tree = await Task.Run(() => _fileSystemService.GetFolderTree());
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                FolderTree = tree;
            });
            StatusText = "フォルダツリーを更新しました";
        }
        catch (Exception ex)
        {
            StatusText = $"フォルダツリー更新エラー: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenSettings()
    {
        MessageBox.Show("設定画面は未実装です", "情報", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void About()
    {
        MessageBox.Show(
            "Image Explorer v1.1.0\n\nエクスプローラー風イメージビューアー\n\n© 2026 Image Explorer Team",
            "バージョン情報",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    [RelayCommand]
    private void Exit()
    {
        Application.Current.Shutdown();
    }

    #endregion

    /// <summary>
    /// サムネイル選択変更時
    /// </summary>
    partial void OnSelectedThumbnailChanged(ThumbnailItem? value)
    {
        if (_isUpdatingSelection || value == null)
            return;

        if (!value.IsFolder)
        {
            // 画像ファイルの場合のみ表示
            var imageIndex = _imageFiles.IndexOf(value.FilePath);
            if (imageIndex >= 0 && imageIndex != _internalImageIndex)
            {
                _internalImageIndex = imageIndex;
                _ = LoadCurrentImageAsync();
            }
            else if (imageIndex < 0)
            {
                // 画像以外のファイルの場合
                StatusText = $"{value.FileName} は画像ファイルではありません";
            }
        }
    }

    /// <summary>
    /// 画像ソース変更時
    /// </summary>
    partial void OnCurrentImageSourceChanged(BitmapSource? value)
    {
        UpdateImageDisplaySize();
    }
}
