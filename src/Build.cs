using System.Numerics;

namespace SnakePet;

/// <summary>
/// Vóc dáng theo tuổi, so với tranh gốc: đầu to mấy lần, đuôi dài mấy lần, đuôi xù mấy lần.
/// Con non đầu to, đuôi ngắn mà mảnh; con già đầu nhỏ lại một chút, đuôi xù to.
/// </summary>
readonly record struct Build(float Head, float Tail, float Fluff)
{
    static readonly Build Young = new(1.17f, 0.74f, 0.7f), Grown = new(1, 1, 1), Old = new(0.95f, 1, 1.42f);

    /// <summary>Tranh gốc là lúc mới lớn, nằm giữa con non và con già.</summary>
    public static Build Of(float age)
    {
        var (a, b, t) = age < 0.5f ? (Young, Grown, age * 2) : (Grown, Old, age * 2 - 1);
        return new(a.Head + (b.Head - a.Head) * t, a.Tail + (b.Tail - a.Tail) * t, a.Fluff + (b.Fluff - a.Fluff) * t);
    }

    static bool Skull(int joint) => joint is >= 4 and <= 6;
    static bool Brush(int joint) => joint is >= 8 and <= 13;

    /// <summary>Khớp này của bộ xương nằm đâu khi có vóc dáng này.</summary>
    public Vector2 Place(Vector2[] pose, int joint)
    {
        var p = pose[joint];
        if (Skull(joint)) return pose[3] + (p - pose[3]) * Head;
        return Brush(joint) ? pose[7] + (p - pose[7]) * Tail - new Vector2(0, Lift(joint)) : p;
    }
    /// <summary>Đuôi xù thì nhấc lên chừng ấy, kẻo lún xuống đất.</summary>
    float Lift(int joint) => MathF.Max(0, Fluff - 1) * 62 * MathF.Min(1, (joint - 7) / 2f);

    /// <summary>Ngược lại: đưa cả bộ xương về vóc dáng của tranh gốc.</summary>
    public void Undo(Vector2[] pose)
    {
        for (int i = 4; i <= 6; i++) pose[i] = pose[3] + (pose[i] - pose[3]) / Head;
        for (int i = 8; i <= 13; i++) pose[i] = pose[7] + (pose[i] + new Vector2(0, Lift(i)) - pose[7]) / Tail;
    }

    public float Long(int a, int b) => Skull(a) || Skull(b) ? Head : Brush(a) || Brush(b) ? Tail : 1;
    public float Wide(int joint) => Skull(joint) ? Head : Brush(joint) ? Fluff : 1;

    /// <summary>Tranh vẽ liền cả con (lúc lượn, lúc ngủ) thì nắn ngay trên tranh: điểm này dời đi đâu.</summary>
    public Vector2 Warp(Plate plate, Vector2 p)
    {
        if (this == Grown) return p;
        var marks = plate.Marks;
        float skull = 1 - Plate.Ramp(80, 165, Vector2.Distance(p, marks[4]));
        if (skull > 0) p = marks[3] + (p - marks[3]) * (1 + (Head - 1) * skull);

        float best = float.MaxValue, along = 0;
        Vector2 on = default;
        for (int i = 7; i < 13; i++)
        {
            var d = marks[i + 1] - marks[i];
            float t = Math.Clamp(Vector2.Dot(p - marks[i], d) / d.LengthSquared(), 0, 1);
            var q = marks[i] + d * t;
            float far = Vector2.DistanceSquared(p, q);
            if (far < best) (best, along, on) = (far, i - 7 + t, q);
        }
        bool curled = plate.Name == "sleep"; // đuôi quấn quanh người thì không ngắn đi được, và xù ít thôi kẻo che mặt
        float brush = Plate.Ramp(0.6f, 2.4f, along) * (1 - Plate.Ramp(60, 105, MathF.Sqrt(best)));
        if (brush <= 0) return p;
        var root = marks[8];
        var to = (curled ? on : root + (on - root) * Tail) + (p - on) * (curled ? 1 + (Fluff - 1) * 0.5f : Fluff);
        p = Vector2.Lerp(p, to, brush);
        return curled ? p with { Y = Math.Min(p.Y, Math.Max(plate.Foot.Y, on.Y)) } : p;
    }
}
