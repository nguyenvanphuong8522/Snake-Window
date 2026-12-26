using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>Đọc vị trí các cửa sổ đang mở trên Windows và dựng thành World.</summary>
static unsafe class DesktopScanner
{
    static readonly List<nint> Found = new(256);

    [UnmanagedCallersOnly]
    static int OnWindow(nint hwnd, nint _)
    {
        Found.Add(hwnd);
        return 1;
    }

    public static void Scan(World world, nint self, float clearance)
    {
        world.Clear();
        foreach (var screen in Screen.AllScreens)
        {
            var w = screen.WorkingArea;
            world.AddScreen(new Box(w.Left, w.Top, w.Right, w.Bottom));
        }

        Found.Clear();
        Native.EnumWindows(&OnWindow, 0); // Windows trả về theo thứ tự từ trên xuống
        foreach (var hwnd in Found)
            if (hwnd != self && TryGetAppWindow(hwnd, out var box))
                world.AddWindow(hwnd, box);

        world.Build(clearance);
    }

    static bool TryGetAppWindow(nint h, out Box box)
    {
        const int GWL_EXSTYLE = -20, DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;
        box = default;
        if (Native.IsWindowVisible(h) == 0 || Native.IsIconic(h) != 0) return false;

        int ex = Native.GetWindowLong(h, GWL_EXSTYLE);
        if ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE)) != 0) return false;
        if (Native.GetWindowTextLength(h) == 0) return false;

        // Cửa sổ "tàng hình": app UWP đang ngủ hoặc nằm ở desktop ảo khác.
        int cloaked = 0;
        if (Native.DwmGetWindowAttribute(h, DWMWA_CLOAKED, &cloaked, sizeof(int)) == 0 && cloaked != 0) return false;

        char* name = stackalloc char[32];
        int len = Native.GetClassName(h, name, 32);
        var cls = new ReadOnlySpan<char>(name, len);
        if (cls.SequenceEqual("Progman") || cls.SequenceEqual("WorkerW") || cls.SequenceEqual("Shell_TrayWnd")) return false;

        // Khung nhìn thấy thật, không tính viền bóng đổ.
        Native.RECT r;
        if (Native.DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, &r, sizeof(Native.RECT)) != 0) return false;
        if (r.Right - r.Left < 100 || r.Bottom - r.Top < 40) return false;

        box = new Box(r.Left, r.Top, r.Right, r.Bottom);
        return true;
    }
}
