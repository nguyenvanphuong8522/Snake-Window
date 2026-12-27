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

    /// <summary>Đặt cả con vào dáng mới. Phải chép đủ Count đốt vào Lie trước; bulk là cỡ rắn nhân mức phóng to.</summary>
    public void Lay(float bulk, float time, bool hurt)
    {
        SetSize(bulk);
        Array.Clear(_roll); // lưng hướng lên trời
        _time = time;
        _dizzy = hurt ? 1 : 0;
    }

    /// <summary>Chỗ của từng đốt, đầu trước.</summary>
    public Span<Vector2> Lie => _pos;
}
