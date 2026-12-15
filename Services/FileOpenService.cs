using System.Diagnostics;

namespace KoExplorer.Services;

public interface IFileOpenService
{
    void Open(string filePath);
}

public sealed class FileOpenService : IFileOpenService
{
    public void Open(string filePath)
    {
        Process.Start(new ProcessStartInfo { FileName = filePath, UseShellExecute = true });
    }
}
