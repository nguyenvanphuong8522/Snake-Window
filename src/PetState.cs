using System.Text.Json;
using System.Text.Json.Serialization;

namespace SnakePet;

public enum Skin { Snake, Worm }

/// <summary>Những gì cần nhớ giữa các lần mở: skin và tổng thời gian đã nuôi.</summary>
public sealed class PetState
{
    [JsonConverter(typeof(JsonStringEnumConverter<Skin>))]
    public Skin Skin { get; set; }

    /// <summary>Số giờ con vật đã sống, chỉ tính lúc chương trình đang mở.</summary>
    public double Hours { get; set; }

    /// <summary>Cỡ lúc mới nở, 1 là cỡ chuẩn. Đổi trong menu, hoặc sửa thẳng trong save.json.</summary>
    public double StartSize { get; set; } = 0.45;

    [JsonIgnore] public float Size => Growth.SizeAt(Hours, StartSize);

    // Để cạnh file exe, nên chép cả thư mục sang chỗ khác là mang theo được con vật.
    static string FilePath => Path.Combine(AppContext.BaseDirectory, "save.json");
    static string BackupPath => FilePath + ".bak";

    public static PetState Load() => Read(FilePath) ?? Read(BackupPath) ?? new PetState();

    static PetState? Read(string path)
    {
        try
        {
            var s = JsonSerializer.Deserialize<PetState>(File.ReadAllText(path));
            if (s == null || !double.IsFinite(s.Hours) || s.Hours < 0 || !Enum.IsDefined(s.Skin)) return null;
            s.StartSize = Math.Clamp(s.StartSize, 0.3, Growth.Adult);
            return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Ghi ra file tạm rồi mới thay thế, để mất điện giữa chừng cũng không hỏng bản đang có.</summary>
    public bool Save()
    {
        try
        {
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, BackupPath);
            else File.Move(temp, FilePath);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Tốc độ lớn: lúc đầu nhanh, về sau chậm dần rồi dừng ở cỡ tối đa.</summary>
public static class Growth
{
    public const double Adult = 1.8; // cỡ tối đa
    const double Pace = 25; // số giờ để đi được khoảng 63% quãng đường từ bé tới tối đa

    /// <summary>Mức trưởng thành từ 0 tới 1.</summary>
    public static double Maturity(double hours) => 1 - Math.Exp(-hours / Pace);

    public static float SizeAt(double hours, double start) => (float)(start + (Adult - start) * Maturity(hours));
}
