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
    const int Front = 10; // số điểm thêm vào phía trước đốt đầu để tạo mõm
    const int Points = Front + (Snake.Count - 1) * Sub + 1;
    const int NearTurn = 5 * Sub; // như SameTurn, khi nửa trước nằm về phía đuôi so với nửa sau
    const int SameTurn = 3 * Sub; // giữa nửa trước và nửa sau của vòng khoanh, xa hơn chừng này thì coi là thân đè lên thân

    /// <summary>Điểm ảnh đang tô: khoảng cách tới mép thân, bán kính, vị trí dọc (tính theo đốt) và ngang thân.</summary>
    struct Cell { public float Edge, Radius, Along, Across, Weight; public int Index, First; public bool Behind, Held, Face, Ahead; public uint Shown; }
    // Held: đã tô rồi (ra màu Shown), giữ lại chỉ để nửa trước ghi tiếp lên. Face: mắt mũi đã vẽ lên đó. Ahead: phần giữ lại nằm ở phía đầu so với nửa trước.

    static readonly Vector4 Edge = Rgb(34, 42, 20), Belly = Rgb(232, 222, 172); // dùng chung cho hai skin
    // Mỗi cặp là màu lúc mới nở và lúc trưởng thành: con non tươi và nhạt, con lớn trầm và tương phản.
    static readonly Vector4 BackYoung = Rgb(152, 188, 88), BackOld = Rgb(116, 134, 54), FlankYoung = Rgb(188, 208, 124), FlankOld = Rgb(160, 162, 82),
        SaddleYoung = Rgb(98, 128, 54), SaddleOld = Rgb(44, 52, 24), Rim = Rgb(222, 208, 126);
    static readonly Vector4 WormBackYoung = Rgb(172, 200, 108), WormBackOld = Rgb(124, 140, 60), WormFlankYoung = Rgb(204, 218, 146), WormFlankOld = Rgb(170, 174, 96),
        WormFold = Rgb(78, 88, 42), WormBand = Rgb(50, 58, 28), WormDot = Rgb(230, 158, 48), WormFaceYoung = Rgb(188, 176, 98), WormFaceOld = Rgb(148, 120, 54);

    // Bề dày của đầu theo vị trí dọc: X tính từ đốt đầu, dương là phía mũi; Y là bề dày, Z là độ lệch về phía lưng;
    // đơn vị là bán kính đầu. Rắn có mõm tù hơi chúc xuống, hàm dưới phẳng, chỗ to nhất là khớp hàm phía sau.
    // Phía sau điểm cuối cùng thì chuyển dần sang bề dày của thân.
    static readonly Vector3[] SnakeYoung = [new(1.75f, 0.52f, -0.12f), new(1.45f, 0.66f, -0.08f), new(1f, 0.82f, -0.03f), new(0.4f, 0.94f, 0), new(-0.4f, 0.96f, 0), new(-1.1f, 0.86f, 0)];
    static readonly Vector3[] SnakeOld = [new(2.5f, 0.42f, -0.2f), new(2.05f, 0.54f, -0.15f), new(1.3f, 0.68f, -0.07f), new(0.5f, 0.82f, 0), new(-0.5f, 0.98f, 0), new(-1.2f, 0.92f, 0)];
    static readonly Vector3[] WormShape = [new(0.72f, 0.72f, 0), new(0.5f, 0.88f, 0), new(0.2f, 0.98f, 0), new(-0.3f, 1f, 0), new(-0.7f, 0.97f, 0)];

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
    float _age;
    readonly Vector3[] _snakeShape = new Vector3[SnakeOld.Length];
    Vector4 _back, _flank, _saddle, _face, _rim;

    /// <summary>Màu người dùng chọn cho rắn, dạng 0xRRGGBB; null là màu gốc.</summary>
    public int? Paintjob { get; set; }
    public Pattern Pattern { get; set; }
    /// <summary>Màu lưng gốc của rắn, để bảng chọn màu trỏ sẵn vào.</summary>
    public const int NaturalColor = 0x74A33A;

    static Vector4 Rgb(int r, int g, int b) => new(b, g, r, 255); // cùng thứ tự với điểm ảnh BGRA
    static float Clamp01(float x) => Math.Clamp(x, 0, 1);
    static float Fract(float x) => x - MathF.Floor(x);
    static float Ease(float x) { x = Clamp01(x); return x * x * (3 - 2 * x); }

    /// <summary>Có vẽ chữ z bay lên khi con vật ngủ không.</summary>
    public bool Snores { get; set; }
    const float SnoreRise = 64, SnoreDrift = 26; // chữ z bay cao và trôi ngang bao xa, theo pixel ở màn hình 100%

    public static Rectangle Bounds(Snake snake, bool snores = false)
    {
        Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var p in snake.Nodes) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
        float pad = Math.Max(snake.Radius * 4.6f * snake.HeadScale, 10 * snake.Scale); // chừa chỗ cho đầu và lưỡi
        if (snake.Mode == Mode.Eating)
        {
            pad += snake.FoodSize.X; // hàm dưới, cục mồi trong cổ và con mồi đang ngậm
            var half = snake.FoodSize / 2;
            lo = Vector2.Min(lo, snake.Food - half);
            hi = Vector2.Max(hi, snake.Food + half);
        }
        else
        {
            var ahead = snake.Nodes[0] - snake.Nodes[1];
            var tongue = snake.Nodes[0] + ahead * (snake.Radius * 1.3f * snake.HeadScale / Math.Max(ahead.Length(), 0.01f));
            lo = Vector2.Min(lo, tongue);
            hi = Vector2.Max(hi, tongue);
        }
        if (snores && snake.Asleep)
        {
            var head = snake.Nodes[0];
            lo = Vector2.Min(lo, head - new Vector2(SnoreDrift, SnoreRise) * snake.Scale - new Vector2(snake.Radius * 2));
        }
        int l = (int)MathF.Floor(lo.X - pad), t = (int)MathF.Floor(lo.Y - pad);
        return new Rectangle(l, t, (int)MathF.Ceiling(hi.X + pad) - l, (int)MathF.Ceiling(hi.Y + pad) - t);
    }

    public void Paint(Canvas canvas, Snake snake, Rectangle box)
    {
        int w = box.Width, h = box.Height;
        canvas.Reserve(w, h);
        if (_cells.Length < w * h) _cells = new Cell[w * h * 5 / 4];

        Dye(snake.Skin, snake.Age);
        for (int i = 0; i < _snakeShape.Length; i++) _snakeShape[i] = Vector3.Lerp(SnakeYoung[i], SnakeOld[i], _age);
        _scale = snake.BodyScale;
        _edge = Math.Max(_scale, 0.75f * snake.Scale);
        _halo = 9 * snake.Scale; // vùng vô hình quanh thân vẫn bấm trúng được, để con bé cũng dễ nắm
        _spacing = snake.Spacing;
        _headRadius = snake.Radius * snake.HeadScale;
        snake.Rolls.CopyTo(_roll);
        _hood = Ease(snake.Hood);
        for (int i = 0; i < 12 && _hood > 0; i++) _roll[i] += (2 - _roll[i]) * _hood * Ease((11 - i) / 5f); // cổ xoay dần cho bụng quay ra trước
        Outline(snake, new Vector2(box.X, box.Y));

        // Đầu nhìn ngang hoà dần sang đầu nhìn thẳng trong lúc mang đang bành ra.
        float turn = Ease((snake.Hood - 0.3f) / 0.4f);
        _front = turn >= 1;
        if (turn is > 0 and < 1)
        {
            Draw(canvas, snake, box);
            Keep(canvas, w, h);
            _front = true;
            Draw(canvas, snake, box);
            Fade(canvas, w, h, turn);
            return;
        }

        float jaw = _jaw;
        if (jaw is 0 or >= NearlyShut) { Draw(canvas, snake, box); return; }
        // Hai hàm sắp chạm nhau thì viền và lợi của chúng dồn thành một vệt sẫm: cho hình miệng đóng hiện dần đè lên, để không đổi hình đột ngột.
        _jaw = 0;
        Draw(canvas, snake, box);
        Keep(canvas, w, h);
        _jaw = jaw;
        Draw(canvas, snake, box);
        Fade(canvas, w, h, Ease(jaw / NearlyShut));
    }

    /// <summary>Giữ lại hình vừa vẽ để hoà với hình sau.</summary>
    void Keep(Canvas canvas, int w, int h)
    {
        if (_shut.Length < w * h) _shut = new uint[w * h * 5 / 4];
        for (int y = 0; y < h; y++) new Span<uint>(canvas.Pixels + y * canvas.Stride, w).CopyTo(_shut.AsSpan(y * w));
    }

    void Fade(Canvas canvas, int w, int h, float now)
    {
        uint open = (uint)(256 * now);
        for (int y = 0; y < h; y++)
        {
            uint* row = canvas.Pixels + y * canvas.Stride;
            for (int x = 0; x < w; x++)
            {
                uint a = row[x], b = _shut[y * w + x];
                if (a != b) row[x] = Mix(a, b, open);
            }
        }
    }

    const float NearlyShut = 0.3f; // há hẹp hơn chừng này (radian) thì bắt đầu hoà sang hình miệng đóng
    uint[] _shut = [];
    float _hood;  // mang bành tới đâu, 0..1
    float Tipped => 1 - 0.75f * Clamp01(_hood * 1.6f); // đầu nhìn ngang chúc dần về phía người xem nên trông ngắn lại
    bool _front;  // đang vẽ đầu nhìn thẳng ra trước

    /// <summary>Trộn hai điểm ảnh; part là phần của a, trên 256.</summary>
    static uint Mix(uint a, uint b, uint part)
    {
        const uint Odd = 0x00FF00FF;
        uint low = ((a & Odd) * part + (b & Odd) * (256 - part)) >> 8 & Odd;
        uint high = (a >> 8 & Odd) * part + (b >> 8 & Odd) * (256 - part) & ~Odd;
        return low | high;
    }

    void Draw(Canvas canvas, Snake snake, Rectangle box)
    {
        int w = box.Width, h = box.Height;
        for (int y = 0; y < h; y++) new Span<uint>(canvas.Pixels + y * canvas.Stride, w).Clear();
        Array.Clear(_cells, 0, w * h);

        // Nửa sau của vòng khoanh vẽ trước, để nửa trước và cổ che lên.
        bool eating = snake.Mode == Mode.Eating, hidden = eating && snake.HeadBehind;
        bool Behind(int i) => i >= Front ? snake.Behind[(i - Front) / Sub] : hidden;
        if (_jaw > 0 && !eating)
        {
            MouthInside(canvas.Graphics);
            canvas.Graphics.Flush(FlushIntention.Sync);
        }
        var food = snake.Food - new Vector2(box.X, box.Y);
        _joints.Clear();
        _fold = eating ? snake.Fold : float.PositiveInfinity;
        if (eating)
        {
            // Chỗ thân vòng từ trước ra sau thì hai nửa nối liền nhau; chỉ phần đè lên con mồi mới có đầu bo tròn.
            for (int i = Front; i < Points - 1; i++)
            {
                if (Behind(i) == Behind(i - 1)) continue;
                if (Math.Abs((float)(i - Front) / Sub - _fold) > 2.4f) // thân gập lại thì vẫn phải bo tròn
                    _joints.Add(i);
            }
        }
        for (int i = Points - 2; i >= (hidden ? 0 : Front); i--) if (Behind(i)) Stamp(canvas, w, h, i, true);
        if (eating)
        {
            // Con mồi nằm giữa: nửa sau của vòng và lòng miệng ở dưới nó, nửa trước, sọ và hàm dưới đè lên nó.
            Resolve(canvas, w, h);
            Hold(canvas, w, h);
            if (hidden)
            {
                PaintFace(canvas.Graphics, snake);
                canvas.Graphics.Flush(FlushIntention.Sync);
                Release(canvas, w, h, true);
            }
            if (_jaw > 0) MouthInside(canvas.Graphics);
            PaintFood(canvas.Graphics, snake, food);
            canvas.Graphics.Flush(FlushIntention.Sync);
            Release(canvas, w, h, false);
        }
        for (int i = Points - 2; i >= (_front ? Front : 0); i--) if (!Behind(i)) Stamp(canvas, w, h, i, false);
        Resolve(canvas, w, h);
        if (_jaw > 0) Jaws(canvas.Graphics);
        if (!hidden) PaintFace(canvas.Graphics, snake);
        if (Snores && snake.Asleep) Snore(canvas.Graphics, snake);
        canvas.Graphics.Flush(FlushIntention.Sync);
    }

    /// <summary>Chọn bộ màu theo loài, tuổi và màu người dùng chọn.</summary>
    void Dye(Skin skin, float age)
    {
        _skin = skin;
        _age = Ease(age * 1.15f);
        bool worm = _skin == Skin.Worm;
        _back = Vector4.Lerp(worm ? WormBackYoung : BackYoung, worm ? WormBackOld : BackOld, _age);
        _flank = Vector4.Lerp(worm ? WormFlankYoung : FlankYoung, worm ? WormFlankOld : FlankOld, _age);
        _saddle = Vector4.Lerp(SaddleYoung, SaddleOld, _age);
        _face = Vector4.Lerp(WormFaceYoung, WormFaceOld, _age);
        _rim = Rim;
        if (!worm && Paintjob is int rgb) Tint(Rgb(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255));
    }

    /// <summary>Một khúc thân nằm ngang bo tròn hai đầu, để cho xem trước vân da.</summary>
    public static Bitmap Sample(Pattern pattern, int? color, float age, int w, int h)
    {
        using var painter = new SnakePainter { Paintjob = color, Pattern = pattern };
        painter.Dye(Skin.Snake, age);
        float r = h / 2f;
        (painter._spacing, painter._headRadius, painter._scale, painter._edge) = (9, 6.5f, 13f / h, Math.Max(1, h / 20f));
        Array.Fill(painter._roll, -1);
        var image = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var bits = image.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadWrite, image.PixelFormat);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float px = x + 0.5f, py = y + 0.5f - r, end = Math.Max(0, Math.Max(r - px, px - (w - r)));
                float edge = MathF.Sqrt(end * end + py * py) - r + 0.5f;
                if (edge >= 0.5f) continue;
                painter.Blend(ref ((uint*)bits.Scan0)[y * w + x], new Cell { Edge = edge, Radius = 6.5f, Along = 11.9f + px / h * 3, Across = -py / r, Index = 1 });
            }
        image.UnlockBits(bits);
        return image;
    }

    /// <summary>Hình con mồi đang ăn.</summary>
    public Bitmap? Food { get; set; }

    // Miệng há: sọ giữ nguyên hình, hàm dưới xoay quanh khớp hàm, giữa hai hàm là lòng miệng và tấm màng hồng ở khoé miệng.
    // Toạ độ trong miệng tính từ khớp hàm: dọc theo một hàm và lệch ra ngoài hàm đó, đơn vị là pixel.
    const float Sag = 1.1f; // họng căng về phía bụng nhiều hơn cổ phình ra một bên chừng này lần
    float _jaw, _jawLength, _foodDepth, _cover, _bow;
    Vector2 _skull; // chỗ của đốt đầu, không bị chỗ phình đẩy đi
    readonly float[] _swell = new float[9]; // chỗ phình dọc theo hàm dưới, từ khớp hàm ra chót mõm
    Vector2 _hinge, _dorsal, _upper, _lower, _axis, _down;

    void MeasureMouth(Snake snake, Vector2 head)
    {
        _skull = head;
        _jaw = snake.JawAngle < 0.002f ? 0 : snake.JawAngle;
        if (_jaw == 0) return;
        _jawLength = snake.JawLength;
        _dorsal = new Vector2(-_facing.Y, _facing.X) * Flip;
        _hinge = head + (_facing * Snake.JawHinge.X + _dorsal * Snake.JawHinge.Y) * _headRadius;
        _upper = Turn(-0.03f); // mép môi trên hơi chếch lên về phía mũi
        _lower = Turn(_jaw);
        _axis = Turn(_jaw / 2);
        _down = -Turn(_jaw - MathF.PI / 2);
        (_foodDepth, _cover) = (snake.FoodDepth, snake.Cover);
        _bow = 0.6f * _jawLength * MathF.Tan(Math.Clamp((MathF.PI - _jaw) / 2, 0, 1.4f));
        for (int i = 0; i < _swell.Length; i++) _swell[i] = snake.SwellAt(snake.NodeAt(i / (_swell.Length - 1f) * _jawLength));
    }

    float SwellIn(float along)
    {
        float at = Clamp01(along) * (_swell.Length - 1);
        int k = Math.Min((int)at, _swell.Length - 2);
        return _swell[k] + (_swell[k + 1] - _swell[k]) * (at - k);
    }

    /// <summary>
    /// Một chỗ trên mép hàm dưới; có mồi bên trong thì hàm cong ra ngoài. Cong quá mức này thì mép hàm dưới nối thẳng vào
    /// hàm trên, góc miệng nhìn như lùi khỏi khớp hàm và hàm dưới trông ngắn hơn hàm trên.
    /// </summary>
    Vector2 LowerLip(float along) => _hinge + _lower * (along * _jawLength) + _down * (Math.Min(SwellIn(along) * 2.6f, _bow) * along * (1 - along));

    PointF[] LowerLips(float from, float to)
    {
        var points = new PointF[9];
        for (int i = 0; i < points.Length; i++) points[i] = At(LowerLip(from + (to - from) * i / (points.Length - 1)));
        return points;
    }

    float CheekEnd => 0.62f + 0.32f * _cover;

    /// <summary>Miệng đang ngậm chặt con mồi tới đâu, 0..1.</summary>
    float Mouthful => Clamp01(SwellIn(0.3f) / (1.2f * _headRadius));

    /// <summary>Hướng ra phía trước, chúc về phía bụng một góc.</summary>
    Vector2 Turn(float angle) => _facing * MathF.Cos(angle) - _dorsal * MathF.Sin(angle);

    /// <summary>Phần đầu nằm dưới mép môi trên: chỗ của hàm dưới, khi miệng há thì không còn ở đó nữa.</summary>
    bool UnderLip(float x, float y)
    {
        var d = new Vector2(x, y) - _hinge;
        float ahead = Vector2.Dot(d, _facing), below = -Vector2.Dot(d, _dorsal);
        // Trong góc giữa hai hàm; há quá một góc vuông thì hàm dưới còn chếch về phía sau.
        return ahead > 0 ? below > -0.03f * ahead : below > 0 && -ahead * MathF.Cos(_jaw - MathF.PI / 2) < below * MathF.Sin(_jaw - MathF.PI / 2);
    }

    static PointF At(Vector2 p) => new(p.X, p.Y);

    /// <summary>Mép tấm màng ở khoé miệng, cong lõm vào từ hàm trên xuống hàm dưới; ngậm mồi thì căng phồng ra và trùm dần lên con mồi.</summary>
    PointF[] Cheek()
    {
        Vector2 a = _hinge + _upper * (_jawLength * CheekEnd), b = LowerLip(CheekEnd), mid = _hinge + _axis * (_jawLength * (0.1f + 0.52f * _cover) * MathF.Cos(_jaw / 2));
        var points = new PointF[13];
        for (int i = 0; i < points.Length; i++)
        {
            float t = i / (points.Length - 1f), u = 1 - t;
            points[i] = At(a * (u * u) + mid * (2 * u * t) + b * (t * t));
        }
        return points;
    }

    static readonly Color Gum = Color.FromArgb(226, 138, 140), Flesh = Color.FromArgb(196, 88, 98), Throat = Color.FromArgb(96, 22, 34);

    /// <summary>Lòng miệng phía bên kia, nằm sau con mồi.</summary>
    void MouthInside(Graphics g)
    {
        Vector2 a = _hinge + _upper * _jawLength * 0.94f, b = _hinge + _lower * _jawLength * 0.94f;
        using var inside = new GraphicsPath();
        inside.AddLine(At(_hinge), At(a));
        inside.AddBezier(At(a), At(Vector2.Lerp(a, _hinge, 0.45f)), At(Vector2.Lerp(b, _hinge, 0.45f)), At(b));
        inside.AddLines(LowerLips(0.94f, 0));
        inside.CloseFigure();
        _brush.Color = Flesh;
        g.FillPath(_brush, inside);
        // Càng vào sâu càng tối.
        PointF[] deep = [At(_hinge), At(Vector2.Lerp(_hinge, a, 0.72f)), At(_hinge + _axis * _jawLength * 0.3f), At(Vector2.Lerp(_hinge, b, 0.72f))];
        _brush.Color = Throat;
        g.FillClosedCurve(_brush, deep, FillMode.Winding, 0.2f);
    }

    /// <summary>
    /// Răng nanh độc ở đầu hàm trên: dài, mảnh, cong về phía họng, gốc bọc trong lợi. Như rắn lục thật, ngậm miệng thì răng
    /// gập nằm dọc theo hàm, há ra thì dựng lên. Nhìn ngang chỉ thấy chiếc bên này, chiếc bên kia bị nó che.
    /// </summary>
    void Fang(Graphics g)
    {
        float unit = _headRadius, tall = Math.Max(0.95f * unit, 6) * (0.55f + 0.45f * Clamp01(_jaw * 1.6f)), wide = Math.Max(0.08f * unit, 0.75f);
        float raised = 0.12f + 1.4f * Ease(Clamp01((_jaw - 0.15f) / 0.6f));
        var (sin, cos) = MathF.SinCos(raised);
        Vector2 root = _hinge + _upper * (0.86f * _jawLength), out1 = -_upper * cos - _dorsal * sin, ahead = _upper * sin - _dorsal * cos;
        Vector2 tip = root + out1 * tall - ahead * (0.34f * tall);
        PointF In(float down, float front) => At(root + out1 * (down * tall) + ahead * front);
        // Chỉ vẽ phía trong miệng; lúc răng gập thì bao lợi dễ lem ra ngoài môi.
        var before = g.Save();
        using var within = new GraphicsPath();
        Vector2 nose = _hinge + _upper * (1.2f * _jawLength), deep = _dorsal * (2 * _jawLength);
        within.AddPolygon((PointF[])[At(_hinge), At(nose), At(nose - deep), At(_hinge - deep)]);
        g.SetClip(within);
        using var tooth = new GraphicsPath();
        tooth.AddBezier(In(0, wide), In(0.4f, wide * 1.2f), In(0.78f, -0.02f * tall), At(tip));
        tooth.AddBezier(At(tip), In(0.7f, -0.02f * tall - wide * 1.1f), In(0.4f, -wide * 0.9f), In(0, -wide));
        tooth.CloseFigure();
        _pen.Color = Ink;
        _pen.Width = Math.Max(1.2f, _edge * 0.75f); // nửa nét nằm ngoài; con mồi màu trắng thì răng vẫn nổi
        g.DrawPath(_pen, tooth);
        _brush.Color = Color.FromArgb(255, 253, 244);
        g.FillPath(_brush, tooth);
        // Bao lợi ôm quanh gốc răng.
        using var sheath = new GraphicsPath();
        sheath.AddClosedCurve((PointF[])[In(-0.1f, wide * 2.6f), In(0.16f, wide * 1.8f), In(0.27f, 0), In(0.16f, -wide * 1.8f), In(-0.1f, -wide * 2.6f)], 0.5f);
        _brush.Color = Gum;
        g.FillPath(_brush, sheath);
        g.Restore(before);
    }

    /// <summary>Phần miệng phía bên này, đè lên con mồi: tấm màng, hàm dưới, lợi và răng.</summary>
    void Jaws(Graphics g)
    {
        float unit = _headRadius, len = _jawLength;
        var cheek = Cheek();
        using (var skin = new GraphicsPath())
        {
            skin.AddLines(cheek);
            skin.AddLines(LowerLips(CheekEnd, 0));
            skin.CloseFigure();
            // Con mồi đội tấm màng lên: chỗ căng nhất thì mỏng và sáng.
            float full = Mouthful;
            using var taut = new PathGradientBrush(skin)
            {
                CenterPoint = At(_hinge + _axis * Math.Clamp(_foodDepth, 0.12f * len, 0.42f * len)), CenterColor = Solid(Vector4.Lerp(Rgb(196, 88, 98), Rgb(250, 196, 186), full)),
                SurroundColors = [Solid(Vector4.Lerp(Rgb(196, 88, 98), Rgb(172, 66, 80), full))], FocusScales = new PointF(0.25f, 0.25f),
            };
            _brush.Color = Flesh;
            g.FillPath(_brush, skin);
            g.FillPath(taut, skin);
        }
        for (int i = 2; i <= 10; i += 2) // các nếp căng từ khớp hàm ra mép màng
            Stroke(g, [At(_hinge), cheek[i]], Color.FromArgb(110, 240, 176, 176), 0.09f * unit);
        Stroke(g, cheek, Gum, 0.15f * unit);

        // Hàm dưới: mép trên là lợi, phía dưới nối liền với da họng.
        var down = _down;
        Vector2 Under(float along, float thick) => LowerLip(along) + down * (thick * unit + SwellIn(along) * 0.7f * (1 - along));
        // Viền hàm mọc ra từ mép bụng của cổ, ngay chỗ đường phân giác của góc ngoài đi qua; phía sau chỗ đó thì viền của thân lo.
        float bend = (MathF.PI - _jaw) / 2;
        var (throat, nape) = BellyEdge(Turn(_jaw + bend), 0.5f * unit + SwellIn(0));
        float start = Math.Clamp(1.15f * (throat - _hinge).Length() * MathF.Cos(bend) / len, 0.45f, 0.84f); // há rộng thì hàm áp vào cổ, phần gốc khuất đi
        PointF[] below = [At(nape), At(throat), At(Under(start, 0.59f - 0.5f * (start - 0.45f))), At(Under(0.54f * start + 0.457f, 0.47f - 0.45f * (start - 0.45f))), At(Under(0.92f + 0.1f * (start - 0.45f), 0.28f)), At(Under(1, 0.02f))];
        // Chỗ đã có thân thì để thân, chỉ phủ lên viền của nó cho liền da.
        var before = g.Save();
        using var body = new GraphicsPath(FillMode.Winding);
        int near = NeckEnd();
        for (int i = Front; i < near; i++)
        {
            float r = _radius[i] - 1.2f * _edge, next = _radius[i + 1] - 1.2f * _edge;
            if (r > 0) body.AddEllipse(_p[i].X - r, _p[i].Y - r, 2 * r, 2 * r);
            var d = _p[i + 1] - _p[i];
            if (r <= 0 || next <= 0 || d.LengthSquared() < 0.01f) continue;
            // Lấp khe giữa hai vòng tròn; đi cùng chiều kim đồng hồ như vòng tròn thì hai hình mới cộng vào nhau.
            var n = Vector2.Normalize(new Vector2(d.Y, -d.X));
            body.AddPolygon((PointF[])[At(_p[i] + n * r), At(_p[i + 1] + n * next), At(_p[i + 1] - n * next), At(_p[i] - n * r)]);
        }
        Vector2 across = _dorsal * (20 * unit), behind = -_facing * (20 * unit), seam = _hinge - _facing * Overlap;
        using var half = new GraphicsPath();
        half.AddPolygon((PointF[])[At(seam + across), At(seam - across), At(seam - across + behind), At(seam + across + behind)]);
        using var solid = new Region(body);
        solid.Intersect(half); // phía trước khớp hàm thì thân đã bị khoét
        g.ExcludeClip(solid);
        using (var jaw = new GraphicsPath())
        {
            jaw.AddCurve(below, 1, below.Length - 2, 0.45f); // điểm đầu chỉ để lấy hướng
            jaw.AddLines(LowerLips(1, 0));
            jaw.CloseFigure();
            var dark = Solid(Vector4.Lerp(Belly, _flank, 0.75f));
            using var fill = new LinearGradientBrush(At(_hinge - down * 0.05f * unit), At(_hinge + down * (0.7f * unit + SwellIn(0.2f))), dark, Solid(Belly * 0.97f));
            fill.WrapMode = WrapMode.TileFlipXY;
            fill.Blend = new Blend { Positions = [0, 0.3f, 0.5f, 1], Factors = [0, 0.25f, 1, 1] };
            g.FillPath(fill, jaw);
            float blend = 1 - Ease(Clamp01((_jaw - 1.2f) / 0.5f));
            if (blend > 0) BlendThroat(g, body, dark, Solid(Belly * 0.97f), blend);
        }
        _pen.Color = Ink;
        _pen.Width = _edge * 1.15f;
        g.DrawCurve(_pen, below, 0.45f); // đoạn đầu trùng với viền của thân, che chỗ hai viền gặp nhau
        g.Restore(before);

        foreach (bool top in (bool[])[true, false])
        {
            // Răng nhỏ li ti cong về phía họng; ở hàm trên thì nằm sau răng nanh.
            Vector2 jaw = top ? _upper : _lower, side = top ? -_dorsal : -down;
            Vector2 Lip(float along) => top ? _hinge + _upper * (along * len) : LowerLip(along);
            _brush.Color = Color.FromArgb(252, 250, 240);
            for (int k = 0; k < 5; k++)
            {
                float tall = (0.19f + 0.015f * k) * unit * Clamp01(_jaw * 2);
                var root = Lip(top ? 0.36f + 0.34f * k / 4 : 0.42f + 0.5f * k / 4) + side * (0.05f * unit);
                g.FillPolygon(_brush, (PointF[])[At(root - jaw * (0.065f * unit)), At(root + jaw * (0.065f * unit)), At(root + side * tall - jaw * (0.07f * unit))]);
            }
            if (top) Fang(g);
            PointF[] gum = top ? [At(_hinge), At(Lip(0.98f))] : LowerLips(0, 0.98f);
            Stroke(g, gum, Ink, _edge * 1.1f + 0.11f * unit);
            Stroke(g, gum, Gum, 0.12f * unit);
        }
    }

    /// <summary>
    /// Chỗ tia đi từ khớp hàm theo hướng này ra khỏi mép bụng của cổ (ít nhất cũng cách khớp hàm least), và một chỗ
    /// trên mép bụng lùi về phía đuôi thêm chút nữa.
    /// </summary>
    (Vector2 Throat, Vector2 Nape) BellyEdge(Vector2 way, float least)
    {
        float inset = 0.55f * _edge, far = least;
        Vector2 nape = _hinge + way * least;
        for (int i = Front, end = NeckEnd(); i < end; i++)
        {
            Vector2 to = _p[i] - _hinge;
            float r = _radius[i] - inset, along = Vector2.Dot(to, way), off = r * r - (to.LengthSquared() - along * along);
            if (off > 0) far = Math.Max(far, along + MathF.Sqrt(off));
        }
        far = Math.Min(far, least + 1.5f * _headRadius);
        var throat = _hinge + way * far;
        for (int i = Front + 1; i < Front + 6 * Sub; i++)
        {
            var ahead = Vector2.Normalize(_p[i - 1] - _p[i + 1]);
            nape = _p[i] - new Vector2(-ahead.Y, ahead.X) * (Flip * (_radius[i] - inset));
            if (Vector2.Dot(nape - throat, _facing) < -0.5f * _headRadius) break;
        }
        return (throat, nape);
    }

    /// <summary>Hết khúc cổ còn chạy theo hướng đầu. Cổ vòng ngược lại thì khúc sau đó ở bên kia khe hở, da họng không được bắc sang.</summary>
    int NeckEnd()
    {
        int i = Front + Sub;
        while (i < Front + 5 * Sub && Vector2.Dot(_p[i] - _p[i + 1], _facing) > 0.2f * _spacing / Sub) i++;
        return i;
    }

    const float Overlap = 1.5f; // hàm dưới phủ lấn vào thân chừng này điểm ảnh, đường nối khỏi hở

    /// <summary>Màu hàm dưới nhạt dần vào da cổ, để chỗ nối không thành một đường thẳng.</summary>
    void BlendThroat(Graphics g, GraphicsPath body, Color dark, Color belly, float strength)
    {
        const int Steps = 8;
        float unit = _headRadius, step = 0.08f * unit;
        var before = g.Save();
        Vector2 deep = -_dorsal * (20 * unit);
        for (int k = 0; k < Steps; k++)
        {
            Vector2 near = _hinge - _facing * (Overlap + k * step), far = near - _facing * step;
            using var band = new GraphicsPath();
            band.AddPolygon((PointF[])[At(near), At(near + deep), At(far + deep), At(far)]);
            g.SetClip(band);
            g.SetClip(body, CombineMode.Intersect);
            int alpha = (int)(255 * strength * (1 - (k + 0.5f) / Steps));
            using var fill = new LinearGradientBrush(At(_hinge - _down * 0.05f * unit), At(_hinge + _down * (0.7f * unit + SwellIn(0.2f))), dark, belly) { WrapMode = WrapMode.TileFlipXY };
            fill.InterpolationColors = new ColorBlend { Positions = [0, 0.25f, 0.55f, 1], Colors = [Color.FromArgb(0, dark), Color.FromArgb(alpha / 8, Mix(dark, belly, 0.25f)), Color.FromArgb(alpha, belly), Color.FromArgb(alpha, belly)] };
            g.FillPath(fill, body);
        }
        g.Restore(before);
    }

    static Color Mix(Color a, Color b, float t) => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    static Color Solid(Vector4 c) => Color.FromArgb((int)Math.Clamp(c.Z, 0, 255), (int)Math.Clamp(c.Y, 0, 255), (int)Math.Clamp(c.X, 0, 255));

    void Stroke(Graphics g, PointF[] points, Color color, float width)
    {
        _pen.Color = color;
        _pen.Width = width;
        g.DrawLines(_pen, points);
    }

    void PaintFood(Graphics g, Snake snake, Vector2 at)
    {
        if (Food == null || snake.Engulfed >= 1) return;
        var saved = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        var size = snake.FoodSize;
        float lean = 0;
        if (snake.Engulfed > 0)
        {
            // Ngậm chặt rồi thì con mồi đi theo miệng: dời theo khớp hàm và nghiêng theo hướng đầu.
            // Phần đã qua mép màng thì khuất trong miệng; phần còn ở giữa hai hàm thì bị hai hàm ép lại.
            at = Vector2.Lerp(at, _hinge + _axis * snake.FoodDepth, snake.Carried);
            lean = MathF.Atan2(-_axis.X, _axis.Y) * 180 / MathF.PI * snake.Carried;
            size.X *= 1 - Clamp01(snake.Engulfed * 10) * (1 - Math.Min(1, 1.84f * _jawLength * MathF.Sin(_jaw / 2) / size.X));
            Vector2 side = new Vector2(-_axis.Y, _axis.X) * (4 * size.X), far = _axis * (5 * size.X), a = _hinge + _upper * _jawLength, b = _hinge + _lower * _jawLength;
            if (Vector2.Dot(side, a - b) < 0) side = -side;
            using var clip = new GraphicsPath();
            clip.AddPolygon((PointF[])[.. Cheek(), At(b), At(b - side), At(b - side + far), At(a + side + far), At(a + side), At(a)]);
            g.SetClip(clip);
        }
        g.TranslateTransform(at.X, at.Y);
        g.RotateTransform(lean);
        g.DrawImage(Food, new RectangleF(-size.X / 2, -size.Y / 2, size.X, size.Y));
        g.Restore(saved);
    }

    /// <summary>Tô các điểm đã ghi lên ảnh.</summary>
    void Resolve(Canvas canvas, int w, int h)
    {
        for (int y = 0; y < h; y++)
        {
            uint* row = canvas.Pixels + y * canvas.Stride;
            for (int x = 0; x < w; x++)
            {
                ref var c = ref _cells[y * w + x];
                if (c.Index != 0 && !c.Held) Blend(ref row[x], c);
            }
        }
    }

    /// <summary>
    /// Nửa sau của vòng cuốn tô xong rồi: chỉ giữ lại phần da ở sát chỗ nối để nửa trước ghi tiếp lên như một thân liền.
    /// </summary>
    void Hold(Canvas canvas, int w, int h)
    {
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                ref var c = ref _cells[y * w + x];
                if (c.Index == 0) continue;
                c.Held = c.Face = false;
                foreach (int at in _joints) c.Held |= Math.Max(c.Index - 1 - at, (at - 1 - c.First) * SameTurn / NearTurn) <= SameTurn;
                if (c.Held) c.Shown = canvas.Pixels[y * canvas.Stride + x]; else c.Index = 0;
            }
    }

    /// <summary>
    /// Chỗ nào con mồi hay cái miệng vừa che lên thì nửa trước nằm trên con mồi: mép của nó là mép riêng,
    /// da nửa sau chỉ còn góp vân để hoa văn không bị cắt theo cạnh con mồi.
    /// </summary>
    void Release(Canvas canvas, int w, int h, bool face)
    {
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                ref var c = ref _cells[y * w + x];
                uint now = canvas.Pixels[y * canvas.Stride + x];
                if (c.Index == 0 || c.Shown == now) continue;
                (c.Shown, c.Face) = (now, face);
                if (!face) c.Edge = 9;
            }
    }

    /// <summary>Suy ra cả bộ màu từ một màu: sườn nhạt hơn lưng, hoa văn sẫm hơn, viền hoa văn sáng; lớn lên thì tương phản hơn.</summary>
    void Tint(Vector4 color)
    {
        var cream = Rgb(250, 242, 214);
        _back = Vector4.Lerp(color, cream, 0.12f * (1 - _age));
        _flank = Vector4.Lerp(color, cream, 0.36f);
        _rim = Vector4.Lerp(color, cream, 0.68f);
        _saddle = color * (0.62f - 0.28f * _age);
        _saddle.W = 255;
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
            _facing = Vector2.Lerp(_facing, Vector2.Normalize(dir), snake.Mode == Mode.Eating ? 0.8f : 0.35f);
            _facing = Vector2.Normalize(_facing.LengthSquared() < 0.01f ? dir : _facing);
        }

        var shape = _skin == Skin.Worm ? WormShape : _snakeShape;
        float nose = shape[0].X, flip = Flip;
        var up = new Vector2(-_facing.Y, _facing.X) * (flip * _headRadius);
        MeasureMouth(snake, head);
        for (int i = 0; i < Points; i++)
        {
            float x; // vị trí dọc theo đơn vị bán kính đầu
            if (i < Front)
            {
                x = nose * (Front - i) / Front;
                _p[i] = head + _facing * (x * _headRadius * Tipped) + up * Profile(shape, x).Z;
                _along[i] = -x * _headRadius / _spacing;
            }
            else
            {
                _along[i] = (float)(i - Front) / Sub;
                x = -_along[i] * _spacing / _headRadius;
            }
            _radius[i] = Thickness(snake, shape, x, Math.Max(0, _along[i]));
            if (_hood > 0 && i >= Front) _radius[i] += Math.Max(0, HoodAt(_along[i]) * Math.Max(snake.Radius, 0.85f * _headRadius) - _radius[i]) * _hood;
            if (_skin == Skin.Worm || snake.SwellAt(_along[i]) is not (> 0.05f and var swell)) continue;
            // Cổ phình đều ra hai bên; còn ở đầu thì sọ giữ nguyên, chỉ phần họng ở phía bụng căng ra.
            float under = Ease((x + 3.6f) / 2.4f);
            _radius[i] += swell * (1 - (1 - Sag / 2) * under);
            _p[i] -= up / _headRadius * (swell * Sag / 2 * under);
        }
    }

    // Nửa bề ngang của mang theo từng đốt cổ, so với bán kính thân.
    static readonly Vector2[] HoodShape = [new(0, 1.35f), new(0.6f, 1.9f), new(1.4f, 2.25f), new(2.4f, 2.1f), new(3.6f, 1.6f), new(5, 1.05f), new(6.5f, 0)];

    static float HoodAt(float node)
    {
        for (int k = 1; k < HoodShape.Length; k++)
            if (node <= HoodShape[k].X) return HoodShape[k - 1].Y + (HoodShape[k].Y - HoodShape[k - 1].Y) * (node - HoodShape[k - 1].X) / (HoodShape[k].X - HoodShape[k - 1].X);
        return 0;
    }

    /// <summary>Đang lật từ phía này sang phía kia thì đầu dẹt lại một chút.</summary>
    float Flip => Math.Clamp(Math.Abs(_roll[0]), 0.45f, 1) * (_roll[0] < 0 ? -1 : 1);

    static Vector3 Profile(Vector3[] shape, float x)
    {
        for (int k = 1; k < shape.Length; k++)
            if (x >= shape[k].X) return Vector3.Lerp(shape[k], shape[k - 1], Clamp01((x - shape[k].X) / (shape[k - 1].X - shape[k].X)));
        return shape[^1];
    }

    float Thickness(Snake snake, Vector3[] shape, float x, float node)
    {
        // Bề dày thân tại đây; riêng chỗ dưới đầu thì lấy bằng cổ.
        float body = _skin == Skin.Snake ? (node < 2.5f ? snake.Radius * Snake.Neck : snake.RadiusAt(node) - snake.SwellAt(node)) : snake.RadiusAt(Math.Max(1, node));
        var last = shape[^1];
        if (x <= last.X)
        {
            float t = Ease((last.X - x) / (_skin == Skin.Snake ? 1.5f : 0.7f));
            return last.Y * _headRadius * (1 - t) + body * t;
        }
        return Profile(shape, x).Y * _headRadius;
    }

    readonly bool[] _straight = new bool[Points], _turned = new bool[Points]; // so với khúc đang ghi: thân chạy gần thẳng tới đó, hay đã quành ngược lại

    void Compare(int i)
    {
        var d = Vector2.Normalize(_p[i + 1] - _p[i] + new Vector2(1e-5f, 0));
        for (int k = 0; k < Points; k++)
        {
            float along = (_along[k] - _along[i]) * _spacing;
            _straight[k] = Vector2.DistanceSquared(_p[k], _p[i]) > 0.8f * along * along;
            var other = k + 1 < Points ? _p[k + 1] - _p[k] : _p[k] - _p[k - 1];
            _turned[k] = Vector2.Dot(d, other) < -0.1f * other.Length();
        }
    }

    /// <summary>
    /// Khúc i có đè lên những gì đã ghi ở điểm này thành một lớp mới không. Các khúc được ghi lần lượt từ đuôi lên đầu,
    /// nên thân đã rời khỏi điểm này một quãng rồi mới quay lại thì chắc chắn là hai lớp da.
    /// </summary>
    bool Covers(int i, bool behind, in Cell c)
    {
        int left = c.Index - 1 - i; // bao nhiêu khúc vừa rồi không chạm tới điểm này
        if (c.Behind != behind) return left > SameTurn || c.Held && (left < -NearTurn || left > 2 && _turned[c.Index - 1]);
        // Chỗ phình to trùm qua nhiều đốt mảnh hơn trên một đoạn thẳng thì vẫn là một mặt da.
        // Liền nhau mà quay ngoắt lại ngay thì là chỗ gập đôi, nửa sau nằm đè lên nửa trước.
        return left > 2 ? !_straight[c.Index - 1] : _turned[c.Index - 1];
    }

    readonly List<int> _joints = []; // chỗ nửa trước nối vào nửa sau của vòng khoanh
    float _fold;      // đốt đang ở chỗ thân gập lại để vòng ra sau con mồi

    /// <summary>Ghi một khúc (từ điểm i tới i+1). Đi từ đuôi lên đầu nên khúc gần đầu nằm trên.</summary>
    void Stamp(Canvas canvas, int w, int h, int i, bool behind)
    {
        Vector2 a = _p[i], d = _p[i + 1] - a;
        float ra = _radius[i], rb = _radius[i + 1];
        float inv = 1 / Math.Max(d.LengthSquared(), 1e-4f), side = 1 / Math.Max(d.Length(), 0.01f);
        float r = Math.Max(Math.Max(ra, rb), _halo) + 1;
        int x0 = Math.Max(0, (int)(Math.Min(a.X, a.X + d.X) - r)), x1 = Math.Min(w - 1, (int)(Math.Max(a.X, a.X + d.X) + r));
        int y0 = Math.Max(0, (int)(Math.Min(a.Y, a.Y + d.Y) - r)), y1 = Math.Min(h - 1, (int)(Math.Max(a.Y, a.Y + d.Y) + r));

        bool mouth = _jaw > 0 && i < Front + 3 * Sub;
        // Mang thon lại nhanh thì chỗ gần mép nhất lệch về phía to hơn; không tính vào thì mép gợn thành từng múi.
        float slope = _hood > 0 && i < Front + 8 * Sub ? Math.Clamp((rb - ra) * side, -0.8f, 0.8f) : 0, lean = slope / MathF.Sqrt(1 - slope * slope) * side;
        // Ở gần chỗ nối, và ở mẩu thân vừa quành lại trước khi khuất đi, thì các khúc liền nhau luôn là một mặt da.
        int same = !behind && Math.Abs((float)(i - Front) / Sub - _fold) < 1.5f ? 2 : 0;
        foreach (int at in _joints) if (Math.Abs(at - i) < 12) same = SameTurn;
        Compare(i);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if (mouth && UnderLip(x + 0.5f, y + 0.5f)) continue;
                float px = x + 0.5f - a.X, py = y + 0.5f - a.Y;
                float t = (px * d.X + py * d.Y) * inv;
                if (slope != 0) t += MathF.Abs(px * d.Y - py * d.X) * side * lean;
                t = Clamp01(t);
                float ex = px - d.X * t, ey = py - d.Y * t;
                float radius = ra + (rb - ra) * t;
                float away = MathF.Sqrt(ex * ex + ey * ey), edge = away - radius;
                ref var c = ref _cells[y * w + x];
                if (edge >= 0.5f)
                {
                    ref uint under = ref canvas.Pixels[y * canvas.Stride + x];
                    if (under == 0 && edge + radius < _halo) under = 0x01000000;
                    continue;
                }

                if (c.Index != 0 && (c.Held || same == 0 || c.Index - 1 - i > same) && Covers(i, behind, c))
                {
                    if (!c.Held) Blend(ref canvas.Pixels[y * canvas.Stride + x], c);
                    c.Index = 0;
                }
                if (c.Index != 0 && c.Held && c.Face) continue;
                // Mọi khúc liền nhau phủ lên điểm này đều góp phần, khúc nào có trục gần hơn thì góp nhiều hơn;
                // chỉ lấy một khúc gần nhất thì chỗ thân phình hay uốn gắt sẽ bị xẻ thành từng mảng.
                float near = Math.Max(0.03f, 1.03f - away / radius), weight = near * near;
                weight *= weight;
                if (c.Index != 0 && c.Held) c.Ahead = c.Index - 1 < i;
                if (c.Index != 0 && !c.Ahead && _turned[c.First]) c.Weight *= 0.55f; // chỗ uốn gắt: khúc gần đầu hơn lấn dần khúc phía đuôi, để vân hai bên không trộn vào nhau
                bool fresh = c.Index == 0;
                float share = fresh ? 1 : weight / (c.Weight + weight);
                c.Along += (_along[i] + (_along[i + 1] - _along[i]) * t - c.Along) * share;
                c.Across += ((px * d.Y - py * d.X) * side / radius - c.Across) * share;
                c.Radius += (radius - c.Radius) * share;
                c.Weight = fresh ? weight : c.Weight + weight;
                c.Edge = fresh ? edge : Math.Min(c.Edge, edge);
                if (fresh) (c.First, c.Ahead) = (i, false);
                c.Index = i + 1;
                c.Behind = behind;
                c.Held = false;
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
        float head = Ease((x + 2.6f) / 1.6f);        // 0 ở thân, 1 ở đầu: mọi thứ chuyển dần qua gáy

        var (saddle, rim, spot) = Marks(c.Along, around);
        var color = Vector4.Lerp(_back, _flank, Clamp01((around - 0.3f) * 4));
        color = Vector4.Lerp(color, _rim, rim * (Pattern == Pattern.Diamond ? 0.8f * _age : 0.4f + 0.4f * _age) * (1 - head));
        color = Vector4.Lerp(color, _saddle, Math.Max(saddle * (0.55f + 0.45f * _age), spot * (Pattern == Pattern.Diamond ? 0.85f * _age : 0.6f + 0.3f * _age)) * (1 - head));

        // Trên đầu: đỉnh sẫm nối từ sống lưng, và một vệt chạy từ mắt ra sau gáy.
        float crown = Clamp01((0.22f - around) * 9 + 0.3f) * (1 - Ease((x - 1.4f) / 1.2f));
        float stripe = Clamp01((0.07f - MathF.Abs(around - 0.43f)) * 30) * Ease((x + 2.8f) / 0.9f) * Clamp01((1.2f - x) * 4);
        color = Vector4.Lerp(color, _saddle, Math.Max(crown * 0.75f * head, stripe * 0.95f) * (0.3f + 0.7f * _age));

        // Lưng phủ lưới vảy chéo, bụng là các vảy ngang; bụng nối liền lên hàm dưới.
        float along = c.Along * _spacing / (3.6f * _scale), girth = around * MathF.PI * c.Radius / (3.6f * _scale);
        float scales = (0.08f + 0.14f * _age) * (1 - 0.5f * head);
        float net = Math.Max(MathF.Abs(Fract(along + girth) - 0.5f), MathF.Abs(Fract(along - girth) - 0.5f)) * 2;
        float plate = MathF.Abs(Fract(along * 0.8f) - 0.5f) * 2;
        float belly = Clamp01((around - (0.7f - 0.12f * head)) * 12 + 0.5f);
        if (_hood > 0 && c.Along < 7) head *= 1 - _hood;
        color = Vector4.Lerp(color * (1 - scales * net * net), Belly * (1 - 0.22f * (1 - head) * plate * plate * plate), belly);
        return _hood > 0 && c.Along < 7 ? HoodColor(c, color, plate) : color;
    }

    /// <summary>Mang nhìn từ phía trước: giữa là vảy bụng, hai bên sẫm với các nẹp xương sườn, mép ngoài sáng.</summary>
    Vector4 HoodColor(in Cell c, Vector4 skin, float plate)
    {
        float neck = _spacing * (Snake.Neck / 1.385f), wide = c.Radius - neck;
        if (wide <= 0) return skin;
        float side = c.Radius + c.Edge, outer = Clamp01((side - 0.85f * neck) / (c.Radius - 0.85f * neck));
        var belly = Belly * (1 - 0.22f * plate * plate * plate);
        var inner = Vector4.Lerp(_back, _saddle, 0.55f + 0.25f * _age) * (1 - 0.18f * (1 - outer));
        var rib = Vector4.Lerp(inner, _flank, 0.45f * plate * plate * plate);
        var color = Vector4.Lerp(rib, _flank, Clamp01((outer - 0.8f) * 8));
        color = Vector4.Lerp(belly, color, Math.Max(Clamp01((side - 0.85f * neck) / (0.6f * _scale) + 0.5f), Clamp01(1 - c.Along * 3))); // vành mang trên đỉnh đầu không có vảy bụng
        return Vector4.Lerp(skin, color, Clamp01(wide / neck * 5) * _hood);
    }

    /// <summary>Vân da tại một chỗ trên thân: phần sẫm, phần viền sáng, và đốm nhỏ; mỗi thứ 0..1.</summary>
    (float Saddle, float Rim, float Spot) Marks(float along, float around)
    {
        static float Within(float distance, float half, float sharp) => Clamp01((half - distance) * sharp + 0.5f);
        switch (Pattern)
        {
            case Pattern.Net: // lưới như trăn gấm: ô thoi sáng, đường lưới sẫm, giữa ô có đốm
            {
                float u = along / 3.6f, v = around * 1.25f;
                float a = MathF.Abs(Fract(u + v) - 0.5f), b = MathF.Abs(Fract(u - v) - 0.5f), line = 0.5f - Math.Max(a, b);
                float net = Within(line, 0.085f, 14), glow = Within(line, 0.17f, 14) - net;
                float middle = MathF.Abs(a) + MathF.Abs(b);
                return (net, glow, Within(middle, 0.13f, 12));
            }
            case Pattern.Bands: // khoang quấn quanh thân
            {
                float d = MathF.Abs(Fract(along / 3.4f) - 0.5f), band = Within(d, 0.19f, 16);
                return (band, Within(d, 0.27f, 16) - band, 0);
            }
            case Pattern.Stripes: // sọc chạy dọc: một ở sống lưng, một ở mỗi bên sườn
            {
                float d = Math.Min(around, MathF.Abs(around - 0.4f)), stripe = Within(d, 0.06f, 24);
                return (stripe, Within(d, 0.115f, 24) - stripe, 0);
            }
            case Pattern.Spots: // hai hàng đốm tròn so le
            {
                float x1 = (Fract(along / 2.6f) - 0.5f) * 2.6f, x2 = (Fract(along / 2.6f + 0.5f) - 0.5f) * 2.6f;
                float d = Math.Min(MathF.Sqrt(x1 * x1 + around * around * 30), MathF.Sqrt(x2 * x2 + (around - 0.42f) * (around - 0.42f) * 30)), dot = Within(d, 0.62f, 6);
                return (dot, Within(d, 0.88f, 6) - dot, 0);
            }
            case Pattern.Plain:
                return default;
            default: // hoa văn thoi đổ từ sống lưng xuống sườn, có viền sáng, xen giữa là đốm nhỏ ở sườn
            {
                float across = MathF.Abs(Fract(along / 3.4f) - 0.5f), diamond = across * 1.5f + around * 1.3f;
                float saddle = Clamp01((0.7f - diamond) * 7 + 0.5f), sx = (0.5f - across) / 0.17f, sy = (around - 0.55f) / 0.09f;
                return (saddle, Clamp01((0.9f - diamond) * 7 + 0.5f) - saddle, Clamp01((1 - sx * sx - sy * sy) * 1.5f));
            }
        }
    }

    Vector4 WormColor(in Cell c, float around)
    {
        float x = -c.Along * _spacing / _headRadius;
        float head = Ease((x + 1.5f) / 1.3f);

        float phase = Fract(c.Along / Snake.WormSegment), across = MathF.Abs(phase - 0.5f) * 2; // 0 giữa khoang, 1 ở nếp gấp
        var color = Vector4.Lerp(_back, _flank, Clamp01((around - 0.3f) * 4));

        // Mỗi khoang có một vạch sẫm vắt qua lưng, thon dần xuống sườn, kèm đốm hổ phách.
        float band = Clamp01((0.5f - across * 0.95f - around * 0.75f) * 7 + 0.5f);
        color = Vector4.Lerp(color, WormBand, band * (0.25f + 0.75f * _age) * (1 - head));
        float dot = 0.4f + 0.7f * _age, dx = across / (0.3f * dot), dy = (around - 0.47f) / (0.08f * dot);
        color = Vector4.Lerp(color, WormDot, Clamp01((1 - dx * dx - dy * dy) * 2) * (1 - head));

        // Mặt ngả dần sang nâu, đỉnh đầu sẫm nối với vạch lưng.
        color = Vector4.Lerp(color, _face, head * 0.8f);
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
        if (_skin == Skin.Worm) WormLimbs(g);
        var saved = g.Save();
        g.TranslateTransform(_skull.X, _skull.Y);
        if (_front)
        {
            g.RotateTransform(MathF.Atan2(_facing.Y, _facing.X) * 180 / MathF.PI + 90);
            g.ScaleTransform(_headRadius, _headRadius); // +X sang phải, +Y xuống dưới
            FrontFace(g, snake.Time, snake.Asleep);
            g.Restore(saved);
            return;
        }
        g.RotateTransform(MathF.Atan2(_facing.Y, _facing.X) * 180 / MathF.PI);
        g.ScaleTransform(_headRadius * Tipped, _headRadius * Flip); // +X là phía mũi, +Y là phía lưng, đơn vị là bán kính đầu

        bool scared = snake.Mode is Mode.Held or Mode.Falling;
        bool asleep = snake.Asleep && !snake.Begging;
        float gape = _jaw;
        if (_skin == Skin.Worm) WormFaceDetails(g, asleep ? 0 : snake.Time, scared, asleep, gape, snake.Dizzy);
        else SnakeFaceDetails(g, snake.Time, scared, asleep, gape, snake.Dizzy, snake.HeadDown);
        g.Restore(saved);
        if (snake.Dizzy) DizzyStars(g, snake);
    }

    /// <summary>Chữ z nối nhau bay lên từ đầu, to dần rồi mờ đi; có viền sẫm để thấy được trên mọi hình nền.</summary>
    void Snore(Graphics g, Snake snake)
    {
        float k = snake.Scale;
        var from = _skull + new Vector2(_facing.X * _headRadius * 0.8f, -_headRadius * 1.2f - 4 * k);
        for (int i = 0; i < 3; i++)
        {
            float t = Fract(snake.Time * 0.3f + i / 3f), half = (3 + 4.5f * t) * k;
            int alpha = (int)(255 * Clamp01(t * 6) * Clamp01((1 - t) * 3));
            if (alpha == 0) continue;
            float x = from.X - (SnoreDrift - 8) * k * t + MathF.Sin(t * 9) * 3 * k, y = from.Y - (SnoreRise - 14) * k * t;
            PointF[] z = [new(x - half, y - half), new(x + half, y - half), new(x - half, y + half), new(x + half, y + half)];
            Stroke(g, z, Color.FromArgb(alpha, Ink), half * 0.5f + 2.2f * k);
            Stroke(g, z, Color.FromArgb(alpha, 214, 232, 255), half * 0.5f);
        }
    }

    /// <summary>Ba ngôi sao bay vòng ngay trên đầu, luôn ở phía trên màn hình dù đầu đang chúc về đâu.</summary>
    void DizzyStars(Graphics g, Snake snake)
    {
        float unit = Math.Max(_headRadius, 8 * snake.Scale);
        var centre = _skull + _facing * (_headRadius * 0.7f) - new Vector2(0, _headRadius * 1.25f + unit * 0.55f);
        Span<PointF> star = stackalloc PointF[10];
        for (int pass = 0; pass < 2; pass++) // sao ở phía sau vẽ trước
            for (int k = 0; k < 3; k++)
            {
                var (sin, cos) = MathF.SinCos(snake.Time * 6 + k * MathF.Tau / 3);
                if (sin > 0 != (pass == 1)) continue;
                float x = centre.X + cos * unit * 1.35f, y = centre.Y + sin * unit * 0.38f, r = unit * (0.44f + 0.12f * sin);
                for (int i = 0; i < 10; i++)
                {
                    var (s, c) = MathF.SinCos(i * MathF.PI / 5 - MathF.PI / 2 + cos * 0.4f);
                    float reach = i % 2 == 0 ? r : r * 0.48f;
                    star[i] = new PointF(x + c * reach, y + s * reach);
                }
                var points = star.ToArray();
                _pen.Color = Ink;
                _pen.Width = unit * 0.2f;
                g.DrawPolygon(_pen, points);
                _brush.Color = Color.FromArgb(255, 214, 64);
                g.FillPolygon(_brush, points);
            }
    }

    /// <summary>Mắt chóng mặt: tròng trắng với một đường xoáy quay liên tục.</summary>
    void DizzyEye(Graphics g, float x, float y, float r, float time)
    {
        Oval(g, Ink, x, y, r + 0.09f, r + 0.09f);
        Oval(g, Color.FromArgb(252, 250, 236), x, y, r, r);
        var swirl = new PointF[20];
        for (int i = 0; i < swirl.Length; i++)
        {
            float t = i / (swirl.Length - 1f);
            var (sin, cos) = MathF.SinCos(t * MathF.Tau * 1.9f - time * 11);
            swirl[i] = new PointF(x + cos * t * r * 0.86f, y + sin * t * r * 0.86f);
        }
        Curve(g, r * 0.24f, swirl);
    }

    /// <summary>Chân của sâu đo chỉ có ở hai đầu thân; sâu già thì mọc thêm lông trên lưng.</summary>
    void WormLimbs(Graphics g)
    {
        foreach (float node in (ReadOnlySpan<float>)[1.6f, 2.8f, 4f, 36.5f, 38f, 39.3f])
        {
            var (at, up, r) = Spot(node);
            var foot = at - up * r * 0.88f;
            r = Math.Min(r, _headRadius); // da căng thì chân không to theo
            Oval(g, Ink, foot.X, foot.Y, r * 0.24f, r * 0.24f);
        }
        float hair = Clamp01((_age - 0.3f) * 1.6f);
        if (hair <= 0) return;
        for (float node = Snake.WormSegment * 1.5f; node < Snake.Count - 3; node += Snake.WormSegment)
        {
            var (at, up, r) = Spot(node);
            var along = new Vector2(up.Y, -up.X);
            for (int k = -1; k <= 1; k++)
            {
                var root = at + (up + along * (k * 0.3f)) * r * 0.9f;
                var tip = root + (up + along * (k * 0.45f)) * r * (0.55f * hair);
                Line(g, Ink, Math.Max(0.09f * r, 0.6f), root.X, root.Y, tip.X, tip.Y);
            }
        }
    }

    /// <summary>Tâm, hướng về phía lưng và bán kính của thân tại một đốt.</summary>
    (Vector2 At, Vector2 Up, float Radius) Spot(float node)
    {
        int i = Math.Clamp(Front + (int)(node * Sub), 1, Points - 2);
        var d = _p[i - 1] - _p[i + 1];
        d = d.LengthSquared() < 1e-4f ? _facing : Vector2.Normalize(d);
        float roll = _roll[Math.Clamp((int)node, 0, Snake.Count - 1)];
        return (_p[i], new Vector2(-d.Y, d.X) * roll, _radius[i]);
    }

    /// <summary>Lưỡi đang thò ra bao nhiêu, 0..1. Mỗi lượt thè dài ngắn và cách nhau không đều.</summary>
    static float Lick(float time, float linger = 0)
    {
        // Lượt thè nào cũng phải lọt trong phần của mình và còn hở ra một chút trước lượt sau.
        float room = 1.25f * Config.LickTime + 0.55f, every = Math.Max(Config.LickEvery, room);
        float turn = MathF.Floor(time / every), chance = Fract(MathF.Sin(turn * 12.99f + 1) * 437.58f);
        float t = time - turn * every - 0.2f - (every - room) * chance, lasts = Config.LickTime * (0.75f + 0.5f * Fract(chance * 7.3f));
        if (t < 0 || t > lasts + linger) return 0;
        return Math.Max(linger, Ease(t / 0.15f) * Ease((lasts - t) / 0.2f));
    }

    /// <summary>Đang thè lưỡi, hoặc vừa rụt vào và còn phải vẽ lại một lần.</summary>
    public static bool Licking(float time) => Lick(time, 0.1f) > 0;

    /// <summary>
    /// Lưỡi rắn: mảnh, chẻ đôi ở đầu, trượt ra từ khe môi rồi uốn lên uốn xuống chậm rãi, chót lưỡi trễ hơn gốc.
    /// Hai nhánh xoè ra khi đã thò hết và khép lại lúc rụt vào.
    /// </summary>
    void Tongue(Graphics g, float time, float x, float y, bool low)
    {
        float lick = Lick(time);
        if (lick <= 0) return;
        const int Steps = 16;
        const float Fork = 0.9f;
        float length = (1.95f + 0.35f * _age) * lick, open = lick * lick, pixel = 1 / _headRadius;
        Span<Vector2> spine = stackalloc Vector2[Steps + 1];
        spine[0] = new Vector2(x, y);
        for (int i = 1; i <= Steps; i++)
        {
            float s = (i - 0.5f) / Steps * lick; // phần còn trong miệng thì thẳng
            float angle = -0.12f + 0.95f * s * MathF.Sin(time * 21 - s * 1.5f);
            var p = spine[i - 1] + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (length / Steps);
            if (low && p.Y < -0.8f) p.Y = -0.8f + (p.Y + 0.8f) * 0.15f; // chạm mặt đất thì lướt trên đó
            spine[i] = p;
        }

        using var path = new GraphicsPath(FillMode.Winding);
        var edge = new PointF[2 * (Steps + 1)];
        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i <= Steps; i++)
            {
                var along = Vector2.Normalize(spine[Math.Min(i + 1, Steps)] - spine[Math.Max(i - 1, 0)]);
                var up = new Vector2(-along.Y, along.X);
                float fork = Clamp01(1 - length * (Steps - i) / Steps / Fork); // 0 ở chỗ bắt đầu chẻ, 1 ở chót
                float half = Math.Max(0.1f - 0.075f * fork, (0.6f - 0.25f * fork) * pixel);
                var at = spine[i] + up * (side * Fork * open * (0.1f * fork + 0.3f * fork * fork));
                edge[i] = new PointF(at.X + up.X * half, at.Y + up.Y * half);
                edge[^(i + 1)] = new PointF(at.X - up.X * half, at.Y - up.Y * half);
            }
            path.AddPolygon(edge);
        }
        using var red = new LinearGradientBrush(new PointF(x - 0.1f, 0), new PointF(x + 2.6f, 0), Color.FromArgb(206, 44, 58), Color.FromArgb(96, 12, 30));
        g.FillPath(red, path);
    }

    void SnakeFaceDetails(Graphics g, float time, bool scared, bool asleep, float gape, bool dizzy, bool low)
    {
        // Mõm con non ngắn hơn, nên mọi thứ trên mặt co theo mõm.
        float nose = _snakeShape[0].X, k = nose / SnakeOld[0].X, end = nose + _snakeShape[0].Y - 0.06f, lip = _snakeShape[0].Z - 0.12f;
        if (!asleep && !dizzy && gape == 0) Tongue(g, time, end - 0.1f, lip, low);

        if (gape == 0) Curve(g, 0.13f, [new(end, lip), new(nose * 0.82f, -0.38f), new(nose * 0.42f, -0.38f), new(0.1f, -0.44f), new(-0.5f, -0.2f)]);

        // Con non mắt to tròn; lớn lên mắt nhỏ lại, có gờ xương phía trên nên trông dữ hơn.
        float eye = (scared ? 1.25f : 1) * (0.38f - 0.14f * _age), ex = 1.22f * k, ey = 0.2f;
        if (asleep)
        {
            ClosedEye(g, ex, ey, eye);
            Oval(g, Ink, nose, _snakeShape[0].Z + 0.18f, 0.08f, 0.06f);
            return;
        }
        if (dizzy)
        {
            DizzyEye(g, ex, ey + 0.06f, Math.Max(eye, 0.4f) * 1.1f, time);
            Oval(g, Ink, nose, _snakeShape[0].Z + 0.18f, 0.08f, 0.06f);
            return;
        }
        Oval(g, Pupil, ex, ey, eye + 0.07f, eye + 0.07f);
        Oval(g, Amber, ex, ey, eye, eye);
        Oval(g, Pupil, ex + 0.02f, ey, eye * (0.6f - 0.32f * _age), eye * (0.75f + 0.17f * _age));
        if (_age < 0.6f) Oval(g, Color.White, ex + eye * 0.25f, ey + eye * 0.35f, eye * 0.2f, eye * 0.2f);
        if (_age > 0.25f) Line(g, Ink, 0.16f * _age, ex - 0.42f, ey + eye + 0.1f, ex + 0.42f, ey + eye + (scared ? 0.1f : -0.06f));
        Oval(g, Ink, nose, _snakeShape[0].Z + 0.18f, 0.08f, 0.06f); // lỗ mũi
    }

    /// <summary>Đầu rắn nhìn thẳng từ phía trước, hơi cúi xuống: sọ rộng, mõm tù chúc về phía người xem, hai răng nanh thò dưới môi.</summary>
    void FrontFace(Graphics g, float time, bool asleep)
    {
        float edge = _edge / _headRadius;
        PointF[] skull = [new(0, -0.92f), new(0.62f, -0.86f), new(1.08f, -0.5f), new(1.14f, 0), new(0.88f, 0.5f), new(0.5f, 0.88f), new(0, 1f), new(-0.5f, 0.88f), new(-0.88f, 0.5f), new(-1.14f, 0), new(-1.08f, -0.5f), new(-0.62f, -0.86f)];
        PointF[] lip = [new(-0.94f, 0.36f), new(-0.5f, 0.62f), new(0, 0.52f), new(0.5f, 0.62f), new(0.94f, 0.36f)];
        using var head = new GraphicsPath();
        head.AddClosedCurve(skull, 0.5f);
        using (var skin = new LinearGradientBrush(new PointF(0, -1.1f), new PointF(0, 1.1f), Solid(_back * 1.04f), Solid(_flank))) g.FillPath(skin, head);
        var saved = g.Save();
        g.SetClip(head, CombineMode.Intersect);
        // Đỉnh sẫm thon xuống giữa hai mắt; hai vệt từ mắt ra sau má.
        int dark = (int)(255 * (0.3f + 0.6f * _age));
        _brush.Color = Color.FromArgb(dark, Solid(_saddle));
        g.FillClosedCurve(_brush, (PointF[])[new(-0.52f, -1.1f), new(0.52f, -1.1f), new(0.3f, -0.45f), new(0, -0.12f), new(-0.3f, -0.45f)], FillMode.Winding, 0.3f);
        foreach (int side in (ReadOnlySpan<int>)[-1, 1])
            Line(g, Color.FromArgb(dark, Solid(_saddle)), 0.2f, side * 0.8f, -0.05f, side * 1.3f, 0.3f);
        using (var chin = new GraphicsPath())
        {
            chin.AddCurve(lip, 0.5f);
            chin.AddLines([new PointF(1.3f, 1.2f), new(-1.3f, 1.2f)]);
            _brush.Color = Solid(Belly * 0.96f);
            g.FillPath(_brush, chin);
        }
        Oval(g, Color.FromArgb(70, Solid(Rim)), 0, 0.2f, 0.42f, 0.3f); // sống mõm bắt sáng
        g.Restore(saved);
        _pen.Color = Ink;
        _pen.Width = edge;
        g.DrawPath(_pen, head);

        if (!asleep) // lưỡi thè xuống từ giữa môi
        {
            var turned = g.Save();
            g.RotateTransform(90);
            Tongue(g, time, 0.6f, 0, false);
            g.Restore(turned);
        }
        foreach (int side in (ReadOnlySpan<int>)[-1, 1])
        {
            float x = side * 0.42f, thin = Math.Max(0.09f, 0.7f / _headRadius);
            PointF[] fang = [new(x - thin, 0.58f), new(x - thin * 0.7f, 0.9f), new(x - side * 0.05f, 1.2f), new(x + thin * 0.7f, 0.9f), new(x + thin, 0.58f)];
            _pen.Width = Math.Min(edge, 0.12f);
            g.DrawLines(_pen, fang);
            _brush.Color = Color.FromArgb(252, 250, 238);
            g.FillPolygon(_brush, fang);
        }
        Curve(g, 0.12f, lip);

        float eye = 0.33f - 0.11f * _age;
        foreach (int side in (ReadOnlySpan<int>)[-1, 1])
        {
            float x = side * 0.66f, y = -0.16f;
            Oval(g, Ink, side * 0.17f, 0.2f, 0.07f, 0.055f); // lỗ mũi
            if (asleep) Curve(g, 0.15f, [new(x - eye * 1.1f, y - eye * 0.1f), new(x, y + eye * 0.5f), new(x + eye * 1.1f, y - eye * 0.1f)]);
            else
            {
                Oval(g, Pupil, x, y, eye + 0.07f, eye + 0.07f);
                Oval(g, Amber, x, y, eye, eye);
                Oval(g, Pupil, x, y, eye * (0.6f - 0.32f * _age), eye * (0.75f + 0.17f * _age));
                if (_age < 0.6f) Oval(g, Color.White, x + eye * 0.25f, y - eye * 0.35f, eye * 0.2f, eye * 0.2f);
            }
            if (_age > 0.25f) Line(g, Ink, 0.16f * _age, side * 0.34f, y - eye * 0.7f, side * 0.98f, y - eye - 0.2f); // gờ xương trên mắt
        }
    }

    void WormFaceDetails(Graphics g, float time, bool scared, bool asleep, float gape, bool dizzy)
    {
        float sway = MathF.Sin(time * 4) * 0.1f;
        foreach (float x in (ReadOnlySpan<float>)[0.05f, 0.55f]) // râu mảnh, hơi cong về trước
        {
            float tall = 0.45f + 0.55f * _age, tx = x + 0.62f * tall + sway, ty = 0.88f + 0.74f * tall;
            Curve(g, 0.15f, [new PointF(x, 0.88f), new(x + 0.2f * tall, 0.88f + 0.44f * tall), new(tx, ty)]);
            Oval(g, Color.FromArgb(226, 164, 58), tx, ty, 0.13f, 0.13f);
        }

        if (gape < 0.03f) Curve(g, 0.13f, WormMouth);
        float eye = (scared ? 1.2f : 1) * (0.36f - 0.1f * _age);
        if (asleep) { ClosedEye(g, 0.66f, 0.2f, eye); return; }
        if (dizzy) { DizzyEye(g, 0.66f, 0.24f, 0.42f, time); return; }
        Oval(g, Pupil, 0.66f, 0.2f, eye + 0.08f, eye + 0.08f);
        Oval(g, Amber, 0.66f, 0.2f, eye, eye);
        Oval(g, Pupil, 0.7f, 0.2f, eye * 0.55f, eye * 0.7f);
    }

    void ClosedEye(Graphics g, float x, float y, float r) =>
        Curve(g, 0.15f, [new(x - r * 1.2f, y + r * 0.2f), new(x, y - r * 0.45f), new(x + r * 1.2f, y + r * 0.2f)]);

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
