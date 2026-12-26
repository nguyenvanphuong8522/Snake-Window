using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SnakePet;

/// <summary>Con rắn như được cất trong tài khoản.</summary>
sealed record SavedSnake(double Hours, int Meals, double Bonus, int? Color, string Pattern, string? RankKey, string? RankName)
{
    public static SavedSnake Of(PetState s, string? rankKey, string? rankName) => new(s.Hours, s.Meals, s.Bonus, s.SnakeColor, s.Pattern.ToString(), rankKey, rankName);

    public PetState ToState()
    {
        var state = new PetState { Hours = Hours, Meals = Meals, Bonus = Bonus, SnakeColor = Color, Pattern = Enum.TryParse<Pattern>(Pattern, out var p) ? p : default };
        return state.Valid ? state : new PetState();
    }

    /// <summary>Vẫn là một con, chỉ chênh vài phút.</summary>
    public bool Same(SavedSnake other) => Meals == other.Meals && Math.Abs(Hours - other.Hours) < 0.1;
    /// <summary>Mới nở, bỏ đi cũng không tiếc.</summary>
    public bool Fresh => Hours < 0.2 && Meals == 0;
    public override string ToString() => $"{RankWindow.Age(Hours)}, {Meals} bữa";
}

/// <summary>
/// Tài khoản để con rắn đi theo người chơi sang máy khác. Mật khẩu không rời khỏi máy: chỉ gửi đi bản đã băm chậm,
/// nên người giữ máy chủ cũng không đọc được.
/// </summary>
static partial class Account
{
    public sealed record Reply(string? Token, SavedSnake? Save);

    public const int Shortest = 8;

    [GeneratedRegex("^[a-z0-9_]{3,20}$")] private static partial Regex GoodUser();
    public static string Tidy(string user) => user.Trim().ToLowerInvariant();

    /// <summary>Chỗ chưa đúng trong tên và mật khẩu; null là được.</summary>
    public static string? Flaw(string user, string password) =>
        !GoodUser().IsMatch(user) ? "Tên đăng nhập dài 3 tới 20 ký tự, chỉ gồm chữ không dấu, số và gạch dưới."
        : password.Length < Shortest ? $"Mật khẩu cần ít nhất {Shortest} ký tự." : null;

    /// <summary>Băm chậm để ai có trộm được dữ liệu máy chủ thì cũng rất lâu mới dò ra. Mất một phần mấy giây nên làm ở luồng khác.</summary>
    public static Task<string> Proof(string user, string password) => Task.Run(() => Convert.ToHexStringLower(Rfc2898DeriveBytes.Pbkdf2(
        Encoding.UTF8.GetBytes(password.Normalize()), Encoding.UTF8.GetBytes("nuoi-ran/account/" + user), 600_000, HashAlgorithmName.SHA256, 32)));

    public static Task<(Reply? Answer, string? Code)> New(string user, string proof, SavedSnake save) => Ask("new", new { user, proof, save });
    /// <summary>Xem con rắn trong tài khoản mà chưa đăng nhập, máy khác đang dùng không bị đẩy ra.</summary>
    public static Task<(Reply? Answer, string? Code)> Look(string user, string proof) => Ask("login", new { user, proof, look = true });
    /// <summary>Đăng nhập; kèm save thì con đó thay con trong tài khoản.</summary>
    public static Task<(Reply? Answer, string? Code)> Login(string user, string proof, SavedSnake? save) => Ask("login", new { user, proof, save });
    public static Task<(Reply? Answer, string? Code)> Save(string user, string token, SavedSnake save) => Ask("save", new { user, token, save });
    public static Task<(Reply? Answer, string? Code)> Password(string user, string token, string proof) => Ask("password", new { user, token, proof });
    public static Task<(Reply? Answer, string? Code)> Logout(string user, string token) => Ask("logout", new { user, token });

    static Task<(Reply? Answer, string? Code)> Ask(string what, object body) => Cloud.Ask<Reply>(HttpMethod.Post, "/account/" + what, body);
}
