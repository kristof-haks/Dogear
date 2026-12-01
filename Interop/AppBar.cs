using System.Runtime.InteropServices;
using Windows.Graphics;

namespace StickyNotes.Interop;

/// <summary>
/// Registers a window as a Windows "app bar" docked to the left or right edge of a monitor. Windows then shrinks the
/// work area so maximized windows stop at the pane's edge.
/// </summary>
internal sealed class AppBar
{
    private const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    private const int ABN_POSCHANGED = 1;
    public const uint EdgeLeft = 0, EdgeRight = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT rect, int size);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, IntPtr id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private readonly IntPtr _hwnd;
    private readonly uint _callbackMessage;
    private readonly SubclassProc _proc; // keep the callback alive
    private readonly Action<RectInt32> _move;
    private RectInt32 _monitor;
    private int _width;

    public bool IsDocked { get; private set; }
    public uint Edge { get; private set; }

    /// <param name="move">Moves the window to the given outer rectangle (physical pixels).</param>
    public AppBar(IntPtr hwnd, Action<RectInt32> move)
    {
        _hwnd = hwnd;
        _move = move;
        _callbackMessage = RegisterWindowMessage("StickyNotes.AppBar");
        _proc = Proc;
        SetWindowSubclass(hwnd, _proc, (IntPtr)0x4142, IntPtr.Zero);
    }

    /// <param name="monitor">Full bounds of the monitor to dock on.</param>
    /// <param name="width">Visible width of the pane in physical pixels.</param>
    public void Dock(uint edge, RectInt32 monitor, int width)
    {
        if (!IsDocked)
        {
            var data = NewData();
            data.uCallbackMessage = _callbackMessage;
            SHAppBarMessage(ABM_NEW, ref data);
            IsDocked = true;
        }
        (Edge, _monitor, _width) = (edge, monitor, width);
        Reposition();
    }

    public void Undock()
    {
        if (!IsDocked) return;
        var data = NewData();
        SHAppBarMessage(ABM_REMOVE, ref data);
        IsDocked = false;
    }

    /// <summary>Claims the strip at the chosen edge (Windows adjusts it for the taskbar and other app bars) and moves there.</summary>
    public void Reposition()
    {
        if (!IsDocked) return;
        var data = NewData();
        data.uEdge = Edge;
        data.rc = new RECT { Left = _monitor.X, Top = _monitor.Y, Right = _monitor.X + _monitor.Width, Bottom = _monitor.Y + _monitor.Height };
        if (Edge == EdgeRight) data.rc.Left = data.rc.Right - _width;
        else data.rc.Right = data.rc.Left + _width;

        SHAppBarMessage(ABM_QUERYPOS, ref data);
        if (Edge == EdgeRight) data.rc.Left = data.rc.Right - _width;
        else data.rc.Right = data.rc.Left + _width;
        SHAppBarMessage(ABM_SETPOS, ref data);

        // The window has invisible resize borders; grow the outer rect so the visible edge sits exactly on the strip.
        GetWindowRect(_hwnd, out var outer);
        DwmGetWindowAttribute(_hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var visible, Marshal.SizeOf<RECT>());
        int l = visible.Left - outer.Left, r = outer.Right - visible.Right, b = outer.Bottom - visible.Bottom, t = visible.Top - outer.Top;
        var target = new RectInt32(data.rc.Left - l, data.rc.Top - t, data.rc.Right - data.rc.Left + l + r, data.rc.Bottom - data.rc.Top + t + b);
        if (target.X != outer.Left || target.Y != outer.Top || target.Width != outer.Right - outer.Left || target.Height != outer.Bottom - outer.Top)
            _move(target);
    }

    private APPBARDATA NewData() => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = _hwnd };

    private IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
    {
        if (msg == _callbackMessage && IsDocked && wParam.ToInt32() == ABN_POSCHANGED)
            Reposition(); // taskbar moved/resized or another app bar changed
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }
}
