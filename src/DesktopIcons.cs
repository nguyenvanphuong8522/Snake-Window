using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>Một icon trên desktop vừa được kéo tới. Id là mã của Windows cho icon đó, tính từ desktop.</summary>
sealed record DesktopIcon(byte[] Id, string Name);

/// <summary>
/// Giấu và cho hiện lại icon trên desktop bằng cách khoét ô trống ở khung vẽ icon, để lộ hình nền bên dưới.
/// Icon vẫn nằm nguyên chỗ cũ; không bao giờ xoá, dời, đổi tên hay sửa thuộc tính của file, cũng không đổi cài đặt desktop.
/// </summary>
static unsafe class DesktopIcons
{
    static Rectangle[] _holes = []; // các ô đang khoét, tính từ góc khung vẽ

    /// <summary>Lấy icon từ dữ liệu kéo thả. Trả về null nếu không phải kéo từ chính màn hình desktop.</summary>
    public static DesktopIcon? FromDrag(IDataObject? data)
    {
        try
        {
            // Cấu trúc CIDA: số icon, rồi vị trí của mã thư mục và mã từng icon.
            if (data?.GetData("Shell IDList Array") is not MemoryStream stream) return null;
            var raw = stream.ToArray();
            if (raw.Length < 12 || BitConverter.ToInt32(raw, 0) < 1) return null;
            int folder = BitConverter.ToInt32(raw, 4), item = BitConverter.ToInt32(raw, 8);
            if (BitConverter.ToUInt16(raw, folder) != 0) return null; // thư mục gốc của desktop có mã rỗng
            int end = item;
            for (int size; (size = BitConverter.ToUInt16(raw, end)) != 0;) end += size;
            var id = raw[item..(end + 2)];
            return NameOf(id) is string name ? new DesktopIcon(id, name) : null;
        }
        catch (Exception e) when (e is ArgumentException or COMException or InvalidCastException or ExternalException) { return null; }
    }

    /// <summary>Cỡ icon đang đặt cho desktop: 32 là nhỏ, 48 là vừa, 96 là lớn, hoặc cỡ lẻ khi lăn chuột với Ctrl. Chỉ đọc.</summary>
    public static int Size()
    {
        const int Medium = 48;
        try { return View() is IFolderView2 view && view.GetViewModeAndIconSize(out _, out int size) == 0 && size is >= 16 and <= 256 ? size : Medium; }
        catch (Exception e) when (e is COMException or InvalidCastException) { return Medium; }
    }

    static string? NameOf(byte[] id)
    {
        fixed (byte* p = id) return NameOf((nint)p);
    }

    static string? NameOf(nint id)
    {
        const uint DesktopAbsoluteParsing = 0x80028000;
        if (SHGetNameFromIDList(id, DesktopAbsoluteParsing, out nint text) != 0) return null;
        var name = Marshal.PtrToStringUni(text);
        Marshal.FreeCoTaskMem(text);
        return name;
    }

    /// <summary>Hình của icon, có nền trong suốt.</summary>
    public static Bitmap Picture(DesktopIcon icon, int size)
    {
        // Máy đang bận thì Windows có thể chưa kịp đưa hình xem trước: lấy icon của loại file, bí nữa thì icon chung.
        const int Any = 0, IconOnly = 4;
        return Picture(icon, size, Any) ?? Picture(icon, size, IconOnly) ?? SystemIcons.Application.ToBitmap();
    }

    static Bitmap? Picture(DesktopIcon icon, int size, int flags)
    {
        nint bitmap = 0, dc = 0;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            fixed (byte* p = icon.Id)
                if (SHCreateItemFromIDList((nint)p, ref iid, out var item) != 0
                    || ((IShellItemImageFactory)item).GetImage(new Native.SIZE { W = size, H = size }, flags, out bitmap) != 0) return null;
            var info = new BitmapInfo { Size = 40 };
            dc = CreateCompatibleDC(0);
            if (GetDIBits(dc, bitmap, 0, 0, null, &info, 0) == 0 || info.Width <= 0 || info.Height == 0) return null;
            int w = info.Width, h = Math.Abs(info.Height);
            info = new BitmapInfo { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
            var result = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            var bits = result.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, result.PixelFormat);
            GetDIBits(dc, bitmap, 0, (uint)h, (void*)bits.Scan0, &info, 0);
            bool clear = true;
            for (int i = 0; i < w * h && clear; i++) clear = ((uint*)bits.Scan0)[i] >> 24 == 0;
            if (clear) for (int i = 0; i < w * h; i++) ((uint*)bits.Scan0)[i] |= 0xFF000000; // hình không có kênh trong suốt
            result.UnlockBits(bits);
            return result;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ExternalException) { return null; }
        finally
        {
            if (dc != 0) DeleteDC(dc);
            if (bitmap != 0) DeleteObject(bitmap);
        }
    }

    /// <summary>
    /// Giấu đúng những icon này, các icon khác đều hiện. Gọi lại đều đặn trong lúc giấu để ô trống đi theo khi icon được sắp xếp lại.
    /// Trả về false nếu không giấu được; khi đó desktop vẫn nguyên như cũ.
    /// </summary>
    public static bool Hide(IReadOnlyList<DesktopIcon> icons)
    {
#if TUNE
        if (Twin.HandsOff) return false;
#endif
        if (icons.Count == 0) return ShowAll();
        try
        {
            nint frame = Frame();
            var view = View();
            var cell = default(Native.POINT);
            if (frame == 0 || view == null || view.GetSpacing(ref cell) != 0) return false;
            var holes = new List<Rectangle>();
            foreach (var icon in icons)
                fixed (byte* p = icon.Id)
                    if (view.GetItemPosition((nint)p, out var at) == 0) holes.Add(new Rectangle(at.X, at.Y, cell.X, cell.Y)); // không thấy là người dùng vừa xoá hay đổi tên nó
            if (holes.Count == 0) return ShowAll();
            if (holes.SequenceEqual(_holes)) return true;
            if (holes.Count > _holes.Length) view.SelectAndPositionItems(0, null, null, DeselectOthers);
            if (GetClientRect(frame, out var all) == 0) return false;
            nint region = CreateRectRgn(0, 0, all.Right, all.Bottom);
            foreach (var hole in holes)
            {
                nint cut = CreateRectRgn(hole.Left, hole.Top, hole.Right, hole.Bottom);
                const int Difference = 4;
                CombineRgn(region, region, cut, Difference);
                DeleteObject(cut);
            }
            if (SetWindowRgn(frame, region, 1) == 0) { DeleteObject(region); return false; }
            _holes = holes.ToArray();
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }

    /// <summary>Cho mọi icon hiện lại như bình thường. Gọi thừa cũng vô hại.</summary>
    public static bool ShowAll()
    {
#if TUNE
        if (Twin.HandsOff) return false;
#endif
        _holes = [];
        nint frame = Frame();
        return frame != 0 && SetWindowRgn(frame, 0, 1) != 0;
    }

    /// <summary>Cửa sổ vẽ các icon, nằm trong Progman hoặc một WorkerW của explorer.exe.</summary>
    static nint Frame()
    {
        nint top = FindWindowEx(0, 0, "Progman", null), view = FindWindowEx(top, 0, "SHELLDLL_DefView", null);
        for (nint w = 0; view == 0 && (w = FindWindowEx(0, w, "WorkerW", null)) != 0;) view = FindWindowEx(w, 0, "SHELLDLL_DefView", null);
        return view == 0 ? 0 : FindWindowEx(view, 0, "SysListView32", null);
    }

    const uint DeselectOthers = 4;

    /// <summary>Khung chứa icon của desktop, thuộc về explorer.exe.</summary>
    static IFolderView? View()
    {
        var windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!)!;
        object where = 0, root = null!;
        const int Desktop = 8, NeedDispatch = 1;
        if (windows.FindWindowSW(ref where, ref root, Desktop, out _, NeedDispatch, out var found) != 0 || found is not IServiceProvider services) return null;
        Guid service = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), iid = typeof(IShellBrowser).GUID;
        if (services.QueryService(ref service, ref iid, out var browser) != 0) return null;
        return ((IShellBrowser)browser).QueryActiveShellView(out var view) == 0 ? view as IFolderView : null;
    }

    // ------------------------------------------------------------------ Windows Shell

    struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, XPels, YPels, Used, Important;
        fixed int _colors[4];
    }

    [DllImport("shell32")] static extern int SHGetNameFromIDList(nint pidl, uint form, out nint name);
    [DllImport("shell32")] static extern int SHCreateItemFromIDList(nint pidl, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);
    [DllImport("gdi32")] static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* bits, BitmapInfo* info, uint usage);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern int DeleteDC(nint dc);
    [DllImport("gdi32")] static extern int DeleteObject(nint handle);
    [DllImport("gdi32")] static extern nint CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32")] static extern int CombineRgn(nint result, nint a, nint b, int mode);
    [DllImport("user32")] static extern int SetWindowRgn(nint window, nint region, int redraw);
    [DllImport("user32")] static extern int GetClientRect(nint window, out Native.RECT rect);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string? kind, string? title);

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Native.SIZE size, int flags, out nint bitmap);
    }

    // Các hàm _N chỉ để giữ đúng thứ tự, không được gọi.
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IShellWindows
    {
        void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8();
        [PreserveSig] int FindWindowSW(ref object where, ref object root, int kind, out int hwnd, int options, [MarshalAs(UnmanagedType.IDispatch)] out object found);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object found);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12();
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView
    {
        void _1(); void _2(); void _3();
        [PreserveSig] int Item(int index, out nint pidl);
        [PreserveSig] int ItemCount(uint flags, out int count);
        void _6(); void _7(); void _8();
        [PreserveSig] int GetItemPosition(nint pidl, out Native.POINT at);
        [PreserveSig] int GetSpacing(ref Native.POINT cell);
        void _11(); void _12(); void _13();
        [PreserveSig] int SelectAndPositionItems(uint count, nint* pidls, Native.POINT* points, uint flags);
    }

    [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView2
    {
        void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11();
        void _12(); void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20(); void _21(); void _22();
        void _23(); void _24(); void _25(); void _26(); void _27(); void _28(); void _29(); void _30(); void _31(); void _32(); void _33();
        [PreserveSig] int GetViewModeAndIconSize(out int mode, out int size);
    }

    /// <summary>Chỉ đọc: mô tả các icon đang có, dùng khi kiểm tra.</summary>
    internal static IEnumerable<(DesktopIcon Icon, Point At)> All(Action<string> say)
    {
        var list = new List<(DesktopIcon, Point)>();
        var view = View();
        if (view == null) { say("no desktop view"); return list; }
        var cell = default(Native.POINT);
        view.GetSpacing(ref cell);
        say($"cell {cell.X}x{cell.Y}");
        view.ItemCount(2, out int count);
        for (int i = 0; i < count; i++)
        {
            view.Item(i, out nint id);
            view.GetItemPosition(id, out var at);
            int end = 0;
            while (((byte*)id)[end] + ((byte*)id)[end + 1] * 256 is int size and not 0) end += size;
            list.Add((new DesktopIcon(new ReadOnlySpan<byte>((void*)id, end + 2).ToArray(), NameOf(id) ?? "?"), new Point(at.X, at.Y)));
            Marshal.FreeCoTaskMem(id);
        }
        return list;
    }
}
