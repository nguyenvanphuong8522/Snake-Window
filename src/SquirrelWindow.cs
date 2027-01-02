using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Numerics;

namespace SnakePet;

/// <summary>Con sóc bay trên màn hình.</summary>
sealed unsafe partial class SquirrelWindow : Creature
{
    readonly SquirrelPainter _painter = new();
    readonly List<Crumb> _crumbs = [];
    record struct Crumb(Vector2 At, Vector2 Speed, float Left, Color Color);
    float _due, _icon;
    int _bitten;

    public SquirrelState State { get; }
    public Squirrel Squirrel { get; }
    public int? Fur => _painter.Fur; // có thể đang xem thử, chưa lưu

    public SquirrelWindow(Keeper keeper, SquirrelState state) : base(keeper)
    {
        State = state;
        Dress(state.Fur);
        Squirrel = new Squirrel(DeviceDpi / 96f, state.Size, null, state.Age);
        foreach (var e in state.Belly)
        {
            Squirrel.Refill(e.Age, e.Size);
            _meals.Add(new DesktopIcon(e.Id, e.Name));
        }
        _hwnd = Handle;
    }

    public override string Status => Squirrel.Eating ? Tr("Đang gặm", "Nibbling") : Squirrel.Dizzy ? Tr("Chóng mặt", "Dizzy") : Squirrel.Act == Act.Air ? Tr("Đang bay", "Gliding") : _keeper.Resting ? Tr("Đang ngủ", "Sleeping") : Squirrel.Full ? Tr("Đang no", "Full")
        : Squirrel.Holding > 0 ? Tr($"Đang thức, bụng {Squirrel.Holding}/{Config.MostIcons}", $"Awake, belly {Squirrel.Holding}/{Config.MostIcons}") : Tr("Đang thức", "Awake");
    public override bool Asleep => Squirrel.Asleep;
    public override bool Held => Squirrel.Act == Act.Held;
    public override bool Busy => Held || Squirrel.Eating;

    readonly Vector2[] _body = new Vector2[3];
    public override ReadOnlySpan<Vector2> Body
    {
        get
        {
            var plate = Plate.Of(Squirrel.Flesh.Shot);
            (_body[0], _body[1], _body[2]) = (On(plate.Head), Squirrel.Out(new(0, 30)), On(plate.Tail));
            return _body;
        }
    }

    /// <summary>Một điểm trên bức tranh đang nằm ở đâu trên màn hình.</summary>
    Vector2 On(Vector2 point) => Squirrel.Seen(Squirrel.Flesh.Find(point));

    /// <summary>Khoác màu lông này lên người, chưa lưu.</summary>
    public void Dress(int? fur)
    {
        (_painter.Fur, _painter.Scarf) = (fur, State.Scarf);
        _keeper.Wake();
    }

    public override void Arrive()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        Squirrel.Home = area.Right - 110 * Squirrel.Unit;
        Squirrel.Drop(new Vector2(area.Left + area.Width * (_keeper.Resting ? 0.75f : 0.3f + 0.4f * Random.Shared.NextSingle()), area.Top + 120 * Squirrel.Unit));
        Squirrel.Rest(_keeper.Resting);
        Bounds = Box();
        Show();
    }

    public override void PutAway()
    {
        Release();
        Squirrel.Gobble();
        _crumbs.Clear();
        Hide();
        Digest(0);
    }

    public override void Away(float dt, World world) => Digest(dt);

    public override void Rest(bool on) => Squirrel.Rest(on);

    /// <summary>Đang xem thử lúc nó lớn bằng nuôi mấy giờ; không lưu lại.</summary>
    public double? Trial { get => _trial; set { _trial = value; Fit(); _keeper.Wake(); } }
    double? _trial;

    void Fit() => Squirrel.Grow(SquirrelState.SizeAt(_trial ?? State.Grown), SquirrelState.AgeAt(_trial ?? State.Grown));

    public override void Live(float dt)
    {
        State.Hours += Math.Min(dt, 2) / 3600;
        Fit();
        Digest(dt);
    }

    public override void Frame(float dt, World world, bool turn)
    {
        _due += dt;
        if (_due < 1 / 70f && !Held) return; // màn hình 144 Hz cũng chỉ vẽ chừng 70 lần mỗi giây cho nhẹ máy
        if (!Held && !turn || Idle && _due < (Asleep ? 0.075f : 0.066f)) return;
        dt = _due;
        _due = 0;
        _listening -= dt;

        world.MakeRoom(Squirrel.Clearance);
        if (Held)
        {
            var c = Cursor.Position;
            Squirrel.MoveHeld(new Vector2(c.X, c.Y));
        }
        var was = Squirrel.At;
        var area = Screen.PrimaryScreen!.WorkingArea;
        Squirrel.Home = area.Right - 110 * Squirrel.Unit;
        for (float left = Math.Min(dt, 0.2f); left > 0; left -= 0.02f) Squirrel.Step(Math.Min(left, 0.02f), world);
        Bite();
        Scatter(dt);
        Idle = Squirrel.Quiet && Squirrel.Flesh.Settled && _crumbs.Count == 0 && Vector2.Distance(was, Squirrel.At) < 1;
        Render();

        float knock = Squirrel.TakeKnock();
        if (knock > 0 && _keeper.Audible) Thud.Play(knock, 1.4f); // tiếng trầm hơn con rắn bé một chút cho ra sức nặng
        var noise = Squirrel.TakeNoise();
        if (noise != Noise.None && _keeper.Audible) Squeak.Play(noise);
    }

    // ------------------------------------------------------------------ ăn

    protected override bool Full => Squirrel.Full;
    protected override bool Eating => Squirrel.Eating;
    protected override bool Begging { set => Squirrel.Begging = value; }

    protected override bool Take(DesktopIcon icon, Vector2 at)
    {
        float size = DesktopIcons.Size();
        if (!Squirrel.Feed(at, size)) return false;
        (_icon, _bitten) = (size, 0);
        _painter.Food?.Dispose();
        _painter.Food = DesktopIcons.Picture(icon, 128);
        return true;
    }

    /// <summary>Khoét vết cắn vào hình icon và cho vụn cùng màu văng ra.</summary>
    void Bite()
    {
        while (_bitten < Squirrel.Bitten && Squirrel.Eating)
        {
            if (_keeper.Audible) Squeak.Crunch();
            var color = _painter.Bite(Squirrel.BiteAt(_bitten++));
            if (color.A < 60) continue; // chỗ đó vốn trong suốt
            var mouth = On(Plate.Of(Squirrel.Flesh.Shot).Mouth);
            for (int i = 0; i < 2; i++)
                _crumbs.Add(new(mouth, new Vector2(Random.Shared.NextSingle() - 0.5f, -0.6f * Random.Shared.NextSingle()) * 260 * Squirrel.Unit, 0.7f, Color.FromArgb(255, color)));
        }
    }

    void Scatter(float dt)
    {
        for (int i = 0; i < _crumbs.Count; i++)
        {
            var c = _crumbs[i];
            _crumbs[i] = c with { At = c.At + c.Speed * dt, Speed = c.Speed + new Vector2(0, 900 * Squirrel.Unit * dt), Left = c.Left - dt };
        }
        _crumbs.RemoveAll(c => c.Left <= 0);
    }

    void Digest(float dt)
    {
        Squirrel.Digest(dt);
        GiveBack(Squirrel.Holding);
        if (_swallowed || Squirrel.Eating) return;
        _swallowed = true;
        State.Ate(_icon);
        _keeper.Save();
    }

    /// <summary>Bữa đang ăn dở chưa được tính thì cũng không ghi.</summary>
    public override void Remember() =>
        State.Belly = [.. Squirrel.Stomach.Take(_meals.Count).Select((m, i) => new Eaten(_meals[i].Id, _meals[i].Name, m.Age, 0, m.Size))];

    // ------------------------------------------------------------------ chuột

    protected override void Grab(Vector2 at)
    {
        if (Squirrel.Dodge(at)) Missed(at);
        else
        {
            _listening = 0;
            Squirrel.Grab(at);
        }
    }
    protected override void Release() => Squirrel.Release();

    // ------------------------------------------------------------------ vẽ

    /// <summary>Khung vừa đủ chứa con sóc ở dáng này, kể cả icon đang bay tới, vụn và chữ z.</summary>
    Rectangle Box()
    {
        Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
        void Hold(Vector2 at, float room) { lo = Vector2.Min(lo, at - new Vector2(room)); hi = Vector2.Max(hi, at + new Vector2(room)); }
        var s = Squirrel;
        var plate = Plate.Of(s.Flesh.Shot);
        float u = s.Unit;
        var (low, high) = s.Flesh.Bounds();
        Hold(low, 12 * s.Dpi);
        Hold(high, 12 * s.Dpi);
        if (s.Eating && s.FoodSize > 0) Hold(s.FoodPlace, s.FoodSize * u);
        foreach (var c in _crumbs) Hold(c.At, 5 * u);
        if (Asleep) Hold(On(plate.Head) - new Vector2(-24, 62) * s.Dpi, 16 * s.Dpi);
        if (s.Wonder >= 0) Hold(On(plate.Head) - new Vector2(0, 58) * s.Dpi * s.Size, 26 * s.Dpi * s.Size);
        if (s.Dizzy) Hold(Stars, 34 * u);
        return Rectangle.FromLTRB((int)lo.X, (int)lo.Y, (int)hi.X + 1, (int)hi.Y + 1);
    }

    void Render()
    {
        var box = Box();
        int reach = (int)(14 * Squirrel.Dpi);
        var spot = Spot(reach);
        if (_listening > 0) box = Rectangle.Union(box, spot);
        _canvas.Reserve(box.Width, box.Height);
        for (int y = 0; y < box.Height; y++) new Span<uint>(_canvas.Pixels + y * _canvas.Stride, box.Width).Clear();
        var g = _canvas.Graphics;
        var origin = new Vector2(box.X, box.Y);
        var s = Squirrel;
        Pad(g, origin);
        _painter.Draw(g, s, s.At - origin);
        foreach (var c in _crumbs)
        {
            using var brush = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, c.Left * 4)), c.Color));
            float r = 2.4f * s.Unit;
            g.FillRectangle(brush, c.At.X - origin.X - r, c.At.Y - origin.Y - r, 2 * r, 2 * r);
        }
        if (Asleep) Snore(g, On(Plate.Of(s.Flesh.Shot).Head) - origin, s.Dpi, s.Time);
        if (s.Wonder >= 0) Puzzle(g, On(Plate.Of(s.Flesh.Shot).Head) - origin, s.Dpi * s.Size, s.Wonder);
        if (s.Dizzy) Whirl(g, Stars - origin, s.Unit, s.Time);
        g.Flush(FlushIntention.Sync);
        if (_listening > 0) Listen(box, spot, reach);
        Present(box);
    }

    /// <summary>Lót quanh tay, chân, đuôi, đầu một lớp mờ tới mức không thấy được, để chuột bấm hơi trượt ra ngoài vẫn nắm trúng.</summary>
    void Pad(Graphics g, Vector2 origin)
    {
        if (Held || Squirrel.Flesh.Shot == Shot.Sleep) return; // cuộn tròn thì không có chỗ nào mảnh
        using var pen = new Pen(Color.FromArgb(1, 0, 0, 0)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        foreach (var (a, b) in Bones.Thin)
        {
            pen.Width = (Squirrel.Flesh.Radius(a) + Squirrel.Flesh.Radius(b)) / Plate.Scale * Squirrel.Unit + 16 * Squirrel.Dpi;
            Vector2 from = Squirrel.Flesh.Joint(a) - origin, to = Squirrel.Flesh.Joint(b) - origin;
            g.DrawLine(pen, from.X, from.Y, to.X, to.Y);
        }
        g.SmoothingMode = mode;
    }

    /// <summary>Sao choáng quay ở đâu: ngay trên đầu, dù đầu đang chúc hay ngửa.</summary>
    Vector2 Stars => On(Plate.Of(Squirrel.Flesh.Shot).Head) - new Vector2(0, 25 * Squirrel.Unit);

    /// <summary>Ba ngôi sao quay vòng trên đầu, cùng kiểu với con rắn.</summary>
    static void Whirl(Graphics g, Vector2 at, float k, float time)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var edge = new Pen(Color.FromArgb(74, 36, 20), 1.8f * k) { LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(255, 214, 64));
        var star = new PointF[10];
        for (int pass = 0; pass < 2; pass++) // sao ở phía sau vẽ trước
            for (int j = 0; j < 3; j++)
            {
                var (sin, cos) = MathF.SinCos(time * 6 + j * MathF.Tau / 3);
                if (sin > 0 != (pass == 1)) continue;
                float r = (4 + 1.1f * sin) * k;
                for (int i = 0; i < 10; i++)
                {
                    var (s, c) = MathF.SinCos(i * MathF.PI / 5 - MathF.PI / 2 + cos * 0.4f);
                    float reach = i % 2 == 0 ? r : r * 0.48f;
                    star[i] = new(at.X + cos * 17 * k + c * reach, at.Y + sin * 4.5f * k + s * reach);
                }
                g.DrawPolygon(edge, star);
                g.FillPolygon(fill, star);
            }
    }

    /// <summary>Dấu hỏi nảy lên trên đầu lúc nó cầm món lạ mà ngắm.</summary>
    static void Puzzle(Graphics g, Vector2 head, float k, float t)
    {
        float pop = t < 0.16f ? t / 0.16f * 1.25f : t < 0.26f ? 1.25f - (t - 0.16f) * 2.5f : t > 0.9f ? (1 - t) * 10 : 1;
        if (pop < 0.05f) return;
        using var path = new GraphicsPath();
        using var font = new Font("Segoe UI Black", 10); // máy không có kiểu chữ này thì tự dùng kiểu khác
        path.AddString("?", font.FontFamily, (int)FontStyle.Regular, 34 * k * pop, default(PointF), StringFormat.GenericTypographic);
        var box = path.GetBounds();
        using var place = new Matrix();
        place.Translate(head.X, head.Y - (56 + 3 * MathF.Sin(t * 14)) * k);
        place.Rotate(9 * MathF.Sin(t * 16));
        place.Translate(-box.X - box.Width / 2, -box.Y - box.Height / 2);
        path.Transform(place);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var edge = new Pen(Color.FromArgb(74, 36, 20), 5 * k) { LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(255, 206, 74));
        g.DrawPath(edge, path);
        g.FillPath(fill, path);
    }

    static void Snore(Graphics g, Vector2 head, float k, float time)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        for (int i = 0; i < 3; i++)
        {
            float t = (time * 0.35f + i / 3f) % 1;
            using var font = new Font("Segoe UI Semibold", (10 + 8 * t) * k, GraphicsUnit.Pixel);
            int alpha = (int)(230 * MathF.Sin(t * MathF.PI));
            float x = head.X + (10 + 20 * t + 3 * MathF.Sin(t * 9)) * k, y = head.Y - (30 + 42 * t) * k;
            using (var dark = new SolidBrush(Color.FromArgb(alpha / 2, 20, 30, 40))) g.DrawString("z", font, dark, x + k, y + k);
            using var brush = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255));
            g.DrawString("z", font, brush, x, y);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _painter.Dispose();
        base.Dispose(disposing);
    }
}
