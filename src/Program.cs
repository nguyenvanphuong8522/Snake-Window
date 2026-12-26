namespace SnakePet;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var single = new Mutex(true, "SnakePet.SingleInstance", out bool first);
        if (!first) return; // chỉ cho một con rắn chạy

        ApplicationConfiguration.Initialize();
        Application.Run(new PetWindow());
    }
}
