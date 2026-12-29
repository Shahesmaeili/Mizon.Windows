using System.Runtime.InteropServices;
using System.Text;
using Windows.Foundation;

internal sealed class StartCloudCursor : IDisposable
{
    private const uint SetCursorMessage = 0x20;
    private const nuint SubclassId = 0x4D5A;
    private readonly Subclass _callback;
    private nint _window, _open, _closed, _current;
    private uint _dpi;
    private Rect _hoverBounds;
    private bool _grabbing;

    internal StartCloudCursor() => _callback = OnWindowMessage;

    internal void Show(bool grabbing, double scale, Rect hoverBounds)
    {
        var window = Companion.StartWindow;
        if (window == 0) return;
        if (_window != window)
        {
            Hide();
            if (!SetWindowSubclass(window, _callback, SubclassId, 0)) return;
            _window = window;
        }

        _hoverBounds = hoverBounds;
        _grabbing = grabbing;
        var dpi = double.IsFinite(scale) ? (uint)Math.Round(96 * Math.Clamp(scale, .5, 4)) : 96;
        if (_dpi != dpi)
        {
            _current = 0;
            ReleaseImages();
            _dpi = dpi;
        }

        ref var image = ref (grabbing ? ref _closed : ref _open);
        if (image == 0) image = Load(grabbing, dpi);
        _current = image != 0 ? image : LoadCursor(0, 32649); // IDC_HAND
        if (_current != 0 && GetCursor() != _current) _ = SetCursor(_current);
    }

    internal void Hide()
    {
        if (_window == 0) return;
        _ = RemoveWindowSubclass(_window, _callback, SubclassId);
        var wasOurCursor = _current != 0 && GetCursor() == _current;
        _current = 0;
        _window = 0;
        _grabbing = false;
        if (wasOurCursor) _ = SetCursor(LoadCursor(0, 32512)); // IDC_ARROW
    }

    private void ReleaseImages()
    {
        // Windows must no longer be displaying a cursor when its handle is destroyed.
        var active = GetCursor();
        if ((active != 0 && active == _open) || (active != 0 && active == _closed))
            _ = SetCursor(LoadCursor(0, 32512));
        if (_open != 0) _ = DestroyCursor(_open);
        if (_closed != 0) _ = DestroyCursor(_closed);
        _open = _closed = 0;
    }

    public void Dispose()
    {
        Hide();
        ReleaseImages();
    }

    private nint OnWindowMessage(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint reference)
    {
        if (message == SetCursorMessage && _current != 0 && (_grabbing || ContainsPointer(_hoverBounds)))
        {
            _ = SetCursor(_current);
            return 1;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    internal static bool ContainsPointer(Rect bounds) =>
        GetCursorPos(out var point) && point.X >= bounds.X && point.Y >= bounds.Y &&
        point.X < bounds.Right && point.Y < bounds.Bottom;

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        internal int X, Y;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetCursorPos(out CursorPoint point);

    private static nint Load(bool grabbing, uint dpi)
    {
        var module = new StringBuilder(32768);
        var length = GetModuleFileName(Companion.PanelModule, module, module.Capacity);
        if (length <= 0 || length >= module.Capacity || Path.GetDirectoryName(module.ToString()) is not { } directory)
            return 0;

        var path = Path.Combine(directory, "Cursors", grabbing ? "grabbing.cur" : "grab.cur");
        var width = Math.Max(16, GetSystemMetricsForDpi(13, dpi));
        var height = Math.Max(16, GetSystemMetricsForDpi(14, dpi));
        return LoadImage(0, path, 2, width, height, 0x10); // IMAGE_CURSOR, LR_LOADFROMFILE
    }

    private delegate nint Subclass(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint reference);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern bool SetWindowSubclass(nint hwnd, Subclass callback, nuint id, nuint reference);
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern bool RemoveWindowSubclass(nint hwnd, Subclass callback, nuint id);
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode)]
    private static extern nint LoadImage(nint instance, string path, uint type, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static extern nint LoadCursor(nint instance, nint resource);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetCursor(nint cursor);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetCursor();
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool DestroyCursor(nint cursor);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleFileNameW", CharSet = CharSet.Unicode)]
    private static extern int GetModuleFileName(nint module, StringBuilder path, int length);
}
