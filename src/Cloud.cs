using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace SnakePet;

/// <summary>Đường nói chuyện với máy chủ (thư mục server), dùng chung cho bảng xếp hạng và tài khoản.</summary>
static class Cloud
{
    static readonly Lazy<HttpClient> _web = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 100_000 });
    static readonly JsonSerializerOptions Style = new(JsonSerializerDefaults.Web);

    /// <summary>Địa chỉ máy chủ; null là chưa có nên cả phần xếp hạng và tài khoản được ẩn đi.</summary>
    static Uri? Server
    {
        get
        {
#if TUNE
            string at = "http://localhost:8787"; // node server/local.mjs; số thử không được lẫn vào bảng thật
#else
            string at = Config.RankServer;
#endif
            return Uri.TryCreate(at, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.IsLoopback) ? uri : null;
        }
    }
    public static bool Available => Server != null;
    /// <summary>Địa chỉ đấu trường.</summary>
    public static Uri? Arena => Server is { } at ? new UriBuilder(new Uri(at, "/arena")) { Scheme = at.Scheme == "https" ? "wss" : "ws" }.Uri : null;

    /// <summary>Hỏi máy chủ. Code là mã lỗi, null khi mọi thứ ổn; không bao giờ ném lỗi ra ngoài.</summary>
    public static async Task<(T? Answer, string? Code)> Ask<T>(HttpMethod method, string path, object? body) where T : class
    {
        if (Server is not { } server) return (null, "no_server");
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(server, path));
            if (body != null)
            {
                request.Content = JsonContent.Create(body, options: Style);
                await request.Content.LoadIntoBufferAsync(); // để gửi kèm độ dài
            }
            using var answer = await _web.Value.SendAsync(request);
            var json = await answer.Content.ReadFromJsonAsync<JsonElement>(Style);
            if (json.ValueKind != JsonValueKind.Object) return (null, "broken");
            if (json.TryGetProperty("error", out var code)) return (null, code.ToString());
            if (!answer.IsSuccessStatusCode) return (null, "server");
            return json.Deserialize<T>(Style) is { } good ? (good, null) : (null, "broken");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return (null, "offline"); }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { return (null, "broken"); }
    }

    public static string Explain(string code) => code switch
    {
        "name" => "Biệt danh dài 2 tới 16 ký tự, chỉ gồm chữ, số, dấu cách và gạch ngang.",
        "taken" => "Email này đã có tài khoản. Bạn chọn Đăng nhập nhé.",
        "login" => "Sai email hoặc mật khẩu.",
        "locked" => "Gõ sai nhiều lần quá. Bạn chờ mười phút rồi thử lại nhé.",
        "no_account" => "Email này chưa có tài khoản.",
        "code" => "Mã chưa đúng. Mã gồm 6 số trong thư mới nhất.",
        "code_old" => "Mã đã hết hạn hoặc gõ sai nhiều lần. Bạn quay lại gửi mã mới nhé.",
        "mail_soon" => "Vừa gửi mã rồi. Bạn chờ một phút hãy gửi lại, mỗi ngày nhiều nhất 5 lần.",
        "mail_full" => "Hôm nay máy chủ đã gửi hết số thư cho phép, mai bạn thử lại nhé.",
        "mail_failed" => "Không gửi được thư tới địa chỉ đó. Bạn xem lại rồi thử lại nhé.",
        "mail_off" => "Máy chủ chưa mở phần gửi thư.",
        "account" => "Bạn đăng nhập trước đã nhé.",
        "signed_out" => "Tài khoản đã đăng nhập ở máy khác, nên máy này không lưu lên nữa.",
        "too_many" => "Bạn thử hơi nhanh, chờ một phút rồi làm lại nhé.",
        "offline" => "Không nối được tới máy chủ.\nBạn xem lại mạng rồi thử lại nhé.",
        "no_server" => "Chưa có máy chủ.",
        "not_found" => "Máy chủ chưa mở phần này.",
        "broken" => "Máy chủ trả lời không đúng.",
        _ => "Máy chủ đang trục trặc, lát nữa bạn thử lại nhé.",
    };
}
