using System.Drawing.Drawing2D;
using System.Runtime.Intrinsics;
using static System.Runtime.Intrinsics.Vector256;
using Reals = System.Runtime.Intrinsics.Vector256<float>;

namespace SnakePet;

/// <summary>
/// Lớp da cũ: một màng trong mờ có vân vảy. Lúc sắp lột nó phủ mờ lên da thật, lột xong thì vẽ riêng nó ra;
/// cả hai cùng một công thức nên khi lớp da tách khỏi con rắn, hình trên màn hình không đổi.
/// </summary>
sealed unsafe partial class SnakePainter
{
    static readonly System.Numerics.Vector4 FilmPale = Rgb(232, 228, 212), FilmLine = Rgb(122, 108, 82);
    float _film;    // màng đang phủ đậm cỡ nào; 0 là da bình thường
    float _torn;    // mõm lớp da đã rách ra tới đâu
    float _crumple; // lớp da rỗng nhăn nhúm tới đâu
    System.Numerics.Vector4 _filmPale;

    /// <summary>Chỉ vẽ lớp da rỗng, không có con rắn bên trong.</summary>
    public bool Husk { get; init; }
    public float Torn { set => _torn = value; }
    public float Crumple { set => _crumple = value; }

    /// <summary>Lấy màu, vân và hướng đầu của con rắn vừa lột, để lớp da vẽ ra khớp ngay từ khung đầu.</summary>
    public void Take(SnakePainter from) => (Paintjob, Pattern, _facing) = (from.Paintjob, from.Pattern, from._facing);

    /// <summary>Da mới thay thì màu đậm và sáng hơn một chút.</summary>
    void Wear(float cloud, float fresh)
    {
        // Làm tròn theo nấc để rắn đang nằm yên không phải vẽ lại cả thân ở mỗi khung.
        _film = Husk ? 1 : MathF.Round(cloud * 40) / 40;
        fresh = MathF.Round(fresh * 40) / 40;
        _filmPale = System.Numerics.Vector4.Lerp(FilmPale, _back, 0.16f);
        if (fresh <= 0) return;
        (_back, _flank, _rim, _saddle) = (Bright(_back, fresh), Bright(_flank, fresh), Bright(_rim, fresh), Bright(_saddle, fresh));
    }

    static System.Numerics.Vector4 Bright(System.Numerics.Vector4 c, float by)
    {
        float grey = (c.X + c.Y + c.Z) / 3;
        var g = new System.Numerics.Vector4(grey, grey, grey, 255);
        c = System.Numerics.Vector4.Clamp((g + (c - g) * (1 + 0.32f * by)) * (1 + 0.08f * by), default, new(255));
        c.W = 255;
        return c;
    }

    /// <summary>Màu và độ đục của màng tại tám điểm.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] // để đường vẽ thường ngày khỏi vướng
    Tone Film(Reals edge, Reals radius, Reals place, Reals across, Reals around, out Reals thick)
    {
        Reals half = Create(0.5f), x = -place * _spacing / _headRadius, head = Smoothed((x + Create(2.6f)) / 1.6f);
        Reals along = place * _spacing / (3.6f * _scale), girth = around * MathF.PI * radius / (3.6f * _scale);
        Reals net = Max(Abs(Part(along + girth) - half), Abs(Part(along - girth) - half)) * 2, plate = Abs(Part(along * 0.8f) - half) * 2;
        Reals belly = Unit((around - Create(0.68f)) * 12 + half), line = Mixed(net * net * net, plate * plate * plate, belly) * (Reals.One - head * 0.6f);
        Reals brink = Unit(edge / (1.7f * _edge) + Reals.One);
        Marks(place, around, out var saddle, out _, out _);
        saddle *= Reals.One - head;
        Reals side = across * across;
        thick = Create(0.36f) + side * 0.12f + line * 0.2f + brink * 0.34f + saddle * 0.07f;
        if (_torn > 0)
        {
            Reals jag = Abs(Part(around * 5) - half) * 0.7f + Abs(Part(around * 2.3f + half) - half) * 0.5f;
            thick *= Reals.One - Unit((x - Create(1.62f) + jag) * 6) * _torn;
        }
        if (Husk && _crumple > 0) // nếp nhăn vắt ngang
        {
            Reals fold = Abs(Part(place * 0.43f + around * 0.35f) - half) * 2;
            Reals crease = Smoothed((fold - Create(0.8f)) * 5) * _crumple;
            line = Max(line, crease * 0.8f);
            thick += crease * 0.12f;
        }
        return ((Tone)_filmPale).To(FilmLine, Unit(Max(line * 0.6f, brink * 0.85f) + saddle * 0.22f)) * (Create(1.04f) - side * 0.18f);
    }

    /// <summary>Mắt rắn sắp lột da phủ màu lam sữa: ngoài mắt cũng có một mảnh da, lột ra cùng với thân.</summary>
    void EyeCap(Graphics g, float x, float y, float r, float strength) => Oval(g, Color.FromArgb((int)(165 * strength), 176, 194, 212), x, y, r, r);

    /// <summary>Mặt của lớp da rỗng: hai mảnh che mắt trong mờ, vết môi và lỗ mũi mờ mờ.</summary>
    void HuskFace(Graphics g)
    {
        float nose = _snakeShape[0].X, k = nose / SnakeOld[0].X, eye = 0.38f - 0.14f * _age + 0.07f;
        _pen.Color = Color.FromArgb(120, 92, 82, 62);
        _pen.Width = 0.1f;
        g.DrawCurve(_pen, (PointF[])[new(nose * 0.5f, -0.38f), new(nose * 0.3f, -0.38f), new(0.1f, -0.44f), new(-0.5f, -0.2f)]);
        var before = g.CompositingMode;
        g.CompositingMode = CompositingMode.SourceCopy;
        EyeCap(g, 1.22f * k, 0.2f, eye, 1);
        g.CompositingMode = before;
        g.DrawEllipse(_pen, 1.22f * k - eye, 0.2f - eye, 2 * eye, 2 * eye);
    }
}
