using System.Runtime.InteropServices;

namespace SnakePet;

static class Program
{
    [STAThread]
    static void Main()
    {
#if TUNE
        if (!Twin.Sit()) { MessageBox.Show("Đã mở đủ hai app rồi.", "Chơi thử"); return; }
        ApplicationConfiguration.Initialize();
        var keeper = new Keeper();
        Twin.Follow(keeper.Quit);
        _ = Twin.Enrol(keeper);
        Application.Run(keeper);
#else
        using var single = new Mutex(true, "SnakePet.SingleInstance", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "SnakePet.Show");
        if (!first)
        {
            // Chỉ chạy một chương trình: mở lần nữa thì hiện cửa sổ của đàn đang chạy.
            AllowSetForegroundWindow(-1);
            show.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        var keeper = new Keeper();
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => keeper.AskForPanel(), null, -1, false);
        Application.Run(keeper);
        wait.Unregister(null);
#endif
    }

    [DllImport("user32")] static extern int AllowSetForegroundWindow(int process);
}
