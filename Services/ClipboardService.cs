using System.Collections.Specialized;
using System.IO;
using System.Windows;

namespace KoExplorer.Services;

public interface IClipboardService
{
    void SetFiles(IReadOnlyList<string> paths, bool cut);
    void SetText(string text);
}

public sealed class ClipboardService : IClipboardService
{
    public void SetFiles(IReadOnlyList<string> paths, bool cut)
    {
        var files = new StringCollection();
        files.AddRange(paths.ToArray());
        var data = new DataObject();
        data.SetFileDropList(files);
        data.SetData("Preferred DropEffect", new MemoryStream(new byte[] { cut ? (byte)2 : (byte)1, 0, 0, 0 }));
        Clipboard.SetDataObject(data, true);
    }

    public void SetText(string text) => Clipboard.SetText(text);
}
