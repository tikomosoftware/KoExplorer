using System.Windows;
using KoExplorer.Models;
using Microsoft.VisualBasic.FileIO;

namespace KoExplorer.Services;

public interface IRecycleBinService
{
    bool Confirm(IReadOnlyList<ThumbnailItem> items);
    void MoveToRecycleBin(ThumbnailItem item);
}

public sealed class RecycleBinService : IRecycleBinService
{
    public bool Confirm(IReadOnlyList<ThumbnailItem> items)
    {
        var names = string.Join("\n", items.Take(5).Select(item => item.FileName));
        if (items.Count > 5) names += $"\n... 他 {items.Count - 5}個";
        var folderNotice = items.Any(item => item.IsFolder) ? "\nフォルダー内のファイルも一緒に移動します。" : "";
        return MessageBox.Show($"選択した {items.Count} 個の項目をゴミ箱に移動しますか？\n\n{names}{folderNotice}",
            "削除確認", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    public void MoveToRecycleBin(ThumbnailItem item)
    {
        if (item.IsFolder)
            FileSystem.DeleteDirectory(item.FilePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        else
            FileSystem.DeleteFile(item.FilePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }
}
