using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using KoExplorer.Models;
using KoExplorer.ViewModels;

namespace KoExplorer;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// メインウィンドウのコードビハインド
/// </summary>
public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private Point _lastMousePosition;
    private bool _isDragging;
    private WindowState _previousWindowState;
    private WindowStyle _previousWindowStyle;
    private ResizeMode _previousResizeMode;
    private readonly Dictionary<FolderTreeNode, Task> _folderLoads = new();
    private bool _thumbnailPriorityUpdatePending;
    private bool _folderTreeHorizontalRestorePending;

    /// <summary>
    /// デバッグログを追加
    /// </summary>
    private void AddDebugLog(string message)
    {
#if DEBUG
        Dispatcher.Invoke(() =>
        {
            var timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
            DebugLogTextBox.AppendText($"[{timestamp}] {message}\n");
            DebugLogTextBox.ScrollToEnd();
        });
#endif
    }

    /// <summary>
    /// デバッグログをクリア
    /// </summary>
    private void ClearDebugLog_Click(object sender, RoutedEventArgs e)
    {
#if DEBUG
        DebugLogTextBox.Clear();
#endif
    }

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        
        // ViewModelのIsFullScreenプロパティ変更を監視
        viewModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsFullScreen))
            {
                if (viewModel.IsFullScreen)
                    EnterFullScreen();
                else
                    ExitFullScreen();
            }
            else if (e.PropertyName == nameof(MainViewModel.IsDarkMode))
            {
                UpdateTitleBarTheme(viewModel.IsDarkMode);
            }
            else if (e.PropertyName == nameof(MainViewModel.IsFolderTreeVisible))
            {
                var col0 = MainContentGrid.ColumnDefinitions[0];
                var col1 = MainContentGrid.ColumnDefinitions[1];
                if (viewModel.IsFolderTreeVisible)
                {
                    col0.Width = new GridLength(250);
                    col0.MinWidth = 150;
                    col1.Width = new GridLength(5);
                }
                else
                {
                    col0.Width = new GridLength(0);
                    col0.MinWidth = 0;
                    col1.Width = new GridLength(0);
                }
            }
        };

        // 起動時のツリー展開要求を購読
        viewModel.OnRestoreTreeRequested += (path) =>
        {
            // ツリーのレイアウトが完了してから展開する
            Dispatcher.InvokeAsync(async () => await ExpandTreeToPathAsync(path),
                System.Windows.Threading.DispatcherPriority.Loaded);
        };
        
        // ウィンドウのContentRenderedイベントで初期サイズを設定
        ContentRendered += (s, e) =>
        {
            if (ImageScrollViewer != null && DataContext is MainViewModel vm)
            {
                // レイアウトが完了した後にサイズを取得
                Dispatcher.InvokeAsync(() =>
                {
                    vm.ViewportWidth = ImageScrollViewer.ActualWidth;
                    vm.ViewportHeight = ImageScrollViewer.ActualHeight;
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        };
        
        // DataGridとListBoxの選択変更イベントを購読
        Loaded += (s, e) =>
        {
            if (FileDataGrid != null)
            {
                FileDataGrid.SelectionChanged += FileDataGrid_SelectionChanged;
            }
            
            // すべてのListBoxに選択変更イベントを追加
            if (ThumbnailListBox != null)
            {
                ThumbnailListBox.SelectionChanged += ListBox_SelectionChanged;
            }
            
            // 他のListBoxも探して追加（名前が自動生成されている場合）
            AddSelectionHandlerToListBoxes(this);
            
            // ScrollViewerのサイズ変更を監視
            if (ImageScrollViewer != null)
            {
                // 初期サイズを設定
                if (DataContext is MainViewModel vm)
                {
                    vm.ViewportWidth = ImageScrollViewer.ActualWidth;
                    vm.ViewportHeight = ImageScrollViewer.ActualHeight;
                }
                
                ImageScrollViewer.SizeChanged += (sender, args) =>
                {
                    if (DataContext is MainViewModel vm2)
                    {
                        vm2.ViewportWidth = ImageScrollViewer.ActualWidth;
                        vm2.ViewportHeight = ImageScrollViewer.ActualHeight;
                    }
                };
            }
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (DataContext is MainViewModel vm) UpdateTitleBarTheme(vm.IsDarkMode);
    }

    private void UpdateTitleBarTheme(bool dark)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        try
        {
            var enabled = dark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
                _ = DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    /// <summary>
    /// フルスクリーンモードに入る
    /// </summary>
    private void EnterFullScreen()
    {
        _previousWindowState = WindowState;
        _previousWindowStyle = WindowStyle;
        _previousResizeMode = ResizeMode;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
    }

    /// <summary>
    /// フルスクリーンモードを終了
    /// </summary>
    private void ExitFullScreen()
    {
        WindowStyle = _previousWindowStyle;
        ResizeMode = _previousResizeMode;
        WindowState = _previousWindowState;
    }

    /// <summary>
    /// すべてのListBoxに選択変更イベントを追加
    /// </summary>
    private void AddSelectionHandlerToListBoxes(DependencyObject parent)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            
            if (child is ListBox listBox && listBox.Name.StartsWith("ThumbnailListBox"))
            {
                listBox.SelectionChanged -= ListBox_SelectionChanged; // 重複登録を防ぐ
                listBox.SelectionChanged += ListBox_SelectionChanged;
            }
            
            AddSelectionHandlerToListBoxes(child);
        }
    }

    private void ThumbnailList_ScrollChanged(object sender, ScrollChangedEventArgs e) => ScheduleThumbnailPriorityUpdate();

    private void ThumbnailList_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => ScheduleThumbnailPriorityUpdate();

    private void ThumbnailList_SizeChanged(object sender, SizeChangedEventArgs e) => ScheduleThumbnailPriorityUpdate();

    private void ScheduleThumbnailPriorityUpdate()
    {
        if (_thumbnailPriorityUpdatePending) return;
        _thumbnailPriorityUpdatePending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _thumbnailPriorityUpdatePending = false;
            var list = ThumbnailListBox?.IsVisible == true ? ThumbnailListBox :
                       ThumbnailListBox2?.IsVisible == true ? ThumbnailListBox2 : null;
            if (list == null || list.Items.Count == 0 || DataContext is not MainViewModel vm) return;

            if (list == ThumbnailListBox)
            {
                // 横スクロールの仮想化パネルでは生成済みコンテナだけを調べる。
                var panel = FindVisualChild<VirtualizingStackPanel>(list);
                if (panel == null) return;
                var visibleItems = new List<ThumbnailItem>();
                foreach (UIElement child in panel.Children)
                {
                    if (child is not FrameworkElement container || !container.IsArrangeValid) continue;
                    try
                    {
                        var bounds = container.TransformToAncestor(list).TransformBounds(new Rect(container.RenderSize));
                        if (bounds.Right >= -bounds.Width && bounds.Left <= list.ActualWidth + bounds.Width &&
                            list.ItemContainerGenerator.ItemFromContainer(container) is ThumbnailItem item)
                            visibleItems.Add(item);
                    }
                    catch (InvalidOperationException) { }
                }
                vm.PrioritizeVisibleThumbnails(visibleItems);
                return;
            }

            // WrapPanel の項目は行の順に並ぶため、画面上下の位置を二分探索する。
            bool TryGetBounds(int index, out Rect bounds)
            {
                bounds = Rect.Empty;
                if (list.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container ||
                    !container.IsArrangeValid) return false;
                try
                {
                    bounds = container.TransformToAncestor(list).TransformBounds(new Rect(container.RenderSize));
                    return true;
                }
                catch (InvalidOperationException) { return false; }
            }

            if (!TryGetBounds(0, out var firstBounds)) return;
            var margin = firstBounds.Height;
            int FindFirst(Func<Rect, bool> predicate)
            {
                var low = 0;
                var high = list.Items.Count;
                while (low < high)
                {
                    var mid = low + (high - low) / 2;
                    if (!TryGetBounds(mid, out var bounds)) return -1;
                    if (predicate(bounds)) high = mid;
                    else low = mid + 1;
                }
                return low;
            }

            var start = FindFirst(bounds => bounds.Bottom >= -margin);
            var end = FindFirst(bounds => bounds.Top > list.ActualHeight + margin);
            if (start < 0 || end < 0) return;
            var visible = new List<ThumbnailItem>();
            for (var index = start; index < end; index++)
                if (list.Items[index] is ThumbnailItem item) visible.Add(item);
            vm.PrioritizeVisibleThumbnails(visible);
        }));
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is T match) return match;
            var descendant = FindVisualChild<T>(child);
            if (descendant != null) return descendant;
        }
        return null;
    }

    /// <summary>
    /// ListBoxの選択変更イベント
    /// </summary>
    private void ListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && sender is ListBox listBox)
        {
            viewModel.SelectedItems.Clear();
            foreach (var item in listBox.SelectedItems)
            {
                if (item is ThumbnailItem thumbnailItem)
                {
                    viewModel.SelectedItems.Add(thumbnailItem);
                }
            }
        }
    }

    /// <summary>
    /// DataGridの選択変更イベント
    /// </summary>
    private void FileDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && sender is DataGrid dataGrid)
        {
            viewModel.SelectedItems.Clear();
            foreach (var item in dataGrid.SelectedItems)
            {
                if (item is ThumbnailItem thumbnailItem)
                {
                    viewModel.SelectedItems.Add(thumbnailItem);
                }
            }
        }
    }

    /// <summary>
    /// フォルダツリーの選択変更イベント
    /// </summary>
    private void FolderTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel viewModel && e.NewValue is FolderTreeNode node)
        {
            if (!string.IsNullOrEmpty(node.FullPath) &&
                !string.Equals(node.FullPath, viewModel.RequestedFolderPath, StringComparison.OrdinalIgnoreCase))
            {
                viewModel.LoadFolderCommand.Execute(node);
            }
        }
    }

    private void FolderTreeView_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        // 選択項目を縦方向に表示する標準動作は残し、横位置だけを維持する。
        if (_folderTreeHorizontalRestorePending || sender is not TreeView tree) return;
        var scrollViewer = FindVisualChild<ScrollViewer>(tree);
        if (scrollViewer == null) return;
        var horizontalOffset = scrollViewer.HorizontalOffset;
        _folderTreeHorizontalRestorePending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            scrollViewer.ScrollToHorizontalOffset(horizontalOffset);
            _folderTreeHorizontalRestorePending = false;
        }));
    }

    /// <summary>
    /// DataGridのダブルクリックイベント
    /// </summary>
    private void DataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && sender is DataGrid dataGrid &&
            e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(dataGrid, source) is DataGridRow { Item: ThumbnailItem item } &&
            !IsInsideCheckBox(source, dataGrid))
        {
            OpenDoubleClickedItem(viewModel, item);
        }
    }

    /// <summary>
    /// ListBoxのダブルクリックイベント
    /// </summary>
    private void ThumbnailListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && sender is ListBox listBox &&
            e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(listBox, source) is ListBoxItem { Content: ThumbnailItem item } &&
            !IsInsideCheckBox(source, listBox))
        {
            OpenDoubleClickedItem(viewModel, item);
        }
    }

    private static bool IsInsideCheckBox(DependencyObject source, DependencyObject container)
    {
        for (var current = source; current != null && current != container;
             current = current is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                 ? System.Windows.Media.VisualTreeHelper.GetParent(current)
                 : LogicalTreeHelper.GetParent(current))
        {
            if (current is CheckBox) return true;
        }
        return false;
    }

    private static void OpenDoubleClickedItem(MainViewModel viewModel, ThumbnailItem item)
    {
        if (item.IsFolder)
            viewModel.LoadFolderCommand.Execute(item);
        else if (MainViewModel.IsVideoFile(item.FilePath))
            viewModel.OpenFileWithDefaultApp(item.FilePath);
    }

    /// <summary>
    /// TreeViewItem展開時のイベント
    /// </summary>
    private async void TreeViewItem_Expanded(object sender, RoutedEventArgs e)
    {
        if (sender is TreeViewItem item && item.DataContext is FolderTreeNode node)
        {
            await LoadSubFoldersAsync(node);
        }
    }

    /// <summary>
    /// サブフォルダを読み込む
    /// </summary>
    private Task LoadSubFoldersAsync(FolderTreeNode node)
    {
        if (_folderLoads.TryGetValue(node, out var existing))
            return existing;

        if (string.IsNullOrEmpty(node.FullPath) || node.Children.Count == 0 ||
            node.Children[0].Name != "読み込み中...")
            return Task.CompletedTask;

        var task = LoadSubFoldersCoreAsync(node);
        _folderLoads[node] = task;
        return task;
    }

    /// <summary>
    /// サブフォルダをバックグラウンドで列挙する
    /// </summary>
    private async Task LoadSubFoldersCoreAsync(FolderTreeNode node)
    {
        // 呼び出し元が進行中のタスクを登録してから処理を開始する。
        await Task.Yield();
        try
        {
            var folders = await Task.Run(() =>
            {
                var result = new List<(string Name, string Path, bool HasChildren)>();
                foreach (var path in Directory.EnumerateDirectories(node.FullPath))
                {
                    try
                    {
                        var info = new DirectoryInfo(path);
                        if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                            continue;

                        bool hasChildren;
                        try { hasChildren = Directory.EnumerateDirectories(path).Any(); }
                        catch { hasChildren = false; }
                        result.Add((info.Name, info.FullName, hasChildren));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        System.Diagnostics.Debug.WriteLine($"フォルダ取得エラー: {path}, {ex.Message}");
                    }
                }
                return result;
            });

            node.Children.Clear();
            for (var index = 0; index < folders.Count; index++)
            {
                var folder = folders[index];
                var child = new FolderTreeNode { Name = folder.Name, FullPath = folder.Path, Icon = "Resources/Icons/folder.png" };
                if (folder.HasChildren)
                    child.Children.Add(new FolderTreeNode { Name = "読み込み中..." });
                node.Children.Add(child);
                if (index % 32 == 31)
                    await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"サブフォルダ読み込みエラー: {ex.Message}");
        }
        finally
        {
            _folderLoads.Remove(node);
        }
    }

    /// <summary>
    /// 画像のマウスホイールイベント（ズーム制御）
    /// </summary>
    private void PreviewImage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (DataContext is MainViewModel viewModel)
            {
                if (e.Delta > 0)
                {
                    viewModel.ZoomInCommand.Execute(null);
                }
                else
                {
                    viewModel.ZoomOutCommand.Execute(null);
                }
            }
            e.Handled = true;
        }
    }

    /// <summary>
    /// スクロールビューアのマウスホイールイベント（画像切り替え）
    /// </summary>
    private void ImageScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
        {
            if (DataContext is MainViewModel viewModel)
            {
                if (e.Delta > 0)
                {
                    viewModel.PreviousImageCommand.Execute(null);
                }
                else
                {
                    viewModel.NextImageCommand.Execute(null);
                }
            }
            e.Handled = true;
        }
    }

    /// <summary>
    /// 画像のマウス左ボタン押下イベント（ドラッグ開始）
    /// </summary>
    private void PreviewImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Image image) return;

        _lastMousePosition = e.GetPosition(ImageScrollViewer);

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            // Ctrl+ドラッグ = パン操作
            _isDragging = true;
            image.CaptureMouse();
        }
        else
        {
            // 通常ドラッグ = ファイルD&D開始準備
            _isDragging = false;
            _dragStartPoint = e.GetPosition(null);
            _isDragStarting = true;
        }
        e.Handled = true;
    }

    /// <summary>
    /// 画像のマウス左ボタン解放イベント（ドラッグ終了）
    /// </summary>
    private void PreviewImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Image image && _isDragging)
        {
            _isDragging = false;
            image.ReleaseMouseCapture();
        }
        _isDragStarting = false;
        e.Handled = true;
    }

    /// <summary>
    /// 画像のマウス移動イベント（パン操作 or ファイルD&D）
    /// </summary>
    private void PreviewImage_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;

        if (_isDragging)
        {
            // Ctrl+ドラッグ = パン
            Point currentPosition = e.GetPosition(ImageScrollViewer);
            double deltaX = currentPosition.X - _lastMousePosition.X;
            double deltaY = currentPosition.Y - _lastMousePosition.Y;
            ImageScrollViewer.ScrollToHorizontalOffset(ImageScrollViewer.HorizontalOffset - deltaX);
            ImageScrollViewer.ScrollToVerticalOffset(ImageScrollViewer.VerticalOffset - deltaY);
            _lastMousePosition = currentPosition;
            e.Handled = true;
        }
        else if (_isDragStarting)
        {
            // 通常ドラッグ = ファイルD&D
            var pos = e.GetPosition(null);
            var diff = _dragStartPoint - pos;
            if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            _isDragStarting = false;

            if (DataContext is not MainViewModel vm) return;

            // 現在表示中のファイルをD&Dデータに乗せる
            var items = vm.SelectedThumbnail != null
                ? new List<KoExplorer.Models.ThumbnailItem> { vm.SelectedThumbnail }
                : new List<KoExplorer.Models.ThumbnailItem>();
            if (items.Count == 0 || items[0].IsFolder) return;

            var paths = items.Select(i => i.FilePath).ToArray();
            var data = new DataObject(DataFormats.FileDrop, paths);
            data.SetData("KoExplorerItems", items);

            if (sender is DependencyObject dep)
                DragDrop.DoDragDrop(dep, data, DragDropEffects.Move | DragDropEffects.Copy);
        }
    }

    /// <summary>
    /// 指定パスのTreeViewItemを展開・選択
    /// </summary>
    public async Task ExpandTreeToPathAsync(string targetPath)
    {
        if (string.IsNullOrEmpty(targetPath))
            return;

        // TreeViewのルートノードから検索
        foreach (var item in FolderTreeView.Items)
        {
            var container = FolderTreeView.ItemContainerGenerator.ContainerFromItem(item) as TreeViewItem;
            if (container != null)
            {
                if (await ExpandTreeViewItemToPathAsync(container, targetPath))
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// アドレスバーのキー入力（Enterで移動、Escで元に戻す）
    /// </summary>
    private void AddressBar_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (DataContext is MainViewModel vm)
                vm.NavigateToAddressCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (DataContext is MainViewModel vm)
                AddressBar.Text = vm.AddressBarPath = vm.AddressBarPath; // 元に戻す
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    /// <summary>
    /// アドレスバーにフォーカスが当たったとき全選択
    /// </summary>
    private void AddressBar_GotFocus(object sender, RoutedEventArgs e)
    {
        AddressBar.SelectAll();
    }

    /// <summary>
    /// アドレスバーの移動ボタン
    /// </summary>
    private void AddressBarGo_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.NavigateToAddressCommand.Execute(null);
    }

    /// <summary>
    /// フォルダを開くボタンクリック
    /// </summary>
    private async void OpenFolderButton_Click(object sender, RoutedEventArgs e)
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

        var folderPath = Path.GetDirectoryName(dialog.FileName);
        if (string.IsNullOrEmpty(folderPath) || !await Task.Run(() => Directory.Exists(folderPath)))
        {
            return;
        }

        // 左ペインのツリーを展開・選択するだけ
        // → FolderTreeView_SelectedItemChanged が発火して右ペインも更新される
        await ExpandTreeToPathAsync(folderPath);
    }

    /// <summary>
    /// テストボタンクリック
    /// </summary>
    private async void TestTreeButton_Click(object sender, RoutedEventArgs e)
    {
#if DEBUG
        // テスト用パス
        var testPath = @"H:\(01)写真データ";
        
        AddDebugLog("=== テスト開始 ===");
        AddDebugLog($"対象パス: {testPath}");

        if (DataContext is MainViewModel vm)
        {
            vm.StatusText = $"テスト開始: {testPath}";
            AddDebugLog($"FolderTree.Count: {vm.FolderTree.Count}");
        }

        if (!Directory.Exists(testPath))
        {
            AddDebugLog($"❌ フォルダが存在しません: {testPath}");
            if (DataContext is MainViewModel vm2)
            {
                vm2.StatusText = $"テスト失敗: フォルダが存在しません";
            }
            MessageBox.Show($"フォルダが存在しません:\n{testPath}", "テストエラー", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // ツリーを展開
        await ExpandTreeToPathAsync(testPath);

        if (DataContext is MainViewModel vm3)
        {
            vm3.StatusText = $"テスト完了: {testPath}";
        }
        
        AddDebugLog("=== テスト完了 ===");
#endif
    }

    /// <summary>
    /// TreeViewItemを再帰的に展開して目的のパスを選択
    /// </summary>
    private async Task<bool> ExpandTreeViewItemToPathAsync(TreeViewItem treeViewItem, string targetPath)
    {
        if (treeViewItem.DataContext is FolderTreeNode node)
        {
            AddDebugLog($"チェック中: {node.Name} ({node.FullPath})");

            // 完全一致
            if (string.Equals(node.FullPath, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                AddDebugLog($"✅ 完全一致: {node.FullPath}");
                treeViewItem.IsExpanded = true;
                treeViewItem.IsSelected = true;
                treeViewItem.BringIntoView();
                return true;
            }

            // パスの途中（展開して子を検索）
            if (!string.IsNullOrEmpty(node.FullPath))
            {
                // パス比較用の正規化
                var nodePathForComparison = node.FullPath;
                // ドライブルート（例: "C:\"）は既に \ で終わっているので追加しない
                if (!nodePathForComparison.EndsWith(Path.DirectorySeparatorChar.ToString()))
                {
                    nodePathForComparison += Path.DirectorySeparatorChar;
                }

                AddDebugLog($"比較: '{targetPath}' が '{nodePathForComparison}' で始まるか？");

                if (targetPath.StartsWith(nodePathForComparison, StringComparison.OrdinalIgnoreCase))
                {
                    AddDebugLog($"📂 部分一致（展開）: {node.FullPath}");
                    
                    // 展開
                    treeViewItem.IsExpanded = true;
                    
                    // 子ノードを読み込む（遅延読み込み対応）
                    await LoadSubFoldersAsync(node);
                    AddDebugLog($"子ノード数: {node.Children.Count}");
                    
                    // ItemContainerGeneratorを更新
                    treeViewItem.UpdateLayout();

                    // 子アイテムを検索
                    int childContainerCount = 0;
                    foreach (var childItem in treeViewItem.Items)
                    {
                        var childContainer = treeViewItem.ItemContainerGenerator.ContainerFromItem(childItem) as TreeViewItem;
                        if (childContainer != null)
                        {
                            childContainerCount++;
                            if (await ExpandTreeViewItemToPathAsync(childContainer, targetPath))
                            {
                                return true;
                            }
                        }
                    }
                    
                    if (childContainerCount == 0)
                    {
                        AddDebugLog($"⚠ 子コンテナが取得できない（Items={treeViewItem.Items.Count}）");
                    }
                }
                else
                {
                    AddDebugLog($"❌ 一致しない");
                }
            }

            // FullPathが空の場合（クイックアクセス、PCなど）、子を検索
            if (string.IsNullOrEmpty(node.FullPath))
            {
                AddDebugLog($"📁 ルートノード展開: {node.Name}");
                treeViewItem.IsExpanded = true;
                treeViewItem.UpdateLayout();

                foreach (var childItem in treeViewItem.Items)
                {
                    var childContainer = treeViewItem.ItemContainerGenerator.ContainerFromItem(childItem) as TreeViewItem;
                    if (childContainer != null)
                    {
                        if (await ExpandTreeViewItemToPathAsync(childContainer, targetPath))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    #region 右クリックメニュー

    /// <summary>
    /// DataGridヘッダーのチェックボックスクリック（全選択/全解除）
    /// </summary>
    private void CheckAllHeader_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (sender is CheckBox cb)
        {
            if (cb.IsChecked == true)
                vm.CheckAllCommand.Execute(null);
            else
                vm.UncheckAllCommand.Execute(null);
        }
    }

    private ItemsControl? _contextMenuOwner;
    private ThumbnailItem? _contextMenuTarget;
    private List<ThumbnailItem> _contextMenuSelection = new();

    private void FileList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ItemsControl control || e.OriginalSource is not DependencyObject source) return;
        _contextMenuOwner = control;
        var container = ItemsControl.ContainerFromElement(control, source);
        _contextMenuTarget = container switch
        {
            DataGridRow row => row.Item as ThumbnailItem,
            ListBoxItem listItem => listItem.Content as ThumbnailItem,
            _ => null
        };
        _contextMenuSelection.Clear();
        if (_contextMenuTarget == null) return;

        if (control is DataGrid grid)
        {
            if (!grid.SelectedItems.Contains(_contextMenuTarget))
            {
                grid.SelectedItems.Clear();
                grid.SelectedItem = _contextMenuTarget;
            }
            _contextMenuSelection = grid.SelectedItems.OfType<ThumbnailItem>().ToList();
        }
        else if (control is ListBox list)
        {
            if (!list.SelectedItems.Contains(_contextMenuTarget))
            {
                list.SelectedItems.Clear();
                list.SelectedItem = _contextMenuTarget;
            }
            _contextMenuSelection = list.SelectedItems.OfType<ThumbnailItem>().ToList();
        }
        if (!_contextMenuSelection.Contains(_contextMenuTarget))
            _contextMenuSelection = new List<ThumbnailItem> { _contextMenuTarget };
    }

    private void FileList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not ItemsControl control) { e.Handled = true; return; }
        if (_contextMenuOwner != control)
        {
            _contextMenuTarget = control switch
            {
                DataGrid grid => grid.SelectedItem as ThumbnailItem,
                ListBox list => list.SelectedItem as ThumbnailItem,
                _ => null
            };
            _contextMenuSelection = control switch
            {
                DataGrid grid => grid.SelectedItems.OfType<ThumbnailItem>().ToList(),
                ListBox list => list.SelectedItems.OfType<ThumbnailItem>().ToList(),
                _ => new List<ThumbnailItem>()
            };
        }
        if (_contextMenuTarget == null)
        {
            _contextMenuOwner = null;
            e.Handled = true;
        }
        else if (_contextMenuSelection.Count == 0) _contextMenuSelection.Add(_contextMenuTarget);
    }

    private void FileList_ContextMenuClosing(object sender, ContextMenuEventArgs e)
    {
        _contextMenuOwner = null;
    }

    private void ContextMenu_Open_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        var item = _contextMenuTarget;
        if (item == null) return;
        if (item.IsFolder)
            vm.LoadFolderCommand.Execute(item);
        else
            vm.OpenFileWithDefaultApp(item.FilePath);
    }

    private void ContextMenu_Explorer_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || _contextMenuTarget == null) return;
        vm.OpenItemInExplorer(_contextMenuTarget);
    }

    private void ContextMenu_Cut_Click(object sender, RoutedEventArgs e) => CopyContextFiles(cut: true);
    private void ContextMenu_Copy_Click(object sender, RoutedEventArgs e) => CopyContextFiles(cut: false);

    private void CopyContextFiles(bool cut)
    {
        if (DataContext is not MainViewModel vm) return;
        vm.CopyItemsToClipboard(_contextMenuSelection, cut);
    }

    private void ContextMenu_CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.CopyItemPathsToClipboard(_contextMenuSelection);
    }

    private void ContextMenu_Rename_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || _contextMenuSelection.Count != 1 || _contextMenuTarget == null)
        {
            if (DataContext is MainViewModel viewModel) viewModel.StatusText = "名前の変更は1つの項目を選択してください";
            return;
        }
        vm.RenameSingleItem(_contextMenuTarget);
    }

    private void ContextMenu_Delete_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.DeleteItemsToRecycleBin(_contextMenuSelection.ToList());
    }

    #endregion

    #region ドラッグ&ドロップ（右ペイン → 左ペインのツリー / 右ペイン内フォルダ）

    private Point _dragStartPoint;
    private bool _isDragStarting = false;
    private bool _isDeferringSelection = false;
    private TreeViewItem? _lastHighlightedTreeItem = null;
    private DataGridRow? _lastHighlightedRow = null;
    private List<KoExplorer.Models.ThumbnailItem> _dragSnapshot = new();

    // DataGrid全体でPreviewMouseLeftButtonDownをフック
    private void DataGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == ModifierKeys.Shift)
        {
            _isDragStarting = false;
            _isDeferringSelection = false;
            _dragSnapshot.Clear();
            return;
        }

        if (DataContext is not MainViewModel vm) return;

        // クリックされた要素がDataGridRow上かどうか確認
        ThumbnailItem? clickedItem = null;
        var element = e.OriginalSource as DependencyObject;
        while (element != null)
        {
            if (element is DataGridRow dgr) { clickedItem = dgr.Item as ThumbnailItem; break; }
            // ScrollBar等のDataGridRow外の要素はドラッグ対象外
            if (element is System.Windows.Controls.Primitives.ScrollBar ||
                element is System.Windows.Controls.Primitives.Track ||
                element is System.Windows.Controls.Primitives.Thumb)
            {
                _isDragStarting = false;
                _isDeferringSelection = false;
                _dragSnapshot.Clear();
                return;
            }
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }

        // DataGridRow上でなければドラッグ開始しない
        if (clickedItem == null)
        {
            _isDragStarting = false;
            _isDeferringSelection = false;
            _dragSnapshot.Clear();
            return;
        }

        _dragStartPoint = e.GetPosition(null);

        if (vm.SelectedItems.Count > 1 && vm.SelectedItems.Contains(clickedItem))
        {
            _dragSnapshot = vm.SelectedItems.ToList();
            _isDeferringSelection = true;
            _isDragStarting = true;
            e.Handled = true;
        }
        else
        {
            _dragSnapshot.Clear();
            _isDeferringSelection = false;
            _isDragStarting = true;
        }
    }

    // マウスボタンを離したとき（ドラッグせずに離した場合）選択を確定する
    private void DataGrid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDeferringSelection)
        {
            _isDeferringSelection = false;
            _isDragStarting = false;
            _dragSnapshot.Clear();

            // クリックされた行を選択確定
            var element = e.OriginalSource as DependencyObject;
            while (element != null)
            {
                if (element is DataGridRow dgr)
                {
                    FileDataGrid.SelectedItems.Clear();
                    FileDataGrid.SelectedItem = dgr.Item;
                    break;
                }
                element = System.Windows.Media.VisualTreeHelper.GetParent(element);
            }
        }
        else
        {
            _isDragStarting = false;
        }
    }

    // DataGrid全体でPreviewMouseMoveをフック（確実にドラッグ開始できる）
    private void DataGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragStarting || e.LeftButton != MouseButtonState.Pressed) return;

        var pos = e.GetPosition(null);
        var diff = _dragStartPoint - pos;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _isDragStarting = false;
        _isDeferringSelection = false;

        if (DataContext is not MainViewModel vm) return;

        var items = _dragSnapshot.Count > 0 ? _dragSnapshot
                  : vm.SelectedItems.Count > 0 ? vm.SelectedItems.ToList()
                  : vm.SelectedThumbnail != null ? new List<KoExplorer.Models.ThumbnailItem> { vm.SelectedThumbnail }
                  : new List<KoExplorer.Models.ThumbnailItem>();
        _dragSnapshot.Clear();

        if (items.Count == 0) return;

        var paths = items.Select(i => i.FilePath).ToArray();
        var data = new DataObject(DataFormats.FileDrop, paths);
        data.SetData("KoExplorerItems", items);

        DragDrop.DoDragDrop(FileDataGrid, data, DragDropEffects.Move | DragDropEffects.Copy);
    }

    // 旧DataGridRow用ハンドラ（XAMLのRowStyleから削除済みだが参照が残る場合のため空実装）
    private void DataGridRow_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) { }
    private void DataGridRow_MouseMove(object sender, MouseEventArgs e) { }

    // 右ペイン内のフォルダ行へのDragOver
    private void DataGridRow_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("KoExplorerItems") && !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (sender is DataGridRow row && row.Item is ThumbnailItem item && item.IsFolder && item.FileName != "..")
        {
            if (_lastHighlightedRow != null && _lastHighlightedRow != row)
                _lastHighlightedRow.Background = System.Windows.Media.Brushes.Transparent;
            row.Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromArgb(80, 0, 120, 212));
            _lastHighlightedRow = row;
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            if (_lastHighlightedRow != null)
            {
                _lastHighlightedRow.Background = System.Windows.Media.Brushes.Transparent;
                _lastHighlightedRow = null;
            }
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    // 右ペイン内のフォルダ行へのDrop
    private void DataGridRow_Drop(object sender, DragEventArgs e)
    {
        if (_lastHighlightedRow != null)
        {
            _lastHighlightedRow.Background = System.Windows.Media.Brushes.Transparent;
            _lastHighlightedRow = null;
        }

        if (sender is not DataGridRow row || row.Item is not ThumbnailItem folderItem || !folderItem.IsFolder) return;
        if (DataContext is not MainViewModel vm) return;

        _ = vm.MoveSelectedItemsToFolderAsync(folderItem.FilePath);
        e.Handled = true;
    }

    // ListBox用
    private void FileList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == ModifierKeys.Shift)
        {
            _isDragStarting = false;
            _dragSnapshot.Clear();
            return;
        }

        if (DataContext is not MainViewModel vm) return;

        // クリックされた要素がListBoxItem上かどうか確認
        ThumbnailItem? clickedItem = null;
        var element = e.OriginalSource as DependencyObject;
        while (element != null)
        {
            if (element is ListBoxItem lbi) { clickedItem = lbi.Content as ThumbnailItem; break; }
            // ScrollBar等のListBoxItem外の要素はドラッグ対象外
            if (element is System.Windows.Controls.Primitives.ScrollBar ||
                element is System.Windows.Controls.Primitives.Track ||
                element is System.Windows.Controls.Primitives.Thumb)
            {
                _isDragStarting = false;
                _dragSnapshot.Clear();
                return;
            }
            // チェックボックスはドラッグ開始しない（チェック操作を優先）
            if (element is CheckBox)
            {
                _isDragStarting = false;
                _dragSnapshot.Clear();
                return;
            }
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }

        // ListBoxItem上でなければドラッグ開始しない
        if (clickedItem == null)
        {
            _isDragStarting = false;
            _dragSnapshot.Clear();
            return;
        }

        if (vm.SelectedItems.Count > 1 && vm.SelectedItems.Contains(clickedItem))
            _dragSnapshot = vm.SelectedItems.ToList();
        else
            _dragSnapshot.Clear();

        _dragStartPoint = e.GetPosition(null);
        _isDragStarting = true;
    }

    private void FileList_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragStarting || e.LeftButton != MouseButtonState.Pressed) return;

        var pos = e.GetPosition(null);
        var diff = _dragStartPoint - pos;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _isDragStarting = false;

        if (DataContext is not MainViewModel vm) return;

        var items = _dragSnapshot.Count > 0 ? _dragSnapshot
                  : vm.SelectedItems.Count > 0 ? vm.SelectedItems.ToList()
                  : vm.SelectedThumbnail != null ? new List<KoExplorer.Models.ThumbnailItem> { vm.SelectedThumbnail }
                  : new List<KoExplorer.Models.ThumbnailItem>();
        _dragSnapshot.Clear();

        if (items.Count == 0) return;

        var paths = items.Select(i => i.FilePath).ToArray();
        var data = new DataObject(DataFormats.FileDrop, paths);
        data.SetData("KoExplorerItems", items);

        DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move | DragDropEffects.Copy);
    }

    // サムネイルListBox内のフォルダアイテムへのDragOver/Drop
    private ListBoxItem? _lastHighlightedListBoxItem = null;

    private void ThumbnailList_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("KoExplorerItems") && !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        // ホバー中のListBoxItemを取得
        ListBoxItem? hoveredItem = null;
        ThumbnailItem? hoveredData = null;
        var element = e.OriginalSource as DependencyObject;
        while (element != null)
        {
            if (element is ListBoxItem lbi && lbi.Content is ThumbnailItem ti)
            {
                hoveredItem = lbi;
                hoveredData = ti;
                break;
            }
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }

        // 前のハイライトを解除
        if (_lastHighlightedListBoxItem != null && _lastHighlightedListBoxItem != hoveredItem)
            _lastHighlightedListBoxItem.Background = System.Windows.Media.Brushes.Transparent;

        if (hoveredItem != null && hoveredData != null && hoveredData.IsFolder && hoveredData.FileName != "..")
        {
            hoveredItem.Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromArgb(80, 0, 120, 212));
            _lastHighlightedListBoxItem = hoveredItem;
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            _lastHighlightedListBoxItem = null;
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void ThumbnailList_Drop(object sender, DragEventArgs e)
    {
        if (_lastHighlightedListBoxItem != null)
        {
            _lastHighlightedListBoxItem.Background = System.Windows.Media.Brushes.Transparent;
            _lastHighlightedListBoxItem = null;
        }

        // ドロップ先のフォルダアイテムを取得
        ThumbnailItem? folderItem = null;
        var element = e.OriginalSource as DependencyObject;
        while (element != null)
        {
            if (element is ListBoxItem lbi && lbi.Content is ThumbnailItem ti && ti.IsFolder)
            {
                folderItem = ti;
                break;
            }
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }

        if (folderItem == null || DataContext is not MainViewModel vm) return;

        _ = vm.MoveSelectedItemsToFolderAsync(folderItem.FilePath);
        e.Handled = true;
    }

    private TreeViewItem? GetTreeViewItemFromPoint(TreeView treeView, Point point)
    {
        var element = treeView.InputHitTest(point) as DependencyObject;
        while (element != null)
        {
            if (element is TreeViewItem tvi) return tvi;
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }
        return null;
    }

    private void FolderTreeView_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("KoExplorerItems") && !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        // ハイライト更新
        var tvi = GetTreeViewItemFromPoint(FolderTreeView, e.GetPosition(FolderTreeView));
        if (_lastHighlightedTreeItem != null && _lastHighlightedTreeItem != tvi)
            _lastHighlightedTreeItem.Background = System.Windows.Media.Brushes.Transparent;

        if (tvi != null && tvi.DataContext is KoExplorer.Models.FolderTreeNode node && !string.IsNullOrEmpty(node.FullPath))
        {
            tvi.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(80, 0, 120, 212));
            _lastHighlightedTreeItem = tvi;
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void FolderTreeView_Drop(object sender, DragEventArgs e)
    {
        // ハイライト解除
        if (_lastHighlightedTreeItem != null)
        {
            _lastHighlightedTreeItem.Background = System.Windows.Media.Brushes.Transparent;
            _lastHighlightedTreeItem = null;
        }

        var tvi = GetTreeViewItemFromPoint(FolderTreeView, e.GetPosition(FolderTreeView));
        if (tvi?.DataContext is not KoExplorer.Models.FolderTreeNode node || string.IsNullOrEmpty(node.FullPath)) return;

        if (DataContext is not MainViewModel vm) return;

        _ = vm.MoveSelectedItemsToFolderAsync(node.FullPath);
        e.Handled = true;
    }

    #endregion
}
