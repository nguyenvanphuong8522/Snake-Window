using System.Numerics;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>Đọc vị trí các cửa sổ đang mở trên Windows và dựng thành World. Cửa sổ của các con rắn tự được bỏ qua nhờ kiểu WS_EX_TOOLWINDOW.</summary>
static unsafe class DesktopScanner
{
    static readonly List<nint> Found = new(256);

    [UnmanagedCallersOnly]
    static int OnWindow(nint hwnd, nint _)
    {
        Found.Add(hwnd);
        return 1;
    }

    /// <summary>Không cần cửa sổ thì chỉ dựng các màn hình.</summary>
    public static void Scan(World world, bool windows)
    {
        world.Clear();
        foreach (var screen in Screen.AllScreens)
        {
            var w = screen.WorkingArea;
            world.AddScreen(new Box(w.Left, w.Top, w.Right, w.Bottom));
        }
        if (!windows) return;

        Found.Clear();
        Native.EnumWindows(&OnWindow, 0); // Windows trả về theo thứ tự từ trên xuống
        foreach (var hwnd in Found)
            if (TryGetAppWindow(hwnd, out var box))
                world.AddWindow(hwnd, box);
    }

    static nint _desk; // cửa sổ chứa các icon desktop

    /// <summary>
    /// Bấm Win + D thì Windows nhấc cả desktop lên trên các cửa sổ khác: Raised cho biết desktop đang nằm trên cửa sổ mốc hay không.
    /// Covered là cả thân rắn đang bị các cửa sổ khác che kín.
    /// </summary>
    public static (bool Raised, bool Covered) Look(nint mark, ReadOnlySpan<Vector2> body)
    {
        Found.Clear();
        Native.EnumWindows(&OnWindow, 0);
        if (_desk == 0 || !HoldsIcons(_desk)) _desk = Found.Find(HoldsIcons);

        const int Spots = 16; // xem chừng này điểm dọc thân, điểm nào cũng bị che thì coi là kín
        uint open = (1u << Spots) - 1;
        foreach (var hwnd in Found)
        {
            if (hwnd == mark) break;
            if (hwnd == _desk) return (true, open == 0);
            if (open == 0 || !TryGetAppWindow(hwnd, out var box)) continue;
            for (int i = 0; i < Spots; i++)
                if (box.Contains(body[i * (body.Length - 1) / (Spots - 1)])) open &= ~(1u << i);
        }
        return (false, open == 0);
    }

    public static bool Topmost(nint h) => (Native.GetWindowLong(h, -20) & Native.WS_EX_TOPMOST) != 0;

    /// <summary>Có cửa sổ "luôn trên cùng" của phần mềm khác đang che một mảng đáng kể của cửa sổ này không.</summary>
    public static bool Buried(nint window)
    {
        if (!TryGetAppWindow(window, out var own)) return false;
        Found.Clear();
        Native.EnumWindows(&OnWindow, 0);
        foreach (var hwnd in Found)
        {
            if (hwnd == window) break;
            if (!Topmost(hwnd) || Control.FromHandle(hwnd) != null || !TryGetAppWindow(hwnd, out var box)) continue;
            float w = Math.Min(own.R, box.R) - Math.Max(own.L, box.L), h = Math.Min(own.B, box.B) - Math.Max(own.T, box.T);
            if (w > 0 && h > 0 && w * h > 0.15f * (own.R - own.L) * (own.B - own.T)) return true;
        }
        return false;
    }

    static bool HoldsIcons(nint h) => Native.FindWindowEx(h, 0, "SHELLDLL_DefView", null) != 0;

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
