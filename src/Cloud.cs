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
        "name" => Tr("Tên dài 2 tới 16 ký tự, chỉ gồm chữ, số, dấu cách và gạch ngang.", "Names are 2 to 16 characters: letters, digits, spaces and hyphens only."),
        "taken" => Tr("Email này đã có tài khoản. Bạn chọn Đăng nhập nhé.", "This email already has an account. Choose Sign in instead."),
        "login" => Tr("Sai email hoặc mật khẩu.", "Wrong email or password."),
        "locked" => Tr("Gõ sai nhiều lần quá. Bạn chờ mười phút rồi thử lại nhé.", "Too many wrong tries. Please wait ten minutes and try again."),
        "no_account" => Tr("Email này chưa có tài khoản.", "There is no account with this email."),
        "code" => Tr("Mã chưa đúng. Mã gồm 6 số trong thư mới nhất.", "Wrong code. Use the 6 digits in the latest email."),
        "code_old" => Tr("Mã đã hết hạn hoặc gõ sai nhiều lần. Bạn quay lại gửi mã mới nhé.", "The code expired or was mistyped too often. Go back and send a new one."),
        "mail_soon" => Tr("Vừa gửi mã rồi. Bạn chờ một phút hãy gửi lại, mỗi ngày nhiều nhất 5 lần.", "A code was just sent. Wait a minute before sending again, up to 5 times a day."),
        "mail_full" => Tr("Hôm nay máy chủ đã gửi hết số thư cho phép, mai bạn thử lại nhé.", "The server has sent all the emails it may send today. Please try again tomorrow."),
        "mail_failed" => Tr("Không gửi được thư tới địa chỉ đó. Bạn xem lại rồi thử lại nhé.", "Couldn't send an email to that address. Please check it and try again."),
        "mail_off" => Tr("Máy chủ chưa mở phần gửi thư.", "The server can't send emails yet."),
        "account" => Tr("Bạn đăng nhập trước đã nhé.", "Please sign in first."),
        "signed_out" => Tr("Tài khoản đã đăng nhập ở máy khác, nên máy này không lưu lên nữa.", "Your account was signed in on another PC, so this one no longer saves to it."),
        "too_many" => Tr("Bạn thử hơi nhanh, chờ một phút rồi làm lại nhé.", "That was a bit fast. Please wait a minute and try again."),
        "offline" => Tr("Không nối được tới máy chủ.\nBạn xem lại mạng rồi thử lại nhé.", "Can't reach the server.\nPlease check your connection and try again."),
        "no_server" => Tr("Chưa có máy chủ.", "There is no server yet."),
        "not_found" => Tr("Máy chủ chưa mở phần này.", "The server doesn't offer this yet."),
        "broken" => Tr("Máy chủ trả lời không đúng.", "The server gave an unexpected answer."),
        _ => Tr("Máy chủ đang trục trặc, lát nữa bạn thử lại nhé.", "The server is having trouble. Please try again later."),
    };
}
