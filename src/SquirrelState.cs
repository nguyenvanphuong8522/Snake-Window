using System.Text.Json.Serialization;

namespace SnakePet;

/// <summary>Con vật đang được nuôi ở ngoài màn hình.</summary>
public enum Kind { Snake, Squirrel }

/// <summary>Những gì cần nhớ về con sóc bay. Chỉ lưu trên máy này, không dính tới tài khoản, bảng xếp hạng hay đấu trường.</summary>
public sealed class SquirrelState
{
    public string? Name { get; set; }
    /// <summary>Số giờ nó đã có mặt.</summary>
    public double Hours { get; set; }
    public int Meals { get; set; }
    /// <summary>Tổng số bữa quy ra icon cỡ vừa.</summary>
    public double Fed { get; set; }
    /// <summary>Màu lông và màu khăn, 0xRRGGBB; null là màu gốc.</summary>
    public int? Fur { get; set; }
    public int? Scarf { get; set; }
    public List<Eaten> Belly { get; set; } = [];

    public void Ate(float icon)
    {
        Meals++;
        Fed += Growth.Worth(icon);
    }

    /// <summary>Nặng mấy gam: mới nuôi là 80, lúc đầu tăng nhanh rồi chậm dần mà không dừng.</summary>
    [JsonIgnore] public double Weight => WeightAt(Grown);
    static double WeightAt(double grown) => 80 + 60 * Math.Log(1 + grown / 5);
    /// <summary>Lớn bằng nuôi suông mấy giờ: ăn thì lớn nhanh hơn.</summary>
    [JsonIgnore] public double Grown => Hours + Fed * 0.25;
    /// <summary>Tuổi để vẽ: 0 là mới nuôi, đầu to đuôi nhỏ; 1 là già hẳn, đuôi xù lông sẫm.</summary>
    [JsonIgnore] public float Age => AgeAt(Grown);
    public static float AgeAt(double grown) => (float)Math.Clamp(grown / Math.Max(1, Config.SquirrelOldAt), 0, 1);
    /// <summary>To cỡ nào: cỡ ban đầu, nhân với đã lớn gấp mấy lần lúc mới nuôi. To quá thì vẽ nặng máy nên dừng ở 2,5.</summary>
    [JsonIgnore] public float Size => SizeAt(Grown);
    public static float SizeAt(double grown) => (float)Math.Min(2.5, Config.SquirrelSize * Math.Min(1.7, Math.Cbrt(WeightAt(grown) / 80)));

    /// <summary>Bản lưu bị hỏng chỗ nào thì bỏ chỗ đó.</summary>
    internal SquirrelState Tidy()
    {
        if (!double.IsFinite(Hours) || Hours < 0) Hours = 0;
        if (!double.IsFinite(Fed) || Fed < 0) Fed = 0;
        Meals = Math.Max(0, Meals);
        if (Fur is < 0 or > 0xFFFFFF) Fur = null;
        if (Scarf is < 0 or > 0xFFFFFF) Scarf = null;
        if (Name != null && !Ranking.IsName(Name)) Name = null;
        Belly ??= [];
        Belly.RemoveAll(e => e is not { Id: not null, Name: not null } || !Eaten.Whole(e.Id) || !float.IsFinite(e.Age) || !float.IsFinite(e.Size));
        return this;
    }
}
