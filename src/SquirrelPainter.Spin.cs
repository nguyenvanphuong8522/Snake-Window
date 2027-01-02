using System.Numerics;

namespace SnakePet;

/// <summary>
/// Quay cả người: thân, đuôi, tay, chân xoay quanh trục đứng đi qua bàn chân, như con rối tròn chứ không phải tấm bìa lật.
/// Từng phần vẫn vẽ nhìn nghiêng ra một tờ nháp, rồi mỗi hàng điểm ảnh được coi là một lát tròn mà xoay: phía trước ngực trượt dần vào giữa, phía sau lưng khuất dần đi.
/// </summary>
sealed partial class SquirrelPainter
{
    int[] _draft = [];
    uint[] _above = []; // hàng ngay phía trên có màu gì

    /// <summary>Dày bao nhiêu theo chiều nhìn vào, và nằm lệch khỏi giữa thân bao nhiêu; điểm ảnh của tranh.</summary>
    static (float Thick, float Side) Depth(Plate plate) =>
        plate == Plate.Tail_ ? (56, 0) : plate == Plate.Torso ? (54, 0) : plate == Plate.Leg ? (20, 24) : plate == Plate.Haunch ? (36, 34) : plate == Plate.Arm ? (16, 36) : (22, 0);

    /// <summary>Vẽ một phần đang xoay. turn là góc còn phải xoay (radian), 0 là đã nhìn nghiêng đúng bên.</summary>
    void Spin(Skin skin, Part part, Vector2[] at, Vector2 move, int w, int h, float axis, int facing, float turn)
    {
        if (_draft.Length != _sheet.Length) _draft = new int[_sheet.Length];
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var p in at) (low, high) = (Vector2.Min(low, p + move), Vector2.Max(high, p + move));
        int left = Math.Max(0, (int)low.X - 1), right = Math.Min(w, (int)high.X + 2), top = Math.Max(0, (int)low.Y - 1), bottom = Math.Min(h, (int)high.Y + 2);
        if (left >= right || top >= bottom) return;

        for (int y = top; y < bottom; y++) Array.Clear(_draft, y * _across + left, right - left);
        (_sheet, _draft) = (_draft, _sheet);
        Lay(skin, part, at, move, w, h, _size, facing);
        (_sheet, _draft) = (_draft, _sheet);

        var (sin, cos) = MathF.SinCos(turn);
        var (thick, side) = Depth(part.Plate);
        uint ink = (uint)(880 - 280 * Math.Max(0, 2 * _age - 1)); // tối hơn chừng này là nét viền; lông con già vốn đã sẫm
        thick *= _size * (part.Plate == Plate.Tail_ ? _fluff : 1);
        float aside = facing * (part.Far ? side : -side) * _size * sin;
        bool round = part.Plate == Plate.Tail_ || part.Plate == Plate.Torso; // hai đầu tròn lại, chứ không cụt ngang
        int first = top, last = bottom - 1;
        while (round && first < last && Blank(first)) first++;
        while (round && last > first && Blank(last)) last--;
        bool Blank(int y)
        {
            foreach (int c in _draft.AsSpan(y * _across + left, right - left)) if (c >>> 24 >= 128) return false;
            return true;
        }
        if (_above.Length < _across) _above = new uint[_across];
        Array.Clear(_above);
        uint clean = (uint)(256 * Plate.Ramp(0.05f, 0.4f, sin));
        // Chân tay bên khuất thì tối; xoay tới giữa thì hai bên sáng như nhau. Lúc đó nó cũng hiện dần ra trước bụng.
        uint light = (uint)(part.Far ? 208 + 36 * sin : side > 0 ? 256 - 12 * sin : 256);
        if (!part.Far) Roll(256);
        else if (_front) Roll((uint)(256 * Plate.Ramp(0.25f, 0.85f, sin)));
        else Roll(256);

        void Roll(uint veil)
        {
            if (veil == 0) return;
            for (int y = top; y < bottom; y++)
            {
                int row = y * _across;
                float end = round ? Math.Clamp(Math.Min(y - first, last - y) + 1, 0, thick) : thick, full = round ? MathF.Sqrt(end * (2 * thick - end)) : thick;
                for (int x = left; x < right;)
                {
                    if (_draft[row + x] >>> 24 < 24) { x++; continue; }
                    int from = x;
                    while (x < right && _draft[row + x] >>> 24 >= 24) x++;
                    Slice(row, from, x, veil, full);
                }
            }
        }

        void Slice(int row, int from, int to, uint veil, float full)
        {
            float a = from + 1 - (_draft[row + from] >>> 24) / 255f, b = to - 1 + (_draft[row + to - 1] >>> 24) / 255f;
            if (b - a < 0.3f) return;
            float half = (b - a) / 2, middle = (a + b) / 2, flat = half * cos, deep = Math.Min(half, full) * sin;
            float wide = MathF.Sqrt(flat * flat + deep * deep), centre = axis + (middle - axis) * cos + aside;
            // Nét viền ở hai mép thì luôn nằm ở mép, không trượt vào giữa bụng.
            int most = (int)((to - from) * 0.42f), inkA = 0, inkB = 0;
            while (inkA < most && Dark((uint)_draft[row + from + inkA])) inkA++;
            while (inkB < most && Dark((uint)_draft[row + to - 1 - inkB])) inkB++;
            float rimA = inkA + 1, rimB = inkB + 1, far = turn / MathF.PI, rimLeft = rimA + (rimB - rimA) * far, rimRight = rimB + (rimA - rimB) * far;
            float least = Math.Min(0, -1 + (rimA + 0.5f) / half), top = Math.Max(0, 1 - (rimB + 0.5f) / half);
            uint swap = (uint)(256 * far);
            int start = Math.Max(0, (int)MathF.Floor(centre - wide)), stop = Math.Min(w, (int)MathF.Ceiling(centre + wide));
            for (int x = start; x < stop; x++)
            {
                float l = x + 0.5f - (centre - wide), r = centre + wide - x - 0.5f, cover = Math.Min(1, Math.Min(l, r) + 0.5f);
                if (cover <= 0) continue;
                float u = Math.Clamp((x + 0.5f - centre) / wide, -1, 1) * facing, s = (u * cos + MathF.Sqrt(1 - u * u) * sin) * facing;
                uint color = At(middle + half * Math.Clamp(s, least, top));
                if (part.Plate == Plate.Tail_)
                {
                    // Mép trên của đuôi lượn sóng, nét viền chỗ đó không được kéo thành vệt ngang giữa đuôi.
                    if (Dark(color) && _above[x] != 0) color = Mix(color, _above[x], clean);
                    _above[x] = Dark(color) ? 0 : color;
                }
                float rim = l < r ? Math.Clamp((rimLeft - l) / 1.2f, 0, 1) : Math.Clamp((rimRight - r) / 1.2f, 0, 1), edge = Math.Min(l, r);
                if (rim > 0)
                {
                    uint mine = At(l < r ? a + edge : b - edge), other = At(l < r ? b - edge : a + edge);
                    color = Mix(color, Mix(mine, other, swap), (uint)(256 * rim));
                }
                uint alpha = (uint)(veil * cover), glow = alpha * light >> 8;
                color = (color >> 24) * alpha >> 8 << 24 | ((color & 0xFF00FF) * glow >> 8 & 0xFF00FF) | ((color >> 8 & 255) * glow >> 8) << 8;
                ref int under = ref _sheet[row + x];
                under = color >> 24 >= 254 || under == 0 ? (int)color : (int)Over(color, (uint)under, 256 - (color >> 24));
            }

            uint At(float x)
            {
                x = Math.Clamp(x - 0.5f, from, to - 1);
                int i = Math.Min((int)x, Math.Max(from, to - 2));
                uint p = Full((uint)_draft[row + i]), q = Full((uint)_draft[row + Math.Min(i + 1, to - 1)]);
                return Mix(p, q, (uint)(Math.Min(1, x - i) * 256));
            }
        }

        bool Dark(uint c) => (c >> 16 & 255) * 3 + (c >> 8 & 255) * 6 + (c & 255) < (c >> 24) * ink / 255;
        // Điểm ở rìa vốn trong mờ: cho đặc lại, độ mờ tính theo mép mới.
        static uint Full(uint c)
        {
            uint alpha = c >> 24;
            if (alpha is 255 or 0) return c;
            uint k = 65280 / alpha;
            return 0xFF000000 | Math.Min(255, (c >> 16 & 255) * k >> 8) << 16 | Math.Min(255, (c >> 8 & 255) * k >> 8) << 8 | Math.Min(255, (c & 255) * k >> 8);
        }
    }

    float _fluff = 1; // đuôi xù cỡ nào
    bool _front; // đang vẽ lại tay chân bên khuất ở phía trước thân
}
