using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace SnakePet;

/// <summary>
/// Card màn hình, gọi thẳng Direct3D 11 có sẵn trong Windows nên không phải kèm thêm thư viện nào.
/// Máy không có card dùng được thì Windows tự vẽ thay bằng CPU (WARP), hình vẫn y như vậy.
/// Mọi lỗi đều thành COMException; khi đó bỏ cả đối tượng này rồi tạo cái mới.
/// </summary>
sealed unsafe class Gpu : IDisposable
{
    const uint Bgra = 87, Real4 = 2, Waitable = 64;
    nint _device, _context, _chain, _back, _data, _dataView, _layer, _layerView, _layerTarget, _smooth, _raster;
    readonly nint[] _blocks = new nint[2];
    readonly List<nint> _owned = [];
    EventWaitHandle? _ready;
    int _room;

    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Đang nhờ CPU vẽ thay card màn hình.</summary>
    public bool Software { get; private set; }
    internal static bool ForceSoftware { get; set; }

    public Gpu(nint window, int w, int h)
    {
        try
        {
            Open();
            Connect(window, w, h);
            float* sampler = stackalloc float[13];
            uint* s = (uint*)sampler;
            (s[0], s[1], s[2], s[3], s[5], s[6], sampler[12]) = (0x15, 3, 3, 3, 1, 1, float.MaxValue); // mịn cả hai chiều, ra ngoài mép thì lấy màu ở mép
            Check(((delegate* unmanaged<nint, void*, nint*, int>)Table(_device)[23])(_device, s, Out(out nint smooth)));
            _smooth = smooth;
            uint* raster = stackalloc uint[10];
            (raster[0], raster[1], raster[6]) = (3, 1, 1); // tô kín, vẽ cả hai mặt
            Check(((delegate* unmanaged<nint, void*, nint*, int>)Table(_device)[22])(_device, raster, Out(out nint filled)));
            _raster = filled;
            for (int i = 0; i < 2; i++) _blocks[i] = Buffer(256, 4);
        }
        catch { Dispose(); throw; }
    }

    // ------------------------------------------------------------------ mở card và nối vào cửa sổ

    void Open()
    {
        uint* levels = stackalloc uint[] { 0xB000, 0xA100, 0xA000 };
        int hr = -1;
        foreach (uint driver in ForceSoftware ? [5u] : (uint[])[1, 5]) // card thật trước, rồi tới WARP
        {
            fixed (nint* device = &_device, context = &_context) hr = D3D11CreateDevice(0, driver, 0, 0x20, levels, 3, 7, device, null, context);
            Software = driver == 5;
            if (hr >= 0) return;
        }
        Check(hr);
    }

    void Connect(nint window, int w, int h)
    {
        nint device = 0, adapter = 0, factory = 0, chain = 0;
        try
        {
            device = Ask(_device, new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"));
            Check(((delegate* unmanaged<nint, nint*, int>)Table(device)[7])(device, &adapter));
            var id = new Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
            Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Table(adapter)[6])(adapter, &id, &factory));
            // Hai khung thay nhau, đưa thẳng cho Windows ghép nên không có bước chép thừa.
            uint* d = stackalloc uint[] { (uint)w, (uint)h, Bgra, 0, 1, 0, 0x20, 2, 1, 4, 3, Waitable };
            Check(((delegate* unmanaged<nint, nint, nint, void*, void*, nint, nint*, int>)Table(factory)[15])(factory, _device, window, d, null, 0, &chain));
            ((delegate* unmanaged<nint, nint, uint, int>)Table(factory)[8])(factory, window, 3); // Alt+Enter để cửa sổ tự lo
            _chain = Ask(chain, new("a8be2ac4-199f-4946-b331-79599fb98de7"));
            Check(((delegate* unmanaged<nint, uint, int>)Table(_chain)[31])(_chain, 1)); // chỉ chờ sẵn một khung: rắn quay theo chuột ngay
            _ready = new EventWaitHandle(false, EventResetMode.AutoReset);
            _ready.SafeWaitHandle.Dispose();
            _ready.SafeWaitHandle = new(((delegate* unmanaged<nint, nint>)Table(_chain)[33])(_chain), true);
        }
        finally { Drop(ref chain); Drop(ref factory); Drop(ref adapter); Drop(ref device); }
        (Width, Height) = (w, h);
        Back();
    }

    void Back()
    {
        nint image = 0;
        var id = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        Check(((delegate* unmanaged<nint, uint, Guid*, nint*, int>)Table(_chain)[9])(_chain, 0, &id, &image));
        try { _back = Target(image); }
        finally { Drop(ref image); }
    }

    /// <summary>Chờ tới lúc màn hình nhận được khung mới; gọi từ luồng khác được. False là chờ hoài không thấy.</summary>
    public bool Ready(int ms)
    {
        try { return _ready?.WaitOne(ms) ?? false; }
        catch (ObjectDisposedException) { return false; }
    }

    public void Resize(int w, int h)
    {
        if (w == Width && h == Height) return;
        Aim(0);
        Drop(ref _back);
        Check(((delegate* unmanaged<nint, uint, uint, uint, uint, uint, int>)Table(_chain)[13])(_chain, 0, (uint)w, (uint)h, 0, Waitable));
        (Width, Height) = (w, h);
        Drop(ref _layerTarget); Drop(ref _layerView); Drop(ref _layer);
        Back();
    }

    public void Present() => Check(((delegate* unmanaged<nint, uint, uint, int>)Table(_chain)[8])(_chain, 1, 0));

    // ------------------------------------------------------------------ đồ dùng để vẽ

    nint Buffer(int bytes, uint bind)
    {
        uint* d = stackalloc uint[] { (uint)bytes, 2, bind, 0x10000, 0, 0 };
        Check(((delegate* unmanaged<nint, void*, void*, nint*, int>)Table(_device)[3])(_device, d, null, Out(out nint made)));
        return made;
    }

    nint Texture(int w, int h, uint usage, uint bind, uint access, void* from)
    {
        uint* d = stackalloc uint[] { (uint)w, (uint)h, 1, 1, Bgra, 1, 0, usage, bind, access, 0 };
        Check(((delegate* unmanaged<nint, void*, void*, nint*, int>)Table(_device)[5])(_device, d, from, Out(out nint made)));
        return made;
    }

    nint View(nint of, void* how)
    {
        Check(((delegate* unmanaged<nint, nint, void*, nint*, int>)Table(_device)[7])(_device, of, how, Out(out nint made)));
        return made;
    }

    nint Target(nint of)
    {
        Check(((delegate* unmanaged<nint, nint, void*, nint*, int>)Table(_device)[9])(_device, of, null, Out(out nint made)));
        return made;
    }

    /// <summary>Đưa một bức hình lên card; trả về chỗ để đọc nó, xong thì Forget.</summary>
    public nint Upload(Bitmap image)
    {
        var bits = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        nint texture = 0;
        try
        {
            nint* from = stackalloc nint[] { bits.Scan0, bits.Stride };
            texture = Texture(image.Width, image.Height, 1, 8, 0, from);
            return View(texture, null);
        }
        finally { Drop(ref texture); image.UnlockBits(bits); }
    }

    public static void Forget(ref nint view) => Drop(ref view);

    /// <summary>Dịch đoạn mã chạy trên card; không cần card nên làm trước ở luồng khác được.</summary>
    public static byte[] Compile(string code, string entry, bool pixel)
    {
        byte[] text = Encoding.UTF8.GetBytes(code), name = Encoding.ASCII.GetBytes(entry + "\0"), model = Encoding.ASCII.GetBytes((pixel ? "ps_4_0" : "vs_4_0") + "\0");
        nint blob = 0, said = 0;
        try
        {
            int hr;
            fixed (byte* t = text, n = name, m = model) hr = D3DCompile(t, (nuint)text.Length, null, null, 0, n, m, 0, 0, &blob, &said);
            if (hr < 0) throw new COMException(said == 0 ? "D3DCompile" : Marshal.PtrToStringAnsi((nint)Content(said)), hr);
            return new Span<byte>(Content(blob), (int)((delegate* unmanaged<nint, nuint>)Table(blob)[4])(blob)).ToArray();
        }
        finally { Drop(ref blob); Drop(ref said); }
        static void* Content(nint blob) => ((delegate* unmanaged<nint, void*>)Table(blob)[3])(blob);
    }

    public nint Shader(byte[] code, bool pixel)
    {
        nint made;
        fixed (byte* from = code) Check(((delegate* unmanaged<nint, void*, nuint, nint, nint*, int>)Table(_device)[pixel ? 15 : 12])(_device, from, (nuint)code.Length, 0, Out(out made)));
        _owned.Add(made);
        return made;
    }

    /// <summary>Cách trộn màu mới vào màu đang có; số theo bảng của Direct3D. write là kênh được ghi: 7 là màu, 8 là độ đục.</summary>
    public nint Mixing(uint from, uint to, uint how, uint fromAlpha, uint toAlpha, uint howAlpha, uint write)
    {
        uint* d = stackalloc uint[66];
        new Span<uint>(d, 66).Clear();
        for (int i = 0; i < 8; i++)
        {
            uint* t = d + 2 + i * 8;
            (t[0], t[1], t[2], t[3], t[4], t[5], t[6], t[7]) = (1, from, to, how, fromAlpha, toAlpha, howAlpha, write);
        }
        Check(((delegate* unmanaged<nint, void*, nint*, int>)Table(_device)[20])(_device, d, Out(out nint made)));
        _owned.Add(made);
        return made;
    }

    // ------------------------------------------------------------------ mỗi khung hình

    void Write(nint buffer, void* from, int bytes)
    {
        nint* map = stackalloc nint[2];
        Check(((delegate* unmanaged<nint, nint, uint, uint, uint, void*, int>)Table(_context)[14])(_context, buffer, 0, 4, 0, map));
        System.Buffer.MemoryCopy(from, (void*)map[0], bytes, bytes);
        ((delegate* unmanaged<nint, nint, uint, void>)Table(_context)[15])(_context, buffer, 0);
    }

    /// <summary>Dãy số mà các đoạn mã đọc: sống lưng từng con rắn, mắt, lưỡi, chấm trên bản đồ.</summary>
    public void Data(ReadOnlySpan<System.Numerics.Vector4> data)
    {
        if (data.Length > _room)
        {
            Drop(ref _dataView); Drop(ref _data);
            _room = Math.Max(4096, data.Length * 3 / 2);
            _data = Buffer(_room * 16, 8);
            uint* d = stackalloc uint[] { Real4, 1, 0, (uint)_room, 0, 0 };
            _dataView = View(_data, d);
        }
        if (data.Length > 0) fixed (void* from = data) Write(_data, from, data.Length * 16);
    }

    public void Block<T>(int slot, in T value) where T : unmanaged
    {
        if (sizeof(T) > 256) throw new ArgumentException(typeof(T).Name);
        fixed (T* from = &value) Write(_blocks[slot], from, sizeof(T));
    }

    /// <summary>Bắt đầu một khung: mọi thứ dùng chung được gắn vào card.</summary>
    public void Begin()
    {
        nint c = _context;
        void** t = Table(c);
        ((delegate* unmanaged<nint, uint, void>)t[24])(c, 5); // mỗi hình là một dải bốn đỉnh
        ((delegate* unmanaged<nint, nint, void>)t[17])(c, 0);
        ((delegate* unmanaged<nint, nint, void>)t[43])(c, _raster);
        fixed (nint* blocks = _blocks, data = &_dataView, smooth = &_smooth)
        {
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[7])(c, 0, 2, blocks);
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[16])(c, 0, 2, blocks);
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[25])(c, 0, 1, data);
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[8])(c, 0, 1, data);
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)t[10])(c, 0, 1, smooth);
        }
        float* view = stackalloc float[] { 0, 0, Width, Height, 0, 1 };
        ((delegate* unmanaged<nint, uint, void*, void>)t[44])(c, 1, view);
    }

    void Aim(nint target) => ((delegate* unmanaged<nint, uint, nint*, nint, void>)Table(_context)[33])(_context, target == 0 ? 0u : 1, target == 0 ? null : &target, 0);

    public void ToScreen() => Aim(_back);

    /// <summary>Vẽ tạm ra một tấm trong suốt cỡ khung hình, để rồi đè cả tấm lên với độ mờ nào đó.</summary>
    public void ToLayer()
    {
        if (_layer == 0)
        {
            _layer = Texture(Width, Height, 0, 0x28, 0, null);
            (_layerView, _layerTarget) = (View(_layer, null), Target(_layer));
        }
        Picture(0);
        Aim(_layerTarget);
        float* clear = stackalloc float[4];
        (clear[0], clear[1], clear[2], clear[3]) = (0, 0, 0, 0);
        ((delegate* unmanaged<nint, nint, float*, void>)Table(_context)[50])(_context, _layerTarget, clear);
    }

    public nint Layer => _layerView;

    public void Picture(nint view) => ((delegate* unmanaged<nint, uint, uint, nint*, void>)Table(_context)[8])(_context, 1, 1, &view);

    public void Draw(nint vertex, nint pixel, nint mixing, int count)
    {
        nint c = _context;
        void** t = Table(c);
        ((delegate* unmanaged<nint, nint, nint*, uint, void>)t[11])(c, vertex, null, 0);
        ((delegate* unmanaged<nint, nint, nint*, uint, void>)t[9])(c, pixel, null, 0);
        ((delegate* unmanaged<nint, nint, float*, uint, void>)t[35])(c, mixing, null, 0xFFFFFFFF);
        ((delegate* unmanaged<nint, uint, uint, uint, uint, void>)t[21])(c, 4, (uint)count, 0, 0);
    }

    /// <summary>Vẽ lại bằng paint vào một tấm riêng rồi đọc về, để kiểm tra.</summary>
    internal Bitmap Snapshot(Action paint)
    {
        nint image = 0, target = 0, copy = 0, screen = _back;
        try
        {
            image = Texture(Width, Height, 0, 0x20, 0, null);
            _back = target = Target(image);
            paint();
            Aim(0);
            copy = Texture(Width, Height, 3, 0, 0x20000, null);
            ((delegate* unmanaged<nint, nint, nint, void>)Table(_context)[47])(_context, copy, image);
            nint* map = stackalloc nint[2];
            Check(((delegate* unmanaged<nint, nint, uint, uint, uint, void*, int>)Table(_context)[14])(_context, copy, 0, 1, 0, map));
            var shot = new Bitmap(Width, Height, PixelFormat.Format32bppRgb);
            var bits = shot.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, shot.PixelFormat);
            for (int y = 0; y < Height; y++) new Span<byte>((byte*)map[0] + y * (uint)map[1], Width * 4).CopyTo(new Span<byte>((byte*)bits.Scan0 + y * bits.Stride, Width * 4));
            shot.UnlockBits(bits);
            ((delegate* unmanaged<nint, nint, uint, void>)Table(_context)[15])(_context, copy, 0);
            return shot;
        }
        finally { _back = screen; Drop(ref copy); Drop(ref target); Drop(ref image); }
    }

    // ------------------------------------------------------------------ gọi vào Windows

    static void** Table(nint of) => *(void***)of;
    static nint* Out(out nint made) { made = 0; return (nint*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref made); }
    static void Check(int hr) { if (hr < 0) throw new COMException("Direct3D", hr); }

    static nint Ask(nint of, Guid id)
    {
        nint made = 0;
        Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Table(of)[0])(of, &id, &made));
        return made;
    }

    static void Drop(ref nint thing)
    {
        if (thing != 0) ((delegate* unmanaged<nint, uint>)Table(thing)[2])(thing);
        thing = 0;
    }

    public void Dispose()
    {
        if (_context != 0) ((delegate* unmanaged<nint, void>)Table(_context)[110])(_context);
        foreach (nint made in _owned) { nint thing = made; Drop(ref thing); }
        _owned.Clear();
        for (int i = 0; i < _blocks.Length; i++) Drop(ref _blocks[i]);
        Drop(ref _layerTarget); Drop(ref _layerView); Drop(ref _layer);
        Drop(ref _dataView); Drop(ref _data); Drop(ref _smooth); Drop(ref _raster);
        Drop(ref _back);
        _ready?.Dispose();
        Drop(ref _chain);
        if (_context != 0) ((delegate* unmanaged<nint, void>)Table(_context)[111])(_context); // cửa sổ được nhả ra ngay, để còn nối lại
        Drop(ref _context); Drop(ref _device);
    }

    [DllImport("d3d11")] static extern int D3D11CreateDevice(nint adapter, uint driver, nint software, uint flags, uint* levels, uint count, uint sdk, nint* device, uint* level, nint* context);
    [DllImport("d3dcompiler_47")] static extern int D3DCompile(void* code, nuint length, byte* name, void* defines, nint include, byte* entry, byte* model, uint flags, uint effect, nint* made, nint* said);
}
