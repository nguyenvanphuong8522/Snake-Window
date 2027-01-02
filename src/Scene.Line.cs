using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Vector2 = System.Numerics.Vector2;

namespace SnakePet;

/// <summary>Cả hàng con vật: con đang chọn đứng giữa, con kế tiếp nhỏ hơn đứng bên cạnh. Kéo ngang, lăn chuột, hoặc bấm vào con bên cạnh là cả hàng trượt sang.</summary>
sealed partial class Scene
{
    public static readonly int Kinds = Enum.GetValues<Kind>().Length;
    const float Gap = 90, Small = 0.5f, Give = 0.12f; // hai con đứng cách nhau; con bên cạnh nhỏ cỡ nào; kéo quá đầu hàng thì nhích thêm được mấy phần
    const float Side = 160, Foot = 140;                // tranh chụp sẵn rộng cỡ nào, chân ở đâu

    readonly Bitmap?[] _stills = new Bitmap?[Kinds];   // mỗi con một tranh chụp sẵn, để lúc trượt và lúc đứng bên cạnh thì khỏi phải vẽ lại
    readonly System.Windows.Forms.Timer _glide = new() { Interval = 10 };
    Kind _kind;       // con đang đứng giữa
    bool _locked;     // con sóc còn khoá: chỉ thấy cái bóng với ổ khoá
    bool _dozing;
    float _at, _goal; // giữa khung cảnh đang là chỗ thứ mấy trong hàng; đang trượt tới chỗ nào
    bool _sliding, _held, _moved;
    float _down, _from, _last, _pace;
    long _stamp, _wheeled;
    int _wheel;
    bool _spent;

    /// <summary>Trượt xong, con này vừa vào giữa.</summary>
    public event Action<Kind>? Picked;

    public void Line(Kind front, (float Age, int? Color, Pattern Pattern) snake, (float Age, int? Fur, int? Scarf) squirrel, bool locked, bool asleep, string status)
    {
        bool coiled = Coil(snake.Age, snake.Color, snake.Pattern, asleep), sat = Sit(squirrel.Age, squirrel.Fur, squirrel.Scarf, asleep && !locked) || _locked != locked;
        bool fresh = coiled || sat || _status != status || front != _kind;
        (_asleep, _locked, _status) = (asleep, locked, status);
        AccessibleName = status;
        if (front != _kind) // đổi từ chỗ khác chứ không phải do trượt
        {
            Halt();
            (_kind, _at, _held) = (front, (int)front, false);
        }
        if (coiled) Take(Kind.Snake);
        if (sat) Take(Kind.Squirrel);
        if (fresh) Invalidate();
    }

    /// <summary>Con sóc mẫu vào dáng; trả về true nếu có gì khác trước.</summary>
    bool Sit(float age, int? fur, int? scarf, bool asleep)
    {
        bool fresh = _pet == null || _pet.Dpi != _scale, posed = fresh || _dozing != asleep || MathF.Abs(_pet!.Age - age) >= 0.01f;
        if (!posed && _brush.Fur == fur && _brush.Scarf == scarf) return false;
        if (fresh) _pet = new Squirrel(_scale, 1.18f, 7, age);
        if (posed)
        {
            _pet!.Grow(1.18f, age);
            if (fresh) _pet.Model(!asleep, Lawn); // phải đổi dáng một lần thì nó mới ngồi xuống
            for (int i = 0; i < (fresh ? 3 : 1); i++) _pet.Model(asleep, Lawn);
            Look();
        }
        (_brush.Fur, _brush.Scarf, _dozing) = (fur, scarf, asleep);
        return true;
    }

    /// <summary>Đợi con sóc mở mắt ra, kẻo chụp đúng lúc nó chớp thì nó nhắm mắt mãi.</summary>
    void Look()
    {
        for (int i = 0; i < 20 && _pet!.Blink; i++) _pet.Model(_dozing, Lawn, 0.02f);
    }

    // ------------------------------------------------------------------ vẽ

    /// <summary>Chụp lại dáng con này lúc đang đứng.</summary>
    void Take(Kind kind)
    {
        float k = _scale;
        int side = (int)MathF.Ceiling(Side * k);
        var still = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(still)) Body(g, kind, side / 2f, Foot * k);
        if (kind == Kind.Squirrel && _locked)
        {
            // Mọi màu thành một màu xanh sẫm, chỉ giữ hình.
            var shadow = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(shadow))
            using (var dark = new ImageAttributes())
            {
                dark.SetColorMatrix(new ColorMatrix([[0, 0, 0, 0, 0], [0, 0, 0, 0, 0], [0, 0, 0, 0, 0], [0, 0, 0, 0.86f, 0], [0.17f, 0.27f, 0.22f, 0, 1]]));
                g.DrawImage(still, new Rectangle(0, 0, side, side), 0, 0, side, side, GraphicsUnit.Pixel, dark);
            }
            still.Dispose();
            still = shadow;
        }
        _stills[(int)kind]?.Dispose();
        _stills[(int)kind] = still;
        if (kind == Kind.Squirrel && (_kind != kind || _locked)) _brush.Forget();
    }

    /// <summary>Vẽ con vật đứng ở đây, không kèm bóng dưới đất.</summary>
    void Body(Graphics g, Kind kind, float x, float y)
    {
        float k = _scale;
        if (kind == Kind.Squirrel)
        {
            if (_pet != null) _brush.Draw(g, _pet, new Vector2(x + 10 * k, y - 3 * k));
            return;
        }
        if (_model == null) return;
        var (left, top) = Corner(x, y);
        g.DrawImage(_canvas.Bitmap, new Rectangle(left, top, _box.Width, _box.Height), new Rectangle(0, 0, _box.Width, _box.Height), GraphicsUnit.Pixel);
    }

    /// <summary>Tranh con rắn đặt góc trái trên ở đâu thì nó đứng giữa chỗ này, chân chạm cỏ.</summary>
    (int Left, int Top) Corner(float x, float y)
    {
        float left = float.MaxValue, right = float.MinValue, foot = 2000 - _box.Y;
        foreach (var p in _model!.Nodes) { left = Math.Min(left, p.X); right = Math.Max(right, p.X); }
        return ((int)(x - ((left + right) / 2 - _box.X)), (int)(y + 3 * _scale - foot));
    }

    void Shade(Graphics g, Kind kind, float x, float y, float s)
    {
        float k = _scale * s;
        using var shade = new SolidBrush(Color.FromArgb(46, 20, 40, 20));
        g.FillEllipse(shade, x - (kind == Kind.Squirrel ? 50 : 46) * k, y - (kind == Kind.Squirrel ? 8 : 2) * k, 92 * k, 10 * k);
    }

    /// <summary>Con đứng giữa, đúng dáng lúc này.</summary>
    void Stand(Graphics g, Kind kind)
    {
        float k = _scale, x = Width / 2f, y = 160 * k;
        if (kind == Kind.Snake && _model == null || kind == Kind.Squirrel && _pet == null) return;
        Shade(g, kind, x, y, 1);
        Body(g, kind, x, y);
        if (!_asleep) return;
        if (kind == Kind.Squirrel) Snore(g, x + 50 * k, y - 43 * k);
        else
        {
            var (left, top) = Corner(x, y);
            Snore(g, left + (_model!.Nodes[0].X - _box.X), top + (_model.Nodes[0].Y - _box.Y));
        }
    }

    (float X, float Y, float Size) Place(Kind kind)
    {
        float off = (int)kind - _at, far = Math.Min(1, MathF.Abs(off));
        return (Width / 2f + off * Gap * _scale, (160 - 7 * far) * _scale, 1 - (1 - Small) * far);
    }

    void PaintLine(Graphics g)
    {
        float k = _scale;
        foreach (var kind in Enum.GetValues<Kind>().OrderByDescending(kind => MathF.Abs((int)kind - _at)))
        {
            bool veiled = kind == Kind.Squirrel && _locked;
            if (kind == _kind && !_sliding && !veiled) { Stand(g, kind); continue; }
            var (x, y, s) = Place(kind);
            if (_stills[(int)kind] is not { } still || x < -Side * k * s || x > Width + Side * k * s) continue;
            Shade(g, kind, x, y, s);
            var state = g.Save();
            (g.InterpolationMode, g.PixelOffsetMode) = (InterpolationMode.HighQualityBilinear, PixelOffsetMode.Half);
            g.DrawImage(still, x - still.Width / 2f * s, y - Foot * k * s, still.Width * s, still.Height * s);
            g.Restore(state);
            if (veiled) Lock(g, x, y - 48 * k * s, k * s);
        }
        if (_sliding || _kind != Kind.Squirrel || !_locked) return;

        // Con còn khoá thì chưa đặt tên được: chỗ bảng tên ghi nó là con gì.
        using var font = new Font("Segoe UI Semibold", 13.5f * k, GraphicsUnit.Pixel);
        var size = g.MeasureString(_status, font);
        float mid = Width / 2f;
        Pill.FillRound(g, new RectangleF(mid - size.Width / 2 - 8 * k, 164 * k, size.Width + 16 * k, 22 * k), 11 * k, Chip(210));
        using var ink = new SolidBrush(Ink);
        g.DrawString(_status, font, ink, mid - size.Width / 2, 175 * k - size.Height / 2);
    }

    static void Lock(Graphics g, float x, float y, float k)
    {
        Color edge = Color.FromArgb(116, 74, 14);
        using (var hoop = new Pen(edge, 9 * k)) g.DrawArc(hoop, x - 10 * k, y - 26 * k, 20 * k, 26 * k, 180, 180);
        using (var hoop = new Pen(Color.FromArgb(226, 230, 226), 5 * k)) g.DrawArc(hoop, x - 10 * k, y - 26 * k, 20 * k, 26 * k, 180, 180);
        Pill.FillRound(g, new RectangleF(x - 19 * k, y - 14 * k, 38 * k, 31 * k), 7 * k, edge);
        Pill.FillRound(g, new RectangleF(x - 17 * k, y - 12 * k, 34 * k, 27 * k), 5.5f * k, Color.FromArgb(255, 200, 74));
        using var hole = new SolidBrush(edge);
        g.FillEllipse(hole, x - 4 * k, y - 6 * k, 8 * k, 8 * k);
        g.FillRectangle(hole, x - 1.7f * k, y, 3.4f * k, 9 * k);
    }

    // ------------------------------------------------------------------ trượt

    /// <summary>Sang con kế tiếp (1) hay con trước (-1).</summary>
    public void Step(int by) => Go((_sliding && !_held ? _goal : (int)_kind) + by);

    void Go(float to)
    {
        to = Math.Clamp(to, 0, Kinds - 1);
        if (_stills[0] == null || !_sliding && to == (int)_kind) return;
        Slide();
        (_held, _goal, _stamp) = (false, to, Stopwatch.GetTimestamp());
        _glide.Start();
    }

    /// <summary>Bắt đầu trượt: con đang đứng giữa thôi cử động, giữ nguyên dáng lúc này.</summary>
    void Slide()
    {
        if (_sliding) return;
        if (_kind != Kind.Squirrel || !_locked) Take(_kind);
        _sliding = true;
    }

    void Halt()
    {
        _glide.Stop();
        _sliding = false;
    }

    void Glide()
    {
        float dt = Math.Min(0.05f, (float)Stopwatch.GetElapsedTime(_stamp).TotalSeconds);
        _stamp = Stopwatch.GetTimestamp();
        _at += (_goal - _at) * (1 - MathF.Exp(-15 * dt));
        Invalidate();
        if (MathF.Abs(_goal - _at) > 0.006f) return;
        Halt();
        var was = _kind;
        (_at, _kind) = (_goal, (Kind)(int)_goal);
        if (was == _kind) return;
        if (was == Kind.Squirrel)
        {
            if (!_locked && _pet is { Blink: true })
            {
                Look();
                Take(was);
            }
            _brush.Forget();
        }
        Picked?.Invoke(_kind);
    }

    /// <summary>Con đứng bên cạnh nằm dưới con trỏ, nếu có.</summary>
    Kind? Beside(Point at)
    {
        foreach (var kind in Enum.GetValues<Kind>())
        {
            if (kind == _kind) continue;
            var (x, y, s) = Place(kind);
            float k = _scale * s;
            if (MathF.Abs(at.X - x) < 58 * k && at.Y > y - 118 * k && at.Y < y + 12 * k) return kind;
        }
        return null;
    }

    bool Lined => _stills[0] != null;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Lined || e.Button != MouseButtons.Left) return;
        _glide.Stop();
        (_held, _moved, _down, _last, _from, _pace, _stamp) = (true, false, e.X, e.X, _at, 0, Stopwatch.GetTimestamp());
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Lined) return;
        if (!_held)
        {
            var hand = Beside(e.Location) != null ? Cursors.Hand : Cursors.Default;
            if (Cursor != hand) Cursor = hand;
            return;
        }
        if (!_moved)
        {
            if (MathF.Abs(e.X - _down) < 4 * _scale) return;
            _moved = true;
            _down = _last = e.X; // tính từ đây, để hàng không bị nhảy một cái lúc bắt đầu
            Slide();
        }
        float step = Gap * _scale, dt = (float)Stopwatch.GetElapsedTime(_stamp).TotalSeconds;
        if (dt > 0.004f)
        {
            _pace += ((_last - e.X) / step / dt - _pace) * (1 - MathF.Exp(-dt / 0.04f));
            (_last, _stamp) = (e.X, Stopwatch.GetTimestamp());
        }
        float to = _from + (_down - e.X) / step, end = Kinds - 1;
        _at = to < 0 ? -Give * (1 - MathF.Exp(to / Give)) : to > end ? end + Give * (1 - MathF.Exp((end - to) / Give)) : to;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_held || e.Button != MouseButtons.Left) return;
        _held = false;
        if (!_moved) Go(_sliding ? _goal : (int)(Beside(e.Location) ?? _kind));
        else
        {
            // Dừng tay một lúc rồi mới thả thì không còn đà.
            float pace = Stopwatch.GetElapsedTime(_stamp).TotalSeconds > 0.1 ? 0 : _pace;
            Go(MathF.Round(_at + Math.Clamp(pace * 0.12f, -0.6f, 0.6f)));
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        // Đang kéo mà bị cửa sổ khác giành chuột thì không có lúc thả tay.
        if (_held && IsHandleCreated) BeginInvoke(() => { if (_held) { _held = false; Go(MathF.Round(_at)); } });
    }

    const int WM_MOUSEWHEEL = 0x20A, WM_MOUSEHWHEEL = 0x20E;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is not (WM_MOUSEWHEEL or WM_MOUSEHWHEEL) || !Lined) { base.WndProc(ref m); return; }
        m.Result = 0;
        int turn = (short)((long)m.WParam >> 16);
        Roll(m.Msg == WM_MOUSEHWHEEL ? turn : -turn);
    }

    /// <summary>Lăn chuột hay vuốt hai ngón trên bàn di: một lần vuốt chỉ sang một con, dù nó còn trôi thêm.</summary>
    void Roll(int turn)
    {
        long now = Environment.TickCount64;
        if (now - _wheeled > 250) (_wheel, _spent) = (0, false);
        _wheeled = now;
        if (_spent || _held) return;
        _wheel += turn;
        if (Math.Abs(_wheel) < 60) return;
        _spent = true;
        Step(Math.Sign(_wheel));
    }
}
