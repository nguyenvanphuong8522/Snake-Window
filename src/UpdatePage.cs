namespace SnakePet;

/// <summary>Trang chắn cả cửa sổ chính khi có bản mới: tự tải, tự cài rồi mở lại, không có nút quay lại. Nút bấm chỉ để dành cho lúc trục trặc.</summary>
sealed class UpdatePage : Panel
{
    readonly Keeper _keeper;
    readonly Version _latest;
    readonly Scene _scene = new() { TabStop = false, Backed = true };
    readonly Label _head, _text;
    readonly Pill _go, _web, _quit;
    readonly List<Font> _fonts = [];
    Rectangle _bar;
    float _done = -1; // tải được mấy phần; âm là chưa tải
    bool _busy;
    internal static int RetryEvery = 30_000;
    readonly System.Windows.Forms.Timer _again = new() { Interval = RetryEvery }; // rớt mạng thì lát nữa tự thử lại

    public UpdatePage(Keeper keeper, Version latest, float k)
    {
        (_keeper, _latest) = (keeper, latest);
        DoubleBuffered = true;
        BackColor = RankPage.Paper;
        ForeColor = RankPage.Ink;
        _head = new Label { Text = $"Có bản mới {latest}", ForeColor = RankPage.Ink, TextAlign = ContentAlignment.MiddleCenter };
        _text = new Label { ForeColor = RankPage.Faint, TextAlign = ContentAlignment.TopCenter };
        _again.Tick += async (_, _) => await Go();
        _go = new Pill { Text = "Cập nhật ngay", Fill = RankPage.Leaf, ForeColor = Color.White };
        _go.Click += async (_, _) => await Go();
        _web = new Pill { Text = "Tải bằng trình duyệt", Fill = RankPage.Track, ForeColor = RankPage.Ink, Visible = false };
        _web.Click += (_, _) =>
        {
            _again.Stop();
            Say(Release.Browse() ? "Tải xong thì chạy Snake-Setup.exe để cập nhật." : "Không mở được trình duyệt.");
        };
        _quit = new Pill { Text = "Thoát", Fill = RankPage.Track, ForeColor = RankPage.Ink };
        _quit.Click += (_, _) => BeginInvoke(_keeper.Quit);
        Controls.AddRange([_scene, _head, _text, _go, _web, _quit]);
        Arrange(k);
        var pet = keeper.Chosen;
        _scene.Show((float)Growth.Maturity(pet.State.Grown), pet.Paintjob, pet.State.Pattern, keeper.Resting, "Đợi bản mới");
    }

    /// <summary>Tự bắt đầu cập nhật; lần trước đã tự cài mà không được thì để người chơi bấm.</summary>
    public void Begin()
    {
        if (!Release.Tried(_latest)) { _ = Go(); return; }
        _web.Visible = true;
        Say("Lần trước chưa cài được bản mới.\nBạn thử lại, hoặc tải về rồi tự chạy.", true);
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
        _scene.Bounds = Box(0, 0, 360, 190);
        _scene.Scale_ = k;
        _head.Bounds = Box(16, 214, 328, 32);
        _head.Font = Face("Segoe UI Semibold", 21);
        _text.Bounds = Box(24, 254, 312, 58);
        _text.Font = _web.Font = _quit.Font = Face("Segoe UI", 13.5f);
        _bar = Box(40, 326, 280, 10);
        _go.Bounds = Box(40, 350, 280, 50);
        _go.Font = Face("Segoe UI Semibold", 19);
        _web.Bounds = Box(84, 414, 192, 36);
        _quit.Bounds = Box(130, 474, 100, 36);
        foreach (var font in old) font.Dispose();
        Invalidate();
    }

    void Say(string text, bool bad = false) => (_text.Text, _text.ForeColor) = (text, bad ? RankPage.Notice : RankPage.Faint);

    async Task Go()
    {
        if (_busy) return;
        _busy = true;
        _again.Stop();
        _go.Text = "Đang tải…";
        _go.Enabled = _web.Visible = false;
        Say("Đang tải bản mới, xong thì tự cài.\nRắn của bạn vẫn giữ nguyên.");
        var progress = new Progress<float>(part =>
        {
            if (!_busy) return;
            _done = part;
            _go.Text = $"Đang tải {part * 100:0}%";
            Invalidate(_bar);
        });
        var (file, error) = await Release.Fetch(_latest, progress);
        if (IsDisposed) return;
        if (file != null)
        {
            Release.Remember(_latest);
            Say("Đang cài. Rắn sẽ tự đóng rồi mở lại.");
            _go.Text = "Đang cài…";
            await Release.Install(file); // cài được thì chương trình này đã bị đóng, không tới dòng dưới
            if (IsDisposed) return;
            error = Release.Trouble.Install;
        }
        (_busy, _done) = (false, -1);
        Invalidate(_bar);
        if (error == Release.Trouble.Missing) { Release.Forget(); _keeper.Unlock(); return; } // lỗi của bản mới, không bắt người chơi chịu
        _go.Text = "Thử lại";
        _go.Enabled = _web.Visible = true;
        Say(error == Release.Trouble.Install ? "Chưa cài được bản mới.\nBạn thử lại, hoặc tải về rồi tự chạy." : "Chưa tải được bản mới, bạn xem lại mạng nhé.\nLát nữa app tự thử lại.", true);
        if (error == Release.Trouble.Network) _again.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_done < 0) return;
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Pill.FillRound(e.Graphics, _bar, _bar.Height / 2f, RankPage.Track);
        Pill.FillRound(e.Graphics, new RectangleF(_bar.X, _bar.Y, Math.Max(_bar.Height, _bar.Width * _done), _bar.Height), _bar.Height / 2f, RankPage.Leaf);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _again.Dispose();
            foreach (var font in _fonts) font.Dispose();
        }
        base.Dispose(disposing);
    }
}
