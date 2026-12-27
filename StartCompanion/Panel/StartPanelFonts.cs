using System.Runtime.InteropServices;
using System.Text;
using Windows.UI.Xaml.Media;

internal static class StartPanelFonts
{
    private static FontFamily? persian;

    internal static FontFamily Persian => persian ??= LoadPersian();

    private static FontFamily LoadPersian()
    {
        var path = new StringBuilder(32768);
        var length = GetModuleFileName(Companion.PanelModule, path, path.Capacity);
        if (length > 0 && length < path.Capacity && Path.GetDirectoryName(path.ToString()) is { } directory)
        {
            var fontPath = Path.Combine(directory, "Fonts", "IRANSANS.TTF");
            if (File.Exists(fontPath))
            {
                const uint privateToProcess = 0x10;
                // The pinned panel and its private font share the Start host's lifetime.
                AddFontResourceEx(fontPath, privateToProcess, 0);
                return new FontFamily(new Uri(fontPath).AbsoluteUri + "#IRANSans, IRANSans, Segoe UI");
            }
        }

        return new FontFamily("IRANSans, Segoe UI");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetModuleFileNameW", CharSet = CharSet.Unicode)]
    private static extern int GetModuleFileName(nint module, StringBuilder path, int capacity);

    [DllImport("gdi32.dll", EntryPoint = "AddFontResourceExW", CharSet = CharSet.Unicode)]
    private static extern int AddFontResourceEx(string file, uint flags, nint reserved);
}
