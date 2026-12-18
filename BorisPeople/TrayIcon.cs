using System.Runtime.InteropServices;

namespace BorisPeople;

/// <summary>
/// Notification-area icon for "minimise to tray": click to open, right-click for Open / Exit.
/// Plain Shell_NotifyIcon; its messages arrive on the main window, which is subclassed to catch them.
/// </summary>
public sealed partial class TrayIcon : IDisposable
{
    private const int WM_APP_TRAY = 0x8000 + 1;
    private const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205;
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    private const int MenuOpen = 1, MenuExit = 2;

    private readonly nint _hwnd;
    private readonly Action _open, _exit;
    private readonly SubclassProc _proc; // kept referenced so the GC doesn't collect the callback
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private bool _visible;

    // Small-icon size for this display, from the same .ico as the window; the tooltip matches the window title.
    private nint _icon;
    private string _tip = "Boris People";

    public TrayIcon(nint hwnd, Action open, Action exit)
    {
        _hwnd = hwnd;
        _open = open;
        _exit = exit;
        _proc = WndProc;
        SetWindowSubclass(hwnd, _proc, 1, 0);
        _icon = LoadIcon(App.IconPath);
    }

    /// <summary>Swaps the icon and tooltip (the seasonal ones, or back), updating the icon in place if it is showing.</summary>
    public void SetLook(string iconPath, string tip)
    {
        var old = _icon;
        _icon = LoadIcon(iconPath);
        _tip = tip;
        if (_visible)
        {
            var data = Data();
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }
        DestroyIcon(old);
    }

    private static nint LoadIcon(string path) =>
        LoadImage(0, path, 1 /* IMAGE_ICON */, GetSystemMetrics(49 /* SM_CXSMICON */), GetSystemMetrics(50), 0x10 /* LR_LOADFROMFILE */);

    public void Show()
    {
        if (!_visible)
        {
            var data = Data();
            _visible = Shell_NotifyIcon(NIM_ADD, ref data);
        }
    }

    public void Hide()
    {
        if (_visible)
        {
            var data = Data();
            Shell_NotifyIcon(NIM_DELETE, ref data);
            _visible = false;
        }
    }

    public void Dispose()
    {
        Hide();
        RemoveWindowSubclass(_hwnd, _proc, 1);
        DestroyIcon(_icon);
    }

    private NOTIFYICONDATA Data() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
        uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = _icon,
        szTip = _tip
    };

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam, nint id, nint data)
    {
        if (msg == WM_APP_TRAY)
        {
            switch ((int)lParam)
            {
                case WM_LBUTTONUP: _open(); break;
                case WM_RBUTTONUP: ShowMenu(); break;
            }
            return 0;
        }

        // Explorer restarted: the icon is gone, add it back.
        if (msg == _taskbarCreated && _visible)
        {
            _visible = false;
            Show();
        }

        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        AppendMenu(menu, 0, MenuOpen, "Open Boris People");
        AppendMenu(menu, 0x800 /* MF_SEPARATOR */, 0, null);
        AppendMenu(menu, 0, MenuExit, "Exit");
        GetCursorPos(out var pt);
        SetForegroundWindow(_hwnd); // otherwise the menu doesn't close when clicking elsewhere
        var choice = TrackPopupMenu(menu, 0x100 /* TPM_RETURNCMD */ | 0x20 /* TPM_BOTTOMALIGN */, pt.X, pt.Y, 0, _hwnd, 0);
        DestroyMenu(menu);

        if (choice == MenuOpen) _open();
        else if (choice == MenuExit) _exit();
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nint id, nint data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public nint hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    private struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nint id, nint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint instance, string name, int type, int cx, int cy, int flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, int flags, nint id, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, int flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
}
