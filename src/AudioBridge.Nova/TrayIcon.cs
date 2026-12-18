using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using AudioBridge.Service;

namespace AudioBridge.Nova;

/// <summary>Bridges the service's <see cref="INotifier"/> to the tray balloon API.</summary>
internal sealed class TrayNotifier : INotifier
{
    /// <summary>(title, message, info flags) - wired to the tray once it exists.</summary>
    public Action<string, string, uint>? Balloon { get; set; }

    public void Notify(string title, string message) =>
        Balloon?.Invoke(title, message, TrayIcon.NiifInfo);
}

/// <summary>
/// Win32 notification-area (system tray) icon: Shell_NotifyIcon with a right-click
/// context menu (Open / Enable-Disable AudioBridge / Reconnect / Exit - and nothing
/// else, per spec) and native balloon notifications. Pure P/Invoke, no dependencies.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    // Context-menu command IDs.
    private const int MenuOpen = 10;
    private const int MenuToggle = 11;
    private const int MenuReconnect = 12;
    private const int MenuExit = 13;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;

    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NifInfo = 0x20;

    public const uint NiifInfo = 0x1;
    public const uint NiifWarning = 0x2;
    public const uint NiifError = 0x3;

    private const uint WmAppCallback = 0x8001; // WM_APP + 1
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextmenu = 0x007B;

    private const uint TpmRetrunCmd = 0x0100;
    private const uint TpmRightButton = 0x0002;
    private const uint MF_STRING = 0x0000;
    private const uint MF_SEPARATOR = 0x0800;

    private readonly IntPtr _hwnd;
    private readonly IntPtr _hIcon;
    private readonly HwndSource _source;
    private readonly uint _iconId = 1;
    private bool _disposed;
    private string _toggleItemLabel = "Disable AudioBridge Nova";

    public event Action? OpenRequested;
    public event Action? ToggleRequested;
    public event Action? ReconnectRequested;
    public event Action? ExitRequested;

    public TrayIcon(IntPtr hwnd, IntPtr hIcon)
    {
        _hwnd = hwnd;
        _hIcon = hIcon;
        _source = HwndSource.FromHwnd(hwnd)
                  ?? throw new InvalidOperationException("The tray window has no HwndSource.");
        _source.AddHook(WndProc);

        var data = NewData();
        data.uFlags = NifMessage | NifIcon | NifTip;
        data.uCallbackMessage = WmAppCallback;
        data.hIcon = _hIcon;
        data.szTip = "AudioBridge Nova";
        Shell_NotifyIconW(NimAdd, ref data);
    }

    /// <summary>Extracts the first icon from an .ico file; falls back to the app icon.</summary>
    public static IntPtr LoadIconFromIco(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var large = new IntPtr[1];
                var small = new IntPtr[1];
                var count = ExtractIconExW(path, 0, large, small, 1);
                if (count > 0 && large[0] != IntPtr.Zero) return large[0];
            }
        }
        catch
        {
            // Fall through to the system icon.
        }

        return LoadIconW(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
    }

    private NOTIFYICONDATAW NewData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = _iconId,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != (int)WmAppCallback) return IntPtr.Zero;

        switch (lParam.ToInt32())
        {
            case WmLButtonDblClk:
            case WmLButtonUp:
                OpenRequested?.Invoke();
                handled = true;
                break;

            case WmRButtonUp:
            case WmContextmenu:
                ShowContextMenu();
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            AppendMenuW(menu, MF_STRING, MenuOpen, "Open");
            AppendMenuW(menu, MF_STRING, MenuToggle, _toggleItemLabel);
            AppendMenuW(menu, MF_STRING, MenuReconnect, "Reconnect");
            AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, MenuExit, "Exit");

            if (!GetCursorPos(out var point)) return;

            var command = TrackPopupMenuEx(menu, TpmRetrunCmd | TpmRightButton, point.X, point.Y, _hwnd, IntPtr.Zero);
            switch (command)
            {
                case MenuOpen: OpenRequested?.Invoke(); break;
                case MenuToggle: ToggleRequested?.Invoke(); break;
                case MenuReconnect: ReconnectRequested?.Invoke(); break;
                case MenuExit: ExitRequested?.Invoke(); break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    /// <summary>Keeps the toggle menu item label in sync with the enabled state.</summary>
    public void UpdateToggleLabel(bool enabled)
    {
        _toggleItemLabel = enabled ? "Disable AudioBridge Nova" : "Enable AudioBridge Nova";
    }

    /// <summary>Shows a native balloon (toast on Windows 10/11).</summary>
    public void Balloon(string title, string message, uint infoFlags)
    {
        if (_disposed) return;
        var data = NewData();
        data.uFlags = NifInfo;
        data.szInfo = Truncate(message, 255);
        data.szInfoTitle = Truncate(title, 63);
        data.dwInfoFlags = infoFlags;
        data.uTimeoutOrVersion = 0;
        Shell_NotifyIconW(NimModify, ref data);
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "â€¦";

    public void Dispose()
    {
        lock (this)
        {
            if (_disposed) return;
            _disposed = true;
        }

        try
        {
            var data = NewData();
            Shell_NotifyIconW(NimDelete, ref data);
        }
        catch
        {
            // Best effort.
        }

        try { _source.RemoveHook(WndProc); } catch { /* source already gone */ }
    }

    // ------------------------------------------------------------------ win32

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW pData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string libFileName, int iconIndex,
        IntPtr[] largeIcons, IntPtr[] smallIcons, uint nIcons);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lpmtp);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
}