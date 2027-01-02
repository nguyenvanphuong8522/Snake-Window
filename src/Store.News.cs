using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>
/// Hỏi Microsoft Store có bản mới chưa, và nhờ Store tải rồi cài. Gọi thẳng các hàm của Windows theo số thứ tự ghi trong
/// Windows.Services.winmd: dùng thư viện có sẵn của .NET cho việc này thì file exe nặng thêm mấy chục MB.
/// </summary>
static partial class Store
{
    public enum Outcome { Done, Cancelled, Failed }

    static readonly Guid Statics = new("9c06ee5f-15c0-4e72-9330-d6191cebd19c"), Async = new("00000036-0000-0000-c000-000000000046"),
        Owned = new("3e68d4bd-7135-4d10-8018-9fb6d9f33fa1"), // IInitializeWithWindow
        Updates = new("6b076c51-849e-5ec5-aed5-9b0585591902"); // IIterable<StorePackageUpdate>
    const int GetDefault = 6, GetUpdates = 23, DownloadAndInstall = 25; // IStoreContextStatics, IStoreContext

    /// <summary>Store có bản mới hơn bản đang chạy không. Không hỏi được thì báo lỗi COMException hoặc TimeoutException.</summary>
    public static async Task<bool> HasNews()
    {
        nint store = Open(), found = 0;
        try
        {
            found = await Finish(Get(store, GetUpdates), 8, 30);
            return found != 0 && Number(found, 7) > 0;
        }
        finally { Free(found); Free(store); }
    }

    /// <summary>
    /// Store hỏi người chơi, tải rồi cài; tới lúc cài thì Windows đóng chương trình này, nên thường không tới dòng cuối.
    /// Phải gọi từ luồng giao diện, window là cửa sổ mà bảng hỏi của Store nằm trên.
    /// </summary>
    public static async Task<Outcome> Install(nint window)
    {
        nint store = 0, found = 0, list = 0, result = 0;
        try
        {
            store = Open();
            Own(store, window);
            found = await Finish(Get(store, GetUpdates), 8, 30);
            if (found == 0 || Number(found, 7) == 0) return Outcome.Done; // Store vừa tự cập nhật xong
            list = As(found, Updates);
            RegisterApplicationRestart(null, 1 | 2 | 8); // cài xong thì mở lại; không tính lúc bị lỗi, bị treo hay khởi động lại máy
            result = await Finish(Get(store, DownloadAndInstall, list), 10, null);
            return result == 0 ? Outcome.Cancelled : Number(result, 6) switch { 3 => Outcome.Done, 4 => Outcome.Cancelled, _ => Outcome.Failed };
        }
        catch (Exception e) when (e is COMException or TimeoutException) { return Outcome.Failed; }
        finally
        {
            UnregisterApplicationRestart();
            foreach (nint thing in (nint[])[result, list, found, store]) Free(thing);
        }
    }

    static nint Open()
    {
        const string name = "Windows.Services.Store.StoreContext";
        Check(WindowsCreateString(name, name.Length, out nint text));
        nint factory = 0;
        try
        {
            Check(RoGetActivationFactory(text, Statics, out factory));
            return Get(factory, GetDefault);
        }
        finally { Free(factory); WindowsDeleteString(text); }
    }

    /// <summary>Chờ việc làm xong rồi lấy kết quả, hàm lấy là hàm thứ results; 0 là bị huỷ. Quá seconds giây thì thôi.</summary>
    static async Task<nint> Finish(nint work, int results, int? seconds)
    {
        nint info = 0;
        try
        {
            info = As(work, Async);
            long until = seconds is { } most ? Environment.TickCount64 + most * 1000 : long.MaxValue;
            int state;
            while ((state = Number(info, 7)) == 0)
            {
                if (Environment.TickCount64 > until) { Call(info, 9); throw new TimeoutException(); }
                await Task.Delay(100);
            }
            if (state == 3) Check(Number(info, 8));
            return state == 1 ? Get(work, results) : 0;
        }
        finally { Free(info); Free(work); }
    }

    static unsafe void* Slot(nint thing, int slot) => (*(void***)thing)[slot];
    static void Check(int error) { if (error < 0) throw new COMException(null, error); }
    static unsafe void Call(nint thing, int slot) => ((delegate* unmanaged<nint, int>)Slot(thing, slot))(thing);
    static unsafe void Own(nint store, nint window)
    {
        nint owned = As(store, Owned);
        try { Check(((delegate* unmanaged<nint, nint, int>)Slot(owned, 3))(owned, window)); }
        finally { Free(owned); }
    }
    static unsafe nint Get(nint thing, int slot) { nint got = 0; Check(((delegate* unmanaged<nint, nint*, int>)Slot(thing, slot))(thing, &got)); return got; }
    static unsafe nint Get(nint thing, int slot, nint with) { nint got = 0; Check(((delegate* unmanaged<nint, nint, nint*, int>)Slot(thing, slot))(thing, with, &got)); return got; }
    static unsafe int Number(nint thing, int slot) { int got = 0; Check(((delegate* unmanaged<nint, int*, int>)Slot(thing, slot))(thing, &got)); return got; }
    static nint As(nint thing, Guid kind) { Check(Marshal.QueryInterface(thing, in kind, out nint got)); return got; }
    static void Free(nint thing) { if (thing != 0) Marshal.Release(thing); }

    [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string text, int length, out nint made);
    [DllImport("combase")] static extern int WindowsDeleteString(nint text);
    [DllImport("combase")] static extern int RoGetActivationFactory(nint name, in Guid kind, out nint factory);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int RegisterApplicationRestart(string? arguments, int except);
    [DllImport("kernel32")] static extern int UnregisterApplicationRestart();
}
