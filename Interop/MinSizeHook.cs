using System.Runtime.InteropServices;

namespace StickyNotes.Interop;

/// <summary>
/// Window subclass for our borderless windows:
/// - enforces a minimum size (in DIPs) by answering WM_GETMINMAXINFO;
/// - keeps the client area flush with the top edge (a resizable window without a title bar otherwise keeps a strip
///   of system frame above the content).
/// Keep the instance alive as long as the window.
/// </summary>
internal sealed class MinSizeHook
{
    private const uint WM_GETMINMAXINFO = 0x0024;
    private const uint WM_NCCALCSIZE = 0x0083;

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, IntPtr id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private readonly SubclassProc _proc; // referenced so the GC doesn't collect the callback
    private readonly double _minWidth, _minHeight;

    public MinSizeHook(IntPtr hwnd, double minWidth, double minHeight)
    {
        (_minWidth, _minHeight) = (minWidth, minHeight);
        _proc = Proc;
        SetWindowSubclass(hwnd, _proc, (IntPtr)0x5354, IntPtr.Zero);
        // Re-run WM_NCCALCSIZE now so the frame change applies before the window is first shown.
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020); // NOSIZE|NOMOVE|NOZORDER|NOACTIVATE|FRAMECHANGED
    }

    private IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            double scale = Win32.ScaleFor(hwnd);
            var info = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            info.MinTrackSize.X = (int)(_minWidth * scale);
            info.MinTrackSize.Y = (int)(_minHeight * scale);
            Marshal.StructureToPtr(info, lParam, false);
        }
        else if (msg == WM_NCCALCSIZE && wParam != IntPtr.Zero)
        {
            // lParam points at NCCALCSIZE_PARAMS, whose first member is the proposed window rect (in: window, out: client).
            // Let the default handling size the side/bottom resize borders, then pull the client area's top back up to
            // the window's top so no strip of system frame is left above our content.
            int top = Marshal.PtrToStructure<RECT>(lParam).Top;
            var result = DefSubclassProc(hwnd, msg, wParam, lParam);
            var client = Marshal.PtrToStructure<RECT>(lParam);
            client.Top = top;
            Marshal.StructureToPtr(client, lParam, false);
            return result;
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }
}
