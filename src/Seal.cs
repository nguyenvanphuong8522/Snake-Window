using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace SnakePet;

/// <summary>
/// Chữ ký chống sửa tay cho phần lớn lên trong file lưu (số giờ, số bữa, đồ còn trong bụng). Màu và vân thì ai muốn sửa cũng được.
/// Khoá nằm ngay trong chương trình nên chỉ cản được người mở file ra sửa số, không cản được người rành kỹ thuật.
/// </summary>
static class Seal
{
    static readonly byte[] Key = "nuoi-ran/save/1/b7e1c94a52f04d6e9a3d"u8.ToArray();
    const string Memo = @"Software\Snake\Growth"; // mỗi thư mục cài một giá trị

    static string Place => Store.Here ? "store" : AppContext.BaseDirectory.TrimEnd('\\', '/').ToLowerInvariant();

    static string Growth(IEnumerable<PetState> snakes) =>
        string.Join(';', snakes.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Hours:R}|{s.Meals}|{s.Bonus:R}")
            + (s.Arena == 0 && s.Belly.Count == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"|{s.Arena:R}")) // chưa vào sân thì viết như bản cũ, để chữ ký cũ vẫn đúng
            + (s.Belly.Count == 0 ? "" : "|" + string.Join('/', s.Belly.Select(Write)))));

    static string Write(Eaten e) => string.Create(CultureInfo.InvariantCulture, $"{Convert.ToHexString(e.Id)},{Convert.ToHexString(Encoding.UTF8.GetBytes(e.Name))},{e.Age:R},{e.At:R},{e.Size:R}");

    static Eaten Read(string text)
    {
        var part = text.Split(',');
        float Number(int i) => float.Parse(part[i], CultureInfo.InvariantCulture);
        return new Eaten(Convert.FromHexString(part[0]), Encoding.UTF8.GetString(Convert.FromHexString(part[1])), Number(2), Number(3), Number(4));
    }

    static string Sign(string growth) => Convert.ToHexString(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes(growth)));

    public static string Of(IEnumerable<PetState> snakes) => Sign(Growth(snakes));

    /// <summary>Ghi lại tuổi thật ở một chỗ khác, để file lưu bị sửa thì còn biết đường trả về.</summary>
    public static void Remember(IEnumerable<PetState> snakes)
    {
        try
        {
            string growth = Growth(snakes);
            using var key = Registry.CurrentUser.CreateSubKey(Memo);
            key.SetValue(Place, growth + "#" + Sign(growth));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    /// <summary>Tuổi thật đã ghi lại; null nếu chưa ghi lần nào, hoặc chính chỗ ghi cũng bị sửa.</summary>
    public static List<PetState>? Recall()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Memo);
            if (key?.GetValue(Place) is not string text || text.Split('#') is not [var growth, var sign] || sign != Sign(growth)) return null;
            var snakes = new List<PetState>();
            foreach (string one in growth.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var part = one.Split('|');
                snakes.Add(new PetState
                {
                    Hours = double.Parse(part[0], CultureInfo.InvariantCulture),
                    Meals = int.Parse(part[1], CultureInfo.InvariantCulture),
                    Bonus = double.Parse(part[2], CultureInfo.InvariantCulture),
                    Arena = part.Length > 3 ? double.Parse(part[3], CultureInfo.InvariantCulture) : 0,
                    Belly = part.Length > 4 ? [.. part[4].Split('/').Select(Read)] : [],
                });
            }
            return snakes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or FormatException) { return null; }
    }
}
