using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>Trang xếp hạng trong cửa sổ chính. Ai cũng xem được; chỉ khi bấm tham gia thì điểm của mình mới được gửi đi.</summary>
sealed class RankPage : Panel
{
    public static readonly Color Ink = Color.FromArgb(38, 48, 38), Faint = Color.FromArgb(112, 122, 110), Paper = Color.FromArgb(252, 252, 248),
        Track = Color.FromArgb(232, 236, 224), Leaf = Color.FromArgb(62, 146, 84), Mine = Color.FromArgb(222, 240, 214), Notice = Color.FromArgb(222, 92, 86);

    readonly Keeper _keeper;
    readonly Podium _podium = new();
    readonly RankList _list = new();
    readonly RankCard _card = new();
    readonly Label _head, _note;
    readonly Field _name = new() { Hint = Tr("Biệt danh của bạn", "Your nickname") };
    readonly Pill _join, _enter;
    readonly bool _forArena;
    readonly Reloader _refresh;
    readonly BackArrow _back;
    readonly ToolTip _tips = new();
    readonly List<Font> _fonts = [];
    bool _busy;
    List<Ranked> _top = [];
    Ranked? _me;
    RankLook _look = null!;
    RankSheet? _sheet;   // đang xem kỹ một con

    public RankPage(Keeper keeper, Action home, float k, bool forArena)
    {
        (_keeper, _forArena) = (keeper, forArena);
        BackColor = Paper;
        ForeColor = Ink;
        _back = new BackArrow(_podium.Backdrop) { AccessibleName = Tr("Quay lại", "Back") };
        _back.Click += (_, _) => home();
        _tips.SetToolTip(_back, Tr("Quay lại", "Back"));
        _podium.Controls.Add(_back);
        _head = new Label { ForeColor = Ink, UseMnemonic = false };
        _note = new Label { ForeColor = Faint, UseMnemonic = false };
        Pill Add(string text, Color fill, Color ink, Func<Task> click)
        {
            var pill = new Pill { Text = text, Fill = fill, ForeColor = ink };
            pill.Click += async (_, _) => await click();
            return pill;
        }
        _join = Add(Tr("Tham gia", "Join"), Leaf, Color.White, Join);
        _enter = Add(Tr("Đăng nhập", "Sign in"), Leaf, Color.White, () => { _keeper.ShowAccount(Tr("Đăng nhập để lên bảng xếp hạng", "Sign in to join the ranking"), () => _keeper.ShowRanking(_forArena)); return Task.CompletedTask; });
        _refresh = new Reloader(_podium.Backdrop) { AccessibleName = Tr("Tải lại", "Refresh") };
        _refresh.Click += async (_, _) => await Look();
        _tips.SetToolTip(_refresh, Tr("Tải lại", "Refresh"));
        _podium.Controls.Add(_refresh);
        _name.Box.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await Join();
        };
        Controls.AddRange([_podium, _list, _card, _head, _note, _name, _join, _enter]);
        _podium.Picked += Peek;
        _list.Picked += Peek;
        _card.Picked += Peek;
        _name.Box.Text = keeper.RankName;
        Arrange(k);
        Dress();
    }

    public void Arrange(float k)
    {
        Rectangle Box(float x, float y, float w, float h) => new((int)MathF.Round(x * k), (int)MathF.Round(y * k), (int)MathF.Round(w * k), (int)MathF.Round(h * k));
        CloseSheet();
        var old = _fonts.ToArray();
        _fonts.Clear();
        Font Face(string family, float size)
        {
            var font = new Font(family, size * k, GraphicsUnit.Pixel);
            _fonts.Add(font);
            return font;
        }
        var look = _look = new RankLook(k, Face("Segoe UI Semibold", 14), Face("Segoe UI", 12), Face("Segoe UI Semibold", 18));
        SuspendLayout();
        Font = Face("Segoe UI", 13);
        _podium.Bounds = Box(0, 0, 360, 204);
        _podium.Dress(look);
        _back.Bounds = Box(12, 12, 28, 28);
        _refresh.Bounds = Box(320, 12, 28, 28);
        _list.Dress(look);
        _card.Dress(look);
        _head.Font = look.Strong;
        _head.Bounds = Box(14, 366, 332, 22);
        _note.Font = look.Small;
        _name.Font = Face("Segoe UI", 15);
        ResumeLayout();
        foreach (var font in old) font.Dispose();
        _place = Box;
        Place();
    }
    Func<float, float, float, float, Rectangle> _place = null!;

    /// <summary>Hàng dưới cùng khác nhau tuỳ lúc: chưa đăng nhập, chưa tham gia. Tham gia rồi thì không cần nút nào, nhường chỗ cho danh sách; đổi tên thì ở cửa sổ chính.</summary>
    void Place()
    {
        bool joined = _keeper.Ranked;
        _list.Bounds = _place(10, 212, 340, joined ? 192 : 146);
        _card.Bounds = _place(14, 414, 332, 52);
        _note.Bounds = joined ? _place(14, 476, 332, 36) : _place(14, 390, 332, 80);
        _name.Bounds = _place(14, 476, 206, 36);
        _join.Bounds = _place(228, 476, 118, 36);
        _enter.Bounds = _place(100, 476, 160, 36);
    }

    /// <summary>Con lăn ở đâu trong cửa sổ cũng cuộn danh sách.</summary>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _list.Wheel(e);
    }

    /// <summary>Chữ và nút tuỳ theo đã tham gia hay chưa.</summary>
    void Dress()
    {
        bool joined = _keeper.Ranked, outside = !_keeper.SignedIn;
        _head.Text = outside ? Tr("Đăng nhập để đưa rắn lên bảng", "Sign in to put your snake on the board") : _forArena ? Tr("Đặt biệt danh để vào đấu trường", "Pick a nickname to enter the arena") : Tr("Đưa rắn của bạn lên bảng", "Put your snake on the board");
        _head.Visible = !joined;
        _card.Visible = joined;
        _name.Visible = _join.Visible = !outside && !joined;
        _enter.Visible = outside;
        foreach (var b in (Button[])[_join, _enter, _refresh]) b.Enabled = !_busy;
        Place();
    }

    void Say(string text, bool bad = false)
    {
        _note.Text = text;
        _note.ForeColor = bad ? Notice : Faint;
    }

    public async Task Look() => await Do(Tr("Đang tải bảng…", "Loading…"), _keeper.Ranked ? () => _keeper.SendScore(true) : Ranking.Top);
    async Task Join() => await Do(Tr("Đang gửi…", "Sending…"), () => _keeper.JoinRanking(_name.Box.Text), true);

    async Task Do(string doing, Func<Task<Board>> ask, bool named = false)
    {
        if (_busy) return;
        _busy = true;
        Say(doing);
        Dress();
        var board = await ask();
        if (IsDisposed) return; // đã quay về trong lúc chờ
        _busy = false;
        if (named && board.Error == null && _forArena) _keeper.ShowArena(); // tới đây là để vào đấu trường
        Dress();
        if (board.Error != null) { Say(board.Error, true); return; }
        var top = _top = board.Top ?? [];
        _me = _keeper.Ranked ? board.Me : null;
        _podium.Show(top, _keeper.Chosen);
        _list.Rows = top.Skip(3).ToList();
        if (!_keeper.SignedIn) Say(_keeper.HasRow ? Tr("Từ bản này phải có tài khoản mới lên bảng và vào đấu trường được. Rắn, tên và điểm của bạn vẫn còn, đăng nhập là gửi tiếp.", "The ranking and the arena now need an account. Your snake, name and score are still here; just sign in.") : Tr("Phải có tài khoản mới lên bảng và vào đấu trường được. Email không hiện cho người chơi khác.", "The ranking and the arena need an account. Other players never see your email."));
        else if (!_keeper.Ranked) Say(Tr("Đặt biệt danh rồi bấm Tham gia. Ai cũng xem được biệt danh, tuổi, cỡ, số bữa của rắn và nó được thua bao nhiêu ở đấu trường.", "Pick a nickname, then press Join. Everyone can see your snake's nickname, age, size, meals and arena results."));
        else if (board.Me is { } me)
        {
            _card.Row = me with { Me = true };
            // Máy chủ chỉ công nhận dần số giờ nuôi từ trước khi tham gia.
            Say(_keeper.Chosen.State.Hours - me.Hours > 0.2 ? Tr("Giờ nuôi từ trước được cộng dần, vài ngày nữa sẽ đủ.", "Earlier hours are added bit by bit, over a few days.") : Tr("Điểm tự gửi mỗi giờ khi rắn đang chạy.", "Your score is sent every hour while the snake runs."));
        }
    }

    // ------------------------------------------------------------------ xem kỹ một con

    /// <summary>Bấm vào ai thì mở bảng nhỏ kể thêm về con rắn đó.</summary>
    void Peek(Ranked who)
    {
        CloseSheet();
        List<(string, string)> facts = [(Tr("Đã nuôi", "Raised for"), Age(who.Hours)), (Tr("Đã ăn", "Eaten"), Eaten(who.Meals))];
        if (who.Arena is { } arena)
        {
            // Phần đấu trường cho hay lấy tính bằng giờ nuôi, ở đây đổi ra chiều dài.
            double part = who.Length - Growth.LengthAt(who.Reared - arena);
            facts.Add((Tr("Ở đấu trường", "In the arena"), Math.Abs(part) < 0.005 ? Tr("chưa thay đổi", "no change") : (part > 0 ? Tr("dài thêm ", "longer by ") : Tr("ngắn đi ", "shorter by ")) + Growth.Written(Math.Abs(part))));
        }
        if (_top.LastOrDefault(p => p.Rank < who.Rank) is { } above) facts.Add((Tr($"Kém hạng {above.Rank}", $"Behind no. {above.Rank}"), Growth.Written(above.Length - who.Length)));
        if (!who.Me && _me is { } me)
        {
            double more = who.Length - me.Length;
            facts.Add((Tr("So với bạn", "Compared to you"), who.Metres == me.Metres ? Tr("dài bằng nhau", "same length") : (more > 0 ? Tr("dài hơn ", "longer by ") : Tr("ngắn hơn ", "shorter by ")) + Growth.Written(Math.Abs(more))));
        }
        var behind = new Bitmap(Width, Height);
        DrawToBitmap(behind, ClientRectangle);
        _sheet = new RankSheet(_look, behind, who, facts, Podium.Portrait(_look.K * 0.95f, who, _keeper.Chosen)) { Bounds = ClientRectangle };
        _sheet.Closing += CloseSheet;
        Controls.Add(_sheet);
        _sheet.BringToFront();
        _sheet.Take();
    }

    void CloseSheet()
    {
        if (_sheet is not { } sheet) return;
        _sheet = null;
        Select();
        sheet.Dispose();
    }

    public static string Eaten(int meals) => Tr($"{meals} bữa", Some(meals, "meal"));
    public static string Age(double hours) => hours >= 1 ? Tr($"{(int)hours} giờ {(int)(hours * 60) % 60}p", $"{(int)hours}h {(int)(hours * 60) % 60}m") : Tr($"{(int)(hours * 60)} phút", $"{(int)(hours * 60)} min");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            foreach (var font in _fonts) font.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Tỉ lệ màn hình và các cỡ chữ dùng chung trong bảng.</summary>
sealed record RankLook(float K, Font Strong, Font Small, Font Big)
{
    public const TextFormatFlags Left = TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsTranslateTransform,
        Right = Left | TextFormatFlags.Right, Middle = Left | TextFormatFlags.HorizontalCenter;
    public int Px(float x) => (int)MathF.Round(x * K);

    /// <summary>Một dòng: hạng trong vòng tròn, tên, chiều dài bên phải.</summary>
    public void Row(Graphics g, Rectangle r, Ranked who)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Pill.FillRound(g, new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), Px(12), who.Me ? RankPage.Mine : Color.FromArgb(243, 245, 237));
        string rank = who.Rank is { } n ? $"{n}" : "1000+";
        int badge = Px(who.Rank is null ? 44 : 30), y = r.Y + (r.Height - Px(30)) / 2;
        var spot = new Rectangle(r.X + Px(10), y, badge, Px(30));
        Pill.FillRound(g, spot, Px(15), who.Rank switch { 1 => Podium.Medals[0], 2 => Podium.Medals[1], 3 => Podium.Medals[2], _ => who.Me ? RankPage.Leaf : Color.White });
        TextRenderer.DrawText(g, rank, Small, spot, who.Me && who.Rank is not <= 3 ? Color.White : RankPage.Ink, Middle | TextFormatFlags.NoPadding);
        int x = spot.Right + Px(8), wide = Px(74), end = r.Right - Px(10) - wide;
        TextRenderer.DrawText(g, who.Name, Strong, new Rectangle(x, r.Y, end - x, r.Height), RankPage.Ink, Left);
        TextRenderer.DrawText(g, who.Metres, Strong, new Rectangle(end, r.Y, wide, r.Height), who.Me ? RankPage.Leaf : RankPage.Ink, Right);
    }
}

/// <summary>Bục ba hạng đầu trên đồi cỏ, mỗi hạng có một con rắn khoanh ở trên.</summary>
sealed class Podium : Control
{
    public static readonly Color[] Medals = [Color.FromArgb(250, 206, 92), Color.FromArgb(212, 219, 224), Color.FromArgb(232, 178, 132)];
    static readonly (int Place, float X)[] Steps = [(1, 14), (0, 126), (2, 238)]; // thứ tự đứng: nhì, nhất, ba
    static readonly float[] Tops = [102, 120, 133];                             // bục của từng hạng cao tới đâu
    const float Wide = 108;

    RankLook _look = null!;
    List<Ranked>? _top;
    readonly Bitmap?[] _snakes = new Bitmap?[3];
    readonly PointF[] _feet = new PointF[3]; // điểm giữa chân con rắn trong ảnh của nó
    PetWindow? _mine;
    /// <summary>Vừa bấm vào ai.</summary>
    public event Action<Ranked>? Picked;

    public Podium()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        TabStop = false;
    }

    public void Dress(RankLook look)
    {
        _look = look;
        Portraits();
    }

    public void Show(List<Ranked> top, PetWindow mine)
    {
        (_top, _mine) = (top.Take(3).ToList(), mine);
        AccessibleName = string.Join("; ", _top.Select(p => Tr($"Hạng {p.Rank}: {p.Name}, dài {p.Metres}", $"No. {p.Rank}: {p.Name}, {p.Metres} long")));
        Portraits();
    }

    /// <summary>Ai đứng ở chỗ này, tính cả con rắn trên bục.</summary>
    Ranked? At(Point p)
    {
        foreach (var (place, x) in Steps)
            if (place < _top?.Count && p.X >= x * _look.K && p.X < (x + Wide) * _look.K && p.Y >= (Tops[Math.Clamp((_top[place].Rank ?? 3) - 1, 0, 2)] - 60) * _look.K) return _top[place];
        return null;
    }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = At(e.Location) == null ? Cursors.Default : Cursors.Hand; }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && At(e.Location) is { } who) Picked?.Invoke(who);
    }

    /// <summary>Vẽ sẵn rắn cho từng bậc: của mình thì đúng màu và vân đang mặc, của người khác thì màu gốc.</summary>
    void Portraits()
    {
        for (int i = 0; i < 3; i++) { _snakes[i]?.Dispose(); _snakes[i] = null; }
        if (_top is { Count: > 0 })
        {
            for (int i = 0; i < _top.Count; i++)
            {
                (_snakes[i], _feet[i]) = Portrait(_look.K * 0.74f, _top[i], _mine!);
                if (i != 1) continue;
                _snakes[i]!.RotateFlip(RotateFlipType.RotateNoneFlipX); // con bên trái quay mặt vào giữa, đầu khỏi chạm nút quay lại
                _feet[i].X = _snakes[i]!.Width - _feet[i].X;
            }
        }
        Invalidate(true);
    }

    /// <summary>Chân dung một con rắn, và điểm giữa chân nó trong ảnh.</summary>
    public static (Bitmap Picture, PointF Foot) Portrait(float scale, Ranked who, PetWindow mine)
    {
        using var painter = new SnakePainter();
        using var canvas = new Canvas();
        var model = Scene.Pose(scale);
        (painter.Paintjob, painter.Pattern) = (who.Me ? mine.Paintjob : null, who.Me ? mine.State.Pattern : Pattern.Diamond);
        model.Grow(1, (float)who.Size);
        var box = SnakePainter.Bounds(model);
        for (int n = 0; n < 12; n++) painter.Paint(canvas, model, box); // hướng đầu được làm mượt qua vài khung
        float left = float.MaxValue, right = float.MinValue;
        foreach (var p in model.Nodes) { left = Math.Min(left, p.X); right = Math.Max(right, p.X); }
        var picture = canvas.Bitmap.Clone(new Rectangle(0, 0, box.Width, box.Height), canvas.Bitmap.PixelFormat);
        var foot = new PointF((left + right) / 2 - box.X, 2000 - box.Y);
        return who.Rank == 1 ? Crown(picture, foot, model.Radius) : (picture, foot);
    }

    /// <summary>Đội vương miện cho con hạng nhất. Ảnh được nối cao thêm để có chỗ; r là nửa bề dày thân.</summary>
    static (Bitmap, PointF) Crown(Bitmap snake, PointF foot, float r)
    {
        // Đỉnh đầu là hàng trên cùng có hình, giữa đầu là giữa mấy hàng ngay dưới đó.
        int top = 0, left = snake.Width, right = 0;
        while (top < snake.Height - 1 && !Enumerable.Range(0, snake.Width).Any(x => snake.GetPixel(x, top).A > 128)) top++;
        for (int y = top; y < Math.Min(snake.Height, top + r); y++)
            for (int x = 0; x < snake.Width; x++)
                if (snake.GetPixel(x, y).A > 128) (left, right) = (Math.Min(left, x), Math.Max(right, x));
        float middle = (left + right + 1) / 2f;
        r *= 1.6f; // từ đây r là cỡ của vương miện
        float half = r * 1.25f, tall = r * 1.7f;
        int more = Math.Max(0, (int)MathF.Ceiling(tall + r * 0.6f) - top);
        var picture = new Bitmap(snake.Width, snake.Height + more, snake.PixelFormat);
        using (snake)
        using (var g = Graphics.FromImage(picture))
        {
            g.DrawImageUnscaled(snake, 0, more);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(middle, top + more + r * 0.21f); // ấn xuống trán một chút cho khỏi lơ lửng
            using var line = new Pen(Color.FromArgb(120, 74, 16), Math.Max(1, r * 0.16f)) { LineJoin = LineJoin.Round };
            using var gold = new SolidBrush(Color.FromArgb(255, 200, 56));
            using var shine = new SolidBrush(Color.FromArgb(255, 232, 140));
            using var gem = new SolidBrush(Color.FromArgb(222, 62, 72));
            PointF[] rim = [new(-half * 0.86f, 0), new(-half, -tall * 0.72f), new(-half * 0.46f, -tall * 0.36f), new(0, -tall * 0.9f), new(half * 0.46f, -tall * 0.36f), new(half, -tall * 0.72f), new(half * 0.86f, 0)];
            g.FillPolygon(gold, rim);
            g.FillRectangle(shine, -half * 0.84f, -tall * 0.2f, half * 1.68f, tall * 0.09f);
            g.DrawPolygon(line, rim);
            void Ball(Brush brush, float x, float y, float size)
            {
                g.FillEllipse(brush, x - size, y - size, 2 * size, 2 * size);
                g.DrawEllipse(line, x - size, y - size, 2 * size, 2 * size);
            }
            Ball(shine, rim[1].X, rim[1].Y, r * 0.2f);
            Ball(gem, rim[3].X, rim[3].Y, r * 0.25f);
            Ball(shine, rim[5].X, rim[5].Y, r * 0.2f);
        }
        return (picture, new PointF(foot.X, foot.Y + more));
    }

    /// <summary>Trời và đồi, cũng là nền phía sau nút tải lại.</summary>
    public void Backdrop(Graphics g)
    {
        float k = _look.K;
        using (var sky = new LinearGradientBrush(new RectangleF(0, -1, Width, Height + 2), Color.FromArgb(176, 220, 236), Color.FromArgb(238, 246, 222), LinearGradientMode.Vertical)) g.FillRectangle(sky, 0, 0, Width, Height);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        void Blob(Color color, float x, float y, float w, float h)
        {
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush, x * k, y * k, w * k, h * k);
        }
        var cloud = Color.FromArgb(150, 255, 255, 255);
        foreach (var (x, y, s) in ((float, float, float)[])[(52, 24, 1), (262, 38, 0.8f)])
        {
            using var puff = new GraphicsPath { FillMode = FillMode.Winding };
            puff.AddEllipse(x * k, (y + 8 * s) * k, 30 * s * k, 14 * s * k);
            puff.AddEllipse((x + 12 * s) * k, y * k, 26 * s * k, 22 * s * k);
            puff.AddEllipse((x + 28 * s) * k, (y + 7 * s) * k, 28 * s * k, 15 * s * k);
            using var brush = new SolidBrush(cloud);
            g.FillPath(brush, puff);
        }
        Blob(Color.FromArgb(190, 222, 156), -90, 140, 300, 160);
        Blob(Color.FromArgb(178, 214, 142), 190, 146, 320, 160);
        Blob(Color.FromArgb(146, 194, 106), -60, 170, 520, 160);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float k = _look.K;
        int Px(float x) => _look.Px(x);
        Backdrop(g);
        foreach (var (place, x) in Steps)
        {
            var who = place < _top?.Count ? _top[place] : null;
            // Đồng hạng thì bục cao bằng nhau và cùng màu huy chương.
            int step = Math.Clamp((who?.Rank ?? place + 1) - 1, 0, 2);
            float top = Tops[step];
            var block = new RectangleF(x * k, top * k, Wide * k - 1, Height - top * k + 20 * k); // chân bục nằm ngoài khung nên chỉ thấy hai góc trên bo tròn
            var medal = Medals[step];
            var body = who == null ? Color.FromArgb(150, MainWindow.Mix(medal, Color.White, 0.6f)) : MainWindow.Mix(medal, Color.White, 0.35f);
            Pill.FillRound(g, block, 10 * k, body);
            if (who != null) Pill.FillRound(g, block with { Height = 9 * k }, 4 * k, medal);
            if (who?.Me == true)
            {
                using var ring = new Pen(RankPage.Leaf, 2.5f * k);
                using var path = Pill.Round(block, 10 * k);
                g.DrawPath(ring, path);
            }
            var room = new Rectangle((int)block.X + Px(4), (int)block.Y, (int)block.Width - Px(8), 0);
            Rectangle Line(float y, float h) => new(room.X, room.Y + Px(y), room.Width, Px(h));
            if (_snakes[place] is { } snake && who != null)
            {
                using (var shade = new SolidBrush(Color.FromArgb(50, 60, 40, 10))) g.FillEllipse(shade, block.X + block.Width / 2 - 28 * k, block.Y - 1 * k, 56 * k, 7 * k);
                g.DrawImage(snake, new Rectangle((int)(block.X + block.Width / 2 - _feet[place].X), (int)(block.Y + 4 * k - _feet[place].Y), snake.Width, snake.Height), 0, 0, snake.Width, snake.Height, GraphicsUnit.Pixel);
            }
            float down = (Height / k - top - 60) / 2 + 4; // chữ nằm giữa phần bục nhìn thấy
            TextRenderer.DrawText(g, $"{who?.Rank ?? place + 1}", _look.Big, Line(down, 24), who == null ? RankPage.Faint : RankPage.Ink, RankLook.Middle);
            TextRenderer.DrawText(g, who?.Name ?? Tr("Còn trống", "Empty"), who == null ? _look.Small : _look.Strong, Line(down + 23, 19), who == null ? RankPage.Faint : RankPage.Ink, RankLook.Middle | TextFormatFlags.NoPadding);
            if (who != null) TextRenderer.DrawText(g, who.Metres, _look.Small, Line(down + 41, 16), RankPage.Ink, RankLook.Middle);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var s in _snakes) s?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Từ hạng tư trở đi.</summary>
sealed class RankList : Roll
{
    List<Ranked>? _rows;

    public RankList() => AccessibleName = Tr("Các hạng tiếp theo", "Next places");

    protected override int Count => _rows?.Count ?? 0;
    protected override string Empty => _rows == null ? "" : Tr("Chưa có ai từ hạng tư trở đi.\nRủ bạn bè nuôi rắn cùng nhé!", "Nobody in fourth place or below yet.\nInvite your friends to raise a snake!");
    protected override void Row(Graphics g, Rectangle r, int i) => Look.Row(g, r, _rows![i]);
    protected override float Tall => 42;
    protected override bool Pickable => true;
    protected override void Pick(int i) => Picked?.Invoke(_rows![i]);
    /// <summary>Vừa bấm vào ai.</summary>
    public event Action<Ranked>? Picked;

    public List<Ranked> Rows
    {
        set
        {
            _rows = value;
            AccessibleDescription = string.Join("; ", value.Select(p => Tr($"Hạng {p.Rank}: {p.Name}, dài {p.Metres}", $"No. {p.Rank}: {p.Name}, {p.Metres} long")));
            Refill();
        }
    }
}

/// <summary>Danh sách các hàng cao bằng nhau, cuộn bằng con lăn, kéo thanh bên phải hoặc phím mũi tên.</summary>
abstract class Roll : Control
{
    RankLook _look = null!;
    float _at;          // đang cuộn xuống bao nhiêu điểm ảnh
    float _grab = -1;   // đang kéo thanh cuộn: chuột cách đầu thanh bao xa

    protected Roll()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
    }

    protected RankLook Look => _look;
    protected abstract int Count { get; }
    /// <summary>Câu hiện ra khi chưa có hàng nào.</summary>
    protected abstract string Empty { get; }
    protected abstract void Row(Graphics g, Rectangle r, int i);
    protected virtual void Dressed() { }
    /// <summary>Mỗi hàng cao bao nhiêu, kể cả khe bên dưới.</summary>
    protected virtual float Tall => 50;
    /// <summary>Bấm vào hàng có chuyện gì không.</summary>
    protected virtual bool Pickable => false;
    protected virtual void Pick(int i) { }

    protected void Refill()
    {
        TabStop = Most > 0;
        Scroll(_at);
    }

    public void Dress(RankLook look)
    {
        _at *= _look == null ? 1 : look.K / _look.K;
        _look = look;
        Dressed();
        Scroll(_at);
    }

    int Step => _look.Px(Tall);
    float Most => Math.Max(0, Count * Step - _look.Px(6) - Height);

    void Scroll(float to)
    {
        _at = Math.Clamp(to, 0, Most);
        Invalidate();
    }

    RectangleF Thumb
    {
        get
        {
            float all = Most + Height, tall = Math.Max(_look.Px(28), Height * Height / all);
            return new RectangleF(Width - _look.Px(7), (Height - tall) * (Most > 0 ? _at / Most : 0), _look.Px(5), tall);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Wheel(e);
    }

    public void Wheel(MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs once) once.Handled = true; // không thì cửa sổ mẹ nhận lại và cuộn hai lần
        Scroll(_at - e.Delta / 120f * Step);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (Most <= 0 || e.Button != MouseButtons.Left || e.X < Width - _look.Px(14)) return;
        var thumb = Thumb;
        _grab = e.Y >= thumb.Top && e.Y <= thumb.Bottom ? e.Y - thumb.Top : thumb.Height / 2;
        Drag(e.Y);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grab >= 0) Drag(e.Y);
        else if (Pickable) Cursor = At(e.Location) < 0 ? Cursors.Default : Cursors.Hand;
    }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (Pickable && _grab < 0 && e.Button == MouseButtons.Left && At(e.Location) is >= 0 and var i) Pick(i);
    }
    /// <summary>Chỗ này là hàng thứ mấy, không trúng hàng nào thì -1.</summary>
    int At(Point p)
    {
        int i = (int)((p.Y + _at) / Step);
        return i < Count && p.Y + _at - i * Step < Step - _look.Px(6) && p.X >= _look.Px(4) && p.X < Width - _look.Px(12) ? i : -1;
    }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _grab = -1; Invalidate(); }
    void Drag(float y) => Scroll((y - _grab) / Math.Max(1, Height - Thumb.Height) * Most);

    protected override bool IsInputKey(Keys key) => key is Keys.Up or Keys.Down || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        float? to = e.KeyCode switch { Keys.Up => _at - Step, Keys.Down => _at + Step, Keys.PageUp => _at - Height, Keys.PageDown => _at + Height, Keys.Home => 0, Keys.End => Most, _ => null };
        if (to is { } y) Scroll(y);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(RankPage.Paper);
        if (Count == 0)
        {
            TextRenderer.DrawText(g, Empty, _look.Small, ClientRectangle, RankPage.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        int gap = _look.Px(6), wide = Width - _look.Px(12);
        for (int i = (int)(_at / Step); i < Count; i++)
        {
            int y = (int)MathF.Round(i * Step - _at);
            if (y > Height) break;
            Row(g, new Rectangle(_look.Px(4), y, wide - _look.Px(4), Step - gap), i);
        }
        if (Most > 0) Pill.FillRound(g, Thumb, _look.Px(5) / 2f, _grab >= 0 ? RankPage.Faint : Color.FromArgb(200, 206, 192));
    }
}

/// <summary>Thẻ của chính mình, luôn hiện dù đang ở hạng nào.</summary>
sealed class RankCard : Control
{
    RankLook _look = null!;
    Ranked? _row;
    /// <summary>Vừa bấm vào thẻ.</summary>
    public event Action<Ranked>? Picked;
    public RankCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && _row != null) Picked?.Invoke(_row);
    }
    public Ranked Row { set { _row = value; AccessibleName = Tr($"Bạn: hạng {value.Rank?.ToString() ?? "ngoài 1000"}, dài {value.Metres}", $"You: no. {value.Rank?.ToString() ?? "below 1000"}, {value.Metres} long"); Invalidate(); } }
    public void Dress(RankLook look) { _look = look; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(RankPage.Paper);
        if (_row != null) _look.Row(e.Graphics, ClientRectangle, _row);
    }
}

/// <summary>
/// Bảng nhỏ nổi lên trên trang xếp hạng, kể thêm về một con rắn. Bấm ra ngoài, nút đóng hay phím Esc thì tắt.
/// Nó phủ kín trang, nền là ảnh chụp của chính trang đó được làm tối đi.
/// </summary>
sealed class RankSheet : Control
{
    readonly RankLook _look;
    readonly Bitmap _behind, _snake;
    readonly PointF _foot;
    readonly Ranked _who;
    readonly List<(string Name, string Value)> _facts;
    readonly Cross _close;
    readonly Rectangle _box;

    public event Action? Closing;

    public RankSheet(RankLook look, Bitmap behind, Ranked who, List<(string, string)> facts, (Bitmap Picture, PointF Foot) snake)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        (_look, _behind, _who, _facts, (_snake, _foot)) = (look, behind, who, facts, snake);
        using (var g = Graphics.FromImage(behind))
        using (var dark = new SolidBrush(Color.FromArgb(120, 24, 34, 24))) g.FillRectangle(dark, 0, 0, behind.Width, behind.Height);
        int wide = look.Px(288), tall = look.Px(Head + 12 + facts.Count * Line);
        _box = new Rectangle((behind.Width - wide) / 2, (behind.Height - tall) / 2, wide, tall);
        AccessibleRole = AccessibleRole.Dialog;
        AccessibleName = Tr($"{who.Name}, {Place}, dài {who.Metres}; ", $"{who.Name}, {Place}, {who.Metres} long; ") + string.Join("; ", facts.Select(f => $"{f.Item1}: {f.Item2}"));
        _close = new Cross(Sky) { AccessibleName = Tr("Đóng", "Close"), Bounds = new Rectangle(_box.Right - look.Px(38), _box.Y + look.Px(10), look.Px(28), look.Px(28)) };
        _close.Click += (_, _) => Closing?.Invoke();
        Controls.Add(_close);
    }

    const int Head = 178, Line = 30; // phần trên có con rắn, tên và chiều dài; mỗi dòng bên dưới
    string Place => _who.Rank is { } n ? Tr($"Hạng {n}", $"No. {n}") : Tr("Ngoài hạng 1000", "Below no. 1000");

    public void Take() => _close.Select();

    protected override bool ProcessDialogKey(Keys key)
    {
        if (key == Keys.Escape) { Closing?.Invoke(); return true; }
        return (key & Keys.KeyCode) == Keys.Tab || base.ProcessDialogKey(key); // không cho nhảy xuống các nút bên dưới
    }
    protected override void OnMouseWheel(MouseEventArgs e) { if (e is HandledMouseEventArgs once) once.Handled = true; }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (!_box.Contains(e.Location)) Closing?.Invoke();
    }

    /// <summary>Phần trời ở nửa trên, cũng là nền sau nút đóng.</summary>
    void Sky(Graphics g)
    {
        var top = new Rectangle(_box.X, _box.Y, _box.Width, _look.Px(112));
        using var sky = new LinearGradientBrush(new Rectangle(top.X, top.Y - 1, top.Width, top.Height + 2), Color.FromArgb(176, 220, 236), Color.FromArgb(238, 246, 222), LinearGradientMode.Vertical);
        g.FillRectangle(sky, top);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var hill = new SolidBrush(Color.FromArgb(146, 194, 106));
        g.FillEllipse(hill, top.X - _look.Px(30), top.Bottom - _look.Px(20), top.Width + _look.Px(60), _look.Px(60));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImageUnscaled(_behind, 0, 0);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int Px(float x) => _look.Px(x);
        Pill.FillRound(g, _box, Px(16), RankPage.Paper);
        using (var round = Pill.Round(_box, Px(16)))
        {
            var before = g.Save();
            g.SetClip(round);
            g.IntersectClip(new Rectangle(_box.X, _box.Y, _box.Width, Px(112)));
            Sky(g);
            g.Restore(before);
        }
        g.DrawImage(_snake, new Rectangle((int)(_box.X + _box.Width / 2f - _foot.X), (int)(_box.Y + Px(108) - _foot.Y), _snake.Width, _snake.Height), 0, 0, _snake.Width, _snake.Height, GraphicsUnit.Pixel);
        Rectangle Row(float y, float h) => new(_box.X + Px(16), _box.Y + Px(y), _box.Width - Px(32), Px(h));
        TextRenderer.DrawText(g, _who.Name, _look.Big, Row(118, 28), RankPage.Ink, RankLook.Middle);
        TextRenderer.DrawText(g, Tr($"{Place} · Dài {_who.Metres}", $"{Place} · {_who.Metres} long"), _look.Strong, Row(146, 22), RankPage.Leaf, RankLook.Middle);
        using var line = new Pen(RankPage.Track, Math.Max(1, _look.K));
        for (int i = 0; i < _facts.Count; i++)
        {
            var at = Row(Head + i * Line, Line);
            g.DrawLine(line, at.X, at.Y, at.Right, at.Y);
            TextRenderer.DrawText(g, _facts[i].Name, _look.Small, at, RankPage.Faint, RankLook.Left);
            TextRenderer.DrawText(g, _facts[i].Value, _look.Strong, at, RankPage.Ink, RankLook.Right);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _behind.Dispose(); _snake.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Nút đóng: dấu nhân.</summary>
sealed class Cross(Action<Graphics> behind) : RoundIcon(behind)
{
    protected override void Draw(Graphics g, Brush brush, Pen line)
    {
        g.DrawLine(line, 0.35f, 0.35f, 0.65f, 0.65f);
        g.DrawLine(line, 0.65f, 0.35f, 0.35f, 0.65f);
    }
}

/// <summary>Ô gõ chữ có viền bo tròn.</summary>
sealed class Field : Control
{
    public TextBox Box { get; } = new() { BorderStyle = BorderStyle.None, MaxLength = 32, BackColor = Color.White, ForeColor = RankPage.Ink };

    public Field()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        Cursor = Cursors.IBeam;
        Controls.Add(Box);
        Box.HandleCreated += (_, _) => Suggest();
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
    }

    /// <summary>Vẽ phần nền sau bốn góc bo; không có thì là nền giấy.</summary>
    public Action<Graphics>? Behind { get; init; }

    string _hint = "";
    /// <summary>Chữ mờ cho biết ô này để gõ gì; vẫn hiện khi con trỏ đã ở trong ô, tới lúc gõ mới mất.</summary>
    public string Hint { set { if (_hint == value) return; Box.AccessibleName = _hint = value; if (Box.IsHandleCreated) Suggest(); } }
    void Suggest() => SendMessage(Box.Handle, 0x1501, 1, _hint); // EM_SETCUEBANNER
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint SendMessage(nint window, int message, nint w, string l);

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Box.Focus(); }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int side = Height * 2 / 5;
        Box.SetBounds(side, (Height - Box.PreferredHeight) / 2, Math.Max(1, Width - 2 * side), Box.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (Behind == null) g.Clear(RankPage.Paper);
        else
        {
            g.TranslateTransform(-Left, -Top);
            Behind(g);
            g.ResetTransform();
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float line = Height / (Box.Focused ? 18f : 26f);
        var r = new RectangleF(line / 2, line / 2, Width - line - 1, Height - line - 1);
        Pill.FillRound(g, r, r.Height / 2, Color.White);
        using var pen = new Pen(Box.Focused ? RankPage.Leaf : Color.FromArgb(196, 204, 188), line);
        using var path = Pill.Round(r, r.Height / 2);
        g.DrawPath(pen, path);
    }
}

/// <summary>Nút quay về màn hình chính: mũi tên chỉ sang trái.</summary>
sealed class BackArrow(Action<Graphics> behind) : RoundIcon(behind)
{
    protected override void Draw(Graphics g, Brush brush, Pen line)
    {
        g.DrawLine(line, 0.3f, 0.5f, 0.7f, 0.5f);
        g.DrawLines(line, (PointF[])[new(0.46f, 0.33f), new(0.29f, 0.5f), new(0.46f, 0.67f)]);
    }
}
