using System.Numerics;

namespace SnakePet;

/// <summary>Cái đầu đang quay: có ba tranh (nhìn nghiêng, chéo, thẳng), góc ở giữa thì nắn hai tranh kề nhau cho mắt mũi tai trùng chỗ rồi hoà vào nhau.</summary>
sealed partial class SquirrelPainter
{
    const float Square = 1.8f; // quay tới đây là hết tranh chéo, chỉ còn tranh thẳng
    const int Mesh = 8; // lưới nắn, mỗi ô mấy điểm
    const int Across = 280, Down = 230;

    // Cùng một chỗ trên đầu thì nằm đâu ở tranh này, nằm đâu ở tranh kia.
    static readonly (Vector2 A, Vector2 B)[] _toTurn =
    [
        (new(48, 17), new(43, 14)), (new(25, 50), new(22, 52)), (new(50, 98), new(53, 99)), (new(101, 58), new(102, 60)), (new(85, 76), new(88, 80)), // tai gần
        (new(115, 4), new(116, 8)), (new(99, 35), new(102, 35)), (new(135, 37), new(139, 40)), // tai xa
        (new(173, 30), new(173, 32)), (new(193, 60), new(190, 58)), (new(197, 82), new(192, 75)), (new(207, 110), new(207, 110)), // mái, trán
        (new(143, 70), new(135, 77)), (new(118, 105), new(115, 105)), (new(155, 121), new(151, 113)), (new(133, 121), new(133, 113)), (new(177, 121), new(169, 113)), (new(155, 149), new(151, 137)), // mắt
        (new(218, 131), new(206, 132)), (new(222, 125), new(228, 108)), (new(229, 145), new(261, 135)), (new(221, 167), new(261, 158)), (new(200, 190), new(230, 192)), // mũi, má xa
        (new(168, 161), new(168, 142)), (new(190, 170), new(182, 157)), (new(215, 160), new(199, 152)), (new(205, 180), new(188, 168)), // miệng
        (new(172, 200), new(200, 199)), (new(120, 203), new(115, 200)), (new(55, 192), new(57, 191)), (new(27, 170), new(30, 172)), (new(27, 150), new(25, 144)), (new(40, 112), new(36, 114)),
    ],
    _toFront =
    [
        (new(43, 14), new(35, 14)), (new(22, 52), new(20, 52)), (new(53, 99), new(44, 98)), (new(102, 60), new(75, 54)), (new(88, 80), new(70, 80)),
        (new(139, 40), new(117, 40)), (new(173, 32), new(149, 9)), (new(190, 58), new(167, 20)), (new(192, 75), new(205, 54)), (new(205, 91), new(213, 74)), (new(214, 104), new(223, 97)),
        (new(135, 77), new(102, 75)), (new(115, 105), new(89, 105)), (new(151, 113), new(115, 112)), (new(133, 113), new(102, 112)), (new(169, 113), new(128, 112)), (new(151, 137), new(116, 136)),
        (new(203, 113), new(165, 112)), (new(210, 113), new(180, 112)), (new(196, 113), new(150, 112)), (new(201, 97), new(165, 87)),
        (new(206, 132), new(140, 131)), (new(228, 108), new(249, 114)), (new(261, 135), new(259, 144)), (new(261, 158), new(254, 172)), (new(230, 192), new(234, 190)),
        (new(168, 142), new(112, 150)), (new(182, 157), new(140, 157)), (new(199, 152), new(174, 145)),
        (new(200, 199), new(190, 200)), (new(155, 193), new(140, 195)), (new(115, 200), new(90, 200)), (new(57, 191), new(46, 190)), (new(30, 172), new(26, 172)), (new(25, 144), new(21, 144)), (new(36, 114), new(30, 115)),
    ],
    // Tai xa chạy vòng sau đầu từ chỗ này sang chỗ kia nên phải là một lớp riêng.
    _farEar = [(new(116, 8), new(245, 14)), (new(102, 35), new(222, 28)), (new(132, 25), new(261, 52)), (new(103, 60), new(206, 56)), (new(139, 40), new(240, 100))],
    // Mặt thẳng với chính nó lật lại: mái và miệng nghiêng một bên, nhờ vậy quay qua giữa không bị lật cái rụp.
    _toMirror = [.. new Vector2[]
    {
        new(35, 14), new(20, 52), new(44, 98), new(75, 54), new(70, 80), new(102, 75), new(89, 105), new(115, 112), new(102, 112), new(128, 112), new(116, 136),
        new(46, 190), new(26, 172), new(21, 144), new(30, 115), new(90, 200),
    }.SelectMany(p => new[] { (p, p), (Flip(p), Flip(p)) }), (new(140, 131), new(140, 131)), (new(140, 157), new(140, 157)),
        (new(130, 17), Flip(new(167, 20))), (new(149, 9), Flip(new(149, 9))), (new(167, 20), Flip(new(130, 17))), (new(134, 30), Flip(new(151, 28))), (new(151, 28), Flip(new(134, 30))), (new(117, 42), Flip(new(163, 42))), (new(163, 42), Flip(new(117, 42))), (new(112, 150), Flip(new(174, 145))), (new(174, 145), Flip(new(112, 150)))];
    static readonly PointF[] _turnEar = [new(97, -2), new(143, -2), new(140, 39), new(126, 50), new(131, 36), new(120, 50), new(103, 61)],
        _frontEar = [new(206, 54), new(212, 80), new(221, 97), new(240, 101), new(282, 101), new(282, -2), new(206, -2)];

    static Vector2 Flip(Vector2 p) => new(Across - p.X, p.Y);

    Skin? _blend;
    readonly Vector2[] _toA = new Vector2[(Across / Mesh + 2) * (Down / Mesh + 2)], _toB = new Vector2[(Across / Mesh + 2) * (Down / Mesh + 2)];

    /// <summary>Đầu quay tới turn (0 là nhìn nghiêng, 1 chéo, 2 thẳng). pin là cổ nằm đâu trên tranh, zoom là tranh to cỡ nào.</summary>
    Skin Between(Key side, float turn, out Vector2 pin, out float zoom)
    {
        zoom = MathF.Min(_size, 1); // đang quay nhanh nên không cần nét hơn
        int w = (int)MathF.Round(Across * zoom), h = (int)MathF.Round(Down * zoom);
        if (_blend is null || _blend.Width != w || _blend.Height != h) _blend = new(new int[w * h], w, h);
        else Array.Clear(_blend.Pixels);
        bool dizzy = side.Mood == Mood.Dizzy;
        Key Head(Plate plate, int ear = 0) => dizzy && ear < 2 ? new(plate, 0, false, false, Mood.Dizzy, side.Beat) { Ear = ear } : new(plate, 0, false, false) { Ear = ear };
        if (turn <= 1)
        {
            pin = new(123, 120);
            Morph(Frame(side), Frame(Head(Plate.Turn)), _toTurn, turn, zoom);
        }
        else if (turn < Square)
        {
            float part = (turn - 1) / (Square - 1);
            pin = new(123 + 17 * part, 120);
            Morph(Frame(Head(Plate.Turn, 2)), Frame(Head(Plate.Front, 2)), _farEar, MathF.Min(1, part * 1.3f), zoom);
            Morph(Frame(Head(Plate.Turn, 1)), Frame(Head(Plate.Front, 1)), _toFront, part, zoom);
        }
        else
        {
            pin = new(140, 120);
            var front = Frame(Head(Plate.Front));
            Morph(front, front, _toMirror, (turn - Square) / (2 - Square) / 2, zoom, true);
        }
        return _blend;
    }

    void Morph(Skin a, Skin b, (Vector2 A, Vector2 B)[] marks, float part, float zoom, bool mirror = false)
    {
        int wide = Across / Mesh + 2, tall = Down / Mesh + 2;
        Span<Vector2> at = stackalloc Vector2[marks.Length];
        for (int k = 0; k < at.Length; k++) at[k] = Vector2.Lerp(marks[k].A, marks[k].B, part);
        for (int i = 0; i < wide * tall; i++)
        {
            var p = new Vector2(i % wide, i / wide) * Mesh;
            Vector2 toA = default, toB = default;
            float sum = 0;
            for (int k = 0; k < at.Length; k++)
            {
                float near = Vector2.DistanceSquared(p, at[k]) + 6, weight = 1 / (near * near);
                toA += (marks[k].A - at[k]) * weight;
                toB += (marks[k].B - at[k]) * weight;
                sum += weight;
            }
            _toA[i] = p + toA / sum;
            _toB[i] = p + toB / sum;
        }
        var to = _blend!;
        uint mix = (uint)(Plate.Ramp(0.15f, 0.85f, part) * 256), rest = 256 - mix;
        var (pa, pb) = (a.Pixels, b.Pixels);
        float cell = Mesh * zoom, scale = _size * 256, step = scale / cell;
        for (int y = 0; y < to.Height; y++)
        {
            float gy = (y + 0.5f) / cell;
            int row = (int)gy;
            gy -= row;
            for (int cx = 0; cx < wide - 1; cx++)
            {
                int left = Math.Max(0, (int)MathF.Ceiling(cx * cell - 0.5f)), right = Math.Min(to.Width, (int)MathF.Ceiling((cx + 1) * cell - 0.5f)), i = row * wide + cx;
                if (left >= right) continue;
                float gx = left + 0.5f - cx * cell;
                Vector2 la = Vector2.Lerp(_toA[i], _toA[i + wide], gy), da = (Vector2.Lerp(_toA[i + 1], _toA[i + wide + 1], gy) - la) * step;
                Vector2 lb = Vector2.Lerp(_toB[i], _toB[i + wide], gy), db = (Vector2.Lerp(_toB[i + 1], _toB[i + wide + 1], gy) - lb) * step;
                if (mirror) (lb, db) = (Flip(lb), new(-db.X, db.Y));
                (la, lb) = (la * scale + da * gx, lb * scale + db * gx);
                int ua = (int)(la.X * 256) - 32768, va = (int)(la.Y * 256) - 32768, sua = (int)(da.X * 256), sva = (int)(da.Y * 256);
                int ub = (int)(lb.X * 256) - 32768, vb = (int)(lb.Y * 256) - 32768, sub = (int)(db.X * 256), svb = (int)(db.Y * 256);
                int at0 = y * to.Width;
                for (int x = left; x < right; x++, ua += sua, va += sva, ub += sub, vb += svb)
                {
                    uint ca = Pick(pa, a.Width, a.Height, ua, va), cb = Pick(pb, b.Width, b.Height, ub, vb);
                    if ((ca | cb) == 0) continue;
                    uint color = Mix(ca, cb, mix), alpha = color >> 24;
                    if (alpha < 250)
                    {
                        // Chỉ một tranh có màu ở đây: viền thì chuyển gọn, không để nhìn xuyên qua mặt.
                        uint full = ((ca >> 24) * rest + (cb >> 24) * mix) >> 8, firm = (uint)Math.Clamp(((int)full - 80) * 8 / 3, 0, 255);
                        if (firm == 0) continue;
                        uint k = firm * 256 / Math.Max(1, alpha);
                        color = firm << 24 | Math.Min(255, (color >> 16 & 255) * k >> 8) << 16 | Math.Min(255, (color >> 8 & 255) * k >> 8) << 8 | Math.Min(255, (color & 255) * k >> 8);
                        alpha = firm;
                    }
                    ref int under = ref to.Pixels[at0 + x];
                    under = alpha == 255 || under == 0 ? (int)color : (int)Over(color, (uint)under, 256 - alpha);
                }
            }
        }
    }

    /// <summary>Màu của tranh tại một chỗ lẻ; u, v tính bằng 1/65536 điểm ảnh.</summary>
    static uint Pick(int[] from, int w, int h, int u, int v)
    {
        int x = u >> 16, y = v >> 16;
        if ((uint)x >= (uint)(w - 1) || (uint)y >= (uint)(h - 1)) return 0;
        int i = y * w + x;
        uint p = (uint)from[i], q = (uint)from[i + 1], r = (uint)from[i + w], s = (uint)from[i + w + 1];
        if ((p | q | r | s) == 0) return 0;
        uint fu = (uint)u >> 8 & 255;
        return Mix(Mix(p, q, fu), Mix(r, s, fu), (uint)v >> 8 & 255);
    }
}
