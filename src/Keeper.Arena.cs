using System.Net.Http;

namespace SnakePet;

/// <summary>Đấu trường: mở cửa sổ sân đấu, và cho rắn ngoài desktop tạm ẩn trong lúc đó.</summary>
sealed partial class Keeper
{
    ArenaWindow? _arena;

    public void ShowArena()
    {
        if (_arena != null) { BringUp(_arena); return; }
        if (!Ranked) { ShowRanking(true); return; } // máy chủ lấy biệt danh và cỡ rắn từ bảng xếp hạng
        _arena = new ArenaWindow(EnterArena, _icon);
        _arena.FormClosed += (_, _) =>
        {
            var window = _arena;
            _arena = null;
            CheckFullscreen();
            _last = System.Diagnostics.Stopwatch.GetTimestamp();
            Wake();
            window?.BeginInvoke(window.Dispose);
        };
        _front.Watch(_arena);
        CheckFullscreen();
        BringUp(_arena);
    }

    ArenaClient EnterArena()
    {
        var pet = _nest.Get(0);
        return new ArenaClient(_nest.RankKey ?? "", pet.SnakeColor, pet.Pattern, SendScoreFirst());
    }

    /// <summary>Để rắn vào sân đúng cỡ mới nhất. Không gửi được thì vào với cỡ máy chủ đang nhớ.</summary>
    Task SendScoreFirst() => Ranked && !_leavingRank ? SendScore(false) : Task.CompletedTask;

    sealed record Crowd(int Playing);

    /// <summary>Đang có mấy người trong sân; null là không hỏi được.</summary>
    public static async Task<int?> ArenaCrowd() => (await Cloud.Ask<Crowd>(HttpMethod.Get, "/arena/count", null)).Answer?.Playing;
}
