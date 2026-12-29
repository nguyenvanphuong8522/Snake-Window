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
    static readonly Graphics Ruler = Graphics.FromImage(new Bitmap(1, 1)); // chỉ để đo chữ
    readonly Dictionary<string, (ArenaPainter.Sprite Picture, float Used)> _prints = []; // tên, chữ, bảng đã vẽ sẵn
    readonly List<SnakePainter.Shape> _shapes = [];
    volatile ArenaPainter? _painter;
    float _retry;
    bool _over, _pressed; // sân đã đóng nên có nút Vào lại; đang nhấn xuống nút đó
    readonly List<(string Text, bool Mine, float Age)> _news = [];
    ArenaClient _client;
    Font _small = null!, _text = null!, _strong = null!, _big = null!;
    float _k = 1;

    Vector2 _eye, _lead; // _lead: máy quay đang lệch đầu rắn chừng nào
    Fighter? _star;      // con đang được máy quay theo
    float _zoom = 1, _want, _sinceEnter, _sinceDeath = 100, _time;
    bool _boost, _full, _fresh = true;
    Rectangle _window; // chỗ của cửa sổ trước khi ra toàn màn hình
    readonly SteadyClock _beat = new(Clock());

    static double Clock() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    volatile bool _running = true, _resting;
    int _pending;

    /// <summary>enter mở một lần vào sân mới.</summary>
    public ArenaWindow(Func<ArenaClient> enter, Icon icon)
    {
        _enter = enter;
        _ = ArenaShaders.Compiled;
        Text = Tr("Đấu trường · Nuôi rắn", "Arena · Iconda");
#if TUNE
        if (Twin.Second) Text += " · App 2";
#endif
        Icon = icon;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(228, 220, 190);
        KeyPreview = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        Cursor = Cursors.Cross;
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
        ForgetPrints();
        (_sinceEnter, _sinceDeath, _fresh, _over, _pressed) = (0, 100, true, false, false);
        _client.Start();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        LoseCard();
        base.OnHandleDestroyed(e);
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
                else
                {
                    _painter?.Ready(100);
                    if (clock.Elapsed.TotalMilliseconds < 0.5) Thread.Sleep(8); // chưa có card để chờ, hay màn hình tắt, thì tự ngủ
                }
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

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (_over) _pressed = Again.Contains(e.Location);
        else _boost = true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        _boost = false;
        bool chosen = _over && _pressed && Again.Contains(e.Location);
        _pressed = false;
        if (chosen) Enter_();
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); _boost = false; }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == Keys.F11) { FullScreen(!_full); return true; }
        if (key == Keys.Escape && _full) { FullScreen(false); return true; }
        return base.ProcessCmdKey(ref msg, key);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_over && (e.KeyCode is Keys.Space or Keys.Enter)) Enter_();
        else if (e.KeyCode == Keys.Space) _boost = true;
        else return;
        e.Handled = true;
    }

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
    }

    /// <summary>Chỗ của nút Vào lại.</summary>
    Rectangle Again => new Rectangle(ClientSize.Width / 2 - (int)(80 * _k), ClientSize.Height / 2 + (int)(34 * _k), (int)(160 * _k), (int)(42 * _k));

    void Scale_(float k)
    {
        _k = k;
        foreach (var font in (Font?[])[_small, _text, _strong, _big]) font?.Dispose();
        Font Face(string family, float size) => new(family, size * k, GraphicsUnit.Pixel);
        (_small, _text, _strong, _big) = (Face("Segoe UI", 12), Face("Segoe UI", 14), Face("Segoe UI Semibold", 15), Face("Segoe UI Semibold", 24));
        ForgetPrints();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Scale_(e.DeviceDpiNew / 96f);
    }

    // ------------------------------------------------------------------ mỗi khung hình

    void Beat()
    {
        float dt = _beat.Next(Clock());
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
        _client.Live(dt, _beat.Shown, _want, _boost);
        for (int i = _news.Count - 1; i >= 0; i--)
        {
            _news[i] = _news[i] with { Age = _news[i].Age + dt };
            if (_news[i].Age > 6) _news.RemoveAt(i);
        }
        _over = _client.State == ArenaClient.Stage.Over;
        var hand = !_over ? Cursors.Cross : Again.Contains(PointToClient(Cursor.Position)) ? Cursors.Hand : Cursors.Default;
        if (Cursor != hand) Cursor = hand;
        if (_resting || w <= 0 || h <= 0) return;
        Look(dt, h);
        if (_painter == null && ((_retry -= dt) > 0 || !ArenaShaders.Compiled.IsCompleted)) return;
        try
        {
            Draw(w, h);
            _painter!.Present();
            _retry = 0;
        }
        catch (Exception e) when (e is COMException or AggregateException or DllNotFoundException or EntryPointNotFoundException)
        {
            // Card vừa khởi động lại (đổi trình điều khiển, máy ngủ dậy) thì tạo lại là xong; không được nữa thì cứ hai giây thử một lần.
            bool never = _painter == null;
            LoseCard();
            _retry = never ? 2 : 0;
            if (never) Invalidate();
        }
    }

    void LoseCard()
    {
        ForgetPrints();
        var painter = _painter;
        _painter = null;
        painter?.Dispose();
    }

    /// <summary>Máy quay đi theo rắn của mình; chết rồi thì ở lại một lát rồi theo con khác. Ai cũng thấy một khoảng sân như nhau, dù cửa sổ to hay nhỏ.</summary>
    void Look(float dt, int h)
    {
        var me = _client.Me;
        var star = me is { Alive: true } ? me : _sinceDeath < 1.6f ? null
            : _client.Killer is { Alive: true } killer ? killer : _client.Fighters.Values.Where(f => f.Alive).MaxBy(f => f.Score * 1000 - f.Id);
        float zoom = h / (Config.ArenaView + Config.ArenaViewGrow * ((me ?? star)?.Bulk ?? 1));
        _zoom = _fresh ? zoom : _zoom + (zoom - _zoom) * Math.Min(1, dt * 3);
        if (Math.Abs(_zoom - zoom) < zoom * 0.004f) _zoom = zoom;
        if (star == null) { _star = null; return; }
        var lead = star == me ? default : Fighter.Way(star.Angle) * 45; // rắn của mình thì luôn ở giữa: nhìn trước thì mỗi lần ngoặt cả sân trôi ngang, như bị trượt
        if (_fresh || star == me && star.Born < 0.3f && Vector2.Distance(star.Head + lead, _eye) > 400) _eye = star.Head + (_lead = lead);
        else if (star != me) _eye += (star.Head + lead - _eye) * (1 - MathF.Exp(-dt * 3));
        else
        {
            // Rắn của mình thì máy quay gắn liền với đầu, quẹo là thấy cả sân quẹo theo ngay; chỉ lúc vừa quay về từ con khác là trôi từ từ.
            // Máy chủ chỉnh lại chỗ của rắn thì máy quay không giật theo.
            var head = star.Head + _client.Slip;
            if (_star != me) _lead = _eye - head;
            _lead += (lead - _lead) * (1 - MathF.Exp(-dt * 3));
            _eye = head + _lead;
        }
        _star = star;
        _fresh = false;
    }

    void Draw(int w, int h)
    {
        var painter = _painter ??= new ArenaPainter(Handle, w, h);
        var eye = _eye;
        var middle = new Vector2(w / 2f, h / 2f);
        painter.Begin(w, h, eye, _zoom, _client.Radius);
        Crumbs(painter, middle);
        foreach (var f in _client.Fighters.Values.OrderBy(f => f == _client.Me).ThenBy(f => f.Size))
        {
            float fade = f.Alive ? 1 : 1 - (f.Gone - (f.Killed ? 0.5f : 0)) / 0.5f;
            if (fade <= 0 || f.Trail.Empty) continue;
            var nodes = f.Body.Lie;
            for (int i = 0; i < nodes.Length; i++) nodes[i] = (nodes[i] - eye) * _zoom + middle;
            float young = 0.45f + 0.55f * Math.Clamp(Math.Max(f.Born / 0.7f, f.Grown), 0, 1);
            f.Body.Lay(f.Thick * _zoom * young, f.Spacing * _zoom * young, _time + f.Id * 3.7f, !f.Alive && f.Killed);
            if (f.Alive && f.Shield) fade = 0.62f + 0.2f * MathF.Sin(_time * 14); // đang được che chở
            painter.Snake(f.Body, f.Color, f.Pattern, Math.Clamp(fade, 0, 1));
        }
        foreach (var f in _client.Fighters.Values)
        {
            if (!f.Alive || f.Trail.Empty) continue;
            var at = f.Body.Lie[0];
            var tag = Print($"tên {f == _client.Me} {f.Name}", () => NameTag(f));
            painter.Picture(tag, at.X - tag.Width / 2f, at.Y - f.Body.Radius * 2.2f - tag.Height); // đúng cả phần lẻ, để tên không rung so với đầu
        }
        Overlay(painter, w, h);
        painter.Finish();
        foreach (var (key, print) in _prints.Where(p => _time - p.Value.Used > 1).ToList())
        {
            print.Picture.Dispose();
            _prints.Remove(key);
        }
    }

    /// <summary>Hạt nằm dưới mọi con rắn, màu của con đã để lại nó.</summary>
    void Crumbs(ArenaPainter painter, Vector2 middle)
    {
        _shapes.Clear();
        foreach (var c in _client.Food.Values)
        {
            var (spot, part) = _client.Where(c);
            var at = (spot - _eye) * _zoom + middle;
            float r = (3 + 12 * MathF.Sqrt(c.Worth)) * part * (1 + 0.1f * MathF.Sin(_time * 4 + c.Id)) * _zoom;
            if (r < 0.3f || at.X < -4 * r || at.Y < -4 * r || at.X > 2 * middle.X + 4 * r || at.Y > 2 * middle.Y + 4 * r) continue;
            int rgb = c.Color ?? SnakePainter.NaturalColor;
            var color = Color.FromArgb(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);
            void Dot(Vector2 by, float size, Color tint) => _shapes.Add(new(at + by, new(size, 0), size, size, true, tint));
            Dot(default, r * 1.8f, Color.FromArgb(60, color));
            Dot(default, r, MainWindow.Mix(color, Color.Black, 0.3f));
            Dot(default, r * 0.82f, MainWindow.Mix(color, Color.White, 0.25f));
            Dot(new(-r * 0.25f, -r * 0.3f), r * 0.28f, Color.FromArgb(210, Color.White));
        }
        painter.Shapes(_shapes);
    }

    /// <summary>Hình vẽ sẵn mang tên key; lâu không dùng tới thì tự bỏ.</summary>
    ArenaPainter.Sprite Print(string key, Func<Bitmap> draw)
    {
        if (!_prints.TryGetValue(key, out var print))
        {
            using var image = draw();
            print.Picture = _painter!.Make(image);
        }
        _prints[key] = (print.Picture, _time);
        return print.Picture;
    }

    void ForgetPrints()
    {
        foreach (var print in _prints.Values) print.Picture.Dispose();
        _prints.Clear();
    }

    Bitmap NameTag(Fighter f)
    {
        using var path = new GraphicsPath();
        path.AddString(f.Name, _strong.FontFamily, (int)_strong.Style, 13.5f * _k, new PointF(4 * _k, 2 * _k), StringFormat.GenericTypographic);
        var size = path.GetBounds();
        return Paper(size.Right + 5 * _k, 20 * _k, g =>
        {
            using var halo = new Pen(Color.FromArgb(210, 252, 250, 240), 3.2f * _k) { LineJoin = LineJoin.Round };
            using var ink = new SolidBrush(f == _client.Me ? Color.FromArgb(36, 110, 58) : Ink);
            g.DrawPath(halo, path);
            g.FillPath(ink, path);
        });
    }

    static Bitmap Paper(float w, float h, Action<Graphics> draw)
    {
        var image = new Bitmap(Math.Max(1, (int)MathF.Ceiling(w)), Math.Max(1, (int)MathF.Ceiling(h)), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        draw(g);
        return image;
    }

    // ------------------------------------------------------------------ chữ và bảng đè lên sân

    void Overlay(ArenaPainter painter, int w, int h)
    {
        float k = _k;
        var me = _client.Me;
        if (_client.State is ArenaClient.Stage.Playing or ArenaClient.Stage.Lost)
        {
            var board = Print($"bảng {_client.Version} {English}", Board);
            painter.Picture(board, w - board.Width - (int)(14 * k), (int)(14 * k));
            Map(painter, w, h);
            float y = 14 * k;
            foreach (var (text, mine, age) in _news)
            {
                Say(painter, text, mine ? _strong : _text, mine ? Notice : Ink, 16 * k, y, Math.Clamp((6 - age) / 0.8f, 0, 1));
                y += 24 * k;
            }
        }

        if (_client.State == ArenaClient.Stage.Over)
        {
            Note(painter, w, h, Tr("Đã rời sân", "You left the arena"), Reason(_client.Why), true);
            var at = Again;
            bool on = at.Contains(PointToClient(Cursor.Position));
            painter.Picture(Print($"nút {on} {_pressed} {English}", () => Button(at.Size, on ? _pressed ? 0.14f : -0.14f : 0)), at.X, at.Y);
        }
        else if (_client.State == ArenaClient.Stage.Lost) Note(painter, w, h, Tr("Mất kết nối", "Connection lost"), Tr("Đang nối lại…", "Reconnecting…"));
        else if (_client.State == ArenaClient.Stage.Joining) { if (_sinceEnter > 0.6f) Note(painter, w, h, Tr("Đang vào sân…", "Entering the arena…"), Tr("Rắn của bạn vào đúng cỡ đang nuôi.", "Your snake enters at the size you raised it to.")); }
        else if (me is { Alive: true })
        {
            float wide = 190 * k, half = 4.5f * k, x = (w - wide) / 2 + half, y = h - 30 * k + half, end = wide - 2 * half;
            _shapes.Clear();
            _shapes.Add(new(new(x, y), new(x + end, y), half + 3 * k, half + 3 * k, false, Sheet));
            _shapes.Add(new(new(x, y), new(x + end * Math.Clamp(_client.Power, 0, 1), y), half, half, false, _client.Dashing ? Sun : Leaf));
            painter.Shapes(_shapes);
            if (_client.Known) Say(painter, Tr($"Dài {Growth.Metres(_client.Grown)}", $"{Growth.Metres(_client.Grown)} long"), _strong, Color.FromArgb(36, 110, 58), (w + wide) / 2 + 16 * k, h - 38 * k, 1);
            if (_sinceEnter < 12) Say(painter, Tr("Trỏ chuột để lái, giữ chuột để lao nhanh. Đâm đầu vào rắn khác là chết, ăn hạt nó để lại thì dài ra. F11: toàn màn hình.", "Point to steer, hold the mouse to dash. Run into another snake and you die, eat pellets to grow. F11: full screen."), _text, Ink, w / 2f, h - 62 * k, 1, true);
            else if (_client.Fighters.Values.Count(f => f.Alive) == 1) Say(painter, Tr("Sân đang vắng, chỉ có mình bạn.", "The arena is empty, it's just you."), _text, Faint, w / 2f, h - 62 * k, 1, true);
        }
        else if (_sinceDeath > 0.7f || _client.KilledBy == null)
        {
            string title = _client.KilledBy is { } name ? Tr($"Bạn đâm vào {name}", $"You ran into {name}") : _sinceDeath < 60 ? Tr("Hai con đâm đầu nhau", "Head-on crash") : Tr("Chờ hồi sinh", "Waiting to come back");
            int wait = Math.Max(1, (int)MathF.Ceiling(_client.Wait));
            string back = Tr($"Hồi sinh sau {wait} giây", $"Back in {Some(wait, "second")}");
            bool thin = _client.KilledBy != null || _sinceDeath < 60;
            Note(painter, w, h, title, thin && Growth.Metres(_client.GrownBefore) != Growth.Metres(_client.Grown) && _client.Grown < _client.GrownBefore ? Tr("Bé đi, từ ", "Shrank from ") + Growth.Metres(_client.GrownBefore) + Tr(" còn ", " to ") + Growth.Metres(_client.Grown) + "  ·  " + back : back, false, 0.18f);
        }
    }

    static string Reason(string? why) => why switch
    {
        "join" => Tr("Bạn đăng nhập và tham gia bảng xếp hạng trước đã nhé.", "Please sign in and join the ranking first."),
        "full" => Tr("Sân đang đủ 30 người. Lát nữa bạn thử lại nhé.", "The arena is full with 30 players. Please try again later."),
        "elsewhere" => Tr("Rắn của bạn vừa vào sân ở máy khác.", "Your snake just entered the arena on another PC."),
        "idle" => Tr("Bạn không cử động mấy phút rồi nên được mời ra nghỉ.", "You didn't move for a few minutes, so you were let out to rest."),
        "quota" => Tr("Hôm nay sân đã hết lượt. 7 giờ sáng mai mở lại.", $"The arena has used up today's quota. It reopens at {DateTime.UtcNow.Date.AddDays(1).ToLocalTime():HH:mm}."),
        "version" => Tr("Bản này đã cũ. Bạn tải bản mới rồi vào lại nhé.", "This version is too old. Please update and come back."),
        _ => Cloud.Explain(why ?? "offline").Replace('\n', ' '),
    };

    /// <summary>Tấm giấy giữa sân: một dòng lớn, một dòng nhỏ.</summary>
    void Note(ArenaPainter painter, int w, int h, string title, string text, bool button = false, float at = 0.5f)
    {
        float k = _k, tall = (button ? 176 : 96) * k;
        var paper = Print($"giấy {title}\n{text}", () =>
        {
            float wide = Math.Max(300 * k, Math.Max(Ruler.MeasureString(title, _big).Width, Ruler.MeasureString(text, _text).Width) + 56 * k);
            return Paper(wide, tall, g =>
            {
                Pill.FillRound(g, new RectangleF(0, 0, wide, tall), 16 * k, Color.FromArgb(236, 252, 252, 248));
                using var middle = new StringFormat { Alignment = StringAlignment.Center };
                using var ink = new SolidBrush(Ink);
                using var faint = new SolidBrush(Faint);
                g.DrawString(title, _big, ink, new PointF(wide / 2, 16 * k), middle);
                g.DrawString(text, _text, faint, new PointF(wide / 2, 56 * k), middle);
            });
        });
        painter.Picture(paper, (w - paper.Width) / 2, (int)(button ? h / 2f - 84 * k : h * at - tall / 2));
    }

    Bitmap Button(Size size, float dark) => Paper(size.Width, size.Height, g =>
    {
        Pill.FillRound(g, new RectangleF(0.5f, 0.5f, size.Width - 1.5f, size.Height - 1.5f), size.Height / 2f - 1, MainWindow.Mix(Leaf, dark > 0 ? Color.Black : Color.White, Math.Abs(dark)));
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(Tr("Vào lại", "Rejoin"), _strong, Brushes.White, new RectangleF(0, 0, size.Width, size.Height), middle);
    });

    void Say(ArenaPainter painter, string text, Font font, Color color, float x, float y, float alpha, bool middle = false)
    {
        var line = Print($"chữ {color.ToArgb()} {text}", () =>
        {
            var size = Ruler.MeasureString(text, font);
            return Paper(size.Width + 12 * _k, size.Height + 2 * _k, g =>
            {
                Pill.FillRound(g, new RectangleF(0, 0, size.Width + 12 * _k, size.Height + 2 * _k), 8 * _k, Color.FromArgb(190, 252, 252, 248));
                using var brush = new SolidBrush(color);
                g.DrawString(text, font, brush, 6 * _k, _k);
            });
        });
        painter.Picture(line, (int)(middle ? x - line.Width / 2f : x - 6 * _k), (int)(y - _k), alpha);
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
        g.DrawString(Tr("Số lần hạ", "Kills"), _small, faint, 10 * k, 9 * k);
        g.DrawString(Tr($"{all.Count} người", Some(all.Count, "player")), _small, faint, new PointF(image.Width - 10 * k, 9 * k), right);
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
    void Map(ArenaPainter painter, int w, int h)
    {
        float r = 58 * _k, x = w - r - 16 * _k, y = h - r - 16 * _k, part = (r - 5 * _k) / Math.Max(1, _client.Radius), room = r + 2 * _k;
        var paper = Print("bản đồ", () => Paper(room * 2, room * 2, g =>
        {
            using var sheet = new SolidBrush(Sheet);
            using var edge = new Pen(Color.FromArgb(150, 128, 108, 70), 2 * _k);
            g.FillEllipse(sheet, room - r, room - r, r * 2, r * 2);
            g.DrawEllipse(edge, room - r, room - r, r * 2, r * 2);
        }));
        painter.Picture(paper, x - room, y - room);
        _shapes.Clear();
        foreach (var f in _client.Fighters.Values.OrderBy(f => f == _client.Me))
        {
            if (!f.Alive || f.Trail.Empty) continue;
            bool mine = f == _client.Me;
            float dot = (mine ? 3.6f : 1.6f + 0.5f * f.Bulk) * _k;
            var at = new Vector2(x, y) + f.Head * part;
            _shapes.Add(new(at, at, dot, dot, false, mine ? Leaf : Color.FromArgb(190, 96, 72)));
        }
        painter.Shapes(_shapes);
    }

    // ------------------------------------------------------------------ đưa lên màn hình

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_painter != null || _retry <= 0) return; // card màn hình tự lo cả cửa sổ
        e.Graphics.Clear(BackColor);
        TextRenderer.DrawText(e.Graphics, Tr("Máy này chưa mở được Direct3D 11 nên không vẽ được sân.\nBạn thử cập nhật Windows và trình điều khiển card màn hình nhé.", "This PC can't start Direct3D 11, so the arena can't be drawn.\nPlease try updating Windows and your graphics driver."), _text, ClientRectangle, Ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    /// <summary>Khung hình vừa vẽ, để kiểm tra.</summary>
    internal Bitmap Snapshot() => _painter!.Snapshot();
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
            LoseCard();
            foreach (var font in (Font[])[_small, _text, _strong, _big]) font.Dispose();
        }
        base.Dispose(disposing);
    }
}
