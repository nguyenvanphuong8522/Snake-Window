using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>Cửa sổ đấu trường: rắn của mọi người nhìn từ trên xuống. Trỏ chuột đi đâu rắn bò theo đó, giữ chuột thì lao nhanh.</summary>
sealed class ArenaWindow : Form
{
    const int WM_FRAME = Native.WM_APP + 3;
    static readonly Color Ink = Color.FromArgb(38, 48, 38), Faint = Color.FromArgb(112, 122, 110), Leaf = Color.FromArgb(62, 146, 84), Sun = Color.FromArgb(240, 160, 48),
        Notice = Color.FromArgb(200, 72, 66), Sheet = Color.FromArgb(222, 252, 252, 248);

    readonly Func<ArenaClient> _enter;
    readonly ArenaPainter _painter = new();
    readonly Pill _again = new() { Text = "Vào lại", Visible = false };
    readonly Dictionary<Fighter, Bitmap> _tags = []; // tên đã vẽ sẵn
    readonly List<(string Text, bool Mine, float Age)> _news = [];
    ArenaClient _client;
    Bitmap? _board;
    int _boardAt = -1;
    Font _small = null!, _text = null!, _strong = null!, _big = null!;
    float _k = 1;

    Vector2 _eye, _eyeWas;
    float _zoom = 1, _want, _sinceEnter, _sinceDeath = 100, _time;
    bool _boost, _full, _fresh = true;
    Rectangle _window; // chỗ của cửa sổ trước khi ra toàn màn hình
    long _last = Stopwatch.GetTimestamp();

    volatile bool _running = true, _resting;
    int _pending;

    /// <summary>enter mở một lần vào sân mới.</summary>
    public ArenaWindow(Func<ArenaClient> enter, Icon icon)
    {
        _enter = enter;
        Text = "Đấu trường · Nuôi rắn";
        Icon = icon;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(228, 220, 190);
        KeyPreview = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        Cursor = Cursors.Cross;
        _again.Fill = Leaf;
        _again.ForeColor = Color.White;
        _again.Click += (_, _) => { if (_client!.State == ArenaClient.Stage.Over) Enter_(); };
        Controls.Add(_again);
        Scale_(DeviceDpi / 96f);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min((int)(1120 * _k), area.Width * 9 / 10), Math.Min((int)(700 * _k), area.Height * 85 / 100));
        MinimumSize = new Size((int)(520 * _k), (int)(400 * _k));
        _client = null!;
        Enter_();
    }

    void Enter_()
    {
        _client?.Dispose();
        _client = _enter();
        _client.News += (text, mine) => { _news.Add((text, mine, 0)); if (_news.Count > 5) _news.RemoveAt(0); };
        _client.Died += () => { _sinceDeath = 0; _boost = false; };
        _news.Clear();
        ForgetTags();
        (_sinceEnter, _sinceDeath, _fresh, _again.Visible, _boardAt) = (0, 100, true, false, -1);
        _client.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        nint handle = Handle;
        new Thread(() =>
        {
            var clock = new Stopwatch();
            while (_running)
            {
                clock.Restart();
                if (_resting) Thread.Sleep(50);
                else if (Native.DwmFlush() != 0 || clock.Elapsed.TotalMilliseconds < 0.5) Thread.Sleep(8); // màn hình tắt thì tự ngủ
                if (_running && Interlocked.Exchange(ref _pending, 1) == 0) Native.PostMessage(handle, WM_FRAME, 0, 0);
            }
        }) { IsBackground = true, Name = "Arena pacer" }.Start();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != WM_FRAME) { base.WndProc(ref m); return; }
        try { if (_running) Beat(); }
        finally { Interlocked.Exchange(ref _pending, 0); }
    }

    // ------------------------------------------------------------------ điều khiển

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) _boost = true; }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left) _boost = false; }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); _boost = false; }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == Keys.F11) { FullScreen(!_full); return true; }
        if (key == Keys.Escape && _full) { FullScreen(false); return true; }
        return base.ProcessCmdKey(ref msg, key);
    }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space && !_again.Visible) { _boost = true; e.Handled = true; } }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); if (e.KeyCode == Keys.Space) _boost = false; }

    void FullScreen(bool on)
    {
        if (on == _full) return;
        _full = on;
        if (on)
        {
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            _window = Bounds;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = Screen.FromControl(this).Bounds;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = _window;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _resting = WindowState == FormWindowState.Minimized;
        PlaceButton();
    }

    void PlaceButton() => _again.Bounds = new Rectangle(ClientSize.Width / 2 - (int)(80 * _k), ClientSize.Height / 2 + (int)(34 * _k), (int)(160 * _k), (int)(42 * _k));

    void Scale_(float k)
    {
        _k = k;
        foreach (var font in (Font?[])[_small, _text, _strong, _big]) font?.Dispose();
        Font Face(string family, float size) => new(family, size * k, GraphicsUnit.Pixel);
        (_small, _text, _strong, _big) = (Face("Segoe UI", 12), Face("Segoe UI", 14), Face("Segoe UI Semibold", 15), Face("Segoe UI Semibold", 24));
        _again.Font = _strong;
        ForgetTags();
        _boardAt = -1;
        PlaceButton();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Scale_(e.DeviceDpiNew / 96f);
    }

    // ------------------------------------------------------------------ mỗi khung hình

    void Beat()
    {
        long now = Stopwatch.GetTimestamp();
        float dt = Math.Min(0.25f, (now - _last) / (float)Stopwatch.Frequency);
        _last = now;
        _time += dt;
        _sinceEnter += dt;
        _sinceDeath += dt;
        int w = ClientSize.Width, h = ClientSize.Height;
        var me = _client.Me;

        if (ActiveForm == this && w > 0 && !_resting)
        {
            var at = PointToClient(Cursor.Position);
            var head = me is { Alive: true } ? (me.Head - _eye) * _zoom : default;
            var to = new Vector2(at.X - w / 2f, at.Y - h / 2f) - head;
            if (to.Length() > 6 * _k) _want = MathF.Atan2(to.Y, to.X);
        }
        _client.Live(dt, _want, _boost);
        for (int i = _news.Count - 1; i >= 0; i--)
        {
            _news[i] = _news[i] with { Age = _news[i].Age + dt };
            if (_news[i].Age > 6) _news.RemoveAt(i);
        }
        if (_client.State == ArenaClient.Stage.Over && !_again.Visible)
        {
            _again.Visible = true;
            Cursor = Cursors.Default;
        }
        else if (_client.State != ArenaClient.Stage.Over && Cursor != Cursors.Cross) Cursor = Cursors.Cross;
        if (_resting || w <= 0 || h <= 0) return;
        Look(dt, h);
        Draw(w, h);
        using var g = CreateGraphics();
        Show(g, w, h);
    }

    /// <summary>Máy quay đi theo rắn của mình; chết rồi thì ở lại một lát rồi theo con khác. Ai cũng thấy một khoảng sân như nhau, dù cửa sổ to hay nhỏ.</summary>
    void Look(float dt, int h)
    {
        var me = _client.Me;
        var star = me is { Alive: true } ? me : _sinceDeath < 1.6f ? null
            : _client.Killer is { Alive: true } killer ? killer : _client.Fighters.Values.Where(f => f.Alive).MaxBy(f => f.Score * 1000 - f.Id);
        float zoom = h / (Config.ArenaView + Config.ArenaViewGrow * ((me ?? star)?.Size ?? 1));
        _zoom = _fresh ? zoom : _zoom + (zoom - _zoom) * Math.Min(1, dt * 3);
        if (Math.Abs(_zoom - zoom) < zoom * 0.004f) _zoom = zoom;
        if (star == null) return;
        var want = star.Head + Fighter.Way(star.Angle) * 45;
        if (_fresh || star == me && star.Born < 0.3f && Vector2.Distance(want, _eye) > 400) _eye = want;
        else _eye += (want - _eye) * (1 - MathF.Exp(-dt * (star == me ? 6 : 3)));
        _fresh = false;
    }

    void Draw(int w, int h)
    {
        // Máy quay luôn dừng đúng điểm ảnh, không thì nền rung nhẹ.
        var eye = new Vector2(MathF.Round(_eye.X * _zoom) / _zoom, MathF.Round(_eye.Y * _zoom) / _zoom);
        _eyeWas = eye;
        var middle = new Vector2(w / 2f, h / 2f);
        var view = new Rectangle(-20, -20, w + 40, h + 40);
        var looks = new List<ArenaPainter.Look>();
        foreach (var f in _client.Fighters.Values.OrderBy(f => f == _client.Me).ThenBy(f => f.Size))
        {
            float fade = f.Alive ? 1 : 1 - (f.Gone - (f.Killed ? 0.5f : 0)) / 0.5f;
            if (fade <= 0 || f.Trail.Empty) continue;
            var nodes = f.Body.Lie;
            for (int i = 0; i < nodes.Length; i++) nodes[i] = (nodes[i] - eye) * _zoom + middle;
            float young = 0.45f + 0.55f * Math.Clamp(Math.Max(f.Born / 0.7f, f.Grown), 0, 1);
            f.Body.Lay(f.Size * _zoom * young, _time + f.Id * 3.7f, !f.Alive && f.Killed);
            var box = SnakePainter.Bounds(f.Body);
            if (!box.IntersectsWith(view)) continue;
            int alpha = (int)(256 * Math.Min(1, fade));
            if (f.Alive && f.Shield) alpha = (int)(256 * (0.62f + 0.2f * MathF.Sin(_time * 14))); // đang được che chở
            looks.Add(new(f.Body, f.Color, f.Pattern, box, Math.Clamp(alpha, 0, 256), Math.Max(1, (int)(f.Body.Radius * 0.45f))));
        }
        _painter.Paint(w, h, eye, _zoom, _client.Radius, looks);

        var g = _painter.Frame.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        foreach (var f in _client.Fighters.Values)
        {
            if (!f.Alive || f.Trail.Empty) continue;
            var at = f.Body.Lie[0];
            var tag = NameTag(f);
            float x = at.X - tag.Width / 2f, y = at.Y - f.Body.Radius * 2.2f - tag.Height;
            if (x < w && y < h && x + tag.Width > 0 && y + tag.Height > 0) g.DrawImageUnscaled(tag, (int)x, (int)y);
        }
        Overlay(g, w, h);
        g.Flush(FlushIntention.Sync);
    }

    Bitmap NameTag(Fighter f)
    {
        if (_tags.TryGetValue(f, out var tag)) return tag;
        using var path = new GraphicsPath();
        path.AddString(f.Name, _strong.FontFamily, (int)_strong.Style, 13.5f * _k, new PointF(4 * _k, 2 * _k), StringFormat.GenericTypographic);
        var size = path.GetBounds();
        tag = new Bitmap((int)(size.Right + 5 * _k), (int)(20 * _k), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(tag);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var halo = new Pen(Color.FromArgb(210, 252, 250, 240), 3.2f * _k) { LineJoin = LineJoin.Round };
        using var ink = new SolidBrush(f == _client.Me ? Color.FromArgb(36, 110, 58) : Ink);
        g.DrawPath(halo, path);
        g.FillPath(ink, path);
        return _tags[f] = tag;
    }

    void ForgetTags()
    {
        foreach (var tag in _tags.Values) tag.Dispose();
        _tags.Clear();
    }

    // ------------------------------------------------------------------ chữ và bảng đè lên sân

    void Overlay(Graphics g, int w, int h)
    {
        float k = _k;
        var me = _client.Me;
        if (_client.State is ArenaClient.Stage.Playing or ArenaClient.Stage.Lost)
        {
            if (_boardAt != _client.Version)
            {
                _boardAt = _client.Version;
                foreach (var old in _tags.Keys.Where(f => !_client.Fighters.ContainsValue(f)).ToList()) { _tags[old].Dispose(); _tags.Remove(old); }
                _board?.Dispose();
                _board = Board();
            }
            g.DrawImageUnscaled(_board!, w - _board!.Width - (int)(14 * k), (int)(14 * k));
            Map(g, w, h);
            float y = 14 * k;
            foreach (var (text, mine, age) in _news)
            {
                int alpha = (int)(255 * Math.Clamp((6 - age) / 0.8f, 0, 1));
                Say(g, text, mine ? _strong : _text, Color.FromArgb(alpha, mine ? Notice : Ink), 16 * k, y, alpha);
                y += 24 * k;
            }
        }

        if (_client.State == ArenaClient.Stage.Over) Note(g, w, h, "Đã rời sân", Reason(_client.Why), true);
        else if (_client.State == ArenaClient.Stage.Lost) Note(g, w, h, "Mất kết nối", "Đang nối lại…");
        else if (_client.State == ArenaClient.Stage.Joining) { if (_sinceEnter > 0.6f) Note(g, w, h, "Đang vào sân…", "Rắn của bạn vào đúng cỡ đang nuôi."); }
        else if (me is { Alive: true })
        {
            float wide = 190 * k, tall = 9 * k, x = (w - wide) / 2, y = h - 30 * k;
            using var under = new SolidBrush(Sheet);
            using (var track = Pill.Round(new RectangleF(x - 3 * k, y - 3 * k, wide + 6 * k, tall + 6 * k), tall / 2 + 3 * k)) g.FillPath(under, track);
            Pill.FillRound(g, new RectangleF(x, y, Math.Max(tall, wide * _client.Power), tall), tall / 2, _client.Dashing ? Sun : Leaf);
            if (_sinceEnter < 12) Say(g, "Trỏ chuột để lái, giữ chuột để lao nhanh. Đâm đầu vào rắn khác là chết. F11: toàn màn hình.", _text, Ink, w / 2f, y - 32 * k, 255, true);
            else if (_client.Fighters.Values.Count(f => f.Alive) == 1) Say(g, "Sân đang vắng, chỉ có mình bạn.", _text, Faint, w / 2f, y - 32 * k, 255, true);
        }
        else if (_sinceDeath > 0.7f || _client.KilledBy == null)
        {
            string title = _client.KilledBy is { } name ? $"Bạn đâm vào {name}" : _sinceDeath < 60 ? "Hai con đâm đầu nhau" : "Chờ hồi sinh";
            Note(g, w, h, title, $"Hồi sinh sau {Math.Max(1, (int)MathF.Ceiling(_client.Wait))} giây", false, 0.18f);
        }
    }

    static string Reason(string? why) => why switch
    {
        "join" => "Bạn tham gia bảng xếp hạng trước đã nhé.",
        "full" => "Sân đang đủ 30 người. Lát nữa bạn thử lại nhé.",
        "elsewhere" => "Rắn của bạn vừa vào sân ở máy khác.",
        "idle" => "Bạn không cử động mấy phút rồi nên được mời ra nghỉ.",
        "quota" => "Hôm nay sân đã hết lượt. 7 giờ sáng mai mở lại.",
        "version" => "Bản này đã cũ. Bạn tải bản mới rồi vào lại nhé.",
        _ => Cloud.Explain(why ?? "offline").Replace('\n', ' '),
    };

    /// <summary>Tấm giấy giữa sân: một dòng lớn, một dòng nhỏ.</summary>
    void Note(Graphics g, int w, int h, string title, string text, bool button = false, float at = 0.5f)
    {
        float k = _k, wide = Math.Max(300 * k, Math.Max(g.MeasureString(title, _big).Width, g.MeasureString(text, _text).Width) + 56 * k), tall = (button ? 176 : 96) * k;
        float x = (w - wide) / 2, y = button ? h / 2f - 84 * k : h * at - tall / 2;
        Pill.FillRound(g, new RectangleF(x, y, wide, tall), 16 * k, Color.FromArgb(236, 252, 252, 248));
        using var middle = new StringFormat { Alignment = StringAlignment.Center };
        using var ink = new SolidBrush(Ink);
        using var faint = new SolidBrush(Faint);
        g.DrawString(title, _big, ink, new PointF(w / 2f, y + 16 * k), middle);
        g.DrawString(text, _text, faint, new PointF(w / 2f, y + 56 * k), middle);
    }

    void Say(Graphics g, string text, Font font, Color color, float x, float y, int alpha, bool middle = false)
    {
        var size = g.MeasureString(text, font);
        if (middle) x -= size.Width / 2;
        Pill.FillRound(g, new RectangleF(x - 6 * _k, y - 1 * _k, size.Width + 12 * _k, size.Height + 2 * _k), 8 * _k, Color.FromArgb(alpha * 190 / 255, 252, 252, 248));
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, x, y);
    }

    /// <summary>Bảng điểm: tám người đầu, và mình nếu đứng sau.</summary>
    Bitmap Board()
    {
        float k = _k;
        var all = _client.Fighters.Values.OrderByDescending(f => f.Score).ThenBy(f => f.Id).ToList();
        var shown = all.Take(8).ToList();
        if (_client.Me is { } me && !shown.Contains(me)) shown.Add(me);
        var image = new Bitmap((int)(196 * k), (int)((38 + shown.Count * 21) * k), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        Pill.FillRound(g, new RectangleF(0, 0, image.Width, image.Height), 12 * k, Sheet);
        using var ink = new SolidBrush(Ink);
        using var faint = new SolidBrush(Faint);
        using var mine = new SolidBrush(Color.FromArgb(36, 110, 58));
        using var right = new StringFormat { Alignment = StringAlignment.Far };
        using var cut = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString("Số lần hạ", _small, faint, 10 * k, 9 * k);
        g.DrawString($"{all.Count} người", _small, faint, new PointF(image.Width - 10 * k, 9 * k), right);
        for (int i = 0; i < shown.Count; i++)
        {
            var f = shown[i];
            float y = (31 + i * 21) * k;
            var brush = f == _client.Me ? mine : ink;
            var font = f == _client.Me ? _strong : _text;
            int rank = 1 + all.Count(o => o.Score > f.Score);
            g.DrawString($"{rank}", _small, faint, 10 * k, y + 1.5f * k);
            g.DrawString(f.Name, font, brush, new RectangleF(32 * k, y, 122 * k, 21 * k), cut);
            g.DrawString($"{f.Score}", font, brush, new PointF(image.Width - 10 * k, y), right);
        }
        return image;
    }

    /// <summary>Bản đồ nhỏ góc phải dưới: đầu từng con là một chấm.</summary>
    void Map(Graphics g, int w, int h)
    {
        float r = 58 * _k, x = w - r - 16 * _k, y = h - r - 16 * _k, part = (r - 5 * _k) / Math.Max(1, _client.Radius);
        using var paper = new SolidBrush(Sheet);
        using var edge = new Pen(Color.FromArgb(150, 128, 108, 70), 2 * _k);
        g.FillEllipse(paper, x - r, y - r, r * 2, r * 2);
        g.DrawEllipse(edge, x - r, y - r, r * 2, r * 2);
        foreach (var f in _client.Fighters.Values.OrderBy(f => f == _client.Me))
        {
            if (!f.Alive || f.Trail.Empty) continue;
            bool mine = f == _client.Me;
            float dot = (mine ? 3.6f : 1.6f + 0.5f * f.Size) * _k, px = x + f.Head.X * part, py = y + f.Head.Y * part;
            using var brush = new SolidBrush(mine ? Leaf : Color.FromArgb(190, 96, 72));
            g.FillEllipse(brush, px - dot, py - dot, dot * 2, dot * 2);
        }
    }

    // ------------------------------------------------------------------ đưa lên màn hình

    void Show(Graphics g, int w, int h)
    {
        if (_painter.Frame.Dc == 0 || _painter.Frame.Stride < w || _painter.Frame.Rows < h) return;
        nint dc = g.GetHdc();
        BitBlt(dc, 0, 0, w, h, _painter.Frame.Dc, 0, 0, 0x00CC0020);
        g.ReleaseHdc(dc);
    }

    protected override void OnPaint(PaintEventArgs e) => Show(e.Graphics, ClientSize.Width, ClientSize.Height);

    /// <summary>Khung hình vừa vẽ, để kiểm tra.</summary>
    internal Bitmap Snapshot() => _painter.Frame.Bitmap.Clone(new Rectangle(Point.Empty, ClientSize), PixelFormat.Format32bppPArgb);
    internal ArenaClient Client => _client;

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _running = false;
        _client.Dispose();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        _running = false;
        if (disposing)
        {
            _client.Dispose();
            _painter.Dispose();
            ForgetTags();
            _board?.Dispose();
            foreach (var font in (Font[])[_small, _text, _strong, _big]) font.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("gdi32")] static extern int BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint how);
}
