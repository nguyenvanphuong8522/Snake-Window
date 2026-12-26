using System.Drawing.Drawing2D;
using System.Numerics;

namespace SnakePet;

/// <summary>
/// Vẽ con vật theo góc nhìn ngang. Đầu và thân là một khối trụ liền, tô trực tiếp từng điểm ảnh;
/// chỉ mắt, miệng, lưỡi, râu là vẽ thêm bằng GDI+.
/// </summary>
sealed unsafe class SnakePainter : IDisposable
{
    const int Sub = 2;   // số điểm nội suy giữa hai đốt
    const int Front = 5; // số điểm thêm vào phía trước đốt đầu để tạo mõm
    const int Points = Front + (Snake.Count - 1) * Sub + 1;
    const int SameLayer = 5 * Sub + Front; // xa hơn chừng này thì coi là thân đè lên thân

    /// <summary>Điểm ảnh đang tô: khoảng cách tới mép thân, bán kính, vị trí dọc (tính theo đốt) và ngang thân.</summary>
    struct Cell { public float Edge, Radius, Along, Across; public int Index; }

    static readonly Vector4 Edge = Rgb(34, 42, 20), Belly = Rgb(232, 222, 172); // dùng chung cho hai skin
    static readonly Vector4 Back = Rgb(134, 152, 66), Flank = Rgb(168, 174, 96), Saddle = Rgb(62, 74, 32), Rim = Rgb(214, 206, 136);
    static readonly Vector4 WormBack = Rgb(142, 158, 74), WormFlank = Rgb(178, 184, 108), WormFold = Rgb(78, 88, 42),
        WormBand = Rgb(58, 68, 32), WormDot = Rgb(226, 164, 58), WormFace = Rgb(158, 138, 66);

    // Bề dày của đầu theo vị trí dọc: X tính từ đốt đầu, dương là phía mũi; đơn vị là bán kính đầu.
    // Phía sau điểm cuối cùng thì chuyển dần sang bề dày của thân.
    static readonly Vector2[] SnakeShape = [new(2.05f, 0.27f), new(1.7f, 0.46f), new(1.1f, 0.7f), new(0.45f, 0.86f), new(-0.3f, 0.92f), new(-1f, 0.84f)];
    static readonly Vector2[] WormShape = [new(0.72f, 0.72f), new(0.5f, 0.88f), new(0.2f, 0.98f), new(-0.3f, 1f), new(-0.7f, 0.97f)];

    static readonly PointF[] SnakeMouth = [new(2.2f, -0.12f), new(1.4f, -0.27f), new(0.5f, -0.24f), new(-0.2f, -0.02f)];
    static readonly PointF[] WormMouth = [new(1.33f, -0.28f), new(1f, -0.42f), new(0.55f, -0.34f)];
    static readonly Color Ink = Color.FromArgb(34, 42, 20), Amber = Color.FromArgb(246, 194, 50), Pupil = Color.FromArgb(18, 20, 12);

    readonly Pen _pen = new(Color.Black) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    readonly SolidBrush _brush = new(Color.Black);
    readonly Vector2[] _p = new Vector2[Points];
    readonly float[] _along = new float[Points], _radius = new float[Points], _roll = new float[Snake.Count];
    Cell[] _cells = [];
    Vector2 _facing = new(1, 0);
    float _spacing, _scale, _edge, _halo, _headRadius;
    Skin _skin;

    static Vector4 Rgb(int r, int g, int b) => new(b, g, r, 255); // cùng thứ tự với điểm ảnh BGRA
    static float Clamp01(float x) => Math.Clamp(x, 0, 1);
    static float Fract(float x) => x - MathF.Floor(x);
    static float Ease(float x) { x = Clamp01(x); return x * x * (3 - 2 * x); }

    public static Rectangle Bounds(Snake snake)
    {
        Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var p in snake.Nodes) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
        float pad = Math.Max(snake.Radius * 4.6f * snake.HeadScale, 10 * snake.Scale); // chừa chỗ cho đầu và lưỡi
        int l = (int)MathF.Floor(lo.X - pad), t = (int)MathF.Floor(lo.Y - pad);
        return new Rectangle(l, t, (int)MathF.Ceiling(hi.X + pad) - l, (int)MathF.Ceiling(hi.Y + pad) - t);
    }

    public void Paint(Canvas canvas, Snake snake, Rectangle box)
    {
        int w = box.Width, h = box.Height;
        canvas.Reserve(w, h);
        for (int y = 0; y < h; y++) new Span<uint>(canvas.Pixels + y * canvas.Stride, w).Clear();
        if (_cells.Length < w * h) _cells = new Cell[w * h * 5 / 4];
        Array.Clear(_cells, 0, w * h);

        _skin = snake.Skin;
        _scale = snake.BodyScale;
        _edge = Math.Max(_scale, 0.75f * snake.Scale);
        _halo = 9 * snake.Scale; // vùng vô hình quanh thân vẫn bấm trúng được, để con bé cũng dễ nắm
        _spacing = snake.Spacing;
        _headRadius = snake.Radius * snake.HeadScale;
        snake.Rolls.CopyTo(_roll);
        Outline(snake, new Vector2(box.X, box.Y));

        for (int i = Points - 2; i >= 0; i--) Stamp(canvas, w, h, i);

        for (int y = 0; y < h; y++)
        {
            uint* row = canvas.Pixels + y * canvas.Stride;
            for (int x = 0; x < w; x++)
            {
                ref var c = ref _cells[y * w + x];
                if (c.Index != 0) Blend(ref row[x], c);
            }
        }
        PaintFace(canvas.Graphics, snake);
        canvas.Graphics.Flush(FlushIntention.Sync);
    }

    // ------------------------------------------------------------------ hình khối

    /// <summary>Dựng trục và bề dày của cả con, từ chót mũi tới chót đuôi.</summary>
    void Outline(Snake snake, Vector2 origin)
    {
        Smooth(snake.Nodes, origin);
        var head = _p[Front];
        var dir = head - _p[Front + 2 * Sub];
        if (dir.LengthSquared() > 0.01f)
        {
            _facing = Vector2.Lerp(_facing, Vector2.Normalize(dir), 0.35f);
            _facing = Vector2.Normalize(_facing.LengthSquared() < 0.01f ? dir : _facing);
        }

        var shape = _skin == Skin.Worm ? WormShape : SnakeShape;
        float nose = shape[0].X;
        for (int i = 0; i < Points; i++)
        {
            float x; // vị trí dọc theo đơn vị bán kính đầu
            if (i < Front)
            {
                x = nose * (Front - i) / Front;
                _p[i] = head + _facing * (x * _headRadius);
                _along[i] = -x * _headRadius / _spacing;
            }
            else
            {
                _along[i] = (float)(i - Front) / Sub;
                x = -_along[i] * _spacing / _headRadius;
            }
            _radius[i] = Thickness(snake, shape, x, Math.Max(0, _along[i]));
        }
    }

    float Thickness(Snake snake, Vector2[] shape, float x, float node)
    {
        // Bề dày thân tại đây; riêng chỗ dưới đầu thì lấy bằng cổ.
        float body = _skin == Skin.Snake ? (node < 2.5f ? snake.Radius * Snake.Neck : snake.RadiusAt(node)) : snake.RadiusAt(Math.Max(1, node));
        var last = shape[^1];
        if (x <= last.X)
        {
            float t = Ease((last.X - x) / (_skin == Skin.Snake ? 1.5f : 0.7f));
            return last.Y * _headRadius * (1 - t) + body * t;
        }
        for (int k = 1; k < shape.Length; k++)
            if (x >= shape[k].X)
            {
                float t = Clamp01((x - shape[k].X) / (shape[k - 1].X - shape[k].X));
                return (shape[k].Y + (shape[k - 1].Y - shape[k].Y) * t) * _headRadius;
            }
        return body;
    }

    /// <summary>Ghi một khúc (từ điểm i tới i+1). Đi từ đuôi lên đầu nên khúc gần đầu nằm trên.</summary>
    void Stamp(Canvas canvas, int w, int h, int i)
    {
        Vector2 a = _p[i], d = _p[i + 1] - a;
        float ra = _radius[i], rb = _radius[i + 1];
        float inv = 1 / Math.Max(d.LengthSquared(), 1e-4f), side = 1 / Math.Max(d.Length(), 0.01f);
        float r = Math.Max(Math.Max(ra, rb), _halo) + 1;
        int x0 = Math.Max(0, (int)(Math.Min(a.X, a.X + d.X) - r)), x1 = Math.Min(w - 1, (int)(Math.Max(a.X, a.X + d.X) + r));
        int y0 = Math.Max(0, (int)(Math.Min(a.Y, a.Y + d.Y) - r)), y1 = Math.Min(h - 1, (int)(Math.Max(a.Y, a.Y + d.Y) + r));

        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f - a.X, py = y + 0.5f - a.Y;
                float t = Clamp01((px * d.X + py * d.Y) * inv);
                float ex = px - d.X * t, ey = py - d.Y * t;
                float radius = ra + (rb - ra) * t;
                float edge = MathF.Sqrt(ex * ex + ey * ey) - radius;
                ref var c = ref _cells[y * w + x];
                if (edge >= 0.5f)
                {
                    ref uint under = ref canvas.Pixels[y * canvas.Stride + x];
                    if (under == 0 && edge + radius < _halo) under = 0x01000000;
                    continue;
                }

                if (c.Index != 0)
                {
                    if (c.Index - (i + 1) > SameLayer) Blend(ref canvas.Pixels[y * canvas.Stride + x], c);
                    else if (edge >= c.Edge) { c.Index = i + 1; continue; }
                }
                c = new Cell
                {
                    Edge = edge, Radius = radius, Along = _along[i] + (_along[i + 1] - _along[i]) * t, Index = i + 1,
                    Across = (px * d.Y - py * d.X) * side / radius,
                };
            }
    }

    // ------------------------------------------------------------------ màu

    void Blend(ref uint pixel, in Cell c)
    {
        // Góc trên mặt trụ tính từ sống lưng: 0 là lưng, 1 là giữa bụng. Roll cho biết lưng đang quay về phía nào.
        float node = Math.Clamp(c.Along, 0, Snake.Count - 1.001f);
        int n = (int)node;
        float roll = _roll[n] + (_roll[n + 1] - _roll[n]) * (node - n);
        float across = Math.Clamp(c.Across, -1, 1);
        float around = Math.Abs(MathF.Asin(across) / MathF.PI - roll * 0.5f);

        var color = _skin == Skin.Worm ? WormColor(c, around) : SnakeColor(c, around);
        color = Vector4.Min(color * (1.1f - 0.32f * across * across), new Vector4(255));
        color.W = 255;

        float cover = Clamp01(0.5f - c.Edge), inner = Clamp01(0.5f - c.Edge - _edge);
        color = Vector4.Lerp(Edge, color, inner) * cover;
        if (cover < 1 && pixel != 0)
            color += new Vector4(pixel & 255, pixel >> 8 & 255, pixel >> 16 & 255, pixel >> 24) * (1 - cover);
        pixel = (uint)(color.X + 0.5f) | (uint)(color.Y + 0.5f) << 8 | (uint)(color.Z + 0.5f) << 16 | (uint)(color.W + 0.5f) << 24;
    }

    Vector4 SnakeColor(in Cell c, float around)
    {
        float x = -c.Along * _spacing / _headRadius; // vị trí trên đầu, dương là phía mũi
        float head = Ease((x + 2.4f) / 1.5f);        // 0 ở thân, 1 ở đầu: mọi thứ chuyển dần qua gáy

        // Hoa văn thoi đổ từ sống lưng xuống sườn, có viền sáng, xen giữa là đốm nhỏ ở sườn.
        float phase = Fract(c.Along / 3.4f), across = MathF.Abs(phase - 0.5f);
        float diamond = across * 1.5f + around * 1.3f;
        float saddle = Clamp01((0.7f - diamond) * 7 + 0.5f), rim = Clamp01((0.9f - diamond) * 7 + 0.5f) - saddle;
        float sx = (0.5f - across) / 0.17f, sy = (around - 0.55f) / 0.09f;
        float spot = Clamp01((1 - sx * sx - sy * sy) * 1.5f);

        var color = Vector4.Lerp(Back, Flank, Clamp01((around - 0.3f) * 4));
        color = Vector4.Lerp(color, Rim, rim * 0.75f * (1 - head));
        color = Vector4.Lerp(color, Saddle, Math.Max(saddle, spot * 0.8f) * (1 - head));

        // Trên đầu: đỉnh sẫm nối từ sống lưng, và một vệt chạy từ mắt ra sau gáy.
        float crown = Clamp01((0.24f - around) * 9 + 0.3f) * (1 - Ease((x - 0.6f) / 1.2f));
        float stripe = Clamp01((0.062f - MathF.Abs(around - 0.44f)) * 30) * Ease((x + 2.6f) / 0.9f) * Clamp01((0.9f - x) * 4);
        color = Vector4.Lerp(color, Saddle, Math.Max(crown * 0.7f * head, stripe * 0.9f));

        // Lưng phủ lưới vảy chéo, bụng là các vảy ngang; bụng nối liền lên hàm dưới.
        float along = c.Along * _spacing / (3.6f * _scale), girth = around * MathF.PI * c.Radius / (3.6f * _scale);
        float net = Math.Max(MathF.Abs(Fract(along + girth) - 0.5f), MathF.Abs(Fract(along - girth) - 0.5f)) * 2;
        float plate = MathF.Abs(Fract(along * 0.8f) - 0.5f) * 2;
        float belly = Clamp01((around - (0.7f - 0.09f * head)) * 12 + 0.5f);
        return Vector4.Lerp(color * (1 - (0.2f - 0.1f * head) * net * net), Belly * (1 - 0.22f * (1 - head) * plate * plate * plate), belly);
    }

    Vector4 WormColor(in Cell c, float around)
    {
        float x = -c.Along * _spacing / _headRadius;
        float head = Ease((x + 1.5f) / 1.3f);

        float phase = Fract(c.Along / Snake.WormSegment), across = MathF.Abs(phase - 0.5f) * 2; // 0 giữa khoang, 1 ở nếp gấp
        var color = Vector4.Lerp(WormBack, WormFlank, Clamp01((around - 0.3f) * 4));

        // Mỗi khoang có một vạch sẫm vắt qua lưng, thon dần xuống sườn, kèm đốm hổ phách.
        float band = Clamp01((0.5f - across * 0.95f - around * 0.75f) * 7 + 0.5f);
        color = Vector4.Lerp(color, WormBand, band * (1 - head));
        float dx = across / 0.3f, dy = (around - 0.47f) / 0.075f;
        color = Vector4.Lerp(color, WormDot, Clamp01((1 - dx * dx - dy * dy) * 2) * (1 - head));

        // Mặt ngả dần sang nâu, đỉnh đầu sẫm nối với vạch lưng.
        color = Vector4.Lerp(color, WormFace, head * 0.8f);
        color = Vector4.Lerp(color, WormBand, Clamp01((0.24f - around) * 8 + 0.3f) * 0.55f * head);

        // Da nhăn ngang rất nhẹ; bụng nối liền lên hàm dưới.
        float along = c.Along * _spacing / (2.4f * _scale), wrinkle = MathF.Abs(Fract(along) - 0.5f) * 2;
        float belly = Clamp01((around - (0.68f - 0.05f * head)) * 12 + 0.5f);
        color = Vector4.Lerp(color, Belly, belly) * (1 - 0.13f * (1 - head) * wrinkle * wrinkle);
        return Vector4.Lerp(color, WormFold, Clamp01((across - 0.84f) * 7) * 0.85f * (1 - head));
    }

    // ------------------------------------------------------------------ mắt, miệng, lưỡi, râu

    void PaintFace(Graphics g, Snake snake)
    {
        float roll = _roll[0];
        float flip = Math.Max(Math.Abs(roll), 0.45f) * (roll < 0 ? -1 : 1); // lật khi đổi phía lưng
        var saved = g.Save();
        g.TranslateTransform(_p[Front].X, _p[Front].Y);
        g.RotateTransform(MathF.Atan2(_facing.Y, _facing.X) * 180 / MathF.PI);
        g.ScaleTransform(_headRadius, _headRadius * flip); // +X là phía mũi, +Y là phía lưng, đơn vị là bán kính đầu

        bool scared = snake.Mode is Mode.Held or Mode.Falling;
        if (_skin == Skin.Worm) WormFaceDetails(g, snake.Time, scared);
        else SnakeFaceDetails(g, snake.Time, scared);
        g.Restore(saved);
    }

    void SnakeFaceDetails(Graphics g, float time, bool scared)
    {
        // Thè lưỡi chẻ đôi từng đợt.
        float cycle = time % 3.1f;
        if (cycle < 0.6f)
        {
            float tip = 2.35f + MathF.Sin(cycle / 0.6f * MathF.PI) * 1.4f, flick = -0.12f + MathF.Sin(time * 40) * 0.28f;
            var tongue = Color.FromArgb(196, 36, 52);
            Line(g, tongue, 0.2f, 2.3f, -0.1f, tip, flick);
            Line(g, tongue, 0.16f, tip, flick, tip + 0.6f, flick + 0.34f);
            Line(g, tongue, 0.16f, tip, flick, tip + 0.6f, flick - 0.26f);
        }

        Curve(g, 0.13f, SnakeMouth);
        float eye = scared ? 0.36f : 0.29f;
        Oval(g, Pupil, 0.85f, 0.3f, eye + 0.08f, eye + 0.08f);
        Oval(g, Amber, 0.85f, 0.3f, eye, eye);
        Oval(g, Pupil, 0.88f, 0.3f, eye * 0.32f, eye * 0.88f); // con ngươi dọc
        Oval(g, Ink, 1.9f, 0.13f, 0.08f, 0.06f);              // lỗ mũi
    }

    void WormFaceDetails(Graphics g, float time, bool scared)
    {
        float sway = MathF.Sin(time * 4) * 0.1f;
        foreach (float x in (ReadOnlySpan<float>)[0.05f, 0.55f]) // râu mảnh, hơi cong về trước
        {
            Curve(g, 0.15f, [new PointF(x, 0.88f), new(x + 0.2f, 1.32f), new(x + 0.62f + sway, 1.62f)]);
            Oval(g, Color.FromArgb(226, 164, 58), x + 0.62f + sway, 1.62f, 0.13f, 0.13f);
        }

        Curve(g, 0.13f, WormMouth);
        float eye = scared ? 0.32f : 0.26f;
        Oval(g, Pupil, 0.66f, 0.2f, eye + 0.08f, eye + 0.08f);
        Oval(g, Amber, 0.66f, 0.2f, eye, eye);
        Oval(g, Pupil, 0.7f, 0.2f, eye * 0.55f, eye * 0.7f);
    }

    void Curve(Graphics g, float width, PointF[] points)
    {
        _pen.Color = Ink;
        _pen.Width = width;
        g.DrawCurve(_pen, points);
    }

    void Line(Graphics g, Color color, float width, float x0, float y0, float x1, float y1)
    {
        _pen.Color = color;
        _pen.Width = width;
        g.DrawLine(_pen, x0, y0, x1, y1);
    }

    void Oval(Graphics g, Color color, float x, float y, float rx, float ry)
    {
        _brush.Color = color;
        g.FillEllipse(_brush, x - rx, y - ry, rx * 2, ry * 2);
    }

    /// <summary>Làm trơn đường thân bằng đường cong Catmull-Rom.</summary>
    void Smooth(ReadOnlySpan<Vector2> nodes, Vector2 origin)
    {
        const int N = Snake.Count;
        Span<Vector2> q = stackalloc Vector2[N];
        for (int i = 0; i < N; i++)
            q[i] = (i is 0 or N - 1 ? nodes[i] : nodes[i] * 0.5f + (nodes[i - 1] + nodes[i + 1]) * 0.25f) - origin;

        for (int i = 0; i < N - 1; i++)
        {
            Vector2 a = q[Math.Max(0, i - 1)], b = q[i], c = q[i + 1], d = q[Math.Min(N - 1, i + 2)];
            for (int k = 0; k < Sub; k++)
            {
                float t = (float)k / Sub, t2 = t * t, t3 = t2 * t;
                _p[Front + i * Sub + k] = 0.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t2 + (3 * b - a - 3 * c + d) * t3);
            }
        }
        _p[Points - 1] = q[N - 1];
    }

    public void Dispose()
    {
        _pen.Dispose();
        _brush.Dispose();
    }
}
