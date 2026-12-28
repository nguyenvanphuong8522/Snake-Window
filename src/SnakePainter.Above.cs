using System.Drawing.Drawing2D;
using System.Numerics;

namespace SnakePet;

/// <summary>
/// Con rắn nhìn từ trên xuống trong đấu trường. Ở đây chỉ tính dáng, màu và mặt mũi; card màn hình lo tô từng điểm ảnh.
/// </summary>
sealed unsafe partial class SnakePainter
{
    // Đầu nhìn từ trên xuống phình ra ở hai khớp hàm phía sau, mõm thuôn lại.
    static readonly Vector3[] AboveYoung = [new(1.7f, 0.5f, 0), new(1.4f, 0.7f, 0), new(0.9f, 0.9f, 0), new(0.2f, 1.06f, 0), new(-0.5f, 1.08f, 0), new(-1.2f, 0.92f, 0)];
    static readonly Vector3[] AboveOld = [new(2.2f, 0.46f, 0), new(1.8f, 0.64f, 0), new(1.15f, 0.86f, 0), new(0.3f, 1.12f, 0), new(-0.5f, 1.22f, 0), new(-1.3f, 0.98f, 0)];

    /// <summary>Màu và các cỡ của một con rắn; thứ tự như khối Item trong ArenaShaders.</summary>
    public struct Hide
    {
        public Vector4 Back, Flank, Saddle, Rim; // đỏ, lục, lam, 0..1
        public int Base, Last, Kind;
        public float Age, Spacing, HeadRadius, Grain, Line;
    }

    /// <summary>Một hình nhỏ. Oval: tâm và nửa trục dài, hai bề dày là nửa trục ngắn. Không thì là thanh bo tròn từ A tới B.</summary>
    public readonly record struct Shape(Vector2 A, Vector2 B, float Ra, float Rb, bool Oval, Color Color);

    /// <summary>Sống lưng thêm vào cuối spine (chỗ, vị trí dọc thân tính theo đốt, bán kính), mắt mũi và lưỡi thêm vào face.</summary>
    public Hide Trace(Snake snake, int? color, Pattern pattern, List<Vector4> spine, List<Shape> face)
    {
        (Paintjob, Pattern, _above) = (color, pattern, true);
        Fit(snake.Count);
        Dye(snake.Skin, snake.Age);
        for (int i = 0; i < _snakeShape.Length; i++) _snakeShape[i] = Vector3.Lerp(AboveYoung[i], AboveOld[i], _age);
        (_spacing, _headRadius) = (snake.Spacing, snake.Radius * snake.HeadScale);
        Outline(snake, default);

        static Vector4 Real(Vector4 c) => new(c.Z / 255, c.Y / 255, c.X / 255, 0);
        var hide = new Hide
        {
            Back = Real(_back), Flank = Real(_flank), Saddle = Real(_saddle), Rim = Real(_rim), Base = spine.Count, Last = Points - 2, Kind = (int)pattern + 1,
            Age = _age, Spacing = _spacing, HeadRadius = _headRadius, Grain = snake.BodyScale, Line = Math.Max(snake.BodyScale, 0.75f * snake.Scale),
        };
        for (int i = 0; i < Points; i++) spine.Add(new(_p[i], _along[i], _radius[i]));
        AboveFace(face, snake.Time, snake.Dizzy);
        return hide;
    }

    void AboveFace(List<Shape> face, float time, bool hurt)
    {
        // +X là phía mũi, +Y là bên phải của nó, đơn vị là bán kính đầu.
        float unit = _headRadius;
        Vector2 ahead = _facing * unit, right = new Vector2(-_facing.Y, _facing.X) * unit;
        Vector2 At(float x, float y) => _skull + ahead * x + right * y;
        void Oval(Color color, float x, float y, float rx, float ry) => face.Add(new(At(x, y), ahead * rx, ry * unit, ry * unit, true, color));
        void Bar(Color color, float width, float x0, float y0, float x1, float y1) => face.Add(new(At(x0, y0), At(x1, y1), width / 2 * unit, width / 2 * unit, false, color));

        float nose = _snakeShape[0].X, k = nose / AboveOld[0].X, eye = 0.36f - 0.1f * _age, x = 0.92f * k;
        if (!hurt) Tongue(nose + _snakeShape[0].Y - 0.15f);
        foreach (int side in (ReadOnlySpan<int>)[-1, 1])
        {
            float y = side * (Profile(_snakeShape, x).Y - eye * 0.62f);
            Oval(Ink, nose + 0.12f, side * 0.2f, 0.09f, 0.06f); // lỗ mũi
            if (hurt)
            {
                float r = eye * 1.15f;
                Oval(Ink, x, y, r + 0.09f, r + 0.09f);
                Oval(Color.FromArgb(252, 250, 236), x, y, r, r);
                Vector2 was = default;
                for (int i = 0; i < 20; i++) // mắt quay tít
                {
                    float t = i / 19f;
                    var (sin, cos) = MathF.SinCos(t * MathF.Tau * 1.9f - time * 11);
                    var now = new Vector2(x + cos * t * r * 0.86f, y + sin * t * r * 0.86f);
                    if (i > 0) Bar(Ink, r * 0.24f, was.X, was.Y, now.X, now.Y);
                    was = now;
                }
                continue;
            }
            Oval(Pupil, x, y, eye + 0.07f, eye + 0.07f);
            Oval(Amber, x, y, eye, eye);
            Oval(Pupil, x + eye * 0.12f, y + side * eye * 0.1f, eye * (0.72f + 0.12f * _age), eye * (0.6f - 0.3f * _age));
            if (_age < 0.6f) Oval(Color.White, x + eye * 0.35f, y - eye * 0.3f, eye * 0.2f, eye * 0.2f);
            if (_age > 0.25f) Bar(Ink, 0.16f * _age, x - eye * 1.3f, y - side * (eye * 0.95f + 0.04f), x + eye * 1.4f, y - side * eye * 0.55f); // gờ xương trên mắt
        }

        void Tongue(float from)
        {
            Span<Vector2> spine = stackalloc Vector2[TongueSteps + 1];
            float length = TongueSpine(spine, time, from, 0, false), lick = Lick(time), pixel = 1 / unit;
            if (length <= 0) return;
            foreach (int side in (ReadOnlySpan<int>)[-1, 1])
            {
                Vector2 was = default;
                float thick = 0;
                for (int i = 0; i <= TongueSteps; i++)
                {
                    var (off, half, fork) = TongueEdge(spine, i, side, length, lick * lick, pixel);
                    if (i == 0) off.X += half; // đầu thanh bo tròn, để vậy thì gốc lưỡi lấn vào trong mõm
                    var now = At(off.X, off.Y);
                    if (i > 0 && (side > 0 || fork > 0)) // phần chưa chẻ thì hai nhánh trùng nhau, vẽ một lần thôi
                        face.Add(new(was, now, thick, half * unit, false, Mix(Color.FromArgb(206, 44, 58), Color.FromArgb(96, 12, 30), Clamp01((off.X - from + 0.1f) / 2.7f))));
                    (was, thick) = (now, half * unit);
                }
            }
        }
    }
}
