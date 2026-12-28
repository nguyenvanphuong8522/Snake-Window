using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace SnakePet;

/// <summary>Một dòng trên bảng xếp hạng.</summary>
sealed record Ranked(int? Rank, string Name, double Hours, int Meals, double Size, bool Me = false, double? Arena = null, double? Grown = null)
{
    /// <summary>Lớn bằng nuôi mấy giờ, tính cả đấu trường. Size là mức trưởng thành 0..1, chỉ dùng để vẽ.</summary>
    public double Reared => Grown ?? Growth.HoursAt(Size);
    public double Length => Growth.LengthAt(Reared);
    public string Metres => Growth.Written(Length);
}

/// <summary>Máy chủ trả lời: bảng, dòng của mình, hoặc lỗi để báo cho người chơi.</summary>
sealed record Board(Ranked? Me, List<Ranked>? Top, string? Error);

/// <summary>
/// Bảng xếp hạng, phải đăng nhập mới lên được. Chỉ gửi điểm sau khi người chơi tự bấm tham gia, và chỉ gửi biệt danh, tuổi, cỡ, số bữa
/// cùng một khoá ngẫu nhiên để lần sau máy chủ nhận ra.
/// </summary>
static partial class Ranking
{
    // Giống hệt cleanName trong server/worker.js.
    [GeneratedRegex(@"^(?=.*[\p{L}\p{N}])(?!.*\p{M}{3})[\p{L}\p{M}\p{N} _-]{2,16}$")] private static partial Regex GoodName();
    [GeneratedRegex(" +")] private static partial Regex Gaps();

    public static string Tidy(string name) => Gaps().Replace(name.Normalize().Trim(), " ");
    public static bool IsName(string name) => GoodName().IsMatch(name);

    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static Task<Board> Top() => Ask(HttpMethod.Get, "/top", null);

    public static Task<Board> Send(string user, string token, string key, string name, PetState pet, bool view) => Ask(HttpMethod.Post, "/score",
        new { user, token, key, name, hours = Math.Round(pet.Hours, 3), meals = pet.Meals, size = Math.Round(Growth.Maturity(pet.Reared), 6), reared = Math.Round(pet.Reared, 3), arena = Math.Round(pet.Arena, 5), view });

    public static Task<Board> Leave(string key) => Ask(HttpMethod.Post, "/leave", new { key });

    static async Task<Board> Ask(HttpMethod method, string path, object? body)
    {
        var (board, code) = await Cloud.Ask<Board>(method, path, body);
        return board ?? new(null, null, Cloud.Explain(code!));
    }
}
