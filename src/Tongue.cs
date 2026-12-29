global using static SnakePet.Tongue;
using System.Globalization;
using Microsoft.Win32;

namespace SnakePet;

/// <summary>Tiếng Việt hay tiếng Anh. Câu nào hiện cho người chơi cũng viết cả hai thứ tiếng ngay tại chỗ dùng: Tr("Thoát", "Exit").</summary>
static class Tongue
{
    public static bool English { get; set; }

    public static string Tr(string vietnamese, string english) => English ? english : vietnamese;

    /// <summary>1 meal, 2 meals.</summary>
    public static string Some(int count, string thing) => $"{count} {thing}{(count == 1 ? "" : "s")}";

    /// <summary>
    /// Người mới mở lần đầu thì nói tiếng gì. Rất nhiều người Việt dùng Windows tiếng Anh, nên chỉ cần một dấu hiệu là người Việt thì nói tiếng Việt;
    /// đoán sai thì bấm nút trong cửa sổ chính để đổi.
    /// </summary>
    public static bool Foreign()
    {
        string[] signs = [CultureInfo.CurrentUICulture.Name, CultureInfo.CurrentCulture.Name, .. InputLanguage.InstalledInputLanguages.Cast<InputLanguage>().Select(l => l.Culture.Name)];
        string? country = null;
        try { using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\Geo"); country = key?.GetValue("Name") as string; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return Foreign(signs, country, TimeZoneInfo.Local.Id);
    }

    /// <summary>Giờ Hà Nội dùng chung với Thái Lan, Indonesia, Campuchia và Lào, nên múi giờ chỉ tính khi không có dấu hiệu của mấy nước đó.</summary>
    internal static bool Foreign(string[] languages, string? country, string zone)
    {
        bool Any(params string[] names) => languages.Any(l => names.Any(n => l.StartsWith(n, StringComparison.OrdinalIgnoreCase)));
        if (Any("vi") || country == "VN") return false;
        return zone != "SE Asia Standard Time" || Any("th", "id", "km", "lo", "jv") || country is "TH" or "ID" or "KH" or "LA";
    }
}
