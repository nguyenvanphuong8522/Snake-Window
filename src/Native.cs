using System.Runtime.InteropServices;

namespace SnakePet;

static unsafe class Native
{
    public const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
        WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    public const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_APP = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int W, H; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
    }

    [DllImport("user32")] public static extern int EnumWindows(delegate* unmanaged<nint, nint, int> cb, nint lp);
    [DllImport("user32")] public static extern int IsWindowVisible(nint h);
    [DllImport("user32")] public static extern int IsIconic(nint h);
    [DllImport("user32", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(nint h, int index);
    [DllImport("user32", EntryPoint = "GetWindowTextLengthW")] public static extern int GetWindowTextLength(nint h);
    [DllImport("user32", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(nint h, char* text, int max);
    [DllImport("user32", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)]
    public static extern nint FindWindowEx(nint parent, nint after, string? kind, string? title);
    [DllImport("user32", EntryPoint = "PostMessageW")] public static extern int PostMessage(nint h, int msg, nint w, nint l);
    [DllImport("user32")] public static extern int SetWindowPos(nint h, nint after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32")] public static extern int UpdateLayeredWindow(nint h, nint dcDst, POINT* dst, SIZE* size,
        nint dcSrc, POINT* src, uint key, BLENDFUNCTION* blend, uint flags);

    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint h, int attr, void* value, int size);
    [DllImport("dwmapi")] public static extern int DwmFlush();

    [DllImport("gdi32")] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] public static extern int DeleteDC(nint dc);
    [DllImport("gdi32")] public static extern nint CreateDIBSection(nint dc, BITMAPINFOHEADER* info, uint usage,
        out nint bits, nint section, uint offset);
    [DllImport("gdi32")] public static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] public static extern int DeleteObject(nint obj);
}
