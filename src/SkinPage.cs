using System.Drawing.Drawing2D;

namespace SnakePet;

/// <summary>Trang bộ sưu tập da trong cửa sổ chính: mỗi lớp da đã lột một hàng, mới nhất ở trên.</summary>
sealed class SkinPage : Panel
{
    readonly Keeper _keeper;
    readonly SkinBanner _banner = new();
    readonly SkinList _list = new();
    readonly BackArrow _back;
    readonly ToolTip _tips = new();
    readonly List<Font> _fonts = [];

    public SkinPage(Keeper keeper, Action home, float k)
    {
        _keeper = keeper;
        BackColor = RankPage.Paper;
        _back = new BackArrow(_banner.Backdrop) { AccessibleName = Tr("Quay lại", "Back") };
        _back.Click += (_, _) => home();
        _tips.SetToolTip(_back, Tr("Quay lại", "Back"));
        _banner.Controls.Add(_back);
        Controls.AddRange([_banner, _list]);
        Arrange(k);
        Fill();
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
        _banner.Bounds = Box(0, 0, 360, 76);
        _banner.Dress(look);
        _back.Bounds = Box(12, 12, 28, 28);
        _list.Bounds = Box(10, 86, 340, 430);
        _list.Dress(look);
        foreach (var font in old) font.Dispose();
    }

    /// <summary>Đọc lại bộ da của con đang nuôi, chẳng hạn vừa có thêm một lớp.</summary>
    public void Fill()
    {
        var state = _keeper.Chosen.State;
        double left = _keeper.Chosen.ShedIn;
        _banner.Note = state.Skins.Count == 0 && left > 0 ? Tr($"Dài thêm {Growth.Written(left)} nữa thì lột lần đầu", $"First shed after growing {Growth.Written(left)}")
            : left > 0 ? Tr($"{state.Skins.Count} lớp, dài thêm {Growth.Written(left)} nữa thì lột tiếp", $"{Some(state.Skins.Count, "skin")}, next shed after growing {Growth.Written(left)}") : Tr("Rắn sắp lột da", "Shedding soon");
        _list.Rows = [.. Enumerable.Reverse(state.Skins)];
    }

    /// <summary>Con lăn ở đâu trong cửa sổ cũng cuộn danh sách.</summary>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _list.Wheel(e);
    }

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

/// <summary>Đầu trang: tên trang và còn bao lâu thì lột tiếp.</summary>
sealed class SkinBanner : Control
{
    RankLook _look = null!;
    string _note = "";

    public SkinBanner() => SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

    public string Note { set { if (_note == value) return; AccessibleName = _note = value; Invalidate(); } }
    public void Dress(RankLook look) { _look = look; Invalidate(true); }

    public void Backdrop(Graphics g)
    {
        using var sky = new LinearGradientBrush(new RectangleF(0, -1, Width, Height + 2), Color.FromArgb(176, 220, 236), Color.FromArgb(238, 246, 222), LinearGradientMode.Vertical);
        g.FillRectangle(sky, 0, 0, Width, Height);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var hill = new SolidBrush(Color.FromArgb(178, 214, 142));
        g.FillEllipse(hill, -60 * _look.K, 62 * _look.K, 480 * _look.K, 90 * _look.K);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Backdrop(e.Graphics);
        TextRenderer.DrawText(e.Graphics, Tr("Da đã lột", "Old skins"), _look.Big, new Rectangle(0, _look.Px(12), Width, _look.Px(26)), RankPage.Ink, RankLook.Middle);
        TextRenderer.DrawText(e.Graphics, _note, _look.Small, new Rectangle(0, _look.Px(38), Width, _look.Px(18)), RankPage.Ink, RankLook.Middle);
    }
}

/// <summary>Các lớp da, vẽ to nhỏ theo cỡ con rắn lúc đó.</summary>
sealed class SkinList : Roll
{
    List<OldSkin> _rows = [];
    readonly Dictionary<OldSkin, Bitmap> _pictures = [];

    public SkinList() => AccessibleName = Tr("Các lớp da đã lột", "Old skins");

    protected override int Count => _rows.Count;
    protected override string Empty => Tr("Chưa có lớp da nào.\nLớp da nào rắn lột ra cũng được giữ ở đây.", "No skins yet.\nEvery skin your snake sheds is kept here.");

    public List<OldSkin> Rows
    {
        set
        {
            _rows = value;
            AccessibleDescription = string.Join("; ", value.Select(s => $"{Day(s)}: {About(s)}"));
            Refill();
        }
    }

    static string Day(OldSkin s) => English ? s.When.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) : $"{s.When:dd/MM/yyyy}";
    static string About(OldSkin s) => Tr($"Dài {Growth.Written(s.Length)}, nuôi {RankPage.Age(s.Hours)}", $"{Growth.Written(s.Length)} long, after {RankPage.Age(s.Hours)}");

    protected override void Dressed() => Forget();

    protected override void Row(Graphics g, Rectangle r, int i)
    {
        var skin = _rows[i];
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Pill.FillRound(g, r, Look.Px(12), Color.FromArgb(240, 243, 232));
        int room = Look.Px(118);
        if (!_pictures.TryGetValue(skin, out var picture))
        {
            float grown = Math.Clamp((float)skin.Grown, 0, 1);
            _pictures[skin] = picture = SnakePainter.Sample(skin.Pattern, skin.Color, grown, Look.Px(62 + 44 * grown), Look.Px(12 + 14 * grown), 0.8f);
        }
        g.DrawImageUnscaled(picture, r.X + (room - picture.Width) / 2 + Look.Px(2), r.Y + (r.Height - picture.Height) / 2);
        const TextFormatFlags Left = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        int x = r.X + room + Look.Px(8), wide = r.Right - x - Look.Px(8);
        TextRenderer.DrawText(g, Day(skin), Look.Strong, new Rectangle(x, r.Y + Look.Px(3), wide, Look.Px(20)), RankPage.Ink, Left);
        TextRenderer.DrawText(g, About(skin), Look.Small, new Rectangle(x, r.Y + Look.Px(22), wide, Look.Px(18)), RankPage.Faint, Left);
    }

    void Forget()
    {
        foreach (var p in _pictures.Values) p.Dispose();
        _pictures.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Forget();
        base.Dispose(disposing);
    }
}
