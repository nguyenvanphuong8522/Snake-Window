using System.Diagnostics;

namespace SnakePet;

/// <summary>Xem trên GitHub đã có bản mới chưa. Chỉ hỏi một lần mỗi lần mở chương trình, và không gửi đi thông tin gì về người chơi.</summary>
static class Release
{
    internal static string Home = "https://github.com/nguyenvanphuong8522/Snake-Window/releases/latest";
    static readonly Lazy<Task<Version?>> _newer = new(() => Task.Run(Look)); // ở luồng khác, để cửa sổ hiện ra không bị khựng

    /// <summary>Số của bản mới hơn bản đang chạy; null là đang mới nhất rồi, hoặc không hỏi được.</summary>
    public static Task<Version?> Newer => _newer.Value;

    static async Task<Version?> Look()
    {
#if TUNE
        return await Task.FromResult<Version?>(null);
#else
        try
        {
            // Trang "latest" chuyển hướng sang .../tag/v1.2.3: chỉ cần đọc địa chỉ đó, không phải tải trang.
            using var web = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12) };
            using var request = new HttpRequestMessage(HttpMethod.Head, Home);
            using var answer = await web.SendAsync(request);
            string tag = answer.Headers.Location?.OriginalString.Split('/')[^1] ?? "";
            return tag.StartsWith('v') && Version.TryParse(tag[1..], out var latest) && latest > typeof(Release).Assembly.GetName().Version ? latest : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
#endif
    }

    /// <summary>Mở trình duyệt để tải bộ cài mới nhất. Không mở được thì trả về false.</summary>
    public static bool Download()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Home + "/download/Snake-Setup.exe") { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { return false; }
    }
}
