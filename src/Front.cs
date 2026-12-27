using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>
/// Có phần mềm đặt cửa sổ của nó "luôn trên cùng" và phủ kín màn hình; cửa sổ của mình được gọi lên thì vẫn nằm khuất bên dưới, trông như không mở.
/// Gặp cảnh đó thì cửa sổ đang dùng tạm lên lớp trên cùng, bấm sang phần mềm khác thì trả về lớp thường.
/// </summary>
sealed class Front : IDisposable
{
    readonly List<Form> _windows = [];
    readonly System.Windows.Forms.Timer _again = new() { Interval = 50 };
    readonly Action _climb;
    int _left;

    /// <summary>climb được gọi sau khi một cửa sổ vượt lên, để rắn đứng lại trên nó.</summary>
    public Front(Action climb)
    {
        _climb = climb;
        _again.Tick += (_, _) => { if (--_left <= 0) _again.Stop(); Settle(); };
    }

    public void Watch(Form window)
    {
        _windows.Add(window);
        window.Activated += (_, _) => Soon();
        window.Deactivate += (_, _) => Soon();
        window.Disposed += (_, _) => _windows.Remove(window);
    }

    /// <summary>Lúc nhận tin thì Windows có khi còn đổi cửa sổ dở, nên xem lại thêm vài lần.</summary>
    public void Soon()
    {
        _left = 6;
        _again.Start();
    }

    /// <summary>Đưa các cửa sổ về đúng lớp theo cửa sổ đang được chọn lúc này.</summary>
    public void Settle()
    {
        nint now = GetForegroundWindow();
        GetWindowThreadProcessId(now, out int process);
        if (process == Environment.ProcessId)
        {
            var window = _windows.Find(w => w.IsHandleCreated && w.Handle == now);
            if (window == null || !window.Visible || !DesktopScanner.Buried(now)) return;
            Place(now, -1);
            _climb();
            return;
        }
        if (now == 0) return; // đang đổi dở, chưa cửa sổ nào được chọn
        foreach (var window in _windows)
        {
            if (!window.IsHandleCreated || !DesktopScanner.Topmost(window.Handle)) continue;
            Place(window.Handle, -2);
            // Vừa rời lớp trên cùng thì nó đứng đầu lớp thường, che mất cửa sổ người dùng vừa bấm sang.
            if (!DesktopScanner.Topmost(now)) Place(window.Handle, now);
        }
    }

    /// <summary>Không dùng Form.TopMost: nó kèm luôn việc chọn cửa sổ, lần sau được bấm tới thì Windows không báo nữa.</summary>
    static void Place(nint window, nint after)
    {
        const uint NoMoveNoSizeNoActivate = 0x1 | 0x2 | 0x10;
        Native.SetWindowPos(window, after, 0, 0, 0, 0, NoMoveNoSizeNoActivate);
    }

    public void Dispose() => _again.Dispose();

    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern int GetWindowThreadProcessId(nint window, out int process);
}
