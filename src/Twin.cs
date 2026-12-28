#if TUNE // chỉ có khi chạy "dotnet run -c Tune"; bản phát hành luôn chỉ chạy một app
using System.Diagnostics;

namespace SnakePet;

/// <summary>
/// Cho bản Tune mở được hai app trên một máy, để một mình cũng đưa được hai con vào chung một sân; con rắn thật đang nuôi cứ để chạy.
/// App 2 có file lưu riêng nên có con rắn và tài khoản thử riêng. Nó không có bảng chỉnh số, và thoát theo app 1.
/// </summary>
static class Twin
{
    const string Real = "SnakePet.SingleInstance", One = "SnakePet.Tune.1", Two = "SnakePet.Tune.2";
    static Mutex? _seat; // giữ tới lúc thoát

    /// <summary>Đây là app thứ hai.</summary>
    public static bool Second { get; private set; }
    /// <summary>Đã có app khác lo việc giấu icon desktop: đụng vào nữa thì icon trong bụng con kia hiện ra.</summary>
    public static bool HandsOff { get; private set; }
    /// <summary>Hai app đang cùng mở.</summary>
    public static bool Both => Taken(One) && Taken(Two);

    /// <summary>Chỗ để file lưu.</summary>
    public static string Folder => Second ? Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "app2")).FullName : AppContext.BaseDirectory;

    /// <summary>Nhận chỗ lúc vừa mở; false là đã đủ hai app.</summary>
    public static bool Sit()
    {
        foreach (string seat in (string[])[One, Two])
        {
            _seat = new Mutex(true, seat, out bool free);
            if (!free) { _seat.Dispose(); continue; }
            Second = seat == Two;
            HandsOff = Second || Taken(Real);
            return true;
        }
        return false;
    }

    /// <summary>Thoát theo chương trình đã mở mình: app 1 theo cửa sổ của server/choi-thu.ps1, app 2 theo app 1. Mở app 2 luôn nếu được dặn.</summary>
    public static void Follow(Action quit)
    {
        var here = SynchronizationContext.Current!;
        if (int.TryParse(Environment.GetEnvironmentVariable(Leader), out int id))
            Task.Run(() =>
            {
                try { using var leader = Process.GetProcessById(id); leader.WaitForExit(); }
                catch (ArgumentException) { } // đã tắt trước rồi
                here.Post(_ => quit(), null);
            });
        if (!Second && Environment.GetEnvironmentVariable("SNAKE_APPS") == "2") Open();
    }
    const string Leader = "SNAKE_LEADER";

    sealed record Mail(string? Digits);

    /// <summary>Tự lập (lần sau thì tự vào) một tài khoản thử rồi lên bảng, để mở ra là vào sân được ngay. Sân thử không bật thì thôi.</summary>
    public static async Task Enrol(Keeper keeper)
    {
        string user = Second ? "app2@example.com" : "app1@example.com", proof = new('0', 64); // chỉ có ở máy chủ thử trên máy này
        if (keeper.SignedIn) await keeper.SaveOnline(); // dữ liệu máy chủ thử đã xoá thì lần này sẽ bị đăng xuất
        if (!keeper.SignedIn)
        {
            var (known, code) = await Account.Look(user, proof);
            if (known?.Save is { } save) await keeper.Login(user, proof, save, true);
            else if (code == "login")
            {
                await Account.SendCode(user, "new");
                var (mail, _) = await Cloud.Ask<Mail>(HttpMethod.Get, "/thu/ma/" + user, null);
                if (mail?.Digits is { } digits) await keeper.Register(user, proof, digits);
            }
        }
        if (keeper.SignedIn && !keeper.HasRow) await keeper.JoinRanking(keeper.RankName != "" ? keeper.RankName : Second ? "App 2" : "App 1");
    }

    static bool Taken(string seat)
    {
        if (!Mutex.TryOpenExisting(seat, out var held)) return false;
        held.Dispose();
        return true;
    }

    public static void Open()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        start.Environment[Leader] = Environment.ProcessId.ToString();
        Process.Start(start)?.Dispose();
    }

    /// <summary>App 2 nằm cạnh app 1 thay vì đè lên.</summary>
    public static void Aside(Form window)
    {
        if (!Second) return;
        var area = Screen.FromControl(window).WorkingArea;
        window.Left = Math.Min(window.Left + window.Width + 12, area.Right - window.Width);
    }

    /// <summary>Đang mở hai app thì mỗi sân chiếm một nửa màn hình.</summary>
    public static void Halve(Form arena)
    {
        if (!Both) return;
        var area = Screen.FromControl(arena).WorkingArea;
        arena.Bounds = area with { X = area.X + (Second ? area.Width / 2 : 0), Width = area.Width / 2 };
    }
}
#endif
