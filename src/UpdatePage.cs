namespace SnakePet;

/// <summary>Trang chắn cả cửa sổ chính khi có bản mới: tự tải, tự cài rồi mở lại, không có nút quay lại. Nút bấm chỉ để dành cho lúc trục trặc.
/// Bản cài từ Microsoft Store thì khác: người chơi bấm mới cập nhật, Store lo việc tải và cài, và được để sau.</summary>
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
        _head = new Label { Text = Store.Here ? Tr("Có bản mới", "A new version is here") : Tr($"Có bản mới {latest}", $"Version {latest} is here"), ForeColor = RankPage.Ink, TextAlign = ContentAlignment.MiddleCenter };
        _text = new Label { ForeColor = RankPage.Faint, TextAlign = ContentAlignment.TopCenter };
        _again.Tick += async (_, _) => await Go();
        _go = new Pill { Text = Tr("Cập nhật ngay", "Update now"), Fill = RankPage.Leaf, ForeColor = Color.White };
        _go.Click += async (_, _) => await Go();
        _web = new Pill { Text = Store.Here ? Tr("Để sau", "Later") : Tr("Tải bằng trình duyệt", "Download in browser"), Fill = RankPage.Track, ForeColor = RankPage.Ink, Visible = Store.Here };
        _web.Click += (_, _) =>
        {
            if (Store.Here)
            {
                Release.Later();
                if (FindForm() is MainWindow window) window.BeginInvoke(window.GoHome);
                return;
            }
            _again.Stop();
            Say(Release.Browse() ? Tr("Tải xong thì chạy Snake-Setup.exe để cập nhật.", "When it's downloaded, run Snake-Setup.exe to update.") : Tr("Không mở được trình duyệt.", "Couldn't open the browser."));
        };
        _quit = new Pill { Text = Tr("Thoát", "Exit"), Fill = RankPage.Track, ForeColor = RankPage.Ink, Visible = !Store.Here };
        _quit.Click += (_, _) => BeginInvoke(_keeper.Quit);
        Controls.AddRange([_scene, _head, _text, _go, _web, _quit]);
        Arrange(k);
        var pet = keeper.Chosen;
        _scene.Show((float)Growth.Maturity(pet.State.Grown), pet.Paintjob, pet.State.Pattern, keeper.Resting, Tr("Đợi bản mới", "Waiting for the update"));
    }

    /// <summary>Tự bắt đầu cập nhật; lần trước đã tự cài mà không được thì để người chơi bấm.</summary>
    public void Begin()
    {
        if (Store.Here) { Say(Tr("Microsoft Store sẽ tải và cài bản mới.\nRắn của bạn vẫn giữ nguyên.", "Microsoft Store will download and install it.\nYour snake stays just as it is.")); return; }
        if (!Release.Tried(_latest)) { _ = Go(); return; }
        _web.Visible = true;
        Say(Tr("Lần trước chưa cài được bản mới.\nBạn thử lại, hoặc tải về rồi tự chạy.", "The last update didn't install.\nTry again, or download it and run it yourself."), true);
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
        if (Store.Here) { await GoStore(); return; }
        _again.Stop();
        _go.Text = Tr("Đang tải…", "Downloading…");
        _go.Enabled = _web.Visible = false;
        Say(Tr("Đang tải bản mới, xong thì tự cài.\nRắn của bạn vẫn giữ nguyên.", "Downloading the new version, then installing it.\nYour snake stays just as it is."));
        var progress = new Progress<float>(part =>
        {
            if (!_busy) return;
            _done = part;
            _go.Text = Tr($"Đang tải {part * 100:0}%", $"Downloading {part * 100:0}%");
            Invalidate(_bar);
        });
        var (file, error) = await Release.Fetch(_latest, progress);
        if (IsDisposed) return;
        if (file != null)
        {
            Release.Remember(_latest);
            Say(Tr("Đang cài. Rắn sẽ tự đóng rồi mở lại.", "Installing. The snake will close and open again."));
            _go.Text = Tr("Đang cài…", "Installing…");
            await Release.Install(file); // cài được thì chương trình này đã bị đóng, không tới dòng dưới
            if (IsDisposed) return;
            error = Release.Trouble.Install;
        }
        (_busy, _done) = (false, -1);
        Invalidate(_bar);
        if (error == Release.Trouble.Missing) { Release.Forget(); _keeper.Unlock(); return; } // lỗi của bản mới, không bắt người chơi chịu
        _go.Text = Tr("Thử lại", "Try again");
        _go.Enabled = _web.Visible = true;
        Say(error == Release.Trouble.Install ? Tr("Chưa cài được bản mới.\nBạn thử lại, hoặc tải về rồi tự chạy.", "The new version didn't install.\nTry again, or download it and run it yourself.") : Tr("Chưa tải được bản mới, bạn xem lại mạng nhé.\nLát nữa app tự thử lại.", "Couldn't download the update. Check your connection.\nThe app will try again shortly."), true);
        if (error == Release.Trouble.Network) _again.Start();
    }

    async Task GoStore()
    {
        _go.Text = Tr("Đang cập nhật…", "Updating…");
        _go.Enabled = _web.Visible = false;
        Say(Tr("Nếu Microsoft Store hỏi thì bấm đồng ý.\nRắn sẽ tự đóng để cài bản mới.", "If Microsoft Store asks, choose to install.\nThe snake will close while it updates."));
        _keeper.Save(); // tới lúc cài thì Windows đóng ngang
        var end = await Store.Install(FindForm()!.Handle);
        if (IsDisposed) return;
        _busy = false;
        if (end == Store.Outcome.Done) // mà vẫn còn chạy tới đây
        {
            _go.Text = Tr("Đã cài xong", "Installed");
            _quit.Visible = true;
            Say(Tr("Thoát ra rồi mở lại để dùng bản mới.", "Exit and open it again to use the new version."));
            return;
        }
        _go.Text = end == Store.Outcome.Failed ? Tr("Thử lại", "Try again") : Tr("Cập nhật ngay", "Update now");
        _go.Enabled = _web.Visible = true;
        if (end == Store.Outcome.Failed) Say(Tr("Chưa cập nhật được, bạn xem lại mạng nhé.\nCứ để sau thì Microsoft Store cũng tự cập nhật.", "The update didn't go through. Check your connection.\nIf you leave it, Microsoft Store will update it later."), true);
        else Begin();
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
