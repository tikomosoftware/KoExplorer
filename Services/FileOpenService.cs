using System.Diagnostics;

namespace KoExplorer.Services;

public interface IFileOpenService
{
    void Open(string filePath);
    void ShowInExplorer(string filePath, bool isFolder);
}

public sealed class FileOpenService : IFileOpenService
{
    public void Open(string filePath)
    {
        Process.Start(new ProcessStartInfo { FileName = filePath, UseShellExecute = true });
    }

    public void ShowInExplorer(string filePath, bool isFolder)
    {
        if (isFolder)
        {
            Open(filePath);
            return;
        }
        var startInfo = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        startInfo.ArgumentList.Add("/select,");
        startInfo.ArgumentList.Add(filePath);
        Process.Start(startInfo);
    }
}
