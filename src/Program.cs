using System.Runtime.InteropServices;

namespace SnakePet;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var single = new Mutex(true, "SnakePet.SingleInstance", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "SnakePet.Show");
        if (!first)
        {
#if TUNE
            MessageBox.Show("Con rắn đang nuôi vẫn đang chạy. Bấm chuột phải vào nó, chọn Thoát, rồi mở lại bảng chỉnh.", "Bảng chỉnh số");
            return;
#else
            // Chỉ chạy một chương trình: mở lần nữa thì hiện cửa sổ của đàn đang chạy.
            AllowSetForegroundWindow(-1);
            show.Set();
            return;
#endif
        }

        ApplicationConfiguration.Initialize();
        var keeper = new Keeper();
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => keeper.AskForPanel(), null, -1, false);
        Application.Run(keeper);
        wait.Unregister(null);
    }

    [DllImport("user32")] static extern int AllowSetForegroundWindow(int process);
}
