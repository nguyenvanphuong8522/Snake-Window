using System.Net.Http;

namespace SnakePet;

/// <summary>Đấu trường: mở cửa sổ sân đấu, và cho rắn ngoài desktop tạm ẩn trong lúc đó.</summary>
sealed partial class Keeper
{
    ArenaWindow? _arena;
    public bool InArena => _arena != null;

    public void ShowArena()
    {
        if (Locked) { ShowPanel(); return; }
        if (_arena != null) { BringUp(_arena); return; }
        if (!SignedIn) { ShowAccount(Tr("Đăng nhập để vào đấu trường", "Sign in to enter the arena"), ShowArena); return; }
        if (!Ranked) { ShowRanking(true); return; } // máy chủ lấy biệt danh và cỡ rắn từ bảng xếp hạng
        _arena = new ArenaWindow(EnterArena, _icon);
        _arena.FormClosed += (_, _) =>
        {
            var window = _arena;
            _arena = null;
            Save();
            _sinceRank = 3590; // rắn còn trong sân thêm mấy giây, có khi vẫn chết: lát nữa hỏi lại
            CheckFullscreen();
            _last = System.Diagnostics.Stopwatch.GetTimestamp();
            Wake();
            window?.BeginInvoke(window.Dispose);
            if (_panel is { Visible: true }) _panel.AskForNews(); // trong lúc chơi có bản mới thì đã phải để lại
        };
        _front.Watch(_arena);
        CheckFullscreen();
        BringUp(_arena);
#if TUNE
        Twin.Halve(_arena);
#endif
    }

    ArenaClient EnterArena()
    {
        var pet = _nest.Get(0);
        var client = new ArenaClient(_nest.RankKey ?? "", pet.SnakeColor, pet.Pattern, SendScoreFirst());
        client.Raised += hours => Raise(hours);
        return client;
    }

    /// <summary>Đấu trường đã cho hay lấy của con rắn mấy giờ nuôi; con ngoài desktop to nhỏ theo.</summary>
    void Raise(double? hours)
    {
        if (hours is { } h && double.IsFinite(h)) _nest.Get(0).Arena = h;
    }

    /// <summary>Máy chủ nhớ phần của đấu trường, nên lần nào gửi điểm cũng nghe lại; đang trong sân thì sân báo số mới hơn.</summary>
    async Task<Board> Heed(Task<Board> sent)
    {
        string? key = _nest.RankKey;
        var board = await Heard(sent);
        if (_arena == null && key == _nest.RankKey) Raise(board.Me?.Arena);
        return board;
    }

    /// <summary>Để rắn vào sân đúng cỡ mới nhất. Không gửi được thì vào với cỡ máy chủ đang nhớ.</summary>
    Task SendScoreFirst() => Ranked ? SendScore(false) : Task.CompletedTask;

    sealed record Crowd(int Playing);

    /// <summary>Đang có mấy người trong sân; null là không hỏi được.</summary>
    public static async Task<int?> ArenaCrowd() => (await Cloud.Ask<Crowd>(HttpMethod.Get, "/arena/count", null)).Answer?.Playing;
}
