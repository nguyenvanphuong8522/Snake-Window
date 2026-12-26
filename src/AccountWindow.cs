namespace SnakePet;

/// <summary>Cửa sổ tài khoản: đăng nhập, đăng ký, đổi mật khẩu, và hỏi giữ con nào khi hai nơi có hai con rắn khác nhau.</summary>
sealed class AccountWindow : Form
{
    enum Step { Login, Register, Home, Password, Choose }

    readonly Keeper _keeper;
    readonly Scene _scene = new() { TabStop = false };
    readonly Pill _toLogin, _toRegister, _main, _second, _cancel;
    readonly Field _user = new(), _pass = new(), _again = new();
    readonly Label _head, _text, _note;
    readonly List<Font> _fonts = [];
    Step _step;
    bool _busy;
    (string User, string Proof, SavedSnake Snake)? _found; // tài khoản đang chờ chọn giữ con nào
    Func<float, float, float, float, Rectangle> _place = null!;

    public AccountWindow(Keeper keeper, Icon icon)
    {
        _keeper = keeper;
        Text = "Tài khoản";
        Icon = icon;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = RankWindow.Paper;
        ForeColor = RankWindow.Ink;

        Pill Add(Func<Task> click)
        {
            var pill = new Pill { Fill = RankWindow.Track, ForeColor = RankWindow.Ink };
            pill.Click += async (_, _) => await click();
            return pill;
        }
        _toLogin = Add(() => Go(Step.Login));
        _toRegister = Add(() => Go(Step.Register));
        (_toLogin.Text, _toRegister.Text) = ("Đăng nhập", "Đăng ký");
        _main = Add(Main);
        _second = Add(Second);
        _cancel = Add(Cancel);
        (_main.Fill, _main.ForeColor) = (RankWindow.Leaf, Color.White);
        Label Write(ContentAlignment at) => new() { ForeColor = RankWindow.Ink, UseMnemonic = false, TextAlign = at };
        (_head, _text, _note) = (Write(ContentAlignment.MiddleCenter), Write(ContentAlignment.TopCenter), Write(ContentAlignment.TopCenter));
        _text.ForeColor = RankWindow.Faint;
        void Set(Field field, string name, int most, bool secret)
        {
            (field.Hint, field.Box.MaxLength, field.Box.UseSystemPasswordChar) = (name, most, secret);
            field.Box.KeyDown += async (_, e) =>
            {
                if (e.KeyCode is not (Keys.Enter or Keys.Escape)) return;
                e.SuppressKeyPress = true;
                if (e.KeyCode == Keys.Escape) await Cancel();
                else if (field == _user) _pass.Box.Focus();
                else if (field == _pass && _again.Visible) _again.Box.Focus();
                else await Main();
            };
        }
        Set(_user, "Tên đăng nhập", 20, false);
        Set(_pass, "Mật khẩu", 100, true);
        Set(_again, "Nhập lại mật khẩu", 100, true);
        Controls.AddRange([_scene, _toLogin, _toRegister, _head, _text, _user, _pass, _again, _main, _second, _cancel, _note]);
        _user.Box.Text = keeper.User;
        Arrange(DeviceDpi / 96f);
        _ = Go(keeper.SignedIn ? Step.Home : keeper.User == "" ? Step.Register : Step.Login);
    }

    void Arrange(float k)
    {
        _place = (x, y, w, h) => new((int)MathF.Round(x * k), (int)MathF.Round(y * k), (int)MathF.Round(w * k), (int)MathF.Round(h * k));
        var old = _fonts.ToArray();
        _fonts.Clear();
        Font Face(string family, float size)
        {
            var font = new Font(family, size * k, GraphicsUnit.Pixel);
            _fonts.Add(font);
            return font;
        }
        Font text = Face("Segoe UI", 13), strong = Face("Segoe UI Semibold", 15), field = Face("Segoe UI", 15);
        SuspendLayout();
        ClientSize = _place(0, 0, 360, 502).Size;
        Font = text;
        _scene.Bounds = _place(0, 0, 360, 190);
        _scene.Scale_ = k;
        _head.Font = Face("Segoe UI Semibold", 17);
        _text.Font = text;
        _note.Font = Face("Segoe UI", 12);
        _main.Font = strong;
        foreach (var f in (Field[])[_user, _pass, _again]) f.Font = field;
        ResumeLayout();
        foreach (var font in old) font.Dispose();
        Place();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Arrange(e.DeviceDpiNew / 96f);
        Dress();
        Location = e.SuggestedRectangle.Location;
    }

    void Place()
    {
        _toLogin.Bounds = _place(24, 206, 152, 32);
        _toRegister.Bounds = _place(184, 206, 152, 32);
        _head.Bounds = _place(24, 208, 312, 28);
        bool choose = _step == Step.Choose, change = _step == Step.Password;
        _user.Bounds = _place(24, 250, 312, 38);
        _pass.Bounds = _place(24, change ? 250 : 296, 312, 38);
        _again.Bounds = _place(24, change ? 296 : 342, 312, 38);
        _text.Bounds = _step == Step.Login ? _place(24, 346, 312, 38) : _place(24, 240, 312, 56);
        _main.Bounds = choose ? _place(24, 292, 312, 44) : change ? _place(24, 350, 200, 44) : _step == Step.Home ? _place(60, 306, 240, 44) : _place(24, 392, 312, 44);
        _second.Bounds = choose ? _place(24, 344, 312, 44) : _place(24, 366, 152, 36);
        _cancel.Bounds = choose ? _place(120, 398, 120, 34) : change ? _place(232, 350, 104, 44) : _place(184, 366, 152, 36);
        _note.Bounds = _place(20, change || _step == Step.Home ? 416 : 444, 320, 50);
    }

    /// <summary>Hiện đúng những phần của bước đang đứng.</summary>
    void Dress()
    {
        var pet = _keeper.Chosen;
        _scene.Night = _keeper.Resting ? 1 : 0;
        _scene.Show((float)Growth.Maturity(pet.State.Grown), pet.Paintjob, pet.State.Pattern, _keeper.Resting, _keeper.SignedIn ? _keeper.User : "Chưa đăng nhập");

        bool outside = _step is Step.Login or Step.Register, home = _step == Step.Home, choose = _step == Step.Choose, change = _step == Step.Password;
        _toLogin.Visible = _toRegister.Visible = _user.Visible = outside;
        foreach (var (tab, on) in ((Pill, bool)[])[(_toLogin, _step == Step.Login), (_toRegister, _step == Step.Register)])
            (tab.Fill, tab.ForeColor) = on ? (RankWindow.Mine, RankWindow.Leaf) : (RankWindow.Track, RankWindow.Faint);
        _pass.Visible = outside || change;
        _again.Visible = _step == Step.Register || change;
        _pass.Hint = change ? "Mật khẩu mới" : "Mật khẩu";
        _head.Visible = !outside;
        _text.Visible = home || choose || _step == Step.Login;
        _second.Visible = home || choose;
        _cancel.Visible = !outside;
        _head.Text = home ? "Xin chào, " + _keeper.User : change ? "Đổi mật khẩu" : "Giữ con rắn nào?";
        _text.Text = home ? "Rắn tự lưu lên tài khoản khi đang chạy.\nSang máy khác chỉ cần đăng nhập là nuôi tiếp."
            : choose ? "Tài khoản và máy này đang có hai con khác nhau." : "Đăng nhập để nuôi tiếp con rắn của bạn\ntrên máy này.";
        _main.Text = _step switch { Step.Login => "Đăng nhập", Step.Register => "Tạo tài khoản", Step.Home => "Lưu ngay", Step.Password => "Lưu", _ => $"Trong tài khoản: {_found?.Snake}" };
        _second.Text = home ? "Đổi mật khẩu" : $"Trên máy này: {_keeper.Mine}";
        _cancel.Text = home ? "Đăng xuất" : "Huỷ";
        foreach (Control c in Controls) if (c is Pill or Field) c.Enabled = !_busy;
        Place();
    }

    void Say(string text, bool bad = false)
    {
        _note.Text = text;
        _note.ForeColor = bad ? RankWindow.Notice : RankWindow.Faint;
    }

    Task Go(Step step)
    {
        _step = step;
        if (step != Step.Choose) _found = null;
        _pass.Box.Text = _again.Box.Text = "";
        Dress();
        switch (step)
        {
            case Step.Register or Step.Password: Say("Nhớ kỹ mật khẩu nhé, quên là không lấy lại được.", true); break;
            case Step.Home: Say(_keeper.SavedAt is { } at ? $"Đã lưu lúc {at:HH:mm}." : "Chưa lưu lần nào từ lúc mở máy."); break;
            case Step.Choose: Say("Con còn lại sẽ rời đi, nhưng vẫn được cất\ntrong một file cạnh trò chơi."); break;
            default: Say(""); break;
        }
        if (step is Step.Login or Step.Register) (_user.Box.Text == "" ? _user : _pass).Box.Select();
        else if (step == Step.Password) _pass.Box.Select();
        return Task.CompletedTask;
    }

    Task Main() => _step switch
    {
        Step.Login => Login(),
        Step.Register => Register(),
        Step.Home => Do("Đang lưu…", _keeper.SaveOnline),
        Step.Password => Change(),
        _ => Choose(false),
    };
    Task Second() => _step == Step.Home ? Go(Step.Password) : Choose(true);
    Task Cancel() => _busy ? Task.CompletedTask : _step switch
    {
        Step.Home => Do("Đang đăng xuất…", _keeper.SignOut),
        Step.Password => Go(Step.Home),
        Step.Choose => Go(Step.Login),
        _ => Task.CompletedTask,
    };

    async Task Register()
    {
        string user = Account.Tidy(_user.Box.Text), password = _pass.Box.Text;
        if (Account.Flaw(user, password) is { } flaw) { Say(flaw, true); return; }
        if (password != _again.Box.Text) { Say("Hai lần nhập mật khẩu chưa giống nhau.", true); return; }
        await Do("Đang tạo tài khoản…", async () => await _keeper.Register(user, await Account.Proof(user, password)));
    }

    async Task Login()
    {
        string user = Account.Tidy(_user.Box.Text), password = _pass.Box.Text;
        if (Account.Flaw(user, password) != null) { Say(Cloud.Explain("login"), true); return; }
        await Do("Đang đăng nhập…", async () =>
        {
            string proof = await Account.Proof(user, password);
            var (reply, code) = await Account.Look(user, proof);
            if (reply?.Save is not { } snake) return Cloud.Explain(code ?? "broken");
            var mine = _keeper.Mine;
            if (mine.Fresh || mine.Same(snake)) return await _keeper.Login(user, proof, snake, false);
            _found = (user, proof, snake); // hai con khác nhau thì để người chơi chọn
            return null;
        });
    }

    async Task Choose(bool keepMine)
    {
        if (_found is not var (user, proof, snake)) return;
        await Do("Đang đăng nhập…", () => _keeper.Login(user, proof, snake, keepMine));
    }

    async Task Change()
    {
        string password = _pass.Box.Text;
        if (Account.Flaw(_keeper.User, password) is { } flaw) { Say(flaw, true); return; }
        if (password != _again.Box.Text) { Say("Hai lần nhập mật khẩu chưa giống nhau.", true); return; }
        await Do("Đang đổi mật khẩu…", async () => await _keeper.ChangePassword(await Account.Proof(_keeper.User, password)), "Đã đổi mật khẩu.");
    }

    /// <summary>Làm một việc với máy chủ rồi sang bước hợp với kết quả; lỗi thì đứng nguyên và báo.</summary>
    async Task Do(string doing, Func<Task<string?>> work, string? done = null)
    {
        if (_busy) return;
        _busy = true;
        Say(doing);
        Dress();
        string? error = await work();
        if (IsDisposed) return; // đã đóng cửa sổ trong lúc chờ
        _busy = false;
        bool inside = _step is Step.Home or Step.Password;
        if (error == null || inside && !_keeper.SignedIn) await Go(_keeper.SignedIn ? Step.Home : _found != null ? Step.Choose : Step.Login);
        else Dress();
        if (error != null) Say(error, true);
        else if (done != null) Say(done);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var font in _fonts) font.Dispose();
        base.Dispose(disposing);
    }
}
