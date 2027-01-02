namespace SnakePet;

/// <summary>Phần giữ con rắn khớp với tài khoản trên máy chủ. Không đăng nhập thì không có gì ở đây chạy.</summary>
sealed partial class Keeper
{
    const float SaveOnlineEvery = 900;

    float _sinceOnline = SaveOnlineEvery - 60; // lần đầu sau khi mở chừng một phút
    readonly SemaphoreSlim _online = new(1);   // mỗi lúc chỉ một việc với tài khoản, kẻo lần lưu dở đè lên lần đăng nhập

    public string User => _nest.User ?? "";
    public bool SignedIn => _nest.Token != null;
    /// <summary>Lần cuối lưu được lên tài khoản kể từ khi mở chương trình.</summary>
    public DateTime? SavedAt { get; private set; }
    public SavedSnake Mine => SavedSnake.Of(_nest.Get(0), _nest.RankKey, _nest.RankName);

    /// <summary>why là lý do cần đăng nhập, then là việc làm tiếp khi đã đăng nhập xong.</summary>
    public void ShowAccount(string? why = null, Action? then = null)
    {
        ShowPanel();
        _panel!.ShowAccount(why, then);
    }

    /// <summary>Lập tài khoản với con rắn đang nuôi; đang ở tài khoản kiểu cũ thì tài khoản đó được thay. Trả về câu báo lỗi, null là xong.</summary>
    public Task<string?> Register(string user, string proof, string digits) => Alone(async () =>
    {
        var (reply, code) = await Account.New(user, proof, digits, Mine, _nest.Token is { } old ? new { user = User, token = old } : null);
        if (reply?.Token is not { } token) return Cloud.Explain(code ?? "broken");
        Enter(user, token);
        return null;
    });

    /// <summary>Đăng nhập với con rắn trong tài khoản, hoặc với con đang ở máy này. Con không được chọn thì cất vào một file.</summary>
    public Task<string?> Login(string user, string proof, SavedSnake found, bool keepMine) => Alone(async () =>
    {
        var (mine, kept) = (Mine, _nest.Get(0));
        var (reply, code) = await Account.Login(user, proof, keepMine ? mine : null);
        if (reply is not { Token: { } token, Save: { } save }) return Cloud.Explain(code ?? "broken");
        foreach (var pet in _pets) pet.Remember();
        var other = keepMine ? found : mine;
        if (!other.Fresh && !other.Same(keepMine ? mine : save)) Nest.PutAway(other, keepMine ? null : kept);
        if (keepMine)
        {
            if (mine.RankKey == null) (_nest.RankKey, _nest.RankName) = (found.RankKey, found.RankName ?? _nest.RankName);
        }
        else
        {
            var state = _nest.Snakes[0] = save.ToState();
            if (mine.Same(save)) (state.ShedGrown, state.Skins, state.Belly) = (kept.ShedGrown, kept.Skins, kept.Belly); // vẫn con ấy; bộ da và đồ trong bụng chỉ có ở máy này
            (_nest.RankKey, _nest.RankName) = (save.RankKey, save.RankName ?? _nest.RankName);
            // Đưa rắn đã lớn ở máy khác về thì cũng phải nuôi thêm một đoạn mới mở khoá sóc. Đăng nhập lại nhiều lần thì mốc vẫn đứng yên.
            if (!SquirrelOpen && (SnakeLength >= SquirrelGoal || SnakeLength < SquirrelFrom)) _nest.StartFrom(state);
            Replace();
        }
        // Con không nuôi nữa thì cũng không đứng trên bảng xếp hạng nữa.
        if (other.RankKey is { } gone && gone != _nest.RankKey) _ = Ranking.Leave(gone);
        _panel?.CloseBoard();
        Enter(user, token);
        return null;
    });

    void Enter(string user, string token)
    {
        (_nest.User, _nest.Token, SavedAt, _sinceOnline) = (user, token, DateTime.Now, 0);
        Save();
    }

    /// <summary>Con đang ở ngoài màn hình đi, con khác tới thay.</summary>
    void Replace()
    {
        _colors?.Close();
        foreach (var pet in _pets) pet.Depart();
        _pets.Clear();
        HideIcons();
        Chosen = null!;
        Gather();
        _panel?.Reload();
    }

    public Task<string?> SaveOnline() => Alone(async () =>
    {
        if (_nest.Token is not { } token) return null;
        _sinceOnline = 0;
        var (reply, code) = await Account.Save(User, token, Mine);
        if (code == "signed_out")
        {
            // Máy khác đã đăng nhập: rắn ở đây vẫn sống tiếp nhưng thôi không gửi gì nữa, kể cả điểm.
            (_nest.Token, _nest.RankKey) = (null, null);
            Save();
            _panel?.CloseBoard();
            _tray.ShowBalloonTip(8000, MainWindow.AppName, Cloud.Explain(code), ToolTipIcon.None);
        }
        if (code != null) return Cloud.Explain(code);
        SavedAt = DateTime.Now;
        var state = _nest.Get(0);
        if (reply?.Save is { } save && save.Hours > state.Hours + 0.01) // file trên máy bị cũ đi, chẳng hạn vì mất điện
        {
            (state.Hours, state.Meals, state.Bonus, state.Arena) = (save.Hours, save.Meals, save.Bonus, save.Arena);
            Save();
        }
        return null;
    });

    public Task<string?> ChangePassword(string proof) => Alone(async () =>
    {
        if (_nest.Token is not { } token) return Cloud.Explain("signed_out");
        var (_, code) = await Account.Password(User, token, proof);
        return code == null ? null : Cloud.Explain(code);
    });

    /// <summary>Lưu lần cuối rồi mới ra. Con rắn vẫn ở lại máy này.</summary>
    public async Task<string?> SignOut()
    {
        string? error = await SaveOnline();
        if (!SignedIn) return null;
        if (error != null) return error;
        return await Alone(async () =>
        {
            if (_nest.Token is not { } token) return null;
            var (_, code) = await Account.Logout(User, token);
            if (code != null) return Cloud.Explain(code);
            (_nest.Token, _nest.RankKey) = (null, null);
            Save();
            _panel?.CloseBoard();
            return null;
        });
    }

    async Task<string?> Alone(Func<Task<string?>> work)
    {
        await _online.WaitAsync();
        try { return await work(); }
        finally { _online.Release(); }
    }

    /// <summary>Gửi lần cuối lúc thoát, chờ nhiều nhất hai giây rưỡi; bộ cài chờ được tám giây.</summary>
    void SaveOnlineAtExit()
    {
        if (_nest.Token is not { } token || _sinceOnline < 15) return;
        var (user, mine) = (User, Mine);
        Task.Run(() => Account.Save(user, token, mine)).Wait(2500);
    }
}
