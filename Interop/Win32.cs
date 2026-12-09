using System.Runtime.InteropServices;

namespace Dogear.Interop;

internal static class Win32
{
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    /// <summary>
    /// Brings a window to the front with the keyboard, while another app is in front (Ctrl+Alt+N). Activating it
    /// alone makes it look active, but Windows can leave the keyboard with the other app; sharing that app's input
    /// state for a moment lets the window take both.
    /// </summary>
    public static void TakeForeground(IntPtr hwnd)
    {
        uint other = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero), me = GetCurrentThreadId();
        bool attached = other != 0 && other != me && AttachThreadInput(me, other, true);
        try
        {
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            SetFocus(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(me, other, false);
        }
    }

    /// <summary>The mouse pointer's position on screen, in physical pixels.</summary>
    public static Windows.Graphics.PointInt32 CursorPosition()
    {
        GetCursorPos(out var p);
        return new Windows.Graphics.PointInt32(p.X, p.Y);
    }

    public static double ScaleFor(IntPtr hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>
    /// Colours the window's 1px system border. A window whose edges are one solid colour (the notes list) sets it to
    /// that colour so the edge is seamless; left at "none" the border pixel is see-through.
    /// </summary>
    public static void SetBorderColor(IntPtr hwnd, Windows.UI.Color color)
    {
        int colorRef = color.R | (color.G << 8) | (color.B << 16); // COLORREF is 0x00BBGGRR
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
    }

    /// <summary>Square corners (used while the notes pane is docked to a screen edge).</summary>
    public static void SetSquareCorners(IntPtr hwnd, bool square)
    {
        int pref = square ? 1 /* DWMWCP_DONOTROUND */ : DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
    }

    /// <summary>Rounded Windows 11 corners and no 1px accent border, so the window reads as a plain card.</summary>
    public static void ApplyNoteFrame(IntPtr hwnd)
    {
        int corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        int none = DWMWA_COLOR_NONE;
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref none, sizeof(int));
    }
}
