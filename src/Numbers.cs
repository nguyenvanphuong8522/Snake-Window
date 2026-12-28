using System.Net;
using System.Reflection;
using System.Text.Json;

namespace SnakePet;

/// <summary>
/// Các số trong Config mà tác giả gửi thẳng tới máy người chơi, không cần ra bản mới: nút "Gửi cho người chơi" trong bảng chỉnh
/// ghi chúng lên nhánh config trên GitHub, còn ở đây thì lúc mở chương trình và cứ năm phút lại đọc về một lần.
/// Không đọc được thì dùng số có sẵn trong chương trình. Không gửi đi thông tin gì về người chơi.
/// </summary>
static class Numbers
{
    public const string Branch = "config", FileName = "config.json";
    internal static string Url = $"https://raw.githubusercontent.com/nguyenvanphuong8522/Snake-Window/{Branch}/{FileName}";
    /// <summary>Máy chủ cũng tính cỡ rắn bằng mấy số này, nên chỉ đổi được khi sửa cả máy chủ rồi ra bản mới.</summary>
    public static readonly string[] Fixed = [nameof(Config.NewbornSize), nameof(Config.AdultSize), nameof(Config.GrowHours), nameof(Config.MealHours)];

    /// <summary>Số lấy từ mạng về. Version là bản mà tác giả đang làm lúc gửi.</summary>
    public sealed record Sheet(string Version, Dictionary<string, double> Numbers);

    static readonly (FieldInfo Field, TuneAttribute Info)[] _open =
        [.. from f in typeof(Config).GetFields(BindingFlags.Public | BindingFlags.Static)
            let info = f.GetCustomAttribute<TuneAttribute>()
            where info != null && !Fixed.Contains(f.Name)
            select (f, info)];

    public static Version Mine => typeof(Numbers).Assembly.GetName().Version!;

    /// <summary>Luật đấu trường: máy chủ giữ, app chỉ nghe theo. Các số còn lại là của app.</summary>
    public static bool OnServer(string name) => name.StartsWith("Arena") && !name.StartsWith(nameof(Config.ArenaView)) && name != nameof(Config.ArenaGuess);

    /// <summary>Các số đang dùng của app hay của máy chủ, để gửi đi.</summary>
    public static Dictionary<string, double> Current(bool server) =>
        _open.Where(o => OnServer(o.Field.Name) == server).ToDictionary(o => o.Field.Name, o => Math.Round(Convert.ToDouble(o.Field.GetValue(null)), 4));
    public static string Title(string name) => _open.FirstOrDefault(o => o.Field.Name == name).Info is { } info ? $"{info.Group}: {info.Name}" : name;

    static volatile Sheet? _come; // vừa về, chờ lúc rắn rảnh mới dùng
    static string? _tag;
    static int _asking;

    /// <summary>Hỏi ở luồng khác; không bao giờ ném lỗi ra ngoài.</summary>
    public static void Ask()
    {
        if (Interlocked.Exchange(ref _asking, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try { _come = await Get() ?? _come; }
            finally { Interlocked.Exchange(ref _asking, 0); }
        });
    }

    static async Task<Sheet?> Get()
    {
        try
        {
            using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 50_000 };
            using var request = new HttpRequestMessage(HttpMethod.Get, Url);
            if (_tag != null) request.Headers.TryAddWithoutValidation("If-None-Match", _tag); // không có gì mới thì chỉ nhận về một câu trả lời rỗng
            using var answer = await web.SendAsync(request);
            if (answer.StatusCode != HttpStatusCode.OK) return null;
            var sheet = Read(await answer.Content.ReadAsStringAsync());
            _tag = answer.Headers.ETag?.ToString();
            return sheet;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException) { return null; }
    }

    public static Sheet? Read(string json)
    {
        try { return JsonSerializer.Deserialize<Sheet>(json, JsonSerializerOptions.Web) is { Version: not null, Numbers: not null } sheet ? sheet : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Dùng các số vừa về, nếu có. Gọi ở luồng giao diện, lúc không con nào đang diễn dở động tác.</summary>
    public static void Use()
    {
        if (_come is not { } sheet) return;
        _come = null;
        // Gửi từ hồi bản cũ hơn bản này: số đi kèm bản này mới hơn.
        if (!Version.TryParse(sheet.Version, out var sent) || sent < new Version(Mine.ToString(3))) return;
        foreach (var (field, info) in _open)
            if (sheet.Numbers.TryGetValue(field.Name, out double value) && double.IsFinite(value))
                field.SetValue(null, Convert.ChangeType(Math.Clamp(value, info.Min, info.Max), field.FieldType));
    }
}
