using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>
/// Cửa sổ trong suốt vừa khít con rắn. Chỗ trong suốt để chuột bấm xuyên qua, và cửa sổ không bao giờ lấy focus.
/// </summary>
sealed unsafe class PetWindow : Form
{
    const int WM_FRAME = Native.WM_APP + 1;

    readonly World _world = new();
    readonly SnakePainter _painter = new();
    readonly PetState _state = PetState.Load();
    Snake _snake;
    readonly NotifyIcon _tray;
    readonly ContextMenuStrip _menu;
    readonly Icon _icon;

    readonly Canvas _canvas = new();

    readonly Thread _pacer;
    readonly AutoResetEvent _wake = new(false);
    nint _hwnd;
    volatile bool _running = true, _idle, _hidden;
    int _pending;
    long _last = Stopwatch.GetTimestamp();
    float _sinceScan = 1, _sinceCheck, _sinceSave;
    bool _saveFailed;

    public PetWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "Snake";

        var area = Screen.PrimaryScreen!.WorkingArea;
        float scale = DeviceDpi / 96f;
        _snake = new Snake(scale, new Vector2(area.Left + area.Width * 0.5f, area.Top + 30 * scale),
            _state.Skin, _state.Size);
        Bounds = SnakePainter.Bounds(_snake);

        _menu = new ContextMenuStrip();
        var age = _menu.Items.Add("");
        age.Enabled = false;
        _menu.Opening += (_, _) => age.Text = DescribeAge();
        _menu.Items.Add(new ToolStripSeparator());
        AddSkin("Con rắn", Skin.Snake);
        AddSkin("Con sâu", Skin.Worm);
        AddStartSizes();
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Thả từ trên xuống", null, (_, _) => DropFromTop());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Thoát", null, (_, _) => Close());

        _icon = MakeIcon();
        _tray = new NotifyIcon { Icon = _icon, Text = "Snake", ContextMenuStrip = _menu, Visible = true };

        _pacer = new Thread(Pace) { IsBackground = true, Name = "Frame pacer" };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _hwnd = Handle;
        _pacer.Start();
    }

    // ------------------------------------------------------------------ nhịp khung hình

    /// <summary>Luồng riêng chờ nhịp quét màn hình rồi báo cho luồng giao diện vẽ khung kế tiếp.</summary>
    void Pace()
    {
        var clock = new Stopwatch();
        while (_running)
        {
            if (_hidden) _wake.WaitOne(1000);
            else if (_idle) _wake.WaitOne(60);
            else
            {
                clock.Restart();
                // Khi màn hình tắt hoặc khoá, DwmFlush trả về ngay: tự ngủ để không chiếm CPU.
                if (Native.DwmFlush() != 0 || clock.Elapsed.TotalMilliseconds < 0.5) Thread.Sleep(8);
            }
            if (_running && Interlocked.Exchange(ref _pending, 1) == 0) Native.PostMessage(_hwnd, WM_FRAME, 0, 0);
        }
    }

    void Frame()
    {
        long now = Stopwatch.GetTimestamp();
        float dt = (float)((now - _last) / (double)Stopwatch.Frequency);
        _last = now;

        // Máy vừa thức dậy sau khi ngủ thì không tính quãng đã ngủ.
        _state.Hours += Math.Min(dt, 2) / 3600;
        _snake.Grow(_state.Size);
        _sinceSave += dt;
        if (_sinceSave >= 60) Save();

        _sinceCheck += dt;
        if (_sinceCheck >= 1)
        {
            _sinceCheck = 0;
            CheckFullscreen();
            const uint NoMoveNoSizeNoActivate = 0x1 | 0x2 | 0x10;
            if (!_hidden) Native.SetWindowPos(_hwnd, -1, 0, 0, 0, 0, NoMoveNoSizeNoActivate); // giữ nằm trên cùng
        }
        if (_hidden) return;

        _sinceScan += dt;
        if (_sinceScan >= 0.012f)
        {
            _sinceScan = 0;
            DesktopScanner.Scan(_world, _hwnd, _snake.Radius * 2.4f);
        }

        if (_snake.Mode == Mode.Held)
        {
            var c = Cursor.Position;
            _snake.MoveHeld(new Vector2(c.X, c.Y));
        }
        Vector2 head = _snake.Nodes[0], tail0 = _snake.Nodes[^1];
        // Lúc nghỉ mỗi khung dài khoảng 60 ms, dài hơn mức một bước mô phỏng nhận.
        for (float left = Math.Min(dt, 0.2f); left > 0; left -= 0.05f) _snake.Step(Math.Min(left, 0.05f), _world);
        var tail = _snake.Nodes[^1];
        _idle = _snake.Resting && Vector2.Distance(head, _snake.Nodes[0]) + Vector2.Distance(tail0, tail) < 1; // cửa sổ bị kéo thì vẽ đủ nhịp
        Render();
    }

    /// <summary>Ẩn rắn khi có game, video hoặc trình chiếu toàn màn hình.</summary>
    void CheckFullscreen()
    {
        bool full = SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4;
        if (full == _hidden) return;
        _hidden = full;
        Visible = !full;
    }

    [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int state);

    void AddSkin(string name, Skin skin)
    {
        var item = new ToolStripMenuItem(name, null, (_, _) => ChangeSkin(skin));
        _menu.Items.Add(item);
        _menu.Opening += (_, _) => item.Checked = _snake.Skin == skin;
    }

    void ChangeSkin(Skin skin)
    {
        if (skin == _state.Skin) return;
        _state.Skin = skin;
        Remake();
    }

    void AddStartSizes()
    {
        var menu = new ToolStripMenuItem("Cỡ ban đầu");
        foreach (var (name, size) in new[] { ("Tí hon", 0.35), ("Bé", 0.45), ("Vừa", 0.7), ("Lớn", 1.0), ("Rất lớn", 1.3) })
        {
            var item = new ToolStripMenuItem($"{name} ({size * 100:0}%)", null, (_, _) =>
            {
                _state.StartSize = size;
                Remake();
            });
            menu.DropDownItems.Add(item);
            _menu.Opening += (_, _) => item.Checked = Math.Abs(_state.StartSize - size) < 0.001;
        }
        _menu.Items.Add(menu);
    }

    /// <summary>Dựng lại con vật tại chỗ theo skin và cỡ vừa chọn; tuổi giữ nguyên.</summary>
    void Remake()
    {
        _snake = _snake.Remake(_state.Skin, _state.Size);
        Save();
        _idle = false;
        _wake.Set();
    }

    string DescribeAge()
    {
        var t = TimeSpan.FromHours(_state.Hours);
        string time = t.TotalHours >= 1 ? $"{(int)t.TotalHours} giờ {t.Minutes} phút" : $"{t.Minutes} phút";
        return $"Đã nuôi {time}, lớn được {Growth.Maturity(_state.Hours) * 100:0}%";
    }

    void Save()
    {
        _sinceSave = 0;
        if (_state.Save() || _saveFailed) return;
        _saveFailed = true; // chỉ báo một lần
        _tray.ShowBalloonTip(8000, "Snake", "Không lưu được kích thước: thư mục chứa Snake.exe không cho ghi file.", ToolTipIcon.Warning);
    }

    void DropFromTop()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        _snake.Drop(new Vector2(area.Left + area.Width * (0.2f + 0.6f * Random.Shared.NextSingle()), area.Top + 30 * _snake.Scale));
        _idle = false;
        _wake.Set();
    }

    // ------------------------------------------------------------------ vẽ

    void Render()
    {
        var box = SnakePainter.Bounds(_snake);
        _painter.Paint(_canvas, _snake, box);

        var dst = new Native.POINT { X = box.X, Y = box.Y };
        var src = default(Native.POINT);
        var size = new Native.SIZE { W = box.Width, H = box.Height };
        var blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
        Native.UpdateLayeredWindow(_hwnd, 0, &dst, &size, _canvas.Dc, &src, 0, &blend, 2);
    }

    static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var body = new Pen(Color.FromArgb(98, 190, 84), 7) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawCurve(body, [new Point(4, 26), new Point(12, 18), new Point(19, 24), new Point(26, 9)]);
            g.FillEllipse(Brushes.White, 22, 4, 7, 7);
            g.FillEllipse(Brushes.Black, 25, 6, 3, 3);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    // ------------------------------------------------------------------ chuột

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_FRAME:
                try { Frame(); }
                finally { Interlocked.Exchange(ref _pending, 0); }
                return;
            case Native.WM_MOUSEACTIVATE:
                m.Result = Native.MA_NOACTIVATE;
                return;
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var c = Cursor.Position;
        _snake.Grab(new Vector2(c.X, c.Y));
        Capture = true;
        _idle = false;
        _wake.Set();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) _snake.Release();
        else if (e.Button == MouseButtons.Right) _menu.Show(Cursor.Position);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) _snake.Release();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _running = false;
        _wake.Set();
        _state.Save();
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _canvas.Dispose();
        _painter.Dispose();
        base.OnFormClosed(e);
    }
}
