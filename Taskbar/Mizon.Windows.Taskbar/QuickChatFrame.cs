using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mizon.Windows.Taskbar;

// Only the companion's own top-level WinUI chat HWND. Keep the whole window
// client-sized even when the presenter recomputes its frame on a DPI change.
internal static unsafe class QuickChatFrame
{
    private const nuint Id = 0x5143;

    internal static void Attach(nint hwnd)
    {
        if (SetWindowSubclass(hwnd, &Process, Id, 0) == 0)
        {
            TaskbarPaths.Log("Quick Chat client frame unavailable.");
            return;
        }
        const uint frameChanged = 0x20 | 0x10 | 0x04 | 0x02 | 0x01;
        Native.SetWindowPos(hwnd, 0, 0, 0, 0, 0, frameChanged);
    }

    internal static void Detach(nint hwnd) => RemoveWindowSubclass(hwnd, &Process, Id);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Process(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        switch (message)
        {
            case 0x0083: // WM_NCCALCSIZE: use the entire proposed window rectangle.
            case 0x0085: // WM_NCPAINT: no legacy non-client outline.
                return 0;
            case 0x0086: // WM_NCACTIVATE: update activation without repainting a frame.
                lParam = -1;
                break;
            case 0x0082: // WM_NCDESTROY
                Detach(hwnd);
                break;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern int SetWindowSubclass(nint hwnd,
        delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> callback, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern int RemoveWindowSubclass(nint hwnd,
        delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> callback, nuint id);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
}
