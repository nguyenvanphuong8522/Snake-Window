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
    readonly Field _name = new() { Hint = "Biệt danh của bạn" };
    readonly Pill _join, _rename, _leave, _cancel;
    readonly Reloader _refresh;
    readonly BackArrow _back;
    readonly ToolTip _tips = new();
    readonly List<Font> _fonts = [];
    bool _busy, _naming; // _naming: đã tham gia và đang gõ tên mới

    public RankPage(Keeper keeper, Action home, float k, bool forArena)
    {
        _keeper = keeper;
        BackColor = Paper;
        ForeColor = Ink;
        _back = new BackArrow(_podium.Backdrop) { AccessibleName = "Quay lại" };
        _back.Click += (_, _) => home();
        _tips.SetToolTip(_back, "Quay lại");
        _podium.Controls.Add(_back);
        _head = new Label { Text = forArena ? "Đặt biệt danh để vào đấu trường" : "Đưa rắn của bạn lên bảng", ForeColor = Ink, UseMnemonic = false };
        _note = new Label { ForeColor = Faint, UseMnemonic = false };
        Pill Add(string text, Color fill, Color ink, Func<Task> click)
        {
            var pill = new Pill { Text = text, Fill = fill, ForeColor = ink };
            pill.Click += async (_, _) => await click();
            return pill;
        }
        _join = Add("Tham gia", Leaf, Color.White, Join);
        _rename = Add("Đổi tên", Track, Ink, () => { Naming(true); return Task.CompletedTask; });
        _leave = Add("Rời bảng", Track, Ink, Quit);
        _cancel = Add("Huỷ", Track, Ink, () => { Naming(false); return Task.CompletedTask; });
        _refresh = new Reloader(_podium.Backdrop) { AccessibleName = "Tải lại" };
        _refresh.Click += async (_, _) => await Look();
        _tips.SetToolTip(_refresh, "Tải lại");
        _podium.Controls.Add(_refresh);
        _name.Box.KeyDown += async (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Escape)) return;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Enter) await Join();
            else if (_naming) Naming(false);
        };
        Controls.AddRange([_podium, _list, _card, _head, _note, _name, _join, _rename, _leave, _cancel]);
        _name.Box.Text = keeper.RankName;
        Arrange(k);
        Dress();
    }

    public void Arrange(float k)
    {
        Rectangle Box(float x, float y, float w, float h) => new((int)MathF.Round(x * k), (int)MathF.Round(y * k), (int)MathF.Round(w * k), (int)MathF.Round(h * k));
        var old = _fonts.ToArray();
        _fonts.Clear();
        Font Face(string family, float size)
        {
            var font = new Font(family, size * k, GraphicsUnit.Pixel);
            _fonts.Add(font);
            return font;
        }
        var look = new RankLook(k, Face("Segoe UI Semibold", 14), Face("Segoe UI", 12), Face("Segoe UI Semibold", 18));
        SuspendLayout();
        Font = Face("Segoe UI", 13);
        _podium.Bounds = Box(0, 0, 360, 204);
        _podium.Dress(look);
        _back.Bounds = Box(12, 12, 28, 28);
        _refresh.Bounds = Box(320, 12, 28, 28);
        _list.Bounds = Box(10, 212, 340, 146);
        _list.Dress(look);
        _card.Bounds = Box(14, 368, 332, 52);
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

    /// <summary>Hàng dưới cùng khác nhau tuỳ lúc: chưa tham gia, đã tham gia, đang đổi tên.</summary>
    void Place()
    {
        bool joined = _keeper.Ranked;
        _note.Bounds = joined ? _place(14, 428, 332, 36) : _place(14, 390, 332, 80);
        _name.Bounds = _place(14, 476, _naming ? 156 : 206, 36);
        _join.Bounds = _naming ? _place(178, 476, 80, 36) : _place(228, 476, 118, 36);
        _cancel.Bounds = _place(266, 476, 80, 36);
        _rename.Bounds = _place(72, 476, 104, 36);
        _leave.Bounds = _place(184, 476, 104, 36);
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
        bool joined = _keeper.Ranked;
        if (!joined) _naming = false;
        _join.Text = _naming ? "Lưu" : "Tham gia";
        _head.Visible = !joined;
        _card.Visible = joined;
        _name.Visible = _join.Visible = !joined || _naming;
        _cancel.Visible = _naming;
        _rename.Visible = _leave.Visible = joined && !_naming;
        foreach (var b in (Button[])[_join, _rename, _leave, _cancel, _refresh]) b.Enabled = !_busy;
        Place();
    }

    void Naming(bool on)
    {
        _naming = on;
        _name.Box.Text = _keeper.RankName;
        Dress();
        if (!on) return;
        _name.Box.Focus();
        _name.Box.SelectAll();
    }

    void Say(string text, bool bad = false)
    {
        _note.Text = text;
        _note.ForeColor = bad ? Notice : Faint;
    }

    public async Task Look() => await Do("Đang tải bảng…", _keeper.Ranked ? () => _keeper.SendScore(true) : Ranking.Top);
    async Task Join() => await Do("Đang gửi…", () => _keeper.JoinRanking(_name.Box.Text), true);

    async Task Quit()
    {
        if (MessageBox.Show(FindForm(), "Tên và điểm của bạn sẽ bị xoá khỏi bảng xếp hạng. Con rắn vẫn giữ nguyên.", "Rời bảng xếp hạng", MessageBoxButtons.OKCancel, MessageBoxIcon.None, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        await Do("Đang rời bảng…", _keeper.LeaveRanking);
    }

    async Task Do(string doing, Func<Task<Board>> ask, bool named = false)
    {
        if (_busy) return;
        _busy = true;
        Say(doing);
        Dress();
        var board = await ask();
        if (IsDisposed) return; // đã quay về trong lúc chờ
        _busy = false;
        if (named && board.Error == null) _naming = false;
        Dress();
        if (board.Error != null) { Say(board.Error, true); return; }
        var top = board.Top ?? [];
        _podium.Show(top, _keeper.Chosen);
        _list.Rows = top.Skip(3).ToList();
        if (!_keeper.Ranked) Say("Đặt biệt danh rồi bấm Tham gia. Chỉ biệt danh, tuổi, cỡ và số bữa của rắn được gửi lên mạng, ai cũng xem được. Muốn rời lúc nào cũng được.");
        else if (board.Me is { } me)
        {
            _card.Row = me with { Me = true };
            // Máy chủ chỉ công nhận dần số giờ nuôi từ trước khi tham gia.
            Say(_keeper.Chosen.State.Hours - me.Hours > 0.2 ? "Giờ nuôi từ trước được cộng dần, vài ngày nữa sẽ đủ." : "Điểm tự gửi mỗi giờ khi rắn đang chạy.");
        }
    }

    public static string Age(double hours) => hours >= 1 ? $"{(int)hours} giờ {(int)(hours * 60) % 60}p" : $"{(int)(hours * 60)} phút";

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

    /// <summary>Một dòng: hạng trong vòng tròn, tên, cỡ và số bữa ở dưới, tuổi bên phải.</summary>
    public void Row(Graphics g, Rectangle r, Ranked who)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Pill.FillRound(g, new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), Px(12), who.Me ? RankPage.Mine : Color.FromArgb(243, 245, 237));
        string rank = who.Rank is { } n ? $"{n}" : "1000+";
        int badge = Px(who.Rank is null ? 44 : 30), y = r.Y + (r.Height - Px(30)) / 2;
        var spot = new Rectangle(r.X + Px(10), y, badge, Px(30));
        Pill.FillRound(g, spot, Px(15), who.Rank switch { 1 => Podium.Medals[0], 2 => Podium.Medals[1], 3 => Podium.Medals[2], _ => who.Me ? RankPage.Leaf : Color.White });
        TextRenderer.DrawText(g, rank, Small, spot, who.Me && who.Rank is not <= 3 ? Color.White : RankPage.Ink, Middle | TextFormatFlags.NoPadding);
        int x = spot.Right + Px(8), age = Px(104), end = r.Right - Px(10) - age, half = r.Height / 2;
        TextRenderer.DrawText(g, who.Name, Strong, new Rectangle(x, r.Y + Px(3), end - x, half), RankPage.Ink, Left);
        TextRenderer.DrawText(g, $"Dài {Growth.Metres(who.Size)} · {who.Meals} bữa", Small, new Rectangle(x, r.Y + half - Px(1), end - x, half - Px(3)), RankPage.Faint, Left);
        TextRenderer.DrawText(g, RankPage.Age(who.Hours), Strong, new Rectangle(end, r.Y, age, r.Height), who.Me ? RankPage.Leaf : RankPage.Ink, Right);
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
        AccessibleName = string.Join("; ", _top.Select(p => $"Hạng {p.Rank}: {p.Name}, {RankPage.Age(p.Hours)}"));
        Portraits();
    }

    /// <summary>Vẽ sẵn rắn cho từng bậc: của mình thì đúng màu và vân đang mặc, của người khác thì màu gốc.</summary>
    void Portraits()
    {
        for (int i = 0; i < 3; i++) { _snakes[i]?.Dispose(); _snakes[i] = null; }
        if (_top is { Count: > 0 })
        {
            using var painter = new SnakePainter();
            using var canvas = new Canvas();
            var model = Scene.Pose(_look.K * 0.74f);
            for (int i = 0; i < _top.Count; i++)
            {
                bool me = _top[i].Me;
                (painter.Paintjob, painter.Pattern) = (me ? _mine!.Paintjob : null, me ? _mine!.State.Pattern : Pattern.Diamond);
                model.Grow(1, (float)_top[i].Size);
                var box = SnakePainter.Bounds(model);
                for (int n = 0; n < 12; n++) painter.Paint(canvas, model, box); // hướng đầu được làm mượt qua vài khung
                float left = float.MaxValue, right = float.MinValue;
                foreach (var p in model.Nodes) { left = Math.Min(left, p.X); right = Math.Max(right, p.X); }
                _feet[i] = new PointF((left + right) / 2 - box.X, 2000 - box.Y);
                _snakes[i] = canvas.Bitmap.Clone(new Rectangle(0, 0, box.Width, box.Height), canvas.Bitmap.PixelFormat);
                if (i != 1) continue;
                _snakes[i]!.RotateFlip(RotateFlipType.RotateNoneFlipX); // con bên trái quay mặt vào giữa, đầu khỏi chạm nút quay lại
                _feet[i].X = box.Width - _feet[i].X;
            }
        }
        Invalidate(true);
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
            TextRenderer.DrawText(g, who?.Name ?? "Còn trống", who == null ? _look.Small : _look.Strong, Line(down + 23, 19), who == null ? RankPage.Faint : RankPage.Ink, RankLook.Middle | TextFormatFlags.NoPadding);
            if (who != null) TextRenderer.DrawText(g, RankPage.Age(who.Hours), _look.Small, Line(down + 41, 16), RankPage.Ink, RankLook.Middle);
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

    public RankList() => AccessibleName = "Các hạng tiếp theo";

    protected override int Count => _rows?.Count ?? 0;
    protected override string Empty => _rows == null ? "" : "Chưa có ai từ hạng tư trở đi.\nRủ bạn bè nuôi rắn cùng nhé!";
    protected override void Row(Graphics g, Rectangle r, int i) => Look.Row(g, r, _rows![i]);

    public List<Ranked> Rows
    {
        set
        {
            _rows = value;
            AccessibleDescription = string.Join("; ", value.Select(p => $"Hạng {p.Rank}: {p.Name}, {RankPage.Age(p.Hours)}"));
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

    int Step => _look.Px(50);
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
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (_grab >= 0) Drag(e.Y); }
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
    public RankCard() => SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    public Ranked Row { set { _row = value; AccessibleName = $"Bạn: hạng {value.Rank?.ToString() ?? "ngoài 1000"}, {RankPage.Age(value.Hours)}"; Invalidate(); } }
    public void Dress(RankLook look) { _look = look; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(RankPage.Paper);
        if (_row != null) _look.Row(e.Graphics, ClientRectangle, _row);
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
        g.Clear(RankPage.Paper);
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
