using System.Diagnostics;

namespace SnakePet;

/// <summary>Xem trên GitHub, hay Microsoft Store nếu cài từ đó, đã có bản mới chưa. Hỏi mỗi lần mở cửa sổ chính, và không gửi đi thông tin gì về người chơi.</summary>
static class Release
{
    internal static string Home = "https://github.com/nguyenvanphuong8522/Snake-Window/releases/latest";
    internal static int AskEvery = 60_000; // mở cửa sổ liên tục thì cũng không hỏi dồn
    static Task<Version?>? _asked;
    static long _askedAt;
    static volatile bool _failed; // lần hỏi gần nhất không nối được
    static long _quiet; // chưa tới lúc này thì đừng nhắc

    /// <summary>
    /// Số của bản mới hơn bản đang chạy; null là đang mới nhất rồi, hoặc không hỏi được. Con rắn hay chạy suốt mấy ngày,
    /// nên hỏi một lần lúc bật máy là chưa đủ. Store không nói số nên trả về luôn số của bản đang chạy. eager là người chơi vừa bấm nút nên hỏi lại sớm hơn. Chỉ gọi từ luồng giao diện.
    /// </summary>
    public static Task<Version?> Newer(bool eager = false)
    {
        if (Environment.TickCount64 < _quiet) return Task.FromResult<Version?>(null);
        bool known = _asked is { IsCompleted: false } or { IsCompletedSuccessfully: true, Result: not null };
        if (_asked != null && (known || Environment.TickCount64 - _askedAt < (eager || _failed ? Math.Min(AskEvery, 5000) : AskEvery))) return _asked;
        _askedAt = Environment.TickCount64;
        return _asked = Task.Run(Look); // ở luồng khác, để cửa sổ hiện ra không bị khựng
    }

    /// <summary>Bản đó không tải được từ GitHub: coi như chưa có, lát nữa hỏi lại.</summary>
    public static void Forget() => (_asked, _askedAt, _failed) = (Task.FromResult<Version?>(null), Environment.TickCount64, false);

    /// <summary>Người chơi muốn để sau: một ngày nữa hãy nhắc lại. Chỉ có ở bản Store, Store thế nào rồi cũng tự cập nhật.</summary>
    public static void Later()
    {
        Forget();
        _quiet = Environment.TickCount64 + 24 * 3600_000;
    }

    static async Task<Version?> Look()
    {
#if TUNE
        return await Task.FromResult<Version?>(null);
#else
        if (Store.Here)
            try
            {
                bool news = await Store.HasNews();
                _failed = false;
                return news ? Numbers.Mine : null;
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or TimeoutException) { _failed = true; return null; }
        try
        {
            // Trang "latest" chuyển hướng sang .../tag/v1.2.3: chỉ cần đọc địa chỉ đó, không phải tải trang.
            using var web = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12) };
            using var request = new HttpRequestMessage(HttpMethod.Head, Home);
            using var answer = await web.SendAsync(request);
            _failed = false;
            string tag = answer.Headers.Location?.OriginalString.Split('/')[^1] ?? "";
            if (tag.StartsWith('v') && Version.TryParse(tag[1..], out var latest) && latest.Build >= 0 && latest > typeof(Release).Assembly.GetName().Version) return latest;
            Tidy();
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { _failed = true; return null; }
#endif
    }

    public enum Trouble { None, Network, Missing, Install }

    static string Folder => Path.Combine(Path.GetTempPath(), "NuoiRan-CapNhat");

    /// <summary>
    /// Tải bộ cài của đúng bản latest về thư mục tạm. Missing là trên mạng không có, hoặc có mà không phải bản đó:
    /// bắt người chơi cập nhật lúc này thì họ không có cách nào làm được.
    /// </summary>
    public static Task<(string? File, Trouble Error)> Fetch(Version latest, IProgress<float> progress) => Task.Run(async () =>
    {
        string file = Path.Combine(Folder, "Snake-Setup.exe");
        try
        {
            Directory.CreateDirectory(Folder);
            using var web = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            using var stall = new CancellationTokenSource(TimeSpan.FromSeconds(30)); // im lặng 30 giây thì coi như đứt
            using var answer = await web.GetAsync($"{Home[..^"latest".Length]}download/v{latest}/Snake-Setup.exe", HttpCompletionOption.ResponseHeadersRead, stall.Token);
            if (answer.StatusCode is System.Net.HttpStatusCode.NotFound) return (null, Trouble.Missing);
            answer.EnsureSuccessStatusCode();
            long all = answer.Content.Headers.ContentLength ?? 0, got = 0;
            using (var from = await answer.Content.ReadAsStreamAsync(stall.Token))
            using (var to = File.Create(file))
            {
                var part = new byte[1 << 17];
                int told = -1;
                for (int n; (n = await from.ReadAsync(part, stall.Token)) > 0;)
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(30));
                    to.Write(part, 0, n);
                    got += n;
                    if (all > 0 && (int)(got * 100 / all) is var now && now != told) progress.Report((told = now) / 100f);
                }
            }
            if (all > 0 && got != all) return (null, Trouble.Network);
            var real = FileVersionInfo.GetVersionInfo(file);
            bool right = (real.FileMajorPart, real.FileMinorPart, real.FileBuildPart) == (latest.Major, latest.Minor, latest.Build);
            return right ? (file, Trouble.None) : ((string?)null, Trouble.Missing);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException) { return (null, Trouble.Network); }
    });

    // Đã tự cài bản nào rồi. Cài mà không lên được bản đó thì lần sau không tự làm nữa, kẻo mở app lần nào cũng tải rồi đóng, không chơi được.
    static string Mark => Path.Combine(Folder, "da-cai.txt");

    public static bool Tried(Version latest)
    {
        try { return File.Exists(Mark) && File.ReadAllText(Mark) == latest.ToString(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Nhớ là sắp cài bản này.</summary>
    public static void Remember(Version latest)
    {
        try { File.WriteAllText(Mark, latest.ToString()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Chạy bộ cài mà không hiện cửa sổ: nó đóng con rắn, thay file rồi mở lại. Trả về nghĩa là chưa cài được.</summary>
    public static async Task Install(string file)
    {
        try
        {
            using var setup = Process.Start(new ProcessStartInfo(file, "/silent") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            if (setup != null) await setup.WaitForExitAsync();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { }
    }

    /// <summary>Đang là bản mới nhất thì bộ cài tải lần trước không còn việc gì.</summary>
    static void Tidy()
    {
        foreach (string file in (string[])[Path.Combine(Folder, "Snake-Setup.exe"), Mark])
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Mở trình duyệt để tải bộ cài mới nhất. Không mở được thì trả về false.</summary>
    public static bool Browse()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Home + "/download/Snake-Setup.exe") { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { return false; }
    }
}
