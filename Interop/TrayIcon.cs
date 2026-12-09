using System.Runtime.InteropServices;

namespace Dogear.Interop;

/// <summary>
/// A hidden window that owns the tray icon and the system-wide new-note shortcut (Ctrl+Alt+N). It is never shown;
/// the app's dispatcher pumps its messages like any other window on the UI thread.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint WM_HOTKEY = 0x0312, WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_NULL = 0;
    private const uint WM_TRAY = 0x0400 + 1; // WM_USER + 1: the icon's mouse messages
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
    private const uint NIIF_INFO = 1, NIIF_RESPECT_QUIET_TIME = 0x80, NIN_BALLOONUSERCLICK = 0x0400 + 5;
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000, VK_N = 0x4E;
    private const uint MF_STRING = 0, MF_SEPARATOR = 0x800, TPM_RIGHTBUTTON = 2, TPM_RETURNCMD = 0x100;
    private const int CmdNewNote = 1, CmdShowList = 2, CmdQuit = 3, CmdUpdate = 4, HotkeyId = 1;

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public uint style;
        public WndProc lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private readonly WndProc _proc; // keep the callback alive
    private readonly IntPtr _hwnd;
    private readonly uint _taskbarCreated;
    private readonly IntPtr _icon;
    private readonly Action _newNote, _showList, _quit, _update;
    private readonly Action<bool> _sessionEnding;
    private readonly Func<string?> _updateLabel;
    private const uint WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016;
    private bool _shown;

    /// <param name="sessionEnding">Windows asked whether the app can end (true), or cancelled that (false).</param>
    /// <param name="updateLabel">The menu item for a newer version ("Update to Dogear 1.2.0"), or null when there's none.</param>
    /// <param name="update">Runs when that item is chosen.</param>
    public TrayIcon(string iconPath, Action newNote, Action showList, Action quit, Action<bool> sessionEnding,
        Func<string?> updateLabel, Action update)
    {
        (_newNote, _showList, _quit, _sessionEnding, _updateLabel, _update) = (newNote, showList, quit, sessionEnding, updateLabel, update);
        _proc = Proc;
        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = _proc,
            hInstance = GetModuleHandle(null),
            lpszClassName = "Dogear.Background",
        };
        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0x80 /* WS_EX_TOOLWINDOW */, wc.lpszClassName, "Dogear", 0x80000000 /* WS_POPUP */,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _icon = LoadImage(IntPtr.Zero, iconPath, 1 /* IMAGE_ICON */, GetSystemMetrics(49), GetSystemMetrics(50), 0x10 /* LR_LOADFROMFILE */);

        // Another app may already own the shortcut; the rest of Dogear works without it.
        if (!RegisterHotKey(_hwnd, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_N))
            Log.Error("Ctrl+Alt+N shortcut", new InvalidOperationException("The shortcut is already in use by another app."));
    }

    /// <summary>Shows or removes the icon in the notification area.</summary>
    public void SetVisible(bool visible)
    {
        if (visible == _shown) return;
        var data = NewData();
        if (visible)
        {
            data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            data.uCallbackMessage = WM_TRAY;
            data.hIcon = _icon;
            data.szTip = "Dogear";
            Shell_NotifyIcon(NIM_ADD, ref data);
        }
        else Shell_NotifyIcon(NIM_DELETE, ref data);
        _shown = visible;
    }

    /// <summary>Shows a notification from the icon (if it's shown); clicking it opens the notes list.</summary>
    public void ShowNotification(string title, string text)
    {
        if (!_shown) return;
        var data = NewData();
        data.uFlags = NIF_INFO;
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = NIIF_INFO | NIIF_RESPECT_QUIET_TIME;
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    /// <summary>Removes the icon and frees the shortcut (before the app exits).</summary>
    public void Dispose()
    {
        SetVisible(false);
        UnregisterHotKey(_hwnd, HotkeyId);
    }

    private NOTIFYICONDATA NewData() =>
        new() { cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = 1, szTip = "", szInfo = "", szInfoTitle = "" };

    private IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId) { _newNote(); return IntPtr.Zero; }
            // Windows is signing out or shutting down, or an installer is closing Dogear to update it. Its windows
            // get these messages too and close, but with the tray icon on that alone doesn't end the app (the
            // installer then fails to close it): quit as from the tray, keeping open notes open for next time.
            if (msg == WM_QUERYENDSESSION) { _sessionEnding(true); return 1; }
            if (msg == WM_ENDSESSION)
            {
                if (wParam != IntPtr.Zero) _quit();
                else _sessionEnding(false); // cancelled
                return IntPtr.Zero;
            }
            if (msg == WM_TRAY)
            {
                uint mouse = (uint)lParam.ToInt64() & 0xFFFF;
                if (mouse == WM_LBUTTONUP || mouse == NIN_BALLOONUSERCLICK) _showList();
                else if (mouse == WM_RBUTTONUP) ShowMenu();
                return IntPtr.Zero;
            }
            if (msg == _taskbarCreated && _shown)
            {
                // Explorer restarted and forgot the icon: add it again.
                _shown = false;
                SetVisible(true);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Tray icon", ex);
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        // A newer version is always offered here, even after its banner in the list was closed.
        if (_updateLabel() is { } update)
        {
            AppendMenu(menu, MF_STRING, (UIntPtr)CmdUpdate, update);
            AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
        }
        AppendMenu(menu, MF_STRING, (UIntPtr)CmdNewNote, "New note\tCtrl+Alt+N");
        AppendMenu(menu, MF_STRING, (UIntPtr)CmdShowList, "Notes list");
        AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
        AppendMenu(menu, MF_STRING, (UIntPtr)CmdQuit, "Quit Dogear");
        GetCursorPos(out var p);
        // The menu only closes on an outside click if its window is in front (a documented quirk of tray menus).
        SetForegroundWindow(_hwnd);
        int cmd = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, p.X, p.Y, 0, _hwnd, IntPtr.Zero);
        PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(menu);
        switch (cmd)
        {
            case CmdNewNote: _newNote(); break;
            case CmdShowList: _showList(); break;
            case CmdQuit: _quit(); break;
            case CmdUpdate: _update(); break;
        }
    }
}
