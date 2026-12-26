using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SnakePet;

/// <summary>Ảnh 32-bit (premultiplied alpha) dùng chung cho cả ghi điểm ảnh trực tiếp lẫn GDI+.</summary>
sealed unsafe class Canvas : IDisposable
{
    nint _dib, _oldBitmap;
    Bitmap? _bitmap;

    public nint Dc { get; private set; }
    public uint* Pixels { get; private set; }
    public int Stride { get; private set; } // tính theo điểm ảnh
    public int Rows { get; private set; }
    public Graphics Graphics { get; private set; } = null!;
    public Bitmap Bitmap => _bitmap!;

    /// <summary>Đảm bảo đủ chỗ; chỉ cấp phát lại khi cần to hơn.</summary>
    public void Reserve(int w, int h)
    {
        if (_bitmap != null && Stride >= w && Rows >= h) return;
        w = (Math.Max(w, Stride) + 63) / 64 * 64;
        h = (Math.Max(h, Rows) + 63) / 64 * 64;
        Dispose();

        var info = new Native.BITMAPINFOHEADER { Size = sizeof(Native.BITMAPINFOHEADER), Width = w, Height = -h, Planes = 1, BitCount = 32 };
        Dc = Native.CreateCompatibleDC(0);
        _dib = Native.CreateDIBSection(Dc, &info, 0, out nint bits, 0, 0);
        if (_dib == 0) throw new OutOfMemoryException("CreateDIBSection");
        _oldBitmap = Native.SelectObject(Dc, _dib);
        Pixels = (uint*)bits;
        Stride = w;
        Rows = h;
        _bitmap = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        Graphics = Graphics.FromImage(_bitmap);
        Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Graphics.PixelOffsetMode = PixelOffsetMode.Half;
    }

    public void Dispose()
    {
        if (_bitmap == null) return;
        Graphics.Dispose();
        _bitmap.Dispose();
        _bitmap = null;
        Native.SelectObject(Dc, _oldBitmap);
        Native.DeleteObject(_dib);
        Native.DeleteDC(Dc);
    }
}
