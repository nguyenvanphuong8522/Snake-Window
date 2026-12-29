using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>Người nuôi: giữ cả đàn, icon ở khay, cửa sổ chính, và nhịp khung hình dùng chung cho mọi con.</summary>
sealed partial class Keeper : ApplicationContext
{
    const int WM_FRAME = Native.WM_APP + 1, WM_PANEL = Native.WM_APP + 2;

    /// <summary>Cửa sổ ẩn chỉ để nhận tin từ luồng khác.</summary>
    sealed class Mailbox : NativeWindow
    {
        readonly Action<int> _read;
        public Mailbox(Action<int> read)
        {
            _read = read;
            CreateHandle(new CreateParams { Parent = -3 }); // chỉ nhận tin, không hiện
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg is WM_FRAME or WM_PANEL) _read(m.Msg);
            else base.WndProc(ref m);
        }
    }

    readonly Nest _nest = Nest.Load();
    readonly List<PetWindow> _pets = [];
    readonly World _world = new();
    readonly ContextMenuStrip _menu = new();
    readonly NotifyIcon _tray;
    readonly Icon _icon;
    readonly Mailbox _mail;
    readonly nint _mailAt;
    readonly Thread _pacer;
    readonly Front _front;
    readonly AutoResetEvent _wake = new(false);
    ColorWindow? _colors;
    MainWindow? _panel;
    readonly ToolStripItem _open, _exit;

    volatile bool _running = true, _idle, _hidden, _asleep;
    int _pending;
    long _last = Stopwatch.GetTimestamp(), _frames;
    float _sinceScan = 1, _sinceLayer = 1, _sinceCheck = 1, _sinceSave, _sinceHide, _sinceRank = 3500; // gửi điểm lần đầu sau khi mở chừng hai phút
    bool _saveFailed;
#if !TUNE
    float _sinceNumbers = 300; // mở lên là hỏi ngay
#endif

    public Keeper()
    {
        English = _nest.Language == "en";
        _front = new Front(Climb);
        DesktopIcons.ShowAll(); // lần trước bị tắt ngang lúc đang no thì icon vẫn còn bị giấu
        var open = _open = _menu.Items.Add(Tr("Mở ", "Open ") + MainWindow.AppName, null, (_, _) => ShowPanel());
        open.Font = new Font(open.Font, FontStyle.Bold);
#if TUNE
        if (!Twin.Second)
        {
            _menu.Items.Add("Mở app thứ hai", null, (_, _) => Twin.Open());
            _menu.Items.Add("Bảng chỉnh số của app", null, (_, _) => ShowTuner(false));
            _menu.Items.Add("Bảng chỉnh số của máy chủ", null, (_, _) => ShowTuner(true));
        }
#endif
        _exit = _menu.Items.Add(Tr("Thoát", "Exit"), null, (_, _) => Quit());

        _icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;
        _tray = new NotifyIcon { Icon = _icon, Text = MainWindow.Caption, ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowPanel(); };

        _mail = new Mailbox(Read);
        _mailAt = _mail.Handle;
        Gather();
        _pacer = new Thread(Pace) { IsBackground = true, Name = "Frame pacer" };
        _pacer.Start();
        ShowPanel();
#if TUNE
        if (Twin.Second) return;
        ShowTuner(true);
        ShowTuner(false);
#endif
    }

    // ------------------------------------------------------------------ đàn rắn

    public IReadOnlyList<PetWindow> Pets => _pets;
    /// <summary>Con đang được xem trong cửa sổ chính.</summary>
    public PetWindow Chosen { get; private set; } = null!;
    public bool Resting => _nest.Resting;

    public void Choose(PetWindow pet)
    {
        if (Chosen == pet) return;
        _colors?.Close();
        Chosen = pet;
        _panel?.Reload();
    }

    /// <summary>Nuôi bấy nhiêu con. Bớt đi thì những con sau cùng chỉ vắng mặt; tuổi và màu của chúng vẫn được giữ cho lần nuôi lại.</summary>
    public void Raise(int count)
    {
        count = Math.Clamp(count, 1, Nest.Most);
        if (count == _nest.Count) return;
        _nest.Count = count;
        Gather();
        Save();
    }

    /// <summary>Mở thêm hoặc đóng bớt cho khớp với số con muốn nuôi.</summary>
    void Gather()
    {
        while (_pets.Count > _nest.Count)
        {
            var gone = _pets[^1];
            _pets.RemoveAt(_pets.Count - 1);
            if (Chosen == gone) Choose(_pets[^1]);
            gone.Depart();
            HideIcons();
        }
        while (_pets.Count < _nest.Count)
        {
            var pet = new PetWindow(this, _nest.Get(_pets.Count));
            _pets.Add(pet);
            Chosen ??= pet;
            GiveSpots();
            pet.Arrive();
        }
        _sinceLayer = 1;
        _sinceHide = 4; // con vừa tới có thể còn icon trong bụng từ lần trước
        Wake();
    }

    /// <summary>Mỗi con một chỗ ngủ, xếp hàng từ góc phải sang trái.</summary>
    void GiveSpots()
    {
        float at = 0, width = Screen.PrimaryScreen!.WorkingArea.Width * 0.8f;
        foreach (var pet in _pets)
        {
            pet.Snake.HomeShift = at % width;
            at += pet.Snake.Radius * 13;
        }
    }

    public void ToggleRest()
    {
        _nest.Resting = !_nest.Resting;
        GiveSpots();
        foreach (var pet in _pets) pet.Snake.Rest(_nest.Resting);
        Save();
        Wake();
    }

    // ------------------------------------------------------------------ chỉ hiện ngoài desktop

    public bool DesktopOnly => _nest.DesktopOnly;
    NativeWindow? _mark; // cửa sổ mốc: không hiện, luôn nằm ngay trên desktop
    bool _covered;       // đang bị các cửa sổ khác che kín

    public void ToggleDesktopOnly()
    {
        _nest.DesktopOnly = !_nest.DesktopOnly;
        _sinceLayer = _sinceScan = 1;
        Save();
        Wake();
    }

    /// <summary>Đưa cả đàn về đúng lớp. Lúc Windows đang nhấc desktop lên (Win + D) thì phải nổi lên theo, không thì bị chính desktop che.</summary>
    void Settle()
    {
        _sinceLayer = 0;
        bool behind = _nest.DesktopOnly;
        _covered = behind;
        if (behind)
        {
            if (_mark == null)
            {
                _mark = new NativeWindow();
                _mark.CreateHandle(new CreateParams { Style = unchecked((int)0x80000000), ExStyle = Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE });
                PetWindow.Layer(_mark.Handle, true);
            }
            foreach (var pet in _pets)
            {
                var (raised, covered) = DesktopScanner.Look(_mark.Handle, pet.Snake.Nodes);
                behind &= !raised;
                _covered &= covered && pet.Snake.Mode != Mode.Held;
            }
        }
        foreach (var pet in _pets) pet.Layer(behind);
    }

    public bool Sound => _nest.Sound;
    /// <summary>Lúc này có nên kêu không: đã bật tiếng, không bị che, và có người đang dùng máy.</summary>
    public bool Audible => _audible && _nest.Sound && !_covered;
    bool _audible;

    /// <summary>Có người đang ngồi trước máy và thấy được con rắn đang thức.</summary>
    public bool Watched => !_hidden && !_covered && !_asleep && !_nest.Resting && Away() < 60;

    /// <summary>Một con vừa lột da: lưu lại ngay, lần đầu thì chỉ cho biết lớp da cũ để làm gì.</summary>
    public void Shed(PetWindow pet)
    {
        Save();
        _panel?.Reload();
        if (pet.State.Skins.Count == 1)
            _tray.ShowBalloonTip(8000, MainWindow.AppName, Tr("Rắn đang lột da lần đầu. Bấm vào lớp da cũ để cất đi, xem lại ở nút \"Da đã lột\" trong cửa sổ chính.", "Your snake is shedding for the first time. Click the old skin to put it away; find it again under \"Old skins\" in the main window."), ToolTipIcon.None);
    }

    /// <summary>Bao nhiêu giây rồi không ai chạm chuột hay bàn phím.</summary>
    static float Away()
    {
        var last = new LASTINPUTINFO { Size = 8 };
        return GetLastInputInfo(ref last) == 0 ? 0 : (uint)(Environment.TickCount - last.Time) / 1000f;
    }

    struct LASTINPUTINFO { public uint Size; public int Time; }
    [DllImport("user32")] static extern int GetLastInputInfo(ref LASTINPUTINFO last);

    public void ToggleSound()
    {
        _nest.Sound = !_nest.Sound;
        if (_nest.Sound) Hiss.Play(); // cho nghe thử luôn
        else Hiss.Stop();
        Save();
    }

    public void Wake()
    {
        _idle = _asleep = false;
        foreach (var pet in _pets) pet.Idle = false;
        _wake.Set();
    }

    // ------------------------------------------------------------------ nhịp khung hình

    /// <summary>Luồng riêng chờ nhịp quét màn hình rồi báo cho luồng giao diện vẽ khung kế tiếp.</summary>
    void Pace()
    {
        var clock = new Stopwatch();
        while (_running)
        {
            if (_hidden) _wake.WaitOne(1000);
            else if (_idle) _wake.WaitOne(_asleep ? 80 : 60);
            else
            {
                clock.Restart();
                // Khi màn hình tắt hoặc khoá, DwmFlush trả về ngay: tự ngủ để không chiếm CPU.
                if (Native.DwmFlush() != 0 || clock.Elapsed.TotalMilliseconds < 0.5) Thread.Sleep(8);
            }
            if (_running && Interlocked.Exchange(ref _pending, 1) == 0) Native.PostMessage(_mailAt, WM_FRAME, 0, 0);
        }
    }

    void Read(int message)
    {
        if (message == WM_PANEL) { ShowPanel(); return; }
        try { if (_running) Frame(); }
        finally { Interlocked.Exchange(ref _pending, 0); }
    }

    void Frame()
    {
        long now = Stopwatch.GetTimestamp();
        float dt = (float)((now - _last) / (double)Stopwatch.Frequency);
        _last = now;
        _frames++;
        if (Locked) return;

        foreach (var pet in _pets) pet.Live(dt);
        _sinceSave += dt;
        if (_sinceSave >= 60) Save();
        _sinceRank += dt;
        if (_sinceRank >= 3600)
        {
            _sinceRank = 0;
            if (Ranked && Cloud.Available) _ = SendScore(false); // lỗi mạng thì thôi, giờ sau gửi lại
        }
        _sinceOnline += dt;
        if (_sinceOnline >= SaveOnlineEvery)
        {
            _sinceOnline = 0;
            if (SignedIn && Cloud.Available) _ = SaveOnline();
        }
#if !TUNE // đang kéo thử thì đừng để số từ mạng chen vào
        _sinceNumbers += dt;
        if (_sinceNumbers >= 300)
        {
            _sinceNumbers = 0;
            Numbers.Ask();
        }
#endif
        _sinceCheck += dt;
        if (_sinceCheck >= 1)
        {
            _sinceCheck = 0;
            if (_pets.All(p => p.Snake is { Biting: false, Mode: not (Mode.Eating or Mode.Held), Molt: not (Molt.Rub or Molt.Out) })) Numbers.Use();
            CheckFullscreen();
            _audible = _nest.Sound && (Config.HissVolume > 0 || Config.ThudVolume > 0) && !_hidden && !_asleep && !_covered && Away() < 120;
            Hiss.Hold(_audible);
            Thud.Hold(_audible);
            GiveSpots();
            _front.Settle();
            if (!_hidden) foreach (var pet in _pets) pet.StayInLayer();
        }
        _sinceHide += dt;
        if (_sinceHide >= 4) HideIcons(); // icon có thể vừa được sắp xếp lại
        if (_hidden) return;

        _sinceLayer += dt;
        if (_sinceLayer >= 0.1f) Settle();
        _sinceScan += dt;
        if (_sinceScan >= (_asleep ? 0.25f : 0.012f))
        {
            _sinceScan = 0;
            DesktopScanner.Scan(_world, !_nest.DesktopOnly); // ở dưới các cửa sổ thì không leo lên chúng nữa
        }

        // Từ ba con trở lên thì chia nhau vẽ xen kẽ cho nhẹ; không thưa hơn một phần ba nhịp màn hình kẻo giật.
        int busy = 0;
        foreach (var pet in _pets) if (!pet.Idle) busy++;
        int turns = Math.Clamp((busy + 1) / 2, 1, 3);
        bool idle = true, asleep = true;
        for (int i = 0; i < _pets.Count; i++)
        {
            _pets[i].Frame(dt, _world, (_frames + i) % turns == 0);
            idle &= _pets[i].Idle;
            asleep &= _pets[i].Snake.Asleep;
        }
        (_idle, _asleep) = (idle || _covered, asleep); // không ai thấy thì chạy thưa cho nhẹ máy
    }

    /// <summary>Ẩn cả đàn khi có game, video, trình chiếu toàn màn hình, hoặc khi đang ở trong đấu trường.</summary>
    void CheckFullscreen()
    {
        bool full = Locked || _arena != null || SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4;
        if (full == _hidden) return;
        _hidden = full;
        foreach (var pet in _pets) pet.Visible = !full;
    }

    /// <summary>Đang bắt cập nhật: cả đàn ẩn đi, đứng yên, không lớn thêm.</summary>
    public bool Locked { get; private set; }

    public void Lock()
    {
        Locked = true;
        _colors?.Close();
        _arena?.Close();
        Hiss.Hold(false);
        Thud.Hold(false);
        DesktopIcons.ShowAll();
        CheckFullscreen();
    }

    public void Unlock()
    {
        Locked = false;
        _panel?.GoHome();
        CheckFullscreen();
        Wake();
    }

    [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int state);

    // ------------------------------------------------------------------ icon đang bị ăn

    public bool IsEaten(DesktopIcon icon) => _pets.Any(p => p.Meals.Any(m => m.Name == icon.Name));

    /// <summary>Giấu đúng những icon đang ở trong bụng cả đàn; những cái khác hiện lại.</summary>
    public void HideIcons()
    {
        _sinceHide = 0;
        DesktopIcons.Hide([.. _pets.SelectMany(p => p.Meals)]);
    }

    // ------------------------------------------------------------------ cửa sổ

    public void ShowPanel()
    {
#if TUNE
        bool fresh = _panel == null;
#endif
        if (_panel == null) _front.Watch(_panel = new MainWindow(this, _icon));
        BringUp(_panel);
#if TUNE
        if (fresh) Twin.Aside(_panel);
#endif
        _panel.AskForNews();
    }

    /// <summary>Đổi tiếng Việt, tiếng Anh. Cửa sổ chính được dựng lại tại chỗ, vì chữ nằm khắp nơi trong đó.</summary>
    public void SwitchTongue()
    {
        if (Locked || _panel is not { } old) return;
        English = !English;
        _nest.Language = Tr("vi", "en");
        Save();
        (_open.Text, _exit.Text, _tray.Text) = (Tr("Mở ", "Open ") + MainWindow.AppName, Tr("Thoát", "Exit"), MainWindow.Caption);
        _colors?.Close();
        _panel = new MainWindow(this, _icon) { StartPosition = FormStartPosition.Manual, Location = old.Location };
        _front.Watch(_panel);
        BringUp(_panel);
        old.BeginInvoke(old.Dispose); // đang ở trong lúc nút của nó được bấm, nên để xong đã
    }

    /// <summary>
    /// Hiện cửa sổ lên trước mặt. Phải hiện rồi mới bung: đang thu nhỏ mà bị đóng từ taskbar thì cửa sổ ẩn đi trong lúc thu nhỏ,
    /// bung lúc còn ẩn thì nó nằm lại ở chỗ Windows cất cửa sổ thu nhỏ, tít ngoài màn hình.
    /// </summary>
    void BringUp(Form window)
    {
        window.Show();
        if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(window.Bounds))) // màn hình nó đang nằm đã bị rút ra
        {
            var area = Screen.PrimaryScreen!.WorkingArea;
            window.Location = new Point(area.X + (area.Width - window.Width) / 2, area.Y + (area.Height - window.Height) / 2);
        }
        window.Activate();
        _front.Soon(); // đang được chọn sẵn mà bị che thì Windows không báo gì thêm
    }

    /// <summary>Cửa sổ vừa vượt lên lớp trên cùng thì rắn lại đứng trên nó.</summary>
    void Climb()
    {
        foreach (var pet in _pets) pet.StayInLayer();
    }

    // ------------------------------------------------------------------ xếp hạng

    /// <summary>Đã tham gia bảng xếp hạng chưa, và có đang đăng nhập không. Chưa thì không có gì được gửi đi.</summary>
    public bool Ranked => HasRow && SignedIn;
    /// <summary>Con rắn này có dòng trên bảng, kể cả dòng từ hồi chưa bắt đăng nhập.</summary>
    public bool HasRow => _nest.RankKey != null;
    /// <summary>Tên con rắn, dùng luôn làm biệt danh trên bảng xếp hạng.</summary>
    public string RankName => _nest.RankName ?? "";

    public void ShowRanking(bool forArena = false)
    {
        ShowPanel();
        _panel!.ShowBoard(forArena);
    }

    public Task<Board> SendScore(bool view) => Heed(Ranking.Send(User, _nest.Token ?? "", _nest.RankKey!, RankName, _nest.Get(0), view));

    /// <summary>Máy chủ nói máy này không còn đăng nhập nữa thì để phần tài khoản lo: báo cho người chơi và thôi gửi.</summary>
    async Task<Board> Heard(Task<Board> sent)
    {
        var board = await sent;
        if (board.Error == Cloud.Explain("signed_out") && SignedIn) _ = SaveOnline();
        return board;
    }

    /// <summary>Tham gia, hoặc đổi tên nếu đã tham gia. Chỉ nhớ lại khi máy chủ đã nhận.</summary>
    public async Task<Board> JoinRanking(string name)
    {
        string key = _nest.RankKey ?? Ranking.NewKey();
        var board = await Heard(Ranking.Send(User, _nest.Token ?? "", key, name.Trim(), _nest.Get(0), true));
        if (board.Me is not { } me) return board;
        (_nest.RankKey, _nest.RankName) = (key, me.Name);
        Raise(me.Arena);
        _sinceOnline = SaveOnlineEvery; // tài khoản cũng cần biết
        Save();
        return board;
    }

    /// <summary>
    /// Đổi tên con rắn. Tên nhận ngay trên máy, đang ở trên bảng xếp hạng thì gửi lên luôn. Trả về câu cần báo cho người chơi;
    /// Kept là đã đổi trên máy rồi, chỉ bảng xếp hạng là chưa.
    /// </summary>
    public async Task<(bool Kept, string? Trouble)> Rename(string typed)
    {
        string name = Ranking.Tidy(typed);
        if (name == RankName) return (true, null);
        if (!Ranking.IsName(name)) return (false, Cloud.Explain("name"));
        _nest.RankName = name;
        _sinceOnline = SaveOnlineEvery; // tài khoản cũng cần biết
        Save();
        if (!Ranked) return (true, null);
        var board = await SendScore(false); // không gửi được thì lần gửi điểm sau mang theo tên mới
        return (true, board.Error == null ? null : Tr("Đã đổi tên ở máy này.\nChưa nối được bảng xếp hạng, lát nữa sẽ đổi theo.", "Renamed on this PC.\nCan't reach the ranking now; it will follow later."));
    }

    /// <summary>Gọi được từ luồng khác, khi người dùng mở chương trình thêm lần nữa.</summary>
    public void AskForPanel() => Native.PostMessage(_mailAt, WM_PANEL, 0, 0);

    public void ShowMenu() => _menu.Show(Cursor.Position);

    /// <summary>Lần đầu đóng cửa sổ chính thì chỉ cho biết con vật vẫn còn đó và mở lại ở đâu.</summary>
    public void PanelHidden()
    {
        if (_nest.Introduced) return;
        _nest.Introduced = true;
        Save();
        _tray.ShowBalloonTip(6000, MainWindow.AppName, (_nest.DesktopOnly ? Tr("Rắn vẫn ở ngoài desktop, bấm Win + D để xem.", "Your snake is still on the desktop, press Win + D to see it.") : Tr("Rắn vẫn ở ngoài màn hình.", "Your snake is still out on the screen.")) + Tr(" Bấm icon này để mở lại cửa sổ.", " Click this icon to open the window again."), ToolTipIcon.None);
    }

    /// <summary>Mở cửa sổ nhỏ chọn màu cho con đang xem; nó đổi màu theo ngay trong lúc chọn.</summary>
    public void PickColor()
    {
        if (_colors != null) { _colors.Activate(); return; }
        var pet = Chosen;
        var window = _colors = new ColorWindow(pet.State.SnakeColor, SnakePainter.NaturalColor, color =>
        {
            pet.TryColor(color);
            _panel?.Reload();
        });
        var at = Cursor.Position;
        var area = Screen.FromPoint(at).WorkingArea;
        window.Location = new Point(Math.Clamp(at.X - window.Width / 2, area.Left, area.Right - window.Width),
            Math.Clamp(at.Y - window.Height - 24, area.Top, area.Bottom - window.Height));
        window.FormClosed += (_, _) =>
        {
            _colors = null;
            if (window.Accepted(out var color)) { pet.State.SnakeColor = color; Save(); }
            window.Dispose();
        };
        window.Show();
    }

    public void UseColor(int? color)
    {
        _colors?.Close();
        Chosen.State.SnakeColor = color;
        Chosen.TryColor(color);
        Save();
    }

    public void UsePattern(Pattern pattern)
    {
        Chosen.State.Pattern = pattern;
        Chosen.TryColor(Chosen.Paintjob);
        Save();
    }

    public void Save()
    {
        _sinceSave = 0;
        foreach (var pet in _pets) pet.Remember();
        if (_nest.Save() || _saveFailed) return;
        _saveFailed = true; // chỉ báo một lần
        _tray.ShowBalloonTip(8000, MainWindow.AppName, Tr("Không lưu được dữ liệu nuôi rắn: thư mục chứa Snake.exe không cho ghi file.", "Couldn't save your snake: the folder with Snake.exe doesn't allow writing files."), ToolTipIcon.Warning);
    }

    public void Quit()
    {
        if (!_running) return;
        _running = false;
#if TUNE
        CloseTuners();
#endif
        _wake.Set();
        _colors?.Close();
        _arena?.Close();
        _panel?.Dispose();
        _front.Dispose();
        foreach (var pet in _pets)
        {
            pet.Remember();
            pet.Depart();
        }
        Hiss.Hold(false);
        Thud.Hold(false);
        Hiss.Stop();
        DesktopIcons.ShowAll();
        _nest.Save();
        _tray.Visible = false;
        SaveOnlineAtExit();
        _tray.Dispose();
        _menu.Dispose();
        _mark?.DestroyHandle();
        _mail.DestroyHandle();
        ExitThread();
    }
}
