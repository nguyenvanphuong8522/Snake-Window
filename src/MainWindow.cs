using System.Drawing.Drawing2D;

namespace SnakePet;

/// <summary>Cửa sổ chính: con vật lớn tới đâu, cho ngủ hay gọi dậy, đổi màu và vân da. Đóng lại thì chỉ ẩn đi, rắn vẫn ở ngoài.</summary>
sealed class MainWindow : Form
{
    public const string AppName = "Nuôi rắn";

    static readonly Color Ink = Color.FromArgb(38, 48, 38), Faint = Color.FromArgb(112, 122, 110), Paper = Color.FromArgb(252, 252, 248),
        Track = Color.FromArgb(232, 236, 224), Leaf = Color.FromArgb(62, 146, 84), Sun = Color.FromArgb(240, 160, 48), Notice = Color.FromArgb(222, 92, 86);

    readonly Keeper _keeper;
    readonly Scene _scene;
    readonly Pill _rest, _more, _skins, _quit;
    readonly Label _ageTitle, _age, _mealsTitle, _meals, _grownTitle, _grown, _color, _pattern, _hint;
    readonly List<Swatch> _swatches = [];
    readonly Skein[] _skeins = [new(), new()]; // chỉ bày hai vân, các vân khác nằm sau nút "Khác…"
    Pattern _spare = Pattern.Net;              // vân bày ở ô thứ hai
    readonly System.Windows.Forms.Timer _clock = new() { Interval = 40 };
    readonly ToolTip _tips = new();
    readonly List<Font> _fonts = [];
    Rectangle _bar;
    float _k = 1, _night, _sinceRefresh;
    bool _swapping;

    static readonly (Pattern Kind, string Name)[] Patterns = [(Pattern.Diamond, "Hoa thoi"), (Pattern.Net, "Trăn gấm"), (Pattern.Bands, "Khoang"), (Pattern.Stripes, "Sọc dọc"), (Pattern.Spots, "Đốm tròn"), (Pattern.Plain, "Trơn")];

    PetState Chosen => _keeper.Chosen.State;

    public MainWindow(Keeper keeper, Icon icon)
    {
        _keeper = keeper;
        Text = AppName;
        Icon = icon;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Paper;
        ForeColor = Ink;
        DoubleBuffered = true;
        _night = keeper.Resting ? 1 : 0;

        _scene = new Scene { TabStop = false };
        Controls.Add(_scene);
        (_ageTitle, _age) = (AddLabel("Đã nuôi", Faint), AddLabel("", Ink));
        (_mealsTitle, _meals) = (AddLabel("Đã ăn", Faint), AddLabel("", Ink));
        (_grownTitle, _grown) = (AddLabel("Lớn được", Faint), AddLabel("", Ink));
        _rest = AddPill("", () => _keeper.ToggleRest());
        _rest.ForeColor = Color.White;
        _color = AddLabel("Màu da", Faint);
        AddSwatch(null);
        foreach (int rgb in ColorWindow.Swatches.Skip(1)) AddSwatch(rgb);
        _more = AddPill("Khác…", () => _keeper.PickColor());
        _pattern = AddLabel("Vân da", Faint);
        foreach (var skein in _skeins)
        {
            skein.Click += (_, _) => { _keeper.UsePattern(skein.Kind); Reload(); };
            Controls.Add(skein);
        }
        _skins = new Pill { Text = "Khác…", AccessibleName = "Vân da khác" };
        _skins.Click += (_, _) => PickPattern();
        Controls.Add(_skins);
        _hint = AddLabel($"Kéo icon ngoài desktop vào con rắn để cho ăn.\nIcon càng to, rắn càng mau lớn.", Notice);
        _quit = AddPill("Thoát hẳn", () => _keeper.Quit());
        foreach (var quiet in (Pill[])[_more, _skins, _quit]) quiet.Fill = Track;

        _clock.Tick += (_, _) => Tick();
        Arrange(DeviceDpi / 96f);
        Reload();
    }

    Label AddLabel(string text, Color color)
    {
        var label = new Label { Text = text, ForeColor = color, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };
        Controls.Add(label);
        return label;
    }

    Pill AddPill(string text, Action click)
    {
        var pill = new Pill { Text = text };
        pill.Click += (_, _) => { click(); if (!IsDisposed) Reload(); };
        Controls.Add(pill);
        return pill;
    }

    void AddSwatch(int? rgb)
    {
        var c = rgb ?? SnakePainter.NaturalColor;
        var swatch = new Swatch { Rgb = rgb, Fill = Rgb(c), AccessibleName = rgb == null ? "Màu gốc" : $"Màu #{c:X6}" };
        swatch.Click += (_, _) => { _keeper.UseColor(rgb); Reload(); };
        _swatches.Add(swatch);
        Controls.Add(swatch);
    }

    // ------------------------------------------------------------------ bố cục

    /// <summary>Xếp mọi thứ theo tỉ lệ của màn hình đang đứng; số trong này tính theo màn hình 100%.</summary>
    void Arrange(float k)
    {
        _k = k;
        int Px(float x) => (int)MathF.Round(x * k);
        Rectangle Box(float x, float y, float w, float h) => new(Px(x), Px(y), Px(w), Px(h));
        var old = _fonts.ToArray();
        _fonts.Clear();
        Font Face(string family, float size)
        {
            var font = new Font(family, size * k, GraphicsUnit.Pixel);
            _fonts.Add(font);
            return font;
        }
        Font text = Face("Segoe UI", 13), small = Face("Segoe UI", 12), strong = Face("Segoe UI Semibold", 16), big = Face("Segoe UI Semibold", 19);

        SuspendLayout();
        ClientSize = new Size(Px(360), Px(526));
        Font = text;
        _scene.Bounds = Box(0, 0, 360, 190);
        _scene.Scale_ = k;

        _color.TextAlign = _pattern.TextAlign = ContentAlignment.MiddleLeft;
        (Label Title, Label Value)[] facts = [(_ageTitle, _age), (_mealsTitle, _meals), (_grownTitle, _grown)];
        for (int i = 0; i < 3; i++)
        {
            facts[i].Title.Bounds = Box(16 + i * 110, 204, 108, 18);
            facts[i].Title.Font = small;
            facts[i].Value.Bounds = Box(16 + i * 110, 222, 108, 24);
            facts[i].Value.Font = strong;
        }
        _bar = Box(24, 252, 312, 8);

        _rest.Bounds = Box(60, 276, 240, 54);
        _rest.Font = big;

        _color.Bounds = Box(24, 346, 62, 28);
        for (int i = 0; i < _swatches.Count; i++) _swatches[i].Bounds = Box(91 + i * 23, 349, 22, 22);
        _more.Bounds = Box(280, 346, 56, 28);
        _more.Font = small;
        _pattern.Bounds = Box(24, 384, 62, 30);
        for (int i = 0; i < _skeins.Length; i++) _skeins[i].Bounds = Box(91 + i * 93, 384, 88, 30);
        _skins.Bounds = Box(280, 385, 56, 28);
        _skins.Font = small;

        _hint.Bounds = Box(16, 426, 328, 38);
        _hint.Font = small;
        _quit.Bounds = Box(120, 474, 120, 36);
        ResumeLayout();
        foreach (var font in old) font.Dispose();
        Invalidate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Arrange(e.DeviceDpiNew / 96f);
        Location = e.SuggestedRectangle.Location;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Pill.FillRound(g, _bar, _bar.Height / 2f, Track);
        float done = (float)Growth.Maturity(Chosen.Grown);
        var filled = new RectangleF(_bar.X, _bar.Y, Math.Max(_bar.Height, _bar.Width * done), _bar.Height);
        Pill.FillRound(g, filled, _bar.Height / 2f, Leaf);
    }

    // ------------------------------------------------------------------ nội dung

    /// <summary>Mở bảng đủ các vân da ngay dưới nút; chọn xong hoặc bấm ra ngoài thì bảng tự đóng.</summary>
    void PickPattern()
    {
        const int Columns = 3;
        int Px(float x) => (int)MathF.Round(x * _k);
        var board = new Panel { BackColor = Paper, Size = new Size(Px(14 + Columns * 96), Px(14 + (Patterns.Length + Columns - 1) / Columns * 58)) };
        var menu = new ToolStripDropDown { Padding = Padding.Empty, BackColor = Paper };
        float grown = (float)Growth.Maturity(Chosen.Grown);
        for (int i = 0; i < Patterns.Length; i++)
        {
            var (kind, name) = Patterns[i];
            int x = Px(12 + i % Columns * 96), y = Px(10 + i / Columns * 58);
            var skein = new Skein { Kind = kind, AccessibleName = name, Bounds = new Rectangle(x, y, Px(88), Px(30)) };
            skein.Wear(_keeper.Chosen.Paintjob, grown, kind == Chosen.Pattern);
            skein.Click += (_, _) => { _keeper.UsePattern(kind); menu.Close(); Reload(); };
            board.Controls.Add(skein);
            board.Controls.Add(new Label { Text = name, Font = _skins.Font, ForeColor = Faint, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(x, y + Px(30), Px(88), Px(20)) });
        }
        menu.Items.Add(new ToolStripControlHost(board) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = board.Size });
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(_skins, new Point(_skins.Width, _skins.Height + Px(4)), ToolStripDropDownDirection.BelowLeft);
    }

    /// <summary>Đọc lại trạng thái của con vật.</summary>
    public void Reload()
    {
        if (IsDisposed) return;
        var state = Chosen;
        float grown = (float)Growth.Maturity(state.Grown);
        var time = TimeSpan.FromHours(state.Hours);
        Write(_age, time.TotalHours >= 1 ? $"{(int)time.TotalHours} giờ {time.Minutes}p" : $"{time.Minutes} phút");
        Write(_meals, $"{state.Meals} bữa");
        Write(_grown, $"{grown * 100:0}%");
        Write(_rest, _keeper.Resting ? "Gọi dậy" : "Cho ngủ");

        int? color = _keeper.Chosen.Paintjob;
        foreach (var s in _swatches) s.Chosen = s.Rgb == color;
        // Vân đang mặc luôn có mặt trong hai ô.
        if (state.Pattern != Pattern.Diamond) _spare = state.Pattern;
        (_skeins[0].Kind, _skeins[1].Kind) = (Pattern.Diamond, _spare);
        foreach (var s in _skeins)
        {
            s.AccessibleName = Patterns.First(p => p.Kind == s.Kind).Name;
            if (_tips.GetToolTip(s) != s.AccessibleName) _tips.SetToolTip(s, s.AccessibleName);
            s.Wear(color, grown, s.Kind == state.Pattern);
        }
        _scene.Show(grown, color, state.Pattern, _keeper.Resting, _keeper.Chosen.Status);
        Invalidate(_bar);
        _swapping = true; // màu nền và nút chuyển dần sang trạng thái mới
        Blend();
    }

    static Color Rgb(int c) => Color.FromArgb(c >> 16 & 255, c >> 8 & 255, c & 255);

    static void Write(Control c, string text)
    {
        if (c.Text != text) c.Text = text;
    }

    void Tick()
    {
        _sinceRefresh += _clock.Interval / 1000f;
        if (_swapping)
        {
            float to = _keeper.Resting ? 1 : 0, step = _clock.Interval / 320f;
            _night += Math.Clamp(to - _night, -step, step);
            _swapping = _night != to;
            Blend();
        }
        _scene.Live(_clock.Interval / 1000f);
        if (_sinceRefresh < 1) return;
        _sinceRefresh = 0;
        Reload();
    }

    void Blend()
    {
        _rest.Fill = Mix(Leaf, Sun, _night);
        _rest.Night = _night;
        _scene.Night = _night;
    }

    public static Color Mix(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    // ------------------------------------------------------------------ mở, đóng

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        Run();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Run();
    }

    /// <summary>Chỉ chạy đồng hồ khi cửa sổ đang mở, để lúc ẩn không tốn gì.</summary>
    void Run()
    {
        if (_scene == null) return; // đang dựng dở
        bool on = Visible && WindowState != FormWindowState.Minimized;
        if (on && !_clock.Enabled) Reload();
        _clock.Enabled = on;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            _keeper.PanelHidden();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
            _tips.Dispose();
            foreach (var font in _fonts) font.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Nút bo tròn. Nút ngủ có thêm hình mặt trăng hoặc mặt trời theo Night.</summary>
sealed class Pill : Button
{
    Color _fill = Color.Gray;
    float _night = -1;
    bool _over, _down;

    public Pill()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    public Color Fill { set { if (_fill == value) return; _fill = value; Invalidate(); } }

    /// <summary>0 là đang thức (vẽ mặt trăng), 1 là đang ngủ (vẽ mặt trời); âm là không vẽ hình.</summary>
    public float Night { set { if (_night == value) return; _night = value; Invalidate(); } }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _down = true; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }

    public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
    {
        using var path = Round(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = Math.Max(1, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = Parent!.BackColor;
        g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var fill = _down ? MainWindow.Mix(_fill, Color.Black, 0.14f) : _over ? MainWindow.Mix(_fill, Color.White, 0.14f) : _fill;
        if (!Enabled) fill = MainWindow.Mix(_fill, back, 0.5f);
        var box = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        float radius = Math.Min(Height / 2f - 1, Height * 0.5f);
        FillRound(g, box, radius, fill);
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(ForeColor, Math.Max(1, Height / 28f)) { DashStyle = DashStyle.Dot };
            using var path = Round(RectangleF.Inflate(box, -3, -3), radius - 3);
            g.DrawPath(ring, path);
        }

        var color = Enabled ? ForeColor : MainWindow.Mix(ForeColor, back, 0.55f);
        const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        var size = TextRenderer.MeasureText(g, Text, Font, Size, Flags);
        int glyph = _night < 0 ? 0 : (int)(Height * 0.42f), gap = glyph / 2, x = (Width - size.Width - glyph - (glyph > 0 ? gap : 0)) / 2;
        if (glyph > 0) Glyph(g, new RectangleF(x, (Height - glyph) / 2f, glyph, glyph), color, fill);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x + (glyph > 0 ? glyph + gap : 0), 0, size.Width + 2, Height - 1), color, Flags);
    }

    void Glyph(Graphics g, RectangleF r, Color color, Color behind)
    {
        using var brush = new SolidBrush(color);
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, half = r.Width / 2;
        if (_night < 0.5f)
        {
            g.FillEllipse(brush, r);
            using var cut = new SolidBrush(behind);
            g.FillEllipse(cut, r.X + r.Width * 0.34f, r.Y - r.Height * 0.12f, r.Width * 0.92f, r.Height * 0.92f);
            return;
        }
        g.FillEllipse(brush, cx - half * 0.5f, cy - half * 0.5f, half, half);
        using var ray = new Pen(color, half * 0.17f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < 8; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.PI / 4);
            g.DrawLine(ray, cx + cos * half * 0.72f, cy + sin * half * 0.72f, cx + cos * half * 0.98f, cy + sin * half * 0.98f);
        }
    }
}

/// <summary>Chấm màu tròn; chấm đang chọn thì có vòng bao quanh.</summary>
sealed class Swatch : Button
{
    bool _chosen;
    public int? Rgb { get; init; }
    Color _fill;
    public Color Fill { get => _fill; set { if (_fill == value) return; _fill = value; Invalidate(); } }
    public bool Chosen { set { if (_chosen == value) return; _chosen = value; Invalidate(); } }

    public Swatch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = Parent!.BackColor;
        g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float inset = Width * 0.19f, line = Width * 0.09f;
        using var fill = new SolidBrush(Enabled ? Fill : MainWindow.Mix(Fill, back, 0.65f));
        g.FillEllipse(fill, inset, inset, Width - 2 * inset - 1, Height - 2 * inset - 1);
        if (!_chosen && !(Focused && ShowFocusCues)) return;
        using var ring = new Pen(_chosen ? Color.FromArgb(38, 48, 38) : Color.FromArgb(150, 158, 148), line);
        g.DrawEllipse(ring, line, line, Width - 2 * line - 1, Height - 2 * line - 1);
    }
}

/// <summary>Nút chọn vân da: vẽ sẵn một khúc thân với màu của con đang xem.</summary>
sealed class Skein : Button
{
    Bitmap? _sample;
    (Pattern Kind, int? Color, float Age, Size Size) _made;
    int? _color;
    float _age;
    bool _chosen;
    Pattern _kind;
    public Pattern Kind { get => _kind; set { if (_kind == value) return; _kind = value; Invalidate(); } }

    public Skein()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    public void Wear(int? color, float age, bool chosen)
    {
        age = MathF.Round(age, 1); // lớn thêm chút ít thì khỏi vẽ lại
        if (_color == color && _age == age && _chosen == chosen) return;
        (_color, _age, _chosen) = (color, age, chosen);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent!.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int inset = Math.Max(3, Height / 7);
        var inner = new Size(Width - 2 * inset, Height - 2 * inset);
        if (_sample == null || _made != (Kind, _color, _age, inner))
        {
            _sample?.Dispose();
            _sample = SnakePainter.Sample(Kind, _color, _age, inner.Width, inner.Height);
            _made = (Kind, _color, _age, inner);
        }
        g.DrawImageUnscaled(_sample, inset, inset);
        if (!_chosen && !(Focused && ShowFocusCues)) return;
        float line = Height / 15f;
        using var ring = new Pen(_chosen ? Color.FromArgb(38, 48, 38) : Color.FromArgb(150, 158, 148), line);
        using var path = Pill.Round(new RectangleF(line / 2, line / 2, Width - line - 1, Height - line - 1), (Height - line - 1) / 2);
        g.DrawPath(ring, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _sample?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Khung cảnh ở đầu cửa sổ: con vật khoanh trên đồi cỏ, ban ngày khi thức và ban đêm khi ngủ.</summary>
sealed class Scene : Control
{
    readonly SnakePainter _painter = new();
    readonly Canvas _canvas = new();
    Snake? _model;
    Rectangle _box;
    float _night, _scale = 1, _z;
    string _status = "";
    bool _asleep;

    public Scene() => SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);

    public float Night { set { if (_night == value) return; _night = value; Invalidate(); } }
    public float Scale_ { set { if (_scale == value) return; _scale = value; _model = null; } }

    public void Show(float age, int? color, Pattern pattern, bool asleep, string status)
    {
        if (_model != null && MathF.Abs(_model.Age - age) < 0.01f && _painter.Paintjob == color && _painter.Pattern == pattern && _asleep == asleep && _status == status) return;
        _model ??= Pose();
        _model.Grow(1, age);
        _model.Rest(asleep);
        (_painter.Paintjob, _painter.Pattern) = (color, pattern);
        (_asleep, _status) = (asleep, status);
        AccessibleName = status;
        for (int i = 0; i < 12; i++) Draw(); // hướng đầu được làm mượt qua vài khung
        Invalidate();
    }

    /// <summary>Cho một con mẫu bò tới góc rồi khoanh lại trong một thế giới riêng, chỉ để lấy dáng.</summary>
    Snake Pose()
    {
        var world = new World();
        world.AddScreen(new Box(0, 0, 3000, 2000));
        var model = new Snake(_scale * 1.2f, new System.Numerics.Vector2(2700, 1900), Skin.Snake, 1, 5);
        world.Build(model.Radius * 2.4f);
        model.Rest(true);
        for (int i = 0; i < 60 * 40 && !model.Asleep; i++) model.Step(1 / 60f, world);
        for (int i = 0; i < 60; i++) model.Step(1 / 60f, world);
        return model;
    }

    void Draw()
    {
        _box = SnakePainter.Bounds(_model!);
        _painter.Paint(_canvas, _model!, _box);
    }

    /// <summary>Thức thì thỉnh thoảng thè lưỡi, ngủ thì chữ z bay lên. Chỉ vẽ lại khi có gì đang động.</summary>
    public void Live(float dt)
    {
        if (_model == null) return;
        _model.Wait(dt);
        if (_asleep)
        {
            float before = _z;
            _z = (_z + dt * 0.4f) % 1;
            if ((int)(before * 12) != (int)(_z * 12)) Invalidate();
            return;
        }
        if (!SnakePainter.Licking(_model.Time)) return;
        Draw();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float k = _scale, w = Width, h = Height;
        Color top = MainWindow.Mix(Color.FromArgb(176, 220, 236), Color.FromArgb(24, 30, 62), _night), low = MainWindow.Mix(Color.FromArgb(238, 246, 222), Color.FromArgb(74, 82, 130), _night);
        using (var sky = new LinearGradientBrush(new RectangleF(0, -1, w, h + 2), top, low, LinearGradientMode.Vertical)) g.FillRectangle(sky, 0, 0, w, h);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Sao hiện dần; mặt trời lặn xuống sau đồi thì mặt trăng mọc lên.
        (float X, float Y, float R)[] stars = [(40, 62, 1.4f), (78, 34, 1.1f), (118, 78, 1), (150, 26, 1.5f), (206, 50, 1), (236, 22, 1.3f), (330, 92, 1.2f), (24, 110, 1), (262, 86, 1)];
        using (var star = new SolidBrush(Color.FromArgb((int)(220 * _night), 255, 250, 225)))
            foreach (var s in stars) g.FillEllipse(star, (s.X - s.R) * k, (s.Y - s.R) * k, 2 * s.R * k, 2 * s.R * k);
        Disc(g, 300 * k, (46 + 160 * _night) * k, 19 * k, Color.FromArgb(255, 206, 92));
        float moon = (46 + 160 * (1 - _night)) * k;
        Disc(g, 300 * k, moon, 17 * k, Color.FromArgb(246, 240, 214));
        using (var crater = new SolidBrush(Color.FromArgb(226, 218, 186)))
        {
            g.FillEllipse(crater, 292 * k, moon - 8 * k, 7 * k, 7 * k);
            g.FillEllipse(crater, 303 * k, moon + 1 * k, 5 * k, 5 * k);
        }
        Hill(g, -70, 148, 260, 140, MainWindow.Mix(Color.FromArgb(190, 222, 156), Color.FromArgb(52, 66, 98), _night));
        Hill(g, 170, 152, 280, 140, MainWindow.Mix(Color.FromArgb(178, 214, 142), Color.FromArgb(46, 60, 90), _night));
        Hill(g, -60, 164, 480, 150, MainWindow.Mix(Color.FromArgb(146, 194, 106), Color.FromArgb(36, 50, 74), _night));

        if (_model != null)
        {
            // Đặt con vật đứng giữa, chân chạm cỏ.
            float left = float.MaxValue, right = float.MinValue, foot = 2000 - _box.Y;
            foreach (var p in _model.Nodes) { left = Math.Min(left, p.X); right = Math.Max(right, p.X); }
            int x = (int)(w / 2 - ((left + right) / 2 - _box.X)), y = (int)(163 * k - foot);
            using (var shade = new SolidBrush(Color.FromArgb(46, 20, 40, 20))) g.FillEllipse(shade, w / 2 - 46 * k, 158 * k, 92 * k, 10 * k);
            g.DrawImage(_canvas.Bitmap, new Rectangle(x, y, _box.Width, _box.Height), new Rectangle(0, 0, _box.Width, _box.Height), GraphicsUnit.Pixel);
            if (_asleep) Snore(g, x + (_model.Nodes[0].X - _box.X), y + (_model.Nodes[0].Y - _box.Y));
        }

        // Trạng thái ở góc trái.
        using var font = new Font("Segoe UI Semibold", 12.5f * k, GraphicsUnit.Pixel);
        var size = g.MeasureString(_status, font);
        var chip = new RectangleF(12 * k, 12 * k, size.Width + 16 * k, 24 * k);
        Pill.FillRound(g, chip, 12 * k, Color.FromArgb(210, MainWindow.Mix(Color.White, Color.FromArgb(18, 22, 48), _night)));
        using var ink = new SolidBrush(MainWindow.Mix(Color.FromArgb(38, 48, 38), Color.White, _night));
        g.DrawString(_status, font, ink, chip.X + 8 * k, chip.Y + (chip.Height - size.Height) / 2);
    }

    void Snore(Graphics g, float x, float y)
    {
        float k = _scale;
        for (int i = 0; i < 3; i++)
        {
            float t = (_z + i / 3f) % 1;
            using var font = new Font("Segoe UI Semibold", (10 + 9 * t) * k, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb((int)(230 * _night * MathF.Sin(t * MathF.PI)), 255, 255, 255));
            g.DrawString("z", font, brush, x - (26 + 22 * t + 4 * MathF.Sin(t * 9)) * k, y - (18 + 44 * t) * k);
        }
    }

    static void Disc(Graphics g, float x, float y, float r, Color color)
    {
        using var glow = new SolidBrush(Color.FromArgb(50, color));
        using var brush = new SolidBrush(color);
        g.FillEllipse(glow, x - r * 1.45f, y - r * 1.45f, r * 2.9f, r * 2.9f);
        g.FillEllipse(brush, x - r, y - r, 2 * r, 2 * r);
    }

    void Hill(Graphics g, float x, float y, float w, float h, Color color)
    {
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, x * _scale, y * _scale, w * _scale, h * _scale);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _painter.Dispose();
            _canvas.Dispose();
        }
        base.Dispose(disposing);
    }
}
