using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;

namespace SnakePet;

/// <summary>
/// Vẽ sân đấu nhìn từ trên xuống. Khung hình chia thành mấy dải ngang, mỗi nhân CPU lo một dải từ nền tới rắn,
/// nên nhiều rắn to cùng lúc vẫn nhẹ. Tên, bảng điểm, bản đồ nhỏ vẽ sau cùng bằng GDI+.
/// </summary>
sealed unsafe class ArenaPainter : IDisposable
{
    /// <summary>Một con rắn đã sẵn sàng để vẽ: dáng theo điểm ảnh, và rõ tới đâu.</summary>
    public readonly record struct Look(Snake Body, int? Color, Pattern Pattern, Rectangle Box, int Alpha, int Shade);

    sealed class Strip : IDisposable
    {
        public readonly SnakePainter Painter = new();
        public readonly Canvas Canvas = new();
        public void Dispose() { Painter.Dispose(); Canvas.Dispose(); }
    }

    static readonly Color Sand = Color.FromArgb(228, 220, 190), Groove = Color.FromArgb(214, 204, 168), Bright = Color.FromArgb(234, 227, 200);
    static readonly Color Wall = Color.FromArgb(128, 108, 70), Outside = Color.FromArgb(74, 82, 54);
    const float Cell = 60, Rim = 16; // cạnh ô nền và bề dày thành sân, theo đơn vị của sân

    readonly Canvas _frame = new();
    readonly Strip[] _strips = [.. Enumerable.Range(0, Math.Clamp(Environment.ProcessorCount, 1, 8)).Select(_ => new Strip())];
    uint[] _tile = [];
    int _tileWide, _tileHigh;
    float _tileZoom;

    public Canvas Frame => _frame;

    /// <summary>Vẽ nền và rắn. eye là chỗ máy quay đang nhìn vào, tính theo sân; giữa khung hình là chỗ đó.</summary>
    // Chia cho nhiều nhân thì nhanh hơn nhưng tốn CPU hơn hẳn, nên cảnh nhẹ chỉ dùng một nhân.
    int _split = 1;
    float _cost;
    int _calm;

    /// <summary>Vẽ chậm quá thì chia thêm một nhân; nhanh dư dả suốt nửa giây thì bớt đi một.</summary>
    void Share(float ms)
    {
        _cost += (ms - _cost) * 0.25f;
        if (_cost > 7 && _split < _strips.Length) (_split, _cost, _calm) = (_split + 1, 5, 0);
        else if (_split == 1 || _cost > 7f * (_split - 1) / (_split + 0.5f)) _calm = 0;
        else if (++_calm > 30) (_split, _cost, _calm) = (_split - 1, 5, 0);
    }

    public void Paint(int w, int h, Vector2 eye, float zoom, float radius, List<Look> looks)
    {
        _frame.Reserve(w, h);
        Lay(zoom);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        int count = Math.Min(_split, Math.Max(1, h / 64));
        if (count == 1) Fill(_strips[0], 0, h);
        else Parallel.For(0, count, i => Fill(_strips[i], h * i / count, h * (i + 1) / count));
        Share((float)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);

        void Fill(Strip strip, int top, int bottom)
        {
            for (int y = top; y < bottom; y++) Ground(new Span<uint>(_frame.Pixels + y * _frame.Stride, w), y, w, h, eye, zoom, radius);
            foreach (var look in looks)
            {
                int shade = look.Shade;
                var box = Rectangle.Intersect(look.Box, Rectangle.FromLTRB(-shade, top - shade, w, bottom));
                if (box.Width <= 0 || box.Height <= 0) continue;
                (strip.Painter.Paintjob, strip.Painter.Pattern) = (look.Color, look.Pattern);
                strip.Painter.Paint(strip.Canvas, look.Body, box);
                for (int y = box.Top; y < box.Bottom; y++) // bóng đổ xuống nền
                    if (y + shade >= top && y + shade < bottom) Shadow(strip.Canvas, box, y, shade, w, look.Alpha);
                for (int y = Math.Max(top, box.Top); y < box.Bottom; y++) Blend(strip.Canvas, box, y, w, look.Alpha);
            }
        }
    }

    void Shadow(Canvas from, Rectangle box, int y, int shift, int w, int alpha)
    {
        uint* source = from.Pixels + (y - box.Y) * from.Stride, target = _frame.Pixels + (y + shift) * _frame.Stride;
        uint strength = (uint)(alpha * 60 / 256);
        for (int x = Math.Max(0, box.X + shift), end = Math.Min(w, box.Right + shift); x < end; x++)
        {
            uint a = source[x - shift - box.X] >> 24;
            if (a == 0) continue;
            uint keep = 256 - (a * strength >> 8), c = target[x];
            target[x] = 0xFF000000 | ((c & 0xFF00FF) * keep >> 8 & 0xFF00FF) | ((c & 0x00FF00) * keep >> 8 & 0x00FF00);
        }
    }

    void Blend(Canvas from, Rectangle box, int y, int w, int alpha)
    {
        uint* source = from.Pixels + (y - box.Y) * from.Stride, target = _frame.Pixels + y * _frame.Stride;
        uint part = (uint)alpha;
        for (int x = Math.Max(0, box.X), end = Math.Min(w, box.Right); x < end; x++)
        {
            uint s = source[x - box.X], a = s >> 24;
            if (a == 0) continue;
            if (part < 256) (s, a) = ((s & 0xFF00FF) * part >> 8 & 0xFF00FF | (s >> 8 & 0xFF00FF) * part & 0xFF00FF00, a * part >> 8);
            else if (a == 255) { target[x] = s; continue; }
            uint c = target[x], keep = 256 - a - (a >> 7);
            target[x] = 0xFF000000 | (s & 0xFFFFFF) + (((c & 0xFF00FF) * keep >> 8 & 0xFF00FF) | ((c & 0x00FF00) * keep >> 8 & 0x00FF00));
        }
    }

    // ------------------------------------------------------------------ nền sân

    /// <summary>Vẽ sẵn một ô nền lặp lại được, mỗi khung hình chỉ việc chép.</summary>
    void Lay(float zoom)
    {
        if (_tileZoom == zoom) return;
        _tileZoom = zoom;
        (_tileWide, _tileHigh) = (Math.Max(8, (int)MathF.Round(Cell * 3 * zoom)), Math.Max(8, (int)MathF.Round(Cell * MathF.Sqrt(3) * zoom)));
        using var image = new Bitmap(_tileWide, _tileHigh, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(image))
        using (var line = new Pen(Groove, Math.Max(1.2f, 3 * zoom)) { LineJoin = LineJoin.Round })
        using (var light = new SolidBrush(Bright))
        {
            g.Clear(Sand);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(_tileWide / 3f, _tileHigh / MathF.Sqrt(3)); // từ đây cạnh ô là 1
            line.Width /= _tileWide / 3f;
            for (int i = -1; i <= 3; i++)
                for (int j = -1; j <= 2; j++)
                {
                    float x = i * 1.5f, y = (j + (i & 1) * 0.5f) * MathF.Sqrt(3);
                    PointF[] Hex(float r) => [.. Enumerable.Range(0, 6).Select(k => new PointF(x + r * MathF.Cos(k * MathF.PI / 3), y + r * MathF.Sin(k * MathF.PI / 3)))];
                    if ((i & 1) == 0) g.FillPolygon(light, Hex(0.8f));
                    g.DrawPolygon(line, Hex(1));
                }
        }
        _tile = new uint[_tileWide * _tileHigh];
        var bits = image.LockBits(new Rectangle(0, 0, _tileWide, _tileHigh), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        for (int y = 0; y < _tileHigh; y++) new Span<uint>((byte*)bits.Scan0 + y * bits.Stride, _tileWide).CopyTo(_tile.AsSpan(y * _tileWide));
        image.UnlockBits(bits);
    }

    void Ground(Span<uint> row, int y, int w, int h, Vector2 eye, float zoom, float radius)
    {
        float cx = w / 2f - eye.X * zoom, dy = y + 0.5f - (h / 2f - eye.Y * zoom), inner = radius * zoom, outer = inner + Rim * zoom;
        uint outside = (uint)Outside.ToArgb();
        float far = outer + 1;
        if (Math.Abs(dy) >= far) { row.Fill(outside); return; }
        float reach = MathF.Sqrt(far * far - dy * dy), near = inner - 1, clear = Math.Abs(dy) < near ? MathF.Sqrt(near * near - dy * dy) : 0;
        int a = Math.Clamp((int)(cx - reach), 0, w), b = Math.Clamp((int)MathF.Ceiling(cx - clear), a, w), c = Math.Clamp((int)(cx + clear), b, w), d = Math.Clamp((int)MathF.Ceiling(cx + reach), c, w);

        // Ô nền có cỡ tròn theo điểm ảnh, nên chỗ bắt đầu cũng tính theo cỡ đó.
        static int Wrap(float x, int n) { int i = (int)MathF.Floor(x) % n; return i < 0 ? i + n : i; }
        int tx = Wrap(eye.X * (_tileWide / (Cell * 3)) - w / 2f + a, _tileWide), ty = Wrap(eye.Y * (_tileHigh / (Cell * MathF.Sqrt(3))) - h / 2f + y, _tileHigh);
        var tile = _tile.AsSpan(ty * _tileWide, _tileWide);
        for (int x = a; x < d;)
        {
            int n = Math.Min(_tileWide - tx, d - x);
            tile.Slice(tx, n).CopyTo(row[x..]);
            x += n;
            tx = 0;
        }
        row[..a].Fill(outside);
        row[d..].Fill(outside);
        for (int x = a; x < d; x++)
        {
            if (x == b) x = c;
            if (x >= d) break;
            float away = MathF.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + dy * dy);
            row[x] = Mix(Mix(row[x], (uint)Wall.ToArgb(), away - inner + 0.5f), outside, away - outer + 0.5f);
        }
    }

    static uint Mix(uint a, uint b, float t)
    {
        uint k = (uint)(256 * Math.Clamp(t, 0, 1));
        return 0xFF000000 | ((a & 0xFF00FF) * (256 - k) + (b & 0xFF00FF) * k) >> 8 & 0xFF00FF | ((a & 0xFF00) * (256 - k) + (b & 0xFF00) * k) >> 8 & 0xFF00;
    }

    public void Dispose()
    {
        foreach (var strip in _strips) strip.Dispose();
        _frame.Dispose();
    }
}
