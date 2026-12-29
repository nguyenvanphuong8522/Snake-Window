namespace SnakePet;

/// <summary>
/// Trang tài khoản trong cửa sổ chính: đăng nhập, đăng ký bằng email, đổi mật khẩu, lấy lại mật khẩu đã quên,
/// và hỏi giữ con nào khi hai nơi có hai con rắn khác nhau.
/// </summary>
sealed class AccountPage : Panel
{
    enum Step { Login, Register, Home, Password, Choose, Code, Forgot, Reset }

    readonly Keeper _keeper;
    readonly string? _why;   // vì sao cần đăng nhập
    readonly Action? _then;  // đăng nhập xong thì làm gì tiếp
    readonly Action _home;
    readonly Scene _scene = new() { TabStop = false, Backed = true };
    readonly Pill _toLogin, _toRegister, _main, _second, _third, _cancel;
    readonly Field _user = new(), _code = new(), _pass = new(), _again = new();
    readonly Label _head, _text, _note;
    readonly LinkLabel _forgot;
    readonly BackArrow _back;
    readonly ToolTip _tips = new();
    readonly List<Font> _fonts = [];
    Step _step;
    bool _busy;
    (string User, string Proof, SavedSnake Snake)? _found; // tài khoản đang chờ chọn giữ con nào
    (string User, string Proof)? _joining;                 // đang chờ mã để lập tài khoản
    Func<float, float, float, float, Rectangle> _place = null!;

    public AccountPage(Keeper keeper, Action home, float k, string? why = null, Action? then = null)
    {
        (_keeper, _home, _why, _then) = (keeper, home, why, then);
        BackColor = RankPage.Paper;
        ForeColor = RankPage.Ink;
        _back = new BackArrow(_scene.Sky) { AccessibleName = Tr("Quay lại", "Back") };
        _back.Click += (_, _) => home();
        _tips.SetToolTip(_back, Tr("Quay lại", "Back"));
        _scene.Controls.Add(_back);

        Pill Add(Func<Task> click)
        {
            var pill = new Pill { Fill = RankPage.Track, ForeColor = RankPage.Ink };
            pill.Click += async (_, _) => await click();
            return pill;
        }
        _toLogin = Add(() => Go(Step.Login));
        _toRegister = Add(() => Go(Step.Register));
        (_toLogin.Text, _toRegister.Text) = (Tr("Đăng nhập", "Sign in"), Tr("Đăng ký", "Sign up"));
        _main = Add(Main);
        _second = Add(() => _step == Step.Home ? Go(Step.Password) : Choose(true));
        _third = Add(() => Go(Step.Register));
        _cancel = Add(Cancel);
        (_main.Fill, _main.ForeColor) = (RankPage.Leaf, Color.White);
        Label Write(ContentAlignment at) => new() { ForeColor = RankPage.Ink, UseMnemonic = false, TextAlign = at };
        (_head, _text, _note) = (Write(ContentAlignment.MiddleCenter), Write(ContentAlignment.TopCenter), Write(ContentAlignment.TopCenter));
        _text.ForeColor = RankPage.Faint;
        _forgot = new LinkLabel { Text = Tr("Quên mật khẩu?", "Forgot password?"), TextAlign = ContentAlignment.MiddleCenter, LinkColor = RankPage.Leaf, ActiveLinkColor = RankPage.Ink, LinkBehavior = LinkBehavior.HoverUnderline };
        _forgot.LinkClicked += async (_, _) => await Go(Step.Forgot);
        void Set(Field field, string name, int most, bool secret = false)
        {
            (field.Hint, field.Box.MaxLength, field.Box.UseSystemPasswordChar) = (name, most, secret);
            field.Box.KeyDown += async (_, e) =>
            {
                if (e.KeyCode is not (Keys.Enter or Keys.Escape)) return;
                e.SuppressKeyPress = true;
                if (e.KeyCode == Keys.Escape) { if (_step != Step.Home) await Cancel(); }
                // Enter sang ô kế tiếp, ở ô cuối thì làm luôn.
                else if (Order.SkipWhile(f => f != field).Skip(1).FirstOrDefault(f => f.Visible) is { } next) next.Box.Focus();
                else await Main();
            };
        }
        Set(_user, "Email", 100);
        Set(_code, Tr("Mã 6 số trong thư", "6-digit code from the email"), 6);
        Set(_pass, Tr("Mật khẩu", "Password"), 100, true);
        Set(_again, Tr("Nhập lại mật khẩu", "Repeat password"), 100, true);
        Controls.AddRange([_scene, _toLogin, _toRegister, _head, _text, _user, _code, _pass, _again, _main, _forgot, _second, _third, _cancel, _note]);
        _user.Box.Text = keeper.User;
        Arrange(k);
    }

    /// <summary>Gọi sau khi trang đã nằm trong cửa sổ, để con trỏ vào được ô đầu tiên.</summary>
    public void Open() => _ = Go(_keeper.SignedIn ? Step.Home : _keeper.User == "" ? Step.Register : Step.Login);

    Field[] Order => [_user, _code, _pass, _again];

    public void Arrange(float k)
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
        Font = text;
        _scene.Bounds = _place(0, 0, 360, 190);
        _scene.Scale_ = k;
        _back.Bounds = _place(12, 12, 28, 28);
        _head.Font = Face("Segoe UI Semibold", 17);
        _text.Font = _forgot.Font = text;
        _note.Font = Face("Segoe UI", 12);
        _main.Font = strong;
        foreach (var f in Order) f.Font = field;
        ResumeLayout();
        foreach (var font in old) font.Dispose();
        Dress();
    }

    void Place()
    {
        _toLogin.Bounds = _place(24, 206, 152, 32);
        _toRegister.Bounds = _place(184, 206, 152, 32);
        _head.Bounds = _place(24, 208, 312, 28);
        _text.Bounds = _step == Step.Login ? _place(24, 346, 312, 38) : _place(24, 240, 312, 46);
        // Các ô của từng bước xếp từ trên xuống; bước có thêm câu giải thích thì bắt đầu thấp hơn.
        float y = _step is Step.Code or Step.Forgot ? 292 : 250;
        foreach (var field in Order.Where(Uses))
        {
            field.Bounds = _place(24, y, 312, 38);
            y += 46;
        }
        if (_step == Step.Login) y = 388; // chừa chỗ cho câu giải thích ở giữa
        y += 4;
        (_main.Bounds, _second.Bounds, _third.Bounds, _cancel.Bounds) = _step switch
        {
            Step.Home => Account.IsOld(_keeper.User)
                ? (_place(60, 296, 240, 44), _place(24, 352, 152, 36), _place(104, 396, 152, 36), _place(184, 352, 152, 36))
                : (_place(60, 306, 240, 44), _place(24, 364, 152, 36), default, _place(184, 364, 152, 36)),
            Step.Choose => (_place(24, 292, 312, 44), _place(24, 344, 312, 44), default, _place(120, 398, 120, 34)),
            Step.Login or Step.Register when !_keeper.SignedIn => (_place(24, y, 312, 44), default, default, default),
            _ => (_place(24, y, 200, 44), default, default, _place(232, y, 104, 44)),
        };
        _forgot.Bounds = _place(110, 440, 140, 24);
        _note.Bounds = _place(20, _step switch { Step.Home or Step.Choose => 440, Step.Login => 468, _ => y + 54 }, 320, 40);
    }

    /// <summary>Bước đang đứng có dùng ô này không.</summary>
    bool Uses(Field field) => _step switch
    {
        Step.Login => field == _user || field == _pass,
        Step.Register => field == _user || field == _pass || field == _again,
        Step.Password => field == _pass || field == _again,
        Step.Code => field == _code,
        Step.Forgot => field == _user,
        Step.Reset => field == _code || field == _pass || field == _again,
        _ => false,
    };

    /// <summary>Phần trước chữ @, đủ để nhận ra mà không bày cả email lên màn hình.</summary>
    string Nick => _keeper.User.Split('@')[0] is { Length: > 18 } name ? name[..17] + "…" : _keeper.User.Split('@')[0];

    /// <summary>Hiện đúng những phần của bước đang đứng.</summary>
    void Dress()
    {
        var pet = _keeper.Chosen;
        _scene.Night = _keeper.Resting ? 1 : 0;
        _scene.Show((float)Growth.Maturity(pet.State.Grown), pet.Paintjob, pet.State.Pattern, _keeper.Resting, _keeper.SignedIn ? Nick : _why ?? Tr("Chưa đăng nhập", "Not signed in"));

        bool moving = _step == Step.Register && _keeper.SignedIn, outside = _step == Step.Login || _step == Step.Register && !moving, home = _step == Step.Home;
        _toLogin.Visible = _toRegister.Visible = outside;
        foreach (var (tab, on) in ((Pill, bool)[])[(_toLogin, _step == Step.Login), (_toRegister, _step == Step.Register)])
            (tab.Fill, tab.ForeColor) = on ? (RankPage.Mine, RankPage.Leaf) : (RankPage.Track, RankPage.Faint);
        foreach (var field in Order) field.Visible = Uses(field);
        _pass.Hint = outside || moving ? Tr("Mật khẩu", "Password") : Tr("Mật khẩu mới", "New password");
        _head.Visible = _cancel.Visible = !outside;
        _forgot.Visible = _step == Step.Login;
        _second.Visible = home || _step == Step.Choose;
        _third.Visible = home && Account.IsOld(_keeper.User);
        _head.Text = _step switch
        {
            Step.Home => Tr("Xin chào, ", "Hello, ") + Nick, Step.Password => Tr("Đổi mật khẩu", "Change password"), Step.Choose => Tr("Giữ con rắn nào?", "Which snake to keep?"),
            Step.Register => Tr("Chuyển sang email", "Switch to email"), Step.Code => Tr("Nhập mã", "Enter the code"), Step.Forgot => Tr("Quên mật khẩu", "Forgot password"), _ => Tr("Đặt mật khẩu mới", "Set a new password"),
        };
        _text.Text = _step switch
        {
            Step.Login => Tr("Đăng nhập để nuôi tiếp con rắn của bạn.\nTài khoản cũ thì nhập tên đăng nhập.", "Sign in to keep raising your snake.\nFor an old account, enter its user name."),
            Step.Home => Tr("Rắn tự lưu lên tài khoản khi đang chạy.\nSang máy khác chỉ cần đăng nhập là nuôi tiếp.", "Your snake is saved to your account as it runs.\nSign in on another PC to carry on there."),
            Step.Choose => Tr("Tài khoản và máy này đang có hai con khác nhau.", "Your account and this PC have different snakes."),
            Step.Code => Tr($"Mã đã gửi tới {_joining?.User}.\nKhông thấy thì xem trong mục Thư rác.", $"We sent a code to {_joining?.User}.\nCan't find it? Check your spam folder."),
            Step.Forgot => Tr("Nhập email của tài khoản, mã để đặt\nmật khẩu mới sẽ được gửi tới đó.", "Enter your account's email and we'll send\na code there to set a new password."),
            _ => "",
        };
        _text.Visible = _text.Text != "";
        _main.Text = _step switch
        {
            Step.Login => Tr("Đăng nhập", "Sign in"), Step.Register => Tr("Tiếp tục", "Continue"), Step.Home => Tr("Lưu ngay", "Save now"), Step.Password => Tr("Lưu", "Save"), Step.Choose => Tr($"Trong tài khoản: {_found?.Snake}", $"In the account: {_found?.Snake}"),
            Step.Code => Tr("Xong", "Done"), Step.Reset => Tr("Đặt mật khẩu", "Set password"), _ => Tr("Gửi mã", "Send code"),
        };
        _second.Text = home ? Tr("Đổi mật khẩu", "Change password") : Tr($"Trên máy này: {_keeper.Mine}", $"On this PC: {_keeper.Mine}");
        _third.Text = Tr("Chuyển sang email", "Switch to email");
        _cancel.Text = _step switch { Step.Home => Tr("Đăng xuất", "Sign out"), Step.Code or Step.Reset => Tr("Đổi email", "Change email"), _ => Tr("Huỷ", "Cancel") };
        foreach (Control c in Controls) if (c is Pill or Field or LinkLabel) c.Enabled = !_busy;
        Place();
    }

    void Say(string text, bool bad = false)
    {
        _note.Text = text;
        _note.ForeColor = bad ? RankPage.Notice : RankPage.Faint;
    }

    Task Go(Step step)
    {
        _step = step;
        if (step != Step.Choose) _found = null;
        if (step != Step.Code) _joining = null;
        if (step == Step.Register && Account.IsOld(_user.Box.Text) || step == Step.Forgot && !Account.IsEmail(Account.Tidy(_user.Box.Text))) _user.Box.Text = "";
        _pass.Box.Text = _again.Box.Text = _code.Box.Text = "";
        Dress();
        string saved = _keeper.SavedAt is { } at ? Tr($"Đã lưu lúc {at:HH:mm}.", $"Saved at {at:HH:mm}.") : Tr("Chưa lưu lần nào từ lúc mở máy.", "Not saved yet since the app started.");
        Say(step switch
        {
            Step.Register => Tr("Mã xác nhận sẽ được gửi tới email này.\nEmail không hiện cho người chơi khác.", "We'll send a code to this email.\nOther players never see your email."),
            Step.Home => saved + (Account.IsOld(_keeper.User) ? Tr("\nChưa có email, quên mật khẩu là không lấy lại được.", "\nNo email yet, so a lost password can't be reset.") : ""),
            Step.Choose => Tr("Con còn lại sẽ rời đi, nhưng vẫn được cất\ntrong một file cạnh trò chơi.", "The other one will leave, but is kept\nin a file with the game's data."),
            Step.Reset => Tr($"Mã đã gửi tới {Account.Tidy(_user.Box.Text)}.\nKhông thấy thì xem trong mục Thư rác.", $"We sent a code to {Account.Tidy(_user.Box.Text)}.\nCan't find it? Check your spam folder."),
            _ => "",
        });
        var first = Order.Where(Uses).ToArray();
        (first.FirstOrDefault(f => f.Box.Text == "") ?? first.FirstOrDefault())?.Box.Select();
        return Task.CompletedTask;
    }

    Task Main() => _step switch
    {
        Step.Login => Login(),
        Step.Register => Register(),
        Step.Home => Do(Tr("Đang lưu…", "Saving…"), _keeper.SaveOnline),
        Step.Password => Change(),
        Step.Code => Do(Tr("Đang tạo tài khoản…", "Creating your account…"), () => _keeper.Register(_joining!.Value.User, _joining.Value.Proof, _code.Box.Text.Trim())),
        Step.Forgot => Forgot(),
        Step.Reset => Reset(),
        _ => Choose(false),
    };

    Task Cancel() => _busy ? Task.CompletedTask : _step switch
    {
        Step.Home => Do(Tr("Đang đăng xuất…", "Signing out…"), _keeper.SignOut),
        Step.Password => Go(Step.Home),
        Step.Register when _keeper.SignedIn => Go(Step.Home),
        Step.Code => Go(Step.Register),
        Step.Choose or Step.Forgot => Go(Step.Login),
        Step.Reset => Go(Step.Forgot),
        _ => Task.CompletedTask,
    };

    /// <summary>Báo chỗ chưa ổn nếu có; null là đi tiếp được.</summary>
    bool Fine(string? flaw)
    {
        if (flaw != null) Say(flaw, true);
        return flaw == null;
    }

    static string? EmailFlaw(string user) => Account.IsEmail(user) ? null : Tr("Địa chỉ email chưa đúng.", "That email address isn't right.");
    string? PasswordFlaw => _pass.Box.Text.Length < Account.Shortest ? Tr($"Mật khẩu cần ít nhất {Account.Shortest} ký tự.", $"The password needs at least {Account.Shortest} characters.")
        : _pass.Box.Text != _again.Box.Text ? Tr("Hai lần nhập mật khẩu chưa giống nhau.", "The two passwords don't match.") : null;

    /// <summary>Gửi mã trước; có mã đúng thì tài khoản mới được lập.</summary>
    async Task Register()
    {
        string user = Account.Tidy(_user.Box.Text), password = _pass.Box.Text;
        if (!Fine(EmailFlaw(user) ?? PasswordFlaw)) return;
        await Do(Tr("Đang gửi mã…", "Sending the code…"), async () =>
        {
            string proof = await Account.Proof(user, password);
            if ((await Account.SendCode(user, "new")).Code is { } code) return Cloud.Explain(code);
            _joining = (user, proof);
            return null;
        }, Step.Code);
    }

    async Task Login()
    {
        string user = Account.Tidy(_user.Box.Text), password = _pass.Box.Text;
        if (!Fine(Account.IsOld(user) ? null : EmailFlaw(user))) return;
        await Do(Tr("Đang đăng nhập…", "Signing in…"), async () => await SignIn(user, await Account.Proof(user, password)));
    }

    async Task<string?> SignIn(string user, string proof)
    {
        var (reply, code) = await Account.Look(user, proof);
        if (reply?.Save is not { } snake) return Cloud.Explain(code ?? "broken");
        var mine = _keeper.Mine;
        if (mine.Fresh || mine.Same(snake)) return await _keeper.Login(user, proof, snake, false);
        _found = (user, proof, snake); // hai con khác nhau thì để người chơi chọn
        return null;
    }

    async Task Choose(bool keepMine)
    {
        if (_found is not var (user, proof, snake)) return;
        await Do(Tr("Đang đăng nhập…", "Signing in…"), () => _keeper.Login(user, proof, snake, keepMine));
    }

    async Task Change()
    {
        string password = _pass.Box.Text;
        if (Fine(PasswordFlaw)) await Do(Tr("Đang đổi mật khẩu…", "Changing the password…"), async () => await _keeper.ChangePassword(await Account.Proof(_keeper.User, password)), done: Tr("Đã đổi mật khẩu.", "Password changed."));
    }

    async Task Forgot()
    {
        string user = Account.Tidy(_user.Box.Text);
        if (!Fine(Account.IsOld(user) ? Tr("Tài khoản dùng tên đăng nhập không có email nên không lấy lại được.", "Accounts with a user name have no email, so the password can't be reset.") : EmailFlaw(user))) return;
        await Do(Tr("Đang gửi mã…", "Sending the code…"), async () => (await Account.SendCode(user, "reset")).Code is { } code ? Cloud.Explain(code) : null, Step.Reset);
    }

    async Task Reset()
    {
        string user = Account.Tidy(_user.Box.Text), password = _pass.Box.Text, digits = _code.Box.Text.Trim();
        if (!Fine(PasswordFlaw)) return;
        await Do(Tr("Đang đặt mật khẩu…", "Setting the password…"), async () =>
        {
            string proof = await Account.Proof(user, password);
            if ((await Account.Reset(user, digits, proof)).Code is { } code) return Cloud.Explain(code);
            _step = Step.Login; // mã đã dùng rồi: từ đây có lỗi mạng thì chỉ cần đăng nhập lại
            return await SignIn(user, proof);
        });
    }

    /// <summary>Làm một việc với máy chủ rồi sang bước kế tiếp; lỗi thì đứng nguyên và báo.</summary>
    async Task Do(string doing, Func<Task<string?>> work, Step? next = null, string? done = null)
    {
        if (_busy) return;
        bool wasIn = _keeper.SignedIn;
        _busy = true;
        Say(doing);
        Dress();
        string? error = await work();
        if (IsDisposed) return; // đã rời trang này trong lúc chờ
        _busy = false;
        bool pushedOut = wasIn && !_keeper.SignedIn;
        if (error == null && !wasIn && _keeper.SignedIn && _then is { } then)
        {
            _home(); // trang này đóng ở đây
            then();
            return;
        }
        if (error == null || pushedOut) await Go(pushedOut ? Step.Login : next ?? (_keeper.SignedIn ? Step.Home : _found != null ? Step.Choose : Step.Login));
        else Dress();
        if (error != null) Say(error, true);
        else if (done != null) Say(done);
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
