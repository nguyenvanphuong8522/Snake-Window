using System.Numerics;

namespace SnakePet;

/// <summary>
/// Con rắn trong đấu trường: nhìn từ trên xuống, không có trọng lực, không tự bò. Chỗ nằm của nó do máy chủ quyết định,
/// ở đây chỉ nhận dáng đã tính sẵn để đưa cho SnakePainter vẽ.
/// </summary>
sealed partial class Snake
{
    /// <summary>Nhìn từ trên xuống.</summary>
    public bool Above { get; private set; }

    /// <summary>Bề dày và khoảng cách giữa hai đốt của con cỡ 1, khi chưa phóng to; máy chủ cũng dùng đúng hai số này.</summary>
    public const float PlainRadius = 6.5f, PlainSpacing = 9;

    public static Snake Seen(float age) => new(1, default, Skin.Snake, 1, 0) { Above = true, Mode = Mode.Crawling, Age = age };

    /// <summary>Vừa ăn thêm hay vừa gầy đi: mặt mũi cũng già trẻ theo.</summary>
    public void Ripen(float age) => Age = age;

    /// <summary>Dài ra thì thêm đốt chứ các đốt không giãn, để vân da vẫn đều.</summary>
    public void Links(int count) => SetCount(count + 1);

    /// <summary>Đặt cả con vào dáng mới. Phải chép đủ Count đốt vào Lie trước; thick là bề dày so với con cỡ 1, spacing là khoảng cách giữa hai đốt, đều đã phóng to.</summary>
    public void Lay(float thick, float spacing, float time, bool hurt)
    {
        (_length, _wantLength, _size, _spacing, _radius) = (thick, thick, thick, spacing, PlainRadius * thick);
        Array.Clear(_roll); // lưng hướng lên trời
        _time = time;
        _dizzy = hurt ? 1 : 0;
    }

    /// <summary>Thân ở chỗ cách đầu t phần chiều dài thì dày bằng mấy phần chỗ dày nhất, theo cách máy chủ xét va chạm: slim() trong arena.js.</summary>
    public static float Slim(float t) => t < 0.32f ? 0.72f + 0.28f * MathF.Sin(t / 0.32f * MathF.PI / 2) : t < 0.5f ? 1 : 1 - 0.88f * MathF.Pow((t - 0.5f) / 0.5f, 1.4f);

    /// <summary>Chỗ của từng đốt, đầu trước.</summary>
    public Span<Vector2> Lie => _pos;
}
