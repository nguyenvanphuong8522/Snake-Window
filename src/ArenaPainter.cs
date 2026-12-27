using System.Numerics;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>
/// Vẽ sân đấu nhìn từ trên xuống bằng card màn hình. Trong một khung cứ gọi lần lượt từ dưới lên trên: nền, rắn, tên, bảng;
/// tới Finish mới gửi cả lượt sang card một lần, rồi Present cho hiện ra.
/// </summary>
sealed class ArenaPainter : IDisposable
{
    /// <summary>Một bức hình đã nằm trên card. Bỏ painter thì phải bỏ luôn các hình của nó.</summary>
    public sealed class Sprite(nint view, Size size) : IDisposable
    {
        nint _view = view;
        internal nint View => _view;
        public int Width => size.Width;
        public int Height => size.Height;
        public void Dispose() => Gpu.Forget(ref _view);
    }

    // Hai khối số gửi sang card, thứ tự như trong ArenaShaders; Direct3D muốn khối nào cũng tròn 16 byte.
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    struct Frame { public Vector2 Size, Eye; public float Zoom, Field; }
    [StructLayout(LayoutKind.Sequential, Size = 128)]
    struct Item
    {
        public SnakePainter.Hide Hide;
        public Vector4 Box;
        public Vector2 Shift;
        public float Alpha;
        public int First; // khúc được vẽ trước nhất; các khúc sau tiến dần lên đầu
    }
    const int Neck = 14; // như trong ArenaShaders
    enum Kind { Snake, Shapes, Picture }
    record struct Job(Kind Kind, Item Item, int Count, nint Picture, bool Faint, int Face, int FaceCount);

    readonly Gpu _gpu;
    readonly SnakePainter _snakes = new();
    readonly List<Vector4> _data = [];
    readonly List<SnakePainter.Shape> _face = [];
    readonly List<Job> _jobs = [];
    readonly nint _whole, _ground, _body, _skin, _head, _shade, _nothing, _shape, _mark, _markShade, _place, _picture, _layer;
    readonly nint _over, _overLayer, _solid, _most, _darken;
    Frame _frame;

    public ArenaPainter(nint window, int w, int h)
    {
        _gpu = new Gpu(window, w, h);
        try
        {
            var code = ArenaShaders.Compiled.GetAwaiter().GetResult();
            nint Of(string entry) => _gpu.Shader(code[entry], entry.EndsWith("PS"));
            (_whole, _ground, _body, _skin, _head, _shade, _nothing) = (Of("WholeVS"), Of("GroundPS"), Of("BodyVS"), Of("BodyPS"), Of("HeadPS"), Of("ShadePS"), Of("NothingPS"));
            (_shape, _mark, _markShade, _place, _picture, _layer) = (Of("ShapeVS"), Of("ShapePS"), Of("ShapeShadePS"), Of("PictureVS"), Of("PicturePS"), Of("LayerPS"));
            // 1: không, 2: nguyên, 6: phần mà màu mới chưa che, 8: phần mà độ đục đang có chưa che; cách trộn 1 là cộng, 5 là lấy số lớn hơn.
            _solid = _gpu.Mixing(2, 1, 1, 2, 1, 1, 15);
            _over = _gpu.Mixing(2, 6, 1, 2, 6, 1, 7); // độ đục của khung hình luôn là 0, để dành cho bóng rắn
            _overLayer = _gpu.Mixing(2, 6, 1, 2, 6, 1, 15);
            _most = _gpu.Mixing(2, 2, 1, 2, 2, 5, 8);
            _darken = _gpu.Mixing(1, 8, 1, 1, 1, 1, 15);
        }
        catch { Dispose(); throw; }
    }

    public bool Software => _gpu.Software;
    public bool Ready(int ms) => _gpu.Ready(ms);

    public void Begin(int w, int h, Vector2 eye, float zoom, float radius)
    {
        _gpu.Resize(w, h);
        _frame = new Frame { Size = new(w, h), Eye = eye, Zoom = zoom, Field = radius };
        _data.Clear();
        _jobs.Clear();
    }

    /// <summary>Con rắn đã nằm đúng chỗ tính theo điểm ảnh; alpha là rõ tới đâu, 0..1.</summary>
    public void Snake(Snake body, int? color, Pattern pattern, float alpha)
    {
        int start = _data.Count;
        _face.Clear();
        var hide = _snakes.Trace(body, color, pattern, _data, _face);
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        for (int i = start; i < _data.Count; i++)
        {
            Vector2 at = new(_data[i].X, _data[i].Y), room = new(_data[i].W);
            (low, high) = (Vector2.Min(low, at - room), Vector2.Max(high, at + room));
        }
        foreach (var s in _face) (low, high) = (Vector2.Min(low, s.A - new Vector2(s.Ra)), Vector2.Max(high, s.A + new Vector2(s.Ra)));
        float shade = body.Radius * 0.45f;
        (low, high) = (Vector2.Max(low - new Vector2(2), default), Vector2.Min(high + new Vector2(2 + shade), _frame.Size));
        if (low.X >= high.X || low.Y >= high.Y) { _data.RemoveRange(start, _data.Count - start); return; }
        int face = Put(_face);
        _jobs.Add(new(Kind.Snake, new Item { Hide = hide, First = hide.Last, Alpha = alpha, Shift = new(shade), Box = new(low, high.X - low.X, high.Y - low.Y) }, hide.Last + 1, 0, alpha < 0.995f, face, _face.Count));
    }

    int Put(List<SnakePainter.Shape> shapes)
    {
        int start = _data.Count;
        foreach (var s in shapes)
        {
            float a = s.Color.A / 255f;
            _data.Add(new(s.A, s.B.X, s.B.Y));
            _data.Add(new(s.Ra, s.Rb, s.Oval ? 1 : 0, 0));
            _data.Add(new(s.Color.R / 255f * a, s.Color.G / 255f * a, s.Color.B / 255f * a, a));
        }
        return start;
    }

    public void Shapes(List<SnakePainter.Shape> shapes)
    {
        if (shapes.Count > 0) _jobs.Add(new(Kind.Shapes, new Item { Hide = { Base = Put(shapes) } }, shapes.Count, 0, false, 0, 0));
    }

    public Sprite Make(Bitmap image) => new(_gpu.Upload(image), image.Size);

    public void Picture(Sprite sprite, float x, float y, float alpha = 1)
    {
        if (x < _frame.Size.X && y < _frame.Size.Y && x + sprite.Width > 0 && y + sprite.Height > 0)
            _jobs.Add(new(Kind.Picture, new Item { Alpha = alpha, Box = new(x, y, sprite.Width, sprite.Height) }, 1, sprite.View, false, 0, 0));
    }

    public void Finish()
    {
        _gpu.Data(CollectionsMarshal.AsSpan(_data));
        _gpu.Block(0, _frame);
        Paint();
    }

    void Paint()
    {
        _gpu.Begin();
        _gpu.ToScreen();
        _gpu.Draw(_whole, _ground, _solid, 1);
        foreach (var job in _jobs)
        {
            var item = job.Item;
            switch (job.Kind)
            {
                case Kind.Snake:
                    var faces = item;
                    faces.Hide.Base = job.Face;
                    var shade = item;
                    shade.Alpha *= 60 / 256f;
                    _gpu.Block(1, shade);
                    _gpu.Draw(_body, _shade, _most, job.Count);
                    shade.Hide.Base = job.Face;
                    _gpu.Block(1, shade);
                    _gpu.Draw(_shape, _markShade, _most, job.FaceCount);
                    _gpu.Draw(_shape, _nothing, _darken, job.FaceCount);
                    shade.Hide.Base = item.Hide.Base;
                    _gpu.Block(1, shade);
                    _gpu.Draw(_body, _nothing, _darken, job.Count);
                    item.Shift = faces.Shift = default;
                    // Con đang mờ thì vẽ rõ ra một tấm riêng rồi mới làm mờ cả tấm, để chỗ thân vắt lên thân không đậm hơn.
                    if (job.Faint) _gpu.ToLayer();
                    _gpu.Block(1, item);
                    _gpu.Draw(_body, _skin, job.Faint ? _overLayer : _over, job.Count - Neck);
                    item.First = Neck - 1;
                    _gpu.Block(1, item);
                    _gpu.Draw(_body, _head, job.Faint ? _overLayer : _over, Neck);
                    _gpu.Block(1, faces);
                    _gpu.Draw(_shape, _mark, job.Faint ? _overLayer : _over, job.FaceCount);
                    if (!job.Faint) break;
                    _gpu.ToScreen();
                    _gpu.Block(1, item);
                    _gpu.Picture(_gpu.Layer);
                    _gpu.Draw(_place, _layer, _over, 1);
                    break;
                case Kind.Shapes:
                    _gpu.Block(1, item);
                    _gpu.Draw(_shape, _mark, _over, job.Count);
                    break;
                default:
                    _gpu.Block(1, item);
                    _gpu.Picture(job.Picture);
                    _gpu.Draw(_place, _picture, _over, 1);
                    break;
            }
        }
    }

    public void Present() => _gpu.Present();

    /// <summary>Khung hình vừa vẽ, để kiểm tra.</summary>
    internal Bitmap Snapshot() => _gpu.Snapshot(Paint);

    public void Dispose()
    {
        _snakes.Dispose();
        _gpu.Dispose();
    }
}
