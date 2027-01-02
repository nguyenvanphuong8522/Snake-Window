using System.Drawing.Drawing2D;

namespace SnakePet;

/// <summary>Cửa sổ chính: con vật lớn tới đâu, cho ngủ hay gọi dậy, đổi màu và vân da; bảng xếp hạng, tài khoản và bộ da đã lột cũng mở ngay trong này. Đóng lại thì chỉ ẩn đi, rắn vẫn ở ngoài.</summary>
sealed class MainWindow : Form
{
    public static string AppName => Tr("Nuôi rắn", "Iconda");
    /// <summary>Tên kèm số phiên bản, lấy từ Version trong Snake.csproj.</summary>
    public static string Caption => $"{AppName} {typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}"
#if TUNE
        + (Twin.Second ? " · App 2" : "")
#endif
        ;

    static readonly Color Ink = Color.FromArgb(38, 48, 38), Faint = Color.FromArgb(112, 122, 110), Paper = Color.FromArgb(252, 252, 248),
        Track = Color.FromArgb(232, 236, 224), Leaf = Color.FromArgb(62, 146, 84), Sun = Color.FromArgb(240, 160, 48), Notice = Color.FromArgb(222, 92, 86);

    readonly Keeper _keeper;
    readonly Sheet _home = new(); // màn hình chính; mở trang khác thì cả tấm này ẩn đi
    Panel? _page;                 // bảng xếp hạng hoặc trang tài khoản đang mở
    readonly Scene _scene;
    readonly RestSwitch _rest;
    readonly Pill _more, _skins, _arena, _ranks, _account, _sheds;
    readonly Speaker _sound;
    readonly Arrow _before, _after; // đổi con vật
    readonly Letters _speech; // đổi tiếng Việt, tiếng Anh
    readonly NameTag _tag;
    readonly Field _naming; // ô gõ tên, chỉ hiện lúc đang sửa
    readonly Tick _desk;
    readonly Label _lockNote; // cần làm gì để mở khoá con sóc
    bool _peek;               // đang ngó con sóc còn khoá; ngoài màn hình vẫn là con rắn
    readonly Label _ageTitle, _age, _mealsTitle, _meals, _grownTitle, _grown, _color, _pattern, _hint;
    readonly List<Swatch> _swatches = [], _scarves = []; // màu da hay màu lông; màu khăn của sóc
    readonly Skein[] _skeins = [new(), new()]; // chỉ bày hai vân, các vân khác nằm sau nút Tr("Khác…", "More…")
    Pattern _spare = Pattern.Net;              // vân bày ở ô thứ hai
    readonly System.Windows.Forms.Timer _clock = new() { Interval = 40 };
    readonly ToolTip _tips = new();
    readonly List<Font> _fonts = [];
    Rectangle _bar;
    float _k = 1, _night, _sinceRefresh;
    bool _swapping;

    static (Pattern Kind, string Name)[] Patterns => [(Pattern.Diamond, Tr("Hoa thoi", "Diamonds")), (Pattern.Net, Tr("Trăn gấm", "Python")), (Pattern.Bands, Tr("Khoang", "Bands")),
        (Pattern.Stripes, Tr("Sọc dọc", "Stripes")), (Pattern.Spots, Tr("Đốm tròn", "Spots")), (Pattern.Plain, Tr("Trơn", "Plain"))];

    PetState Chosen => _keeper.Chosen.State;

    public MainWindow(Keeper keeper, Icon icon)
    {
        _keeper = keeper;
        Text = Caption;
        Icon = icon;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Paper;
        ForeColor = Ink;
        _home.Paint += (_, e) => PaintBar(e.Graphics);
        Controls.Add(_home);
        _night = keeper.Resting ? 1 : 0;

        _scene = new Scene { TabStop = false };
        _scene.Picked += Pick;
        _home.Controls.Add(_scene);
        (_ageTitle, _age) = (AddLabel(Tr("Đã nuôi", "Raised for"), Faint), AddLabel("", Ink));
        (_mealsTitle, _meals) = (AddLabel(Tr("Đã ăn", "Eaten"), Faint), AddLabel("", Ink));
        (_grownTitle, _grown) = (AddLabel(Tr("Dài", "Length"), Faint), AddLabel("", Ink));
        _rest = new RestSwitch(_scene);
        _rest.Click += (_, _) => { _keeper.ToggleRest(); Reload(); };
        _scene.Controls.Add(_rest);
        _arena = AddPill(Tr("Đấu trường", "Arena"), () => RenewThen(_keeper.ShowArena));
        _arena.Fill = Leaf;
        _arena.ForeColor = Color.White;
        _arena.Swords = true;
        _tips.SetToolTip(_arena, Tr("Đưa rắn vào sân chung với rắn của mọi người.\nĐâm đầu vào rắn khác là chết, 30 giây sau hồi sinh.\nĂn hạt thì rắn đang nuôi lớn thêm, chết thì nó gầy đi một chút.", "Send your snake into an arena with everyone else's.\nRun your head into another snake and you die, then come back 30 seconds later.\nEating pellets makes your snake grow; dying makes it a little smaller."));
        _color = AddLabel(Tr("Màu da", "Color"), Faint);
        AddSwatch(null);
        foreach (int rgb in ColorWindow.Swatches.Skip(1)) AddSwatch(rgb);
        foreach (int? rgb in (int?[])[null, 0xE39A32, 0xF2C230, 0x74A33A, 0x2FA39A, 0x3F78D0, 0x8A5CC8, 0xD65A8C, 0x5B5F66]) AddScarf(rgb);
        _more = AddPill(Tr("Khác…", "More…"), () => _keeper.PickColor());
        _pattern = AddLabel(Tr("Vân da", "Pattern"), Faint);
        foreach (var skein in _skeins)
        {
            skein.Click += (_, _) => { _keeper.UsePattern(skein.Kind); Reload(); };
            _home.Controls.Add(skein);
        }
        _skins = new Pill { Text = Tr("Khác…", "More…"), AccessibleName = Tr("Vân da khác", "More patterns") };
        _skins.Click += (_, _) => PickPattern();
        _home.Controls.Add(_skins);
        _desk = new Tick { Text = Tr("Chỉ hiện ngoài desktop", "Show on the desktop only") };
        _desk.Click += (_, _) => { _keeper.ToggleDesktopOnly(); Reload(); };
        _tips.SetToolTip(_desk, Tr("Con vật nằm dưới mọi cửa sổ khác.\nThu nhỏ hết cửa sổ (Win + D) thì mới thấy.", "Your pet stays below all other windows.\nMinimize them (Win + D) to see it."));
        _home.Controls.Add(_desk);
        _hint = AddLabel(Hint, Notice);
        _lockNote = AddLabel("", Ink);
        _lockNote.Visible = false;
        _before = new Arrow(_scene, false);
        _after = new Arrow(_scene, true);
        _before.Click += (_, _) => _scene.Step(-1);
        _after.Click += (_, _) => _scene.Step(1);
        _scene.Controls.AddRange([_before, _after]);
        _sound = new Speaker(_scene);
        _sound.Click += (_, _) => { _keeper.ToggleSound(); Reload(); };
        _scene.Controls.Add(_sound);
        _speech = new Letters(_scene) { AccessibleName = Tr("Switch to English", "Đổi sang tiếng Việt") }; // viết bằng thứ tiếng sắp đổi sang, để người cần nó đọc được
        _speech.Click += (_, _) => _keeper.SwitchTongue();
        _tips.SetToolTip(_speech, _speech.AccessibleName);
        _scene.Controls.Add(_speech);
        _tag = new NameTag(_scene);
        _tag.Click += (_, _) => EditName();
        _naming = new Field { Visible = false, Hint = Tr("Tên rắn", "Snake name"), Behind = _scene.Ground };
        _naming.Box.TextAlign = HorizontalAlignment.Center;
        _naming.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Escape)) return;
            e.SuppressKeyPress = true;
            EndName(e.KeyCode == Keys.Enter, true);
        };
        _naming.Box.LostFocus += (_, _) => EndName(true, false);
        _scene.MouseDown += (_, _) => EndName(true, false);
        _home.MouseDown += (_, _) => EndName(true, false);
        _scene.Controls.AddRange([_naming, _tag]);
        _ranks = AddPill(Tr("Xếp hạng", "Ranking"), () => RenewThen(() => _keeper.ShowRanking()));
        _ranks.Trophy = true;
        _account = AddPill(Tr("Tài khoản", "Account"), () => _keeper.ShowAccount());
        _account.Person = true;
        _sheds = AddPill(Tr("Da đã lột", "Old skins"), ShowSkins);
        _arena.Visible = _ranks.Visible = _account.Visible = Cloud.Available;
        foreach (var quiet in (Pill[])[_more, _skins, _ranks, _account, _sheds]) quiet.Fill = Track;

        _clock.Tick += (_, _) => Tick();
        Arrange(DeviceDpi / 96f);
        Reload();
    }

    /// <summary>Có bản mới thì tự cập nhật rồi mới chơi tiếp. Hỏi mỗi lần mở cửa sổ này; không hỏi được, chẳng hạn mất mạng, thì cứ chơi.</summary>
    public async void AskForNews() => await Renew(false);

    /// <summary>Trả về true nếu phải cập nhật, tức là đừng mở gì khác nữa.</summary>
    async Task<bool> Renew(bool eager)
    {
        bool Busy() => _page is AccountPage || _keeper.InArena; // đang chơi trong sân, đang đăng ký dở thì để lúc xong
        if (IsDisposed || _keeper.Locked || _page is UpdatePage) return true;
        if (Busy() || await Release.Newer(eager) is not { } latest) return false;
        if (IsDisposed || _keeper.Locked || _page is UpdatePage) return true;
        if (Busy()) return false;
        var page = new UpdatePage(_keeper, latest, _k);
        Open(page, Tr("Cập nhật", "Update")); // trước khi khoá, vì khoá rồi thì không đóng được trang đang mở
        if (!Store.Here) _keeper.Lock(); // bản Store thì cho để sau, nên rắn vẫn sống bình thường
        page.Begin();
        return true;
    }

    /// <summary>Sắp vào chỗ cần tới máy chủ: có bản mới thì cập nhật đã. Mạng chậm thì chỉ chờ một chút rồi cứ mở.</summary>
    async void RenewThen(Action go)
    {
        if (_renewing) return;
        _renewing = true;
        var renew = Renew(true);
        await Task.WhenAny(renew, Task.Delay(3000));
        _renewing = false;
        if (renew.IsCompletedSuccessfully && renew.Result || IsDisposed || _keeper.Locked) return;
        go();
        if (!IsDisposed) Reload();
    }
    bool _renewing;

    Label AddLabel(string text, Color color)
    {
        var label = new Label { Text = text, ForeColor = color, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };
        _home.Controls.Add(label);
        return label;
    }

    Pill AddPill(string text, Action click)
    {
        var pill = new Pill { Text = text };
        pill.Click += (_, _) => { click(); if (!IsDisposed) Reload(); };
        _home.Controls.Add(pill);
        return pill;
    }

    void AddSwatch(int? rgb)
    {
        var c = rgb ?? SnakePainter.NaturalColor;
        var swatch = new Swatch { Rgb = rgb, Fill = Rgb(c), AccessibleName = rgb == null ? Tr("Màu gốc", "Original color") : Tr($"Màu #{c:X6}", $"Color #{c:X6}") };
        swatch.Click += (_, _) => { _keeper.UseColor(rgb); Reload(); };
        _swatches.Add(swatch);
        _home.Controls.Add(swatch);
    }

    void AddScarf(int? rgb)
    {
        var c = rgb ?? SquirrelPainter.NaturalScarf;
        var swatch = new Swatch { Rgb = rgb, Fill = Rgb(c), Visible = false, AccessibleName = Tr($"Khăn màu #{c:X6}", $"Scarf #{c:X6}") };
        swatch.Click += (_, _) => { _keeper.UseScarf(rgb); Reload(); };
        _scarves.Add(swatch);
        _home.Controls.Add(swatch);
    }

    bool Furry => _keeper.Shown == Kind.Squirrel;

    /// <summary>Hàng con vật vừa trượt xong: con này đang đứng giữa.</summary>
    void Pick(Kind kind)
    {
        EndName(true, false);
        _peek = kind == Kind.Squirrel && !_keeper.SquirrelOpen;
        if (!_peek && kind != _keeper.Shown) _keeper.Swap(kind - _keeper.Shown);
        Write(_hint, Hint);
        Reload();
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
        _home.Bounds = new Rectangle(Point.Empty, ClientSize);
        if (_page != null) _page.Bounds = _home.Bounds;
        (_page as RankPage)?.Arrange(k);
        (_page as AccountPage)?.Arrange(k);
        (_page as SkinPage)?.Arrange(k);
        (_page as UpdatePage)?.Arrange(k);
        _scene.Bounds = Box(0, 0, 360, 190);
        _scene.Scale_ = k;
        _sound.Bounds = Box(320, 12, 28, 28);
        _speech.Bounds = Box(320, 46, 28, 28);
        _before.Bounds = Box(14, 98, 34, 34);
        _after.Bounds = Box(312, 98, 34, 34);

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

        _rest.Font = Face("Segoe UI Semibold", 12.5f);
        _rest.Bounds = Box(12, 12, 130, 28);
        _tag.Font = _naming.Font = Face("Segoe UI Semibold", 13.5f);
        _tag.Bounds = Box(100, 164, 160, 23);
        _naming.Bounds = Box(80, 161, 200, 27);
        _arena.Bounds = Box(40, 270, 280, 50);
        _arena.Font = big;

        _color.Bounds = Box(24, 331, 62, 28);
        for (int i = 0; i < _swatches.Count; i++) _swatches[i].Bounds = Box(91 + i * 23, 334, 22, 22);
        for (int i = 0; i < _scarves.Count; i++) _scarves[i].Bounds = Box(91 + i * 27, 370, 22, 22);
        _more.Bounds = Box(280, 331, 56, 28);
        _more.Font = small;
        _pattern.Bounds = Box(24, 366, 62, 30);
        for (int i = 0; i < _skeins.Length; i++) _skeins[i].Bounds = Box(91 + i * 93, 366, 88, 30);
        _skins.Bounds = Box(280, 367, 56, 28);
        _skins.Font = small;
        _lockNote.Bounds = Box(16, 330, 328, 68);
        _desk.Bounds = Box(24, 402, 312, 26);

        _hint.Bounds = Box(16, 431, 328, 36);
        _hint.Font = small;
        _ranks.Bounds = Box(16, 474, 106, 36);
        _account.Bounds = Box(127, 474, 112, 36);
        _sheds.Bounds = Cloud.Available ? Box(244, 474, 100, 36) : Box(100, 474, 160, 36);
        ResumeLayout();
        foreach (var font in old) font.Dispose();
        _home.Invalidate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Arrange(e.DeviceDpiNew / 96f);
        Reload();
        Location = e.SuggestedRectangle.Location;
    }

    void PaintBar(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Pill.FillRound(g, _bar, _bar.Height / 2f, Track);
        double metres = Furry ? _keeper.Squirrel.Weight / 10 : Growth.LengthAt(Chosen.Grown); // sóc thì thanh chạy theo từng 10 gam
        if (_peek) metres = Math.Min(_keeper.SquirrelDone, 0.999); // tới mốc mở khoá là đầy
        float done = (float)(metres - Math.Floor(metres)); // dài mãi không có mức cuối, nên thanh này chạy từ mét đang có tới mét kế tiếp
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
        (_page as SkinPage)?.Fill();
        bool opened = _peek && (_keeper.SquirrelOpen || Furry);
        if (opened)
        {
            _peek = false;
            Write(_hint, Tr("Đã mở khoá sóc bay!\nBấm vào nó, hoặc kéo nó vào giữa để nuôi.", "Flying squirrel unlocked!\nClick it, or drag it to the middle, to raise it."));
        }
        var state = Chosen;
        bool furry = Furry;
        var squirrel = _keeper.Squirrel;
        float grown = (float)Growth.Maturity(state.Grown);
        Write(_age, RankPage.Age(furry ? squirrel.Hours : state.Hours));
        Write(_meals, RankPage.Eaten(furry ? squirrel.Meals : state.Meals));
        Write(_grownTitle, furry ? Tr("Nặng", "Weight") : Tr("Dài", "Length"));
        Write(_grown, furry ? $"{squirrel.Weight:0} g" : Growth.Metres(state.Grown));
        Write(_ageTitle, Tr("Đã nuôi", "Raised for"));
        Write(_mealsTitle, Tr("Đã ăn", "Eaten"));
        if (_peek)
        {
            double goal = Math.Ceiling(_keeper.SquirrelGoal * 100 - 1e-4) / 100, now = Math.Floor(_keeper.SnakeLength * 100 + 1e-4) / 100; // để chưa tới mốc thì không ghi như đã tới
            string wait = RankPage.Age(Math.Ceiling(_keeper.SquirrelLeft * 60 - 1e-3) / 60 + 1e-6);
            Write(_ageTitle, Tr("Rắn đang dài", "Snake length"));
            Write(_age, Growth.Written(now));
            Write(_mealsTitle, Tr("Cần dài", "Needed"));
            Write(_meals, Growth.Written(goal));
            Write(_grownTitle, Tr("Còn nuôi", "Time left"));
            Write(_grown, wait);
            Write(_lockNote, _keeper.SquirrelGoal > Config.SquirrelUnlock + 1e-6
                ? Tr($"Nuôi thêm {wait} là mở khoá con vật mới.\nCứ để rắn sống trên màn hình là được,\ncho ăn icon thì nhanh hơn.", $"Raise it {wait} more to unlock the next pet.\nJust keep it on your screen;\nfeeding it makes it faster.")
                : Tr($"Rắn dài tới {Growth.Written(goal)} là mở khoá con vật mới.\nCứ để rắn sống trên màn hình là nó dài ra,\ncho ăn icon thì nhanh hơn.", $"Raise your snake to {Growth.Written(goal)} to unlock the next pet.\nIt grows while it's on your screen,\nfaster when you feed it."));
        }
        Write(_rest, _keeper.CreatureStatus);
        string? name = furry ? squirrel.Name : _keeper.RankName;
        Write(_tag, name is { Length: > 0 } ? name : furry ? Tr("Đặt tên cho sóc", "Name your squirrel") : Tr("Đặt tên cho rắn", "Name your snake"));
        string rename = furry ? Tr("Đổi tên sóc", "Rename your squirrel") : _keeper.Ranked ? Tr("Đổi tên rắn, cả trên bảng xếp hạng", "Rename your snake, also on the ranking") : Tr("Đổi tên rắn", "Rename your snake");
        if (_tips.GetToolTip(_tag) != rename) _tips.SetToolTip(_tag, rename);
        string nap = _keeper.Resting ? Tr("Gọi dậy", "Wake up") : Tr("Cho ngủ", "Put to sleep");
        if (_rest.AccessibleName != nap) _tips.SetToolTip(_rest, _rest.AccessibleName = nap);

        (_desk.On, _desk.Aside) = (_keeper.DesktopOnly, _keeper.DesktopOnly ? furry ? Tr("Win + D để xem sóc", "Win + D to see it") : Tr("Win + D để xem rắn", "Win + D to see it") : "");
        _sound.On = _keeper.Sound;
        string tip = _keeper.Sound ? Tr("Tắt âm thanh", "Turn sound off") : Tr("Bật âm thanh", "Turn sound on");
        if (_sound.AccessibleName != tip) _tips.SetToolTip(_sound, _sound.AccessibleName = tip);

        string other = furry ? Tr("Nuôi rắn", "Switch to the snake") : _peek ? Tr("Về con rắn", "Back to the snake") : _keeper.SquirrelOpen ? Tr("Nuôi sóc bay", "Switch to the flying squirrel") : Tr("Con vật bí ẩn (đang khoá)", "Mystery pet (locked)");
        if (_after.AccessibleName != other)
            foreach (var arrow in (Arrow[])[_before, _after]) _tips.SetToolTip(arrow, arrow.AccessibleName = other);
        var seen = _peek ? Kind.Squirrel : _keeper.Shown;
        bool left = seen > 0, right = (int)seen < Scene.Kinds - 1, handed = _before.Focused || _after.Focused;
        (_before.Visible, _after.Visible) = (left, right); // hết hàng thì thôi mũi tên phía đó
        if (handed && !_before.Focused && !_after.Focused) (left ? _before : _after).Focus();
        NameArena();
        Write(_color, furry ? Tr("Lông", "Fur") : Tr("Màu da", "Color"));
        Write(_pattern, furry ? Tr("Khăn", "Scarf") : Tr("Vân da", "Pattern"));
        int face = _peek ? 2 : furry ? 1 : 0;
        if (_face != face)
        {
            _face = face;
            if (!opened) Write(_hint, Hint);
            foreach (var s in _scarves) s.Visible = face == 1;
            foreach (var s in _skeins) s.Visible = face == 0;
            _skins.Visible = face == 0;
            foreach (var c in (Control[])[.. _swatches, _color, _pattern, _more, _rest, _tag, _hint]) c.Visible = face != 2;
            _lockNote.Visible = face == 2;
        }
        foreach (var s in _scarves) s.Chosen = s.Rgb == squirrel.Scarf;

        int? color = furry ? _keeper.Fur : _keeper.Chosen.Paintjob;
        _swatches[0].Fill = Rgb(furry ? SquirrelPainter.NaturalFur : SnakePainter.NaturalColor);
        foreach (var s in _swatches) s.Chosen = s.Rgb == color;
        // Vân đang mặc luôn có mặt trong hai ô.
        if (state.Pattern != Pattern.Diamond) _spare = state.Pattern;
        (_skeins[0].Kind, _skeins[1].Kind) = (Pattern.Diamond, _spare);
        foreach (var s in _skeins)
        {
            s.AccessibleName = Patterns.First(p => p.Kind == s.Kind).Name;
            if (_tips.GetToolTip(s) != s.AccessibleName) _tips.SetToolTip(s, s.AccessibleName);
            s.Wear(_keeper.Chosen.Paintjob, grown, s.Kind == state.Pattern);
        }
        bool locked = !_keeper.SquirrelOpen;
        _scene.Line(seen, (grown, _keeper.Chosen.Paintjob, state.Pattern), locked ? (0.5f, null, null) : (squirrel.Age, furry ? _keeper.Fur : squirrel.Fur, squirrel.Scarf), locked, _keeper.Resting,
            _peek ? Tr("Con vật bí ẩn · đang khoá", "Mystery pet · locked") : _keeper.CreatureStatus);
        _home.Invalidate(_bar);
        _swapping = true; // màu nền và nút chuyển dần sang trạng thái mới
        Blend();
    }

    int _face = -1; // đang bày đồ của con nào: 0 rắn, 1 sóc, 2 sóc còn khoá

    string Hint => Furry ? Tr("Kéo icon ngoài desktop thả vào con sóc,\nnó ôm lấy gặm như gặm hạt dẻ.", "Drag a desktop icon onto the squirrel.\nIt will nibble it like an acorn.") : Tr("Kéo icon ngoài desktop vào con rắn để cho ăn.\nIcon càng to, rắn càng mau lớn.", "Drag a desktop icon onto the snake to feed it.\nThe bigger the icon, the faster it grows.");

    void EditName()
    {
        Write(_hint, Hint);
        _naming.Box.Text = Furry ? _keeper.Squirrel.Name ?? "" : _keeper.RankName;
        _naming.Hint = Furry ? Tr("Tên sóc", "Squirrel name") : Tr("Tên rắn", "Snake name");
        _naming.Visible = true;
        _tag.Visible = false;
        _naming.Box.Focus();
        _naming.Box.SelectAll();
    }

    /// <summary>Xong việc sửa tên. Bấm Enter mà tên không hợp lệ thì ở lại cho sửa tiếp; bấm ra ngoài thì thôi, giữ tên cũ.</summary>
    async void EndName(bool save, bool byKey)
    {
        if (!_naming.Visible || _ending) return;
        _ending = true; // ẩn ô gõ đi cũng làm nó mất con trỏ, rồi gọi lại vào đây
        var work = save ? _keeper.Rename(_naming.Box.Text) : Task.FromResult((Kept: true, Trouble: (string?)null));
        if (byKey && work.IsCompletedSuccessfully && !work.Result.Kept)
        {
            Write(_hint, work.Result.Trouble!);
            _ending = false;
            return;
        }
        _tag.Visible = true;
        if (byKey) _tag.Select();
        _naming.Visible = false;
        _ending = false;
        Write(_hint, Hint);
        Reload();
        var (kept, trouble) = await work;
        if (!IsDisposed && kept && trouble != null && !_naming.Visible) Write(_hint, trouble);
    }
    bool _ending;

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
        _sinceCount += _clock.Interval / 1000f;
        if (_sinceCount >= 60 && Cloud.Available) Count();
        if (_sinceRefresh < 1) return;
        _sinceRefresh = 0;
        Reload();
    }

    float _sinceCount = 60; // mở cửa sổ ra là hỏi ngay, sau đó mỗi phút một lần

    /// <summary>Ghi lên nút đang có mấy người trong sân, để biết lúc nào vào thì vui.</summary>
    async void Count()
    {
        _sinceCount = 0;
        int? playing = await Keeper.ArenaCrowd();
        if (IsDisposed) return;
        _playing = playing ?? 0;
        NameArena();
    }
    int _playing;

    /// <summary>Vào sân luôn là con rắn, nên lúc đang xem sóc thì nói rõ ra.</summary>
    void NameArena()
    {
        string name = Furry ? Tr("Đấu trường rắn", "Snake arena") : Tr("Đấu trường", "Arena");
        Write(_arena, _playing > 0 ? Tr($"{name} · {_playing} người", $"{name} · {_playing} playing") : name);
    }

    void Blend()
    {
        _rest.Night = _night;
        _scene.Night = _night;
    }

    public static Color Mix(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    // ------------------------------------------------------------------ bảng xếp hạng, tài khoản

    public void ShowBoard(bool forArena = false)
    {
        if (_page is RankPage || _keeper.Locked) return;
        var board = new RankPage(_keeper, Back, _k, forArena);
        Open(board, Tr("Bảng xếp hạng", "Ranking"));
        board.Select();
        _ = board.Look();
    }

    public void ShowAccount(string? why = null, Action? then = null)
    {
        if (_page is AccountPage && then == null || _keeper.Locked) return;
        var account = new AccountPage(_keeper, Back, _k, why, then);
        Open(account, Tr("Tài khoản", "Account"));
        account.Open();
    }

    public void ShowSkins()
    {
        if (_page is SkinPage || _keeper.Locked) return;
        var skins = new SkinPage(_keeper, Back, _k);
        Open(skins, Tr("Da đã lột", "Old skins"));
        skins.Select();
    }

    void Open(Panel page, string title)
    {
        GoHome();
        page.Bounds = _home.Bounds;
        _page = page;
        Controls.Add(page);
        _home.Visible = false;
        Text = title;
        Run();
    }

    /// <summary>Người chơi bấm quay về; lúc nãy đang dở trang kia mà có bản mới thì giờ cập nhật.</summary>
    void Back()
    {
        GoHome();
        AskForNews();
    }

    /// <summary>Đóng trang đang mở, quay về màn hình chính.</summary>
    public void GoHome()
    {
        if (_page is not { } page || _keeper.Locked) return;
        _page = null;
        _home.Visible = true;
        Text = Caption;
        (page is RankPage ? _ranks : page is SkinPage ? _sheds : _account).Select();
        page.Dispose();
        Run();
    }

    /// <summary>Đổi tài khoản thì bảng xếp hạng đang mở không còn đúng nữa; trang tài khoản thì cứ để yên.</summary>
    public void CloseBoard()
    {
        if (_page is RankPage) GoHome();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (base.ProcessCmdKey(ref msg, key)) return true;
        if (key != (Keys.Alt | Keys.Left) || _page == null) return false;
        Back();
        return true;
    }

    // ------------------------------------------------------------------ mở, đóng

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        AskForNews(); // bung lên từ taskbar thì không qua ShowPanel
    }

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
        bool on = Visible && _page == null && WindowState != FormWindowState.Minimized;
        if (on && !_clock.Enabled) Reload();
        _clock.Enabled = on;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && _keeper.Locked)
        {
            e.Cancel = true;
            BeginInvoke(_keeper.Quit); // rắn đang ẩn, để chạy ngầm thì không ai thấy gì
        }
        else if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            EndName(true, false);
            Hide();
            Write(_hint, Hint);
            GoHome(); // lần sau mở lại là màn hình chính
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

/// <summary>Tấm nền chứa một màn hình, vẽ không nháy.</summary>
sealed class Sheet : Panel
{
    public Sheet() => DoubleBuffered = true;
}

/// <summary>Ô tích kèm chữ; Aside là lời nhắc mờ ở bên phải.</summary>
sealed class Tick : Button
{
    bool _on, _over;
    string _aside = "";

    public Tick()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    public bool On { get => _on; set { if (_on == value) return; _on = value; Invalidate(); } }
    public string Aside { set { if (_aside == value) return; _aside = value; Invalidate(); } }

    protected override AccessibleObject CreateAccessibilityInstance() => new Voice(this);
    sealed class Voice(Tick owner) : ButtonBaseAccessibleObject(owner)
    {
        public override AccessibleStates State => base.State | (owner._on ? AccessibleStates.Checked : 0);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent!.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float side = Height * 0.66f, line = Height / 17f, y = (Height - side) / 2;
        var box = new RectangleF(line, y, side, side);
        using (var shape = Pill.Round(box, side * 0.26f))
        {
            using var fill = new SolidBrush(_on ? RankPage.Leaf : Color.White);
            using var edge = new Pen(_on || _over || Focused && ShowFocusCues ? RankPage.Leaf : Color.FromArgb(150, 158, 148), line);
            g.FillPath(fill, shape);
            g.DrawPath(edge, shape);
        }
        if (_on)
        {
            using var mark = new Pen(Color.White, line * 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(mark, (PointF[])[new(box.X + side * 0.24f, y + side * 0.52f), new(box.X + side * 0.43f, y + side * 0.7f), new(box.X + side * 0.77f, y + side * 0.32f)]);
        }
        const TextFormatFlags Middle = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        int x = (int)(box.Right + Height * 0.32f);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x, Height), RankPage.Ink, Middle);
        TextRenderer.DrawText(g, _aside, Font, new Rectangle(x, 0, Width - x, Height), RankPage.Faint, Middle | TextFormatFlags.Right);
    }
}

/// <summary>Nút bo tròn. Nút ngủ có thêm hình mặt trăng hoặc mặt trời theo Night, nút xếp hạng có hình cúp, nút tài khoản có hình người.</summary>
sealed class Pill : Button
{
    Color _fill = Color.Gray;
    bool _over, _down;

    public Pill()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    public Color Fill { set { if (_fill == value) return; _fill = value; Invalidate(); } }
    public bool Trophy { get; set; }
    public bool Person { get; set; }
    public bool Swords { get; set; }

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
        int glyph = Trophy || Person || Swords ? (int)(Height * 0.5f) : 0, gap = glyph / 2, x = (Width - size.Width - glyph - (glyph > 0 ? gap : 0)) / 2;
        var spot = new RectangleF(x, (Height - glyph) / 2f, glyph, glyph);
        if (Trophy) Cup(g, spot);
        else if (Person) Head(g, spot);
        else if (Swords) Duel(g, spot);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x + (glyph > 0 ? glyph + gap : 0), 0, size.Width + 2, Height - 1), color, Flags);
    }

    static void Cup(Graphics g, RectangleF r)
    {
        float X(float x) => r.X + r.Width * x;
        float Y(float y) => r.Y + r.Height * y;
        var gold = Color.FromArgb(222, 154, 32);
        using var brush = new SolidBrush(gold);
        using var line = new Pen(gold, r.Width * 0.09f);
        g.DrawArc(line, X(0.06f), Y(0.12f), r.Width * 0.36f, r.Height * 0.36f, 80, 200);  // hai quai
        g.DrawArc(line, X(0.58f), Y(0.12f), r.Width * 0.36f, r.Height * 0.36f, -100, 200);
        using var bowl = new GraphicsPath();
        bowl.AddLine(X(0.22f), Y(0.04f), X(0.78f), Y(0.04f));
        bowl.AddBezier(X(0.78f), Y(0.04f), X(0.78f), Y(0.42f), X(0.68f), Y(0.6f), X(0.5f), Y(0.66f));
        bowl.AddBezier(X(0.5f), Y(0.66f), X(0.32f), Y(0.6f), X(0.22f), Y(0.42f), X(0.22f), Y(0.04f));
        g.FillPath(brush, bowl);
        g.FillRectangle(brush, X(0.44f), Y(0.6f), r.Width * 0.12f, r.Height * 0.24f);
        g.FillRectangle(brush, X(0.27f), Y(0.82f), r.Width * 0.46f, r.Height * 0.14f);
    }

    /// <summary>Hai con rắn vắt chéo nhau.</summary>
    void Duel(Graphics g, RectangleF r)
    {
        foreach (int side in (ReadOnlySpan<int>)[-1, 1])
        {
            float X(float x) => r.X + r.Width * (0.5f + side * x);
            float Y(float y) => r.Y + r.Height * y;
            var color = side < 0 ? ForeColor : Color.FromArgb(255, 206, 92);
            using var line = new Pen(color, r.Width * 0.15f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var head = new SolidBrush(color);
            g.DrawBezier(line, X(-0.42f), Y(0.95f), X(0.25f), Y(0.95f), X(-0.35f), Y(0.4f), X(0.3f), Y(0.2f));
            g.FillEllipse(head, X(0.32f) - r.Width * 0.14f, Y(0.06f), r.Width * 0.28f, r.Height * 0.24f);
        }
    }

    static void Head(Graphics g, RectangleF r)
    {
        using var brush = new SolidBrush(Color.FromArgb(62, 146, 84));
        g.FillEllipse(brush, r.X + r.Width * 0.28f, r.Y + r.Height * 0.02f, r.Width * 0.44f, r.Height * 0.44f);
        using var body = new GraphicsPath();
        body.AddArc(r.X + r.Width * 0.08f, r.Y + r.Height * 0.54f, r.Width * 0.84f, r.Height * 0.84f, 180, 180);
        body.CloseFigure();
        g.FillPath(brush, body);
    }
}

/// <summary>Nút tròn nhỏ nằm trên một bức vẽ; nền phía sau được vẽ lại để góc nút không lộ ô vuông.</summary>
abstract class RoundIcon : Button
{
    readonly Action<Graphics> _behind;
    bool _over;

    protected RoundIcon(Action<Graphics> behind)
    {
        _behind = behind;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    protected virtual Color Ink => Color.FromArgb(38, 48, 38);
    protected virtual Color Chip(int alpha) => Color.FromArgb(alpha, Color.White);
    /// <summary>Vẽ hình trong khung 1 x 1; nét được phóng theo cỡ nút.</summary>
    protected abstract void Draw(Graphics g, Brush brush, Pen line);

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TranslateTransform(-Left, -Top);
        _behind(g);
        g.ResetTransform();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Width;
        using (var back = new SolidBrush(Chip(_over ? 255 : 210))) g.FillEllipse(back, 0.5f, 0.5f, s - 1.5f, s - 1.5f);
        var ink = Enabled ? Ink : Color.FromArgb(110, Ink);
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(ink, s * 0.05f) { DashStyle = DashStyle.Dot };
            g.DrawEllipse(ring, s * 0.07f, s * 0.07f, s * 0.84f, s * 0.84f);
        }
        using var brush = new SolidBrush(ink);
        using var line = new Pen(ink, 0.065f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.ScaleTransform(s, s);
        Draw(g, brush, line);
        g.ResetTransform();
    }
}

/// <summary>Công tắc ngủ ở góc trái khung cảnh: chữ là rắn đang làm gì, gạt sang trái là cho ngủ, sang phải là gọi dậy.</summary>
sealed class RestSwitch : Button
{
    readonly Scene _scene;
    float _night;
    bool _over;

    public RestSwitch(Scene scene)
    {
        _scene = scene;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    /// <summary>0 là đang thức, 1 là đang ngủ.</summary>
    public float Night { set { if (_night == value) return; _night = value; Invalidate(); } }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Fit(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Fit(); }

    const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;

    void Fit()
    {
        int wide = TextRenderer.MeasureText(Text, Font, Size.Empty, Flags).Width + (int)(Height * 2.15f);
        if (Width != wide) Width = wide;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TranslateTransform(-Left, -Top);
        _scene.Sky(g);
        g.ResetTransform();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Height, tall = h * 0.62f, wide = h * 1.12f, x = h * 0.24f, y = (h - 1 - tall) / 2, knob = tall * 0.78f, rim = (tall - knob) / 2;
        Pill.FillRound(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, h - 1.5f), h / 2 - 1, _scene.Chip(_over ? 255 : 210));
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(_scene.Ink, Math.Max(1, h / 22f)) { DashStyle = DashStyle.Dot };
            using var around = Pill.Round(new RectangleF(2, 2, Width - 5, h - 5), h / 2 - 3);
            g.DrawPath(ring, around);
        }

        // Nút gạt: thức thì nằm bên phải và là mặt trời, ngủ thì sang trái và khuyết thành mặt trăng.
        var track = MainWindow.Mix(Color.FromArgb(62, 146, 84), Color.FromArgb(92, 102, 160), _night);
        Pill.FillRound(g, new RectangleF(x, y, wide, tall), tall / 2, track);
        var at = new RectangleF(x + rim + (wide - tall) * (1 - _night), y + rim, knob, knob);
        using (var light = new SolidBrush(MainWindow.Mix(Color.White, Color.FromArgb(255, 236, 170), _night))) g.FillEllipse(light, at);
        if (_night > 0.02f)
        {
            using var bite = new SolidBrush(track);
            var before = g.Save();
            using var inside = new GraphicsPath();
            inside.AddEllipse(at);
            g.SetClip(inside);
            float cut = knob * (1 - 0.68f * _night);
            g.FillEllipse(bite, at.X + cut, at.Y - knob * 0.14f, knob * 0.95f, knob * 0.95f);
            g.Restore(before);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(x + wide + h * 0.26f), 0, Width, Height - 1), _scene.Ink, Flags);
    }
}

/// <summary>Bảng tên dưới chân con rắn, bấm vào để sửa. Tự rộng ra theo tên và đứng giữa.</summary>
sealed class NameTag : Button
{
    readonly Scene _scene;
    bool _over;

    public NameTag(Scene scene)
    {
        _scene = scene;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Fit(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Fit(); }

    const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;

    void Fit()
    {
        int wide = TextRenderer.MeasureText(Text, Font, Size.Empty, Flags).Width + (int)(Height * 1.65f);
        if (Width != wide) SetBounds((_scene.Width - wide) / 2, Top, wide, Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TranslateTransform(-Left, -Top);
        _scene.Ground(g);
        g.ResetTransform();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Height;
        Pill.FillRound(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, h - 1.5f), h / 2 - 1, _scene.Chip(_over ? 255 : 210));
        if (Focused && ShowFocusCues)
        {
            using var ring = new Pen(_scene.Ink, Math.Max(1, h / 22f)) { DashStyle = DashStyle.Dot };
            using var around = Pill.Round(new RectangleF(2, 2, Width - 5, h - 5), h / 2 - 3);
            g.DrawPath(ring, around);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(h * 0.5f), 0, Width, Height - 1), _scene.Ink, Flags);

        // Cây bút chì nhỏ sau tên.
        g.TranslateTransform(Width - h * 0.98f, h * 0.24f);
        g.ScaleTransform(h * 0.5f, h * 0.5f);
        using var brush = new SolidBrush(Color.FromArgb(_over ? 255 : 150, _scene.Ink));
        g.FillPolygon(brush, (PointF[])[new(0.02f, 0.98f), new(0.1f, 0.68f), new(0.32f, 0.9f)]);
        g.FillPolygon(brush, (PointF[])[new(0.16f, 0.62f), new(0.62f, 0.16f), new(0.84f, 0.38f), new(0.38f, 0.84f)]);
        g.FillPolygon(brush, (PointF[])[new(0.68f, 0.1f), new(0.78f, 0f), new(1f, 0.22f), new(0.9f, 0.32f)]);
    }
}

/// <summary>Nút loa: bật thì có sóng âm, tắt thì có dấu gạch chéo.</summary>
sealed class Speaker(Scene scene) : RoundIcon(scene.Sky)
{
    bool _on = true;
    public bool On { set { if (_on == value) return; _on = value; Invalidate(); } }
    protected override Color Ink => scene.Ink;
    protected override Color Chip(int alpha) => scene.Chip(alpha);

    protected override void Draw(Graphics g, Brush brush, Pen line)
    {
        g.FillPolygon(brush, (PointF[])[new(0.24f, 0.41f), new(0.34f, 0.41f), new(0.49f, 0.28f), new(0.49f, 0.7f), new(0.34f, 0.57f), new(0.24f, 0.57f)]);
        if (_on)
        {
            g.DrawArc(line, 0.44f, 0.38f, 0.2f, 0.22f, -55, 110);
            g.DrawArc(line, 0.42f, 0.28f, 0.35f, 0.42f, -55, 110);
        }
        else
        {
            g.DrawLine(line, 0.59f, 0.41f, 0.74f, 0.57f);
            g.DrawLine(line, 0.74f, 0.41f, 0.59f, 0.57f);
        }
    }
}

/// <summary>Mũi tên hai bên con vật, bấm để đổi sang con khác.</summary>
sealed class Arrow(Scene scene, bool right) : RoundIcon(scene.Ground)
{
    protected override Color Ink => scene.Ink;
    protected override Color Chip(int alpha) => scene.Chip(alpha);

    protected override void Draw(Graphics g, Brush brush, Pen line)
    {
        float tip = right ? 0.6f : 0.4f, back = right ? 0.42f : 0.58f;
        line.Width = 0.09f;
        g.DrawLines(line, (PointF[])[new(back, 0.29f), new(tip, 0.5f), new(back, 0.71f)]);
    }
}

/// <summary>Nút đổi ngôn ngữ: hai chữ cái của thứ tiếng đang dùng.</summary>
sealed class Letters(Scene scene) : RoundIcon(scene.Sky)
{
    protected override Color Ink => scene.Ink;
    protected override Color Chip(int alpha) => scene.Chip(alpha);

    protected override void Draw(Graphics g, Brush brush, Pen line)
    {
        using var shape = new GraphicsPath();
        using var family = new FontFamily("Segoe UI");
        using var middle = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        shape.AddString(Tr("VI", "EN"), family, (int)FontStyle.Bold, 40, new PointF(49, 48), middle); // vẽ to rồi thu lại, chữ cỡ dưới 1 thì GDI+ làm tròn mất
        using var small = new Matrix(0.01f, 0, 0, 0.01f, 0, 0);
        shape.Transform(small);
        g.FillPath(brush, shape);
    }
}

/// <summary>Nút tải lại: mũi tên vòng tròn.</summary>
sealed class Reloader(Action<Graphics> behind) : RoundIcon(behind)
{
    protected override void Draw(Graphics g, Brush brush, Pen line)
    {
        g.DrawArc(line, 0.3f, 0.31f, 0.4f, 0.4f, -15, 280);
        g.FillPolygon(brush, (PointF[])[new(0.48f, 0.19f), new(0.48f, 0.43f), new(0.67f, 0.31f)]);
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
sealed partial class Scene : Control
{
    readonly SnakePainter _painter = new();
    readonly Canvas _canvas = new();
    Snake? _model;
    Rectangle _box;
    float _night, _scale = 1, _z;
    string _status = "";
    bool _asleep;
    readonly SquirrelPainter _brush = new();
    Squirrel? _pet; // con sóc mẫu
    static readonly World Lawn = Meadow();
    float _sincePet;

    static World Meadow()
    {
        var world = new World();
        world.AddScreen(new Box(0, 0, 3000, 2000));
        world.Build(80);
        return world;
    }

    public Scene()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        _glide.Tick += (_, _) => Glide();
    }

    public float Night { set { if (_night == value) return; _night = value; Invalidate(true); } }
    public Color Ink => MainWindow.Mix(Color.FromArgb(38, 48, 38), Color.White, _night);
    public Color Chip(int alpha) => Color.FromArgb(alpha, MainWindow.Mix(Color.White, Color.FromArgb(18, 22, 48), _night));
    /// <summary>Góc trái có nút quay lại thì nhãn trạng thái đứng bên phải nút đó.</summary>
    public bool Backed { get; init; }
    public float Scale_ { set { if (_scale == value) return; _scale = value; _model = null; } }

    public void Show(float age, int? color, Pattern pattern, bool asleep, string status)
    {
        if (!Coil(age, color, pattern, asleep) && _status == status) return;
        (_asleep, _status) = (asleep, status);
        AccessibleName = status;
        Invalidate();
    }

    /// <summary>Con rắn mẫu vào dáng; trả về true nếu có gì khác trước.</summary>
    bool Coil(float age, int? color, Pattern pattern, bool asleep)
    {
        if (_model != null && MathF.Abs(_model.Age - age) < 0.01f && _painter.Paintjob == color && _painter.Pattern == pattern && _asleep == asleep) return false;
        _model ??= Pose(_scale * 1.2f);
        _model.Grow(1, age);
        _model.Rest(asleep);
        (_painter.Paintjob, _painter.Pattern) = (color, pattern);
        for (int i = 0; i < 12; i++) Draw(); // hướng đầu được làm mượt qua vài khung
        return true;
    }

    /// <summary>Cho một con mẫu bò tới góc rồi khoanh lại trong một thế giới riêng, chỉ để lấy dáng.</summary>
    public static Snake Pose(float scale)
    {
        var world = new World();
        world.AddScreen(new Box(0, 0, 3000, 2000));
        var model = new Snake(scale, new System.Numerics.Vector2(2700, 1900), Skin.Snake, 1, 5);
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
        if (_sliding || _kind == Kind.Squirrel && _locked) return;
        if (_kind == Kind.Squirrel)
        {
            if (_pet == null) return;
            _z = (_z + dt * 0.4f) % 1;
            if ((_sincePet += dt) < 0.075f) return;
            _pet.Model(_asleep, Lawn, _sincePet);
            _sincePet = 0;
            Invalidate(new Rectangle((int)(80 * _scale), 0, (int)(200 * _scale), Height));
            return;
        }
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

    /// <summary>Bầu trời, sao, mặt trời hoặc mặt trăng.</summary>
    public void Sky(Graphics g)
    {
        float k = _scale, w = Width, h = Height;
        Color top = MainWindow.Mix(Color.FromArgb(176, 220, 236), Color.FromArgb(24, 30, 62), _night), low = MainWindow.Mix(Color.FromArgb(238, 246, 222), Color.FromArgb(74, 82, 130), _night);
        using (var sky = new LinearGradientBrush(new RectangleF(0, -1, w, h + 2), top, low, LinearGradientMode.Vertical)) g.FillRectangle(sky, 0, 0, w, h);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Sao hiện dần; mặt trời lặn xuống sau đồi thì mặt trăng mọc lên.
        (float X, float Y, float R)[] stars = [(40, 62, 1.4f), (78, 34, 1.1f), (118, 78, 1), (150, 26, 1.5f), (206, 50, 1), (236, 22, 1.3f), (330, 92, 1.2f), (24, 110, 1), (316, 60, 1)];
        using (var star = new SolidBrush(Color.FromArgb((int)(220 * _night), 255, 250, 225)))
            foreach (var s in stars) g.FillEllipse(star, (s.X - s.R) * k, (s.Y - s.R) * k, 2 * s.R * k, 2 * s.R * k);
        Disc(g, 270 * k, (46 + 160 * _night) * k, 19 * k, Color.FromArgb(255, 206, 92));
        float moon = (46 + 160 * (1 - _night)) * k;
        Disc(g, 270 * k, moon, 17 * k, Color.FromArgb(246, 240, 214));
        using (var crater = new SolidBrush(Color.FromArgb(226, 218, 186)))
        {
            g.FillEllipse(crater, 262 * k, moon - 8 * k, 7 * k, 7 * k);
            g.FillEllipse(crater, 273 * k, moon + 1 * k, 5 * k, 5 * k);
        }
    }

    /// <summary>Bầu trời và mấy ngọn đồi: nền sau những thứ đặt dưới chân con rắn.</summary>
    public void Ground(Graphics g)
    {
        Sky(g);
        Hill(g, -70, 148, 260, 140, MainWindow.Mix(Color.FromArgb(190, 222, 156), Color.FromArgb(52, 66, 98), _night));
        Hill(g, 170, 152, 280, 140, MainWindow.Mix(Color.FromArgb(178, 214, 142), Color.FromArgb(46, 60, 90), _night));
        Hill(g, -60, 164, 480, 150, MainWindow.Mix(Color.FromArgb(146, 194, 106), Color.FromArgb(36, 50, 74), _night));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float k = _scale, w = Width;
        Ground(g);

        if (_stills[0] != null) PaintLine(g);
        else Stand(g, Kind.Snake);

        if (!Backed) return; // cửa sổ chính có nút ngủ ghi luôn trạng thái ở góc đó
        using var font = new Font("Segoe UI Semibold", 12.5f * k, GraphicsUnit.Pixel);
        var size = g.MeasureString(_status, font);
        var chip = new RectangleF(46 * k, 14 * k, size.Width + 16 * k, 24 * k);
        Pill.FillRound(g, chip, 12 * k, Chip(210));
        using var ink = new SolidBrush(Ink);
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
            _brush.Dispose();
            _glide.Dispose();
            foreach (var still in _stills) still?.Dispose();
            _canvas.Dispose();
        }
        base.Dispose(disposing);
    }
}
