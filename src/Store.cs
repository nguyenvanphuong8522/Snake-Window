using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>
/// Bản cài từ Microsoft Store vẫn là đúng file Snake.exe này, chỉ nằm trong một gói. Khác ở chỗ: thư mục cài không ghi được và đổi tên
/// sau mỗi lần cập nhật, nên con rắn nằm ở thư mục riêng của gói; và bản mới thì phải lấy qua Store (xem Store.News.cs), app không được tự tải.
/// </summary>
static partial class Store
{
    /// <summary>Tên gói; null là bản cài bằng Snake-Setup.exe hay chạy thẳng.</summary>
    internal static string? Family = Ask();
    internal static string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static bool Here => Family != null;

    /// <summary>Chỗ để file lưu: cạnh file exe, hoặc thư mục riêng của gói. Gỡ app khỏi Windows là thư mục riêng này mất theo.</summary>
    public static string Folder => Here ? Path.Combine(Local, "Packages", Family!, "LocalState") : AppContext.BaseDirectory;

    /// <summary>Lần đầu mở bản Store mà máy đã nuôi rắn bằng bản cài thường thì chép con đó sang; con ở bản cũ vẫn để nguyên.</summary>
    public static void Bring()
    {
        if (!Here) return;
        try
        {
            string old = Path.Combine(Local, "Programs", "SnakeWindow", "save.json"), save = Path.Combine(Folder, "save.json");
            Directory.CreateDirectory(Folder);
            if (!File.Exists(save) && !File.Exists(save + ".bak") && File.Exists(old)) File.Copy(old, save);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static string? Ask()
    {
        int length = 0;
        const int TooSmall = 122;
        if (GetCurrentPackageFamilyName(ref length, null) != TooSmall) return null; // không nằm trong gói nào
        var name = new char[length];
        return GetCurrentPackageFamilyName(ref length, name) == 0 ? new string(name, 0, length - 1) : null;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFamilyName(ref int length, [Out] char[]? name);
}
