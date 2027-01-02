using System.Numerics;

namespace SnakePet;

/// <summary>Khớp xương của con sóc. N là bên gần mắt người xem, F là bên khuất.</summary>
enum Joint
{
    Hip, Waist, Chest, Neck, Skull, Snout, Ear, Rump, Tail1, Tail2, Tail3, Tail4, Tail5, Tail6,
    ElbowN, PawN, ElbowF, PawF, KneeN, FootN, KneeF, FootF, Scarf, ScarfTip, Nape, ToeN, ToeF,
}

/// <summary>
/// Bộ xương: đầu, thân, đuôi, tay, chân, khăn là những khúc rời nối với nhau ở khớp.
/// Số đo tính bằng điểm ảnh của tranh, con sóc quay mặt sang phải, mặt đất ở Ground.
/// </summary>
static class Bones
{
    public const int Count = 27;
    public const float Ground = 330;
    static readonly Vector2 Foot = new(280, Ground);

    /// <summary>Cái đầu to bằng mấy lần tranh gốc.</summary>
    public const float Noggin = 0.84f;
    static Vector2 OnHead(float x, float y) => new Vector2(358, 195) + new Vector2(x, y) * Noggin; // so với cổ

    /// <summary>Dáng gốc: đang phi, người duỗi thẳng.</summary>
    public static readonly Vector2[] Rest =
    [
        new(194, 250), new(260, 248), new(324, 226), new(358, 195), OnHead(23, -55), OnHead(116, -30), OnHead(-37, -140),
        new(166, 230), new(119, 209), new(70, 191), new(17, 182), new(-36, 174), new(-89, 166), new(-130, 162),
        new(381, 243), new(442, 264), new(381, 243), new(442, 264), new(120, 262), new(75, 277), new(120, 262), new(75, 277),
        new(261, 180), new(221, 180), new(308, 180), new(30, 294), new(30, 294),
    ];

    /// <summary>Khúc xương nối hai khớp; tay đặt vào khúc nào thì nắm khúc đó.</summary>
    public static readonly (int A, int B)[] Links =
    [
        (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (4, 6), (0, 7), (7, 8), (8, 9), (9, 10), (10, 11), (11, 12), (12, 13),
        (2, 14), (14, 15), (2, 16), (16, 17), (0, 18), (18, 19), (0, 20), (20, 21), (2, 24), (24, 22), (22, 23), (19, 25), (21, 26),
    ];
    /// <summary>Mấy khúc mảnh, bấm chuột dễ trượt: mõm, tai, chóp đuôi, tay, chân.</summary>
    public static readonly (int A, int B)[] Thin = [(4, 5), (4, 6), (12, 13), (2, 14), (14, 15), (2, 16), (16, 17), (0, 18), (18, 19), (0, 20), (20, 21), (19, 25), (21, 26)];
    public static readonly float[] Long = [.. Links.Select(l => Vector2.Distance(Rest[l.A], Rest[l.B]))];

    /// <summary>Gập tới đâu thì kịt: hai khớp này không gần nhau hơn chừng ấy.</summary>
    public static readonly (int A, int B, float Least)[] Stops =
    [
        (2, 15, 66), (2, 17, 66), (0, 19, 62), (0, 21, 62), (18, 25, 62), (20, 26, 62), (0, 2, 100), (2, 4, 92), (1, 4, 110), (1, 14, 50), (1, 16, 50),
        (4, 14, 90), (4, 16, 94), (4, 15, 126), (4, 17, 140), // dốc ngược thì tay thõng bên cạnh đầu, không chui ra sau đầu
        (0, 8, 58), (7, 9, 90), (8, 10, 97), (9, 11, 98), (10, 12, 99), (11, 13, 89), (0, 9, 97),
    ];

    /// <summary>Nhóm khớp muốn giữ dáng, và giữ chặt tới đâu lúc cả thân thả lỏng: đầu và hông là xương, đuôi dẻo, tay chân lủng lẳng.</summary>
    public static readonly (int[] Nodes, float Firm)[] Groups =
    [
        ([0, 1, 7], 0.5f), ([0, 1, 2], 0.08f), ([1, 2, 3, 24], 0.3f), ([2, 3, 4], 0.03f),
        ([0, 7, 8], 0.03f), ([7, 8, 9], 0.022f), ([8, 9, 10], 0.018f), ([9, 10, 11], 0.015f), ([10, 11, 12], 0.012f), ([11, 12, 13], 0.012f),
        ([1, 2, 14], 0.012f), ([2, 14, 15], 0.01f), ([1, 2, 16], 0.012f), ([2, 16, 17], 0.01f),
        ([1, 0, 18], 0.006f), ([0, 18, 19], 0.014f), ([1, 0, 20], 0.006f), ([0, 20, 21], 0.014f), ([18, 19, 25], 0.02f), ([20, 21, 26], 0.02f),
        ([3, 24, 22], 0.008f), ([24, 22, 23], 0.02f),
    ];
    /// <summary>Quay mặt sang bên kia thì tay chân bên gần thành bên khuất.</summary>
    public static void Swap(Vector2[] at)
    {
        foreach (var (n, f) in _sides) (at[n], at[f]) = (at[f], at[n]);
    }
    static readonly (int, int)[] _sides = [(14, 16), (15, 17), (18, 20), (19, 21), (25, 26)];
    public static readonly int[] Head = [3, 4, 5, 6];
    public static readonly int[] Trunk = [0, 1, 2, 7];

    public static readonly float[] Mass = [4, 4, 4, 2.5f, 4, 1, 0.6f, 1.5f, 1, 1, 1, 0.9f, 0.7f, 0.5f, 0.8f, 0.7f, 0.8f, 0.7f, 1, 0.9f, 1, 0.9f, 0.15f, 0.12f, 1, 0.6f, 0.6f];
    /// <summary>Dày cỡ nào khi chạm sàn, chạm tường.</summary>
    public static readonly float[] Radius = [44, 44, 36, 20, 58, 16, 12, 40, 48, 60, 62, 60, 48, 16, 17, 17, 17, 17, 20, 14, 20, 14, 6, 4, 8, 12, 12];
    /// <summary>Hình vẽ vươn xa khớp nhiều nhất bao nhiêu.</summary>
    public static readonly float[] Reach = [78, 76, 70, 66, 118, 60, 46, 96, 126, 126, 124, 122, 113, 106, 38, 40, 38, 40, 64, 48, 64, 48, 40, 34, 40, 48, 48];
    /// <summary>Lúc tự cử động: 0 là theo sát dáng, 1 là để mặc cho đà kéo.</summary>
    public static readonly float[] Soft = [0, 0, 0, 0, 0, 0, 0.1f, 0, 0.2f, 0.4f, 0.6f, 0.75f, 0.9f, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0.9f, 1, 0, 0, 0];

    /// <summary>Đi từ khúc đang bị nắm ra hai đầu, khớp nào trước khớp nào sau.</summary>
    public static (int From, int To, float Long)[] Spread(int a, int b, float[] far)
    {
        var path = new List<(int, int, float)>();
        var seen = new HashSet<int> { a, b };
        var line = new Queue<int>([a, b]);
        while (line.TryDequeue(out int at))
            for (int i = 0; i < Links.Length; i++)
            {
                int to = Links[i].A == at ? Links[i].B : Links[i].B == at ? Links[i].A : -1;
                if (to < 0 || !seen.Add(to)) continue;
                path.Add((at, to, far[i]));
                line.Enqueue(to);
            }
        return [.. path];
    }

    // ------------------------------------------------------------------ dáng

    /// <summary>
    /// Một dáng, tính bằng góc (độ): 0 là ra trước, 90 là chúc xuống, 180 là ra sau. Arch là lưng gồ lên; Curl là mỗi đốt đuôi cong thêm bao nhiêu.
    /// </summary>
    public record struct Stance(float Spine, float Arch, float Head, float ArmN, float HandN, float ArmF, float HandF, float LegN, float ShinN, float LegF, float ShinF, float Tail, float Curl, float Scarf, float Toe);

    /// <summary>Thả lỏng khi bị nắm.</summary>
    public static readonly Stance Limp = new(-6, 0, 0, 70, 84, 58, 74, 80, 128, 68, 116, 188, 5, 176, 84);
    /// <summary>Vừa húc đầu vào tường: đầu hất ra sau, lưng ưỡn, tay với chới với, chân đá về phía tường.</summary>
    public static readonly Stance Reel = new(-6, 24, -34, -24, -46, 6, -22, 44, 66, 28, 56, 200, 6, 176, 8);
    /// <summary>Đang lao trên không.</summary>
    public static readonly Stance Flying = new(-9, 9, 0, 14, 20, 24, 32, 158, 172, 146, 160, 196, 8, 184, 156);

    // ------------------------------------------------------------------ phi

    /// <summary>Cú nhảy dài nhất lúc chạy thường, tính bằng đơn vị của con sóc: chừng hai lần thân nó.</summary>
    public const float Stride = 170;
    /// <summary>Mỗi cú nhảy bắt đầu lúc hai chân sau đang đạp đất, và kết thúc cũng ở đó.</summary>
    public const float Crouch = 0.38f;

    // Bàn tay, bàn chân đi đâu trong một cú nhảy, lúc không chạm đất: (lúc nào, x, y, bàn chân chúc mấy độ).
    // Lúc chạm đất thì nó đứng yên một chỗ, còn thân lướt qua phía trên. Hai chân sau đáp xuống vượt lên trước chỗ hai tay vừa chống.
    const float HandOff = 0.19f, FootOn = 0.3f, FootOff = 0.5f, HandX = 368, FootX = 216;
    static readonly (float T, float X, float Y, float Turn)[]
        _hand = [(HandOff, 0, 316, 0), (0.28f, 296, 290, 0), (0.42f, 322, 272, 0), (0.6f, 366, 268, 0), (0.8f, 432, 252, 0), (0.92f, 450, 272, 0), (1, 0, 316, 0)],
        _foot = [(FootOff, 0, 318, 88), (0.58f, 72, 322, 116), (0.72f, 34, 282, 150), (0.9f, 40, 272, 152), (1.04f, 96, 290, 110), (1.17f, 204, 298, 58), (FootOn + 1, 0, 318, 30)];

    /// <summary>from, to là chỗ rời đất và chỗ chạm đất; mid là quanh đâu; near là cú nhảy ngắn thì vung ít đi.</summary>
    static (Vector2 At, float Turn) Along((float T, float X, float Y, float Turn)[] path, float t, float from, float to, float mid, float near, float march)
    {
        if (t < path[0].T) t++;
        int k = 0, last = path.Length - 1;
        while (k < last - 1 && t > path[k + 1].T) k++;
        float wide = path[k + 1].T - path[k].T, u = Math.Clamp((t - path[k].T) / wide, 0, 1), u2 = u * u, u3 = u2 * u;
        Vector3 P(int i) => new(i == 0 ? from : i == last ? to : mid + (path[i].X - mid) * near, path[i].Y, path[i].Turn);
        // Vừa rời đất và sắp chạm đất thì đang trôi về sau đúng bằng tốc độ chạy.
        Vector3 Lead(int i) => i == 0 || i == last ? new(-march, i == 0 ? -120 : 260, i == 0 ? 340 : -60) : (P(i + 1) - P(i - 1)) / (path[i + 1].T - path[i - 1].T);
        var at = P(k) * (2 * u3 - 3 * u2 + 1) + Lead(k) * (wide * (u3 - 2 * u2 + u)) + P(k + 1) * (3 * u2 - 2 * u3) + Lead(k + 1) * (wide * (u3 - u2));
        return (new(at.X, k == last - 1 || k == 0 ? Math.Min(at.Y, path[0].Y) : at.Y), at.Z);
    }

    /// <summary>Gập hai khúc xương sao cho đầu kia tới đúng chỗ; side là gập về phía nào.</summary>
    static void Bend(Vector2[] to, int root, int mid, int end, Vector2 goal, float a, float b, int side)
    {
        var d = goal - to[root];
        float far = Math.Clamp(d.Length(), MathF.Abs(a - b) + 6, (a + b) * 0.995f);
        d = Vector2.Normalize(d);
        float along = (a * a - b * b + far * far) / (2 * far), off = MathF.Sqrt(Math.Max(0, a * a - along * along)) * side;
        to[mid] = to[root] + d * along + new Vector2(-d.Y, d.X) * off;
        to[end] = to[root] + d * far;
    }

    /// <summary>
    /// Chạy kiểu sóc: từng cú nhảy một. Hai tay chống xuống, lưng gồ lên cho hai chân sau vung vượt tới trước, đạp một cái rồi cả người duỗi dài bay đi, đuôi thả ngang phía sau.
    /// hop là cú này xa mấy đơn vị; steep là nhảy cao hay chỉ lướt sát mặt (bò trên tường).
    /// </summary>
    public static void Gallop(Vector2[] to, float beat, float hop, float steep)
    {
        beat -= MathF.Floor(beat);
        float Wave(float top) => MathF.Cos((beat - top) * MathF.Tau);
        float march = hop * Plate.Scale, near = Math.Clamp(hop / Stride, 0.25f, 1.15f);
        float pitch = (2 + 16 * Wave(0.03f)) * near * steep, arch = -19 + (11 + 17 * near) * Wave(0.79f);
        // Đuôi trễ theo người: người lao lên thì nó rũ xuống, người rơi xuống thì nó còn hất lên.
        Fill(to, new(pitch, arch, -0.6f * pitch + 3 * Wave(0.2f), 0, 0, 0, 0, 0, 0, 0, 0, 193 - (pitch + arch) + 9 * near * Wave(0.02f), 2 + 5 * Wave(0.88f), 182 + 14 * Wave(0.05f), 0), beat * MathF.Tau);
        float fly = Math.Max(0, (beat - FootOff) / (1 - FootOff)), lift = -88 * steep * near * 4 * fly * (1 - fly);
        float sink = beat < FootOff ? 9 * MathF.Sin(beat / FootOff * MathF.Tau * 1.5f) * near : 0; // chống tay, đạp chân thì người nhún
        float stand = 222 - Math.Max(222 + 30, Math.Max(to[0].Y, to[2].Y)); // hông với vai không thấp hơn chừng này, để tay chân còn chỗ mà duỗi
        for (int i = 0; i < Count; i++) to[i].Y += lift + sink + stand;

        Limbs(beat, 14, 15, 18, 19, 25, 0);
        Limbs(beat + 0.97f, 16, 17, 20, 21, 26, 20);

        void Limbs(float at, int elbow, int paw, int knee, int heel, int toe, float ahead)
        {
            at -= MathF.Floor(at);
            float handOn = HandX + HandOff / 2 * march, footOn = FootX + (FootOff - FootOn) / 2 * march;
            var hand = at < HandOff ? new Vector2(handOn - at * march, 316) : Along(_hand, at, handOn - HandOff * march, handOn, HandX, near, march).At;
            Bend(to, 2, elbow, paw, hand + new Vector2(ahead, at < HandOff ? 0 : lift), Long[13], Long[14], 1);
            bool down = at >= FootOn && at < FootOff;
            float push = (at - FootOn) / (FootOff - FootOn);
            var (foot, turn) = down ? (new Vector2(footOn - (at - FootOn) * march, 318), 30 + 58 * push * push) : Along(_foot, at, footOn - (FootOff - FootOn) * march, footOn, FootX, near, march);
            foot += new Vector2(ahead, down ? 0 : lift);
            Bend(to, 0, knee, heel, foot - Way(turn, Long[24]), Long[17], Long[18], -1);
            to[toe] = to[heel] + Way(turn, Long[24]);
        }
    }

    static Vector2 Way(float degrees, float far)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        return new(cos * far, sin * far);
    }

    static Vector2 Turn(Vector2 p, float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        return new(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos);
    }

    /// <summary>Dựng các khớp từ một dáng; wave là sóng chạy dọc đuôi.</summary>
    public static void Fill(Vector2[] to, in Stance s, float wave)
    {
        float back = s.Spine + s.Arch, front = s.Spine - s.Arch;
        to[1] = new(260, 246);
        to[0] = to[1] - Way(back, Long[0]);
        to[2] = to[1] + Way(front, Long[1]);
        to[3] = to[2] + Way(front - 26, Long[2]);
        for (int i = 4; i <= 6; i++) to[i] = to[3] + Turn(Rest[i] - Rest[3], s.Head);
        to[24] = to[2] + Turn(Rest[24] - Rest[2], front + 18);
        to[7] = to[0] + Turn(Rest[7] - Rest[0], back);
        float way = s.Tail + back;
        for (int i = 0; i < 6; i++)
        {
            to[8 + i] = to[7 + i] + Way(way + 13 * MathF.Sin(wave - i * 0.75f), Long[7 + i]);
            way += s.Curl;
        }
        to[14] = to[2] + Way(s.ArmN, Long[13]);
        to[15] = to[14] + Way(s.HandN, Long[14]);
        to[16] = to[2] + Way(s.ArmF, Long[13]);
        to[17] = to[16] + Way(s.HandF, Long[14]);
        to[18] = to[0] + Way(s.LegN, Long[17]);
        to[19] = to[18] + Way(s.ShinN, Long[18]);
        to[20] = to[0] + Way(s.LegF, Long[17]);
        to[21] = to[20] + Way(s.ShinF, Long[18]);
        to[25] = to[19] + Way(s.Toe, Long[24]);
        to[26] = to[21] + Way(s.Toe - 8, Long[25]);
        to[22] = to[24] + Way(s.Scarf + 10 * MathF.Sin(wave * 2), Long[22]);
        to[23] = to[22] + Way(s.Scarf + 14 * MathF.Sin(wave * 2 - 1), Long[23]);
    }

    /// <summary>Đặt bàn chân xuống chỗ này, chúc mấy độ, rồi gập gối cho vừa.</summary>
    static void Step(Vector2[] to, int knee, int heel, int toe, Vector2 at, float turn)
    {
        Bend(to, 0, knee, heel, at - Way(turn, Long[24]), Long[17], Long[18], -1);
        to[toe] = to[heel] + Way(turn, Long[24]);
    }

    /// <summary>
    /// Ngồi: mông chạm đất, lưng thẳng, đuôi dựng sau lưng. sway là nhịp thở và ve vẩy, -1..1; nod là cúi đầu mấy độ.
    /// hands là hai bàn tay đang giơ ở đâu so với bàn chân; không có thì buông trước ngực.
    /// </summary>
    public static void Sit(Vector2[] to, float sway, float nod, Vector2? hands)
    {
        to[0] = Foot + new Vector2(-42, -54);
        to[1] = to[0] + Way(-84 + 0.6f * sway, Long[0]);
        to[2] = to[1] + Way(-78 + 1.2f * sway, Long[1]);
        to[3] = to[2] + Way(-70 + 1.6f * sway, Long[2]);
        for (int i = 4; i <= 6; i++) to[i] = to[3] + Turn(Rest[i] - Rest[3], nod - 2 + 1.5f * sway);
        to[24] = to[2] + Way(-128, Long[21]);
        to[22] = to[24] + Way(172 + 5 * sway, Long[22]);
        to[23] = to[22] + Way(160 + 9 * sway, Long[23]);
        to[7] = Foot + new Vector2(-72, -62);
        for (int i = 0; i < 6; i++) to[8 + i] = to[7 + i] + Way(_brush[i] + 4 * sway * (i + 1) * 0.5f, Long[7 + i]);
        var up = hands ?? new Vector2(44, -122 + 2 * sway);
        Bend(to, 2, 14, 15, Foot + up, Long[13], Long[14], 1);
        Bend(to, 2, 16, 17, Foot + up + new Vector2(32, -8), Long[13], Long[14], 1);
        Step(to, 18, 19, 25, Foot + new Vector2(19, -10), 2);
        Step(to, 20, 21, 26, Foot + new Vector2(73, -14), 2);
    }
    static readonly float[] _brush = [204, 236, 264, 272, 236, 178]; // từng đốt đuôi chỉ về hướng nào lúc ngồi

    /// <summary>Nằm sấp mà chống hai tay lên, ngóc đầu dậy, đuôi còn trải trên đất. shake là lắc đầu mấy độ.</summary>
    static void Prop(Vector2[] to, float shake)
    {
        to[0] = Foot + new Vector2(-70, -46);
        to[1] = to[0] + Way(-12, Long[0]);
        to[2] = to[1] + Way(-34, Long[1]);
        to[3] = to[2] + Way(-52, Long[2]);
        for (int i = 4; i <= 6; i++) to[i] = to[3] + Turn(Rest[i] - Rest[3], shake + 2);
        to[24] = to[2] + Way(-96, Long[21]);
        to[22] = to[24] + Way(170, Long[22]);
        to[23] = to[22] + Way(158, Long[23]);
        to[7] = to[0] + Way(196, Long[6]);
        for (int i = 0; i < 6; i++) to[8 + i] = to[7 + i] + Way(188 + 4 * i, Long[7 + i]);
        Bend(to, 2, 14, 15, Foot + new Vector2(84, -14), Long[13], Long[14], 1);
        Bend(to, 2, 16, 17, Foot + new Vector2(112, -16), Long[13], Long[14], 1);
        Step(to, 18, 19, 25, Foot + new Vector2(14, -12), 8);
        Step(to, 20, 21, 26, Foot + new Vector2(44, -14), 8);
    }

    static readonly Vector2[] _prop = new Vector2[Count];

    /// <summary>Đang nằm ngửa mà lăn qua cho bụng xuống đất: quay quanh trục thân, body với head là cosin của góc đã quay (1 là nằm ngửa, -1 là nằm sấp); đầu quay trước, thân theo sau.</summary>
    public static void RollOver(Vector2[] to, Vector2[] from, float body, float head)
    {
        float up = 12 * MathF.Sqrt(1 - body * body), nod = up + 30 * MathF.Sqrt(1 - head * head);
        for (int i = 0; i < Count; i++)
        {
            bool skull = i is >= 4 and <= 6;
            int root = skull ? 3 : i is >= 14 and <= 17 or >= 22 and <= 24 ? 2 : i is >= 18 and <= 21 or 25 or 26 ? 0 : i;
            to[i] = new(from[i].X, from[root].Y + (from[i].Y - from[root].Y) * (skull ? head : body) - (skull ? nod : i is >= 8 and <= 13 ? 0 : up));
            to[i].Y = Math.Min(to[i].Y, Ground - Radius[i] * (i is >= 8 and <= 13 ? 0.7f : 1));
            // Nằm sấp rồi thì tay chân duỗi ra trên đất, không hất ngược lên lưng.
            if (body < 0 && i is >= 14 and <= 21 or 25 or 26) to[i].Y += (Ground - Radius[i] - to[i].Y) * Plate.Ramp(0, 0.9f, -body) * (i is 14 or 16 or 18 or 20 ? 0.75f : 1);
        }
    }

    /// <summary>
    /// Từ dáng from mà ngồi dậy; to đang là dáng ngồi, t đi từ 0 tới 1. prop là phải chống tay bò dậy trước, không thì ngồi thẳng xuống luôn.
    /// Xoay từng khúc xương chứ không kéo khớp đi đường thẳng, nên tay chân không bị co ngắn giữa chừng.
    /// </summary>
    public static void GetUp(Vector2[] to, Vector2[] from, float t, bool prop)
    {
        if (!prop) { Swing(to, from, to, _ => Plate.Ramp(0, 1, t)); return; }
        Prop(_prop, 7 * MathF.Sin((t - 0.3f) * 44) * Plate.Ramp(0.28f, 0.34f, t) * (1 - Plate.Ramp(0.44f, 0.56f, t))); // lắc đầu cho tỉnh
        // Ngóc đầu trước, rồi chống tay nâng ngực; co chân, dựng người; sau cùng mới rụt tay về, đuôi dựng lên.
        Swing(_prop, from, _prop, i => i is >= 3 and <= 6 ? Plate.Ramp(0, 0.22f, t) : i is >= 14 and <= 17 ? Plate.Ramp(0, 0.2f, t) : Plate.Ramp(0.1f, 0.4f, t));
        Swing(to, _prop, to, i => i is >= 18 and <= 21 or 25 or 26 ? Plate.Ramp(0.46f, 0.74f, t) : i is >= 14 and <= 17 ? Plate.Ramp(0.62f, 0.95f, t) : i is >= 7 and <= 13 ? Plate.Ramp(0.52f + 0.02f * i - 0.14f, 1, t) : Plate.Ramp(0.48f, 0.88f, t));
    }

    /// <summary>Hạ một chân xuống chống đất ngay dưới người; leg 2 là chân gần, 3 là chân khuất, ahead là trước hông bao xa, part là hạ tới đâu, 0..1.</summary>
    public static void Plant(Vector2[] to, int leg, float ahead, float part)
    {
        var (knee, heel, toe) = leg == 2 ? (18, 19, 25) : (20, 21, 26);
        var way = to[toe] - to[heel];
        float turn = MathF.Atan2(way.Y, way.X) * 180 / MathF.PI;
        Step(to, knee, heel, toe, Vector2.Lerp(to[toe], new(to[0].X + ahead, Ground - 10), part), turn + (2 - turn) * part);
    }

    /// <summary>Dáng nằm giữa a và b, mỗi khúc xương có phần riêng của nó: 0 là a, 1 là b.</summary>
    /// <summary>Đang ngồi mà đứng lên đi: nhổm người dậy trước, chân sau cùng mới nhấc. to đang là dáng đi, from là dáng lúc bắt đầu.</summary>
    public static void StandUp(Vector2[] to, Vector2[] from, float t) =>
        Swing(to, from, to, i => i is 20 or 21 or 26 ? Plate.Ramp(0.35f, 1, t) : i is 18 or 19 or 25 ? Plate.Ramp(0.1f, 0.85f, t) : i is >= 7 and <= 13 ? Plate.Ramp(0.1f, 1, t) : Plate.Ramp(0, 0.85f, t));

    static void Swing(Vector2[] to, Vector2[] a, Vector2[] b, Func<int, float> part)
    {
        Span<Vector2> done = stackalloc Vector2[Count];
        done[0] = Vector2.Lerp(a[0], b[0], part(0));
        float lastA = 0, lastB = 0, head = 0;
        foreach (var (from, end) in Links)
        {
            Vector2 p = a[end] - a[from], q = b[end] - b[from];
            float u = part(end), start = MathF.Atan2(p.Y, p.X), turn = MathF.IEEERemainder(MathF.Atan2(q.Y, q.X) - start, MathF.Tau), far = p.Length() + (q.Length() - p.Length()) * u;
            if ((end is >= 18 and <= 21 or 25 or 26 || end is >= 14 and <= 17 && MathF.Cos(start) < -0.3f) && MathF.Abs(turn) > 1.7f && MathF.Sin(start + turn / 2) < 0) turn -= MathF.CopySign(MathF.Tau, turn); // tay chân co qua dưới bụng chứ không vòng qua lưng
            if (end == 5) head = turn;
            if (end == 6) turn = head + MathF.IEEERemainder(turn - head, MathF.Tau); // mõm với tai cùng một cái đầu, phải xoay cùng chiều
            if (end is >= 7 and <= 13)
            {
                // Đuôi thì tính theo độ cong giữa hai đốt liền nhau, để cả cái đuôi duỗi ra một lượt chứ không đốt xoay xuôi đốt xoay ngược.
                float stop = start + turn;
                if (end > 7) (start, stop) = (lastA + MathF.IEEERemainder(start - lastA, MathF.Tau), lastB + MathF.IEEERemainder(stop - lastB, MathF.Tau));
                (lastA, lastB, turn) = (start, stop, stop - start);
            }
            done[end] = done[from] + new Vector2(MathF.Cos(start + turn * u), MathF.Sin(start + turn * u)) * far;
            if (end >= 8 && end != 24) done[end].Y = Math.Min(done[end].Y, Ground - Radius[end] * (end <= 13 ? 0.7f : 1)); // lê trên sàn, không xuyên xuống dưới
        }
        done.CopyTo(to);
    }

    /// <summary>Bám trên tường: bốn chân áp vào mặt tường.</summary>
    public const float Pace = 74; // đi hai chân: một vòng hai bước đi được chừng này, nhân với Config.SquirrelStride

    /// <summary>
    /// Rón rén bằng hai chân sau: lưng khom, gối nhấc cao, bàn chân đặt khẽ mà áp hẳn xuống đất, hai tay co trước ngực thõng cổ tay, đuôi vểnh rón rén theo.
    /// beat là đang ở đâu trong vòng hai bước, 0..1; hop là vòng này đi xa bao nhiêu; glance là vươn cổ ngó tới trước (1) hay ngả đầu liếc ra sau (-1).
    /// </summary>
    public static void Sneak(Vector2[] to, float beat, float hop, float glance)
    {
        beat -= MathF.Floor(beat);
        float march = hop * Plate.Scale, near = Math.Clamp(hop / Pace, 0.35f, 1.2f);
        // Bước dài thì chân ở trên không lâu hơn, và hông hạ xuống lúc hai chân sải ra cho bàn chân vẫn áp được xuống đất.
        float wide = Math.Clamp((hop / Pace - 0.9f) / 0.6f, 0, 1), leap = Math.Clamp((hop / Pace - 1.5f) / 0.3f, 0, 1), down = 0.6f - 0.1f * wide - 0.04f * leap;
        float round = beat * MathF.Tau, bob = MathF.Cos(2 * round), late = MathF.Sin(2 * round); // chân kia nhấc cao nhất thì người cũng nhón cao nhất
        to[0] = new(250 + 3 * late, Ground - 116 - 7 * near * bob + (9 * wide + 6 * leap) * (1 - bob));
        to[1] = to[0] + Way(-64 + 2 * late, Long[0]);
        to[2] = to[1] + Way(-50 + 3 * bob, Long[1]);
        to[3] = to[2] + Way(-62 + 3 * bob + 16 * glance, Long[2]);
        for (int i = 4; i <= 6; i++) to[i] = to[3] + Turn(Rest[i] - Rest[3], 1 - 5 * near * bob + 11 * glance);
        to[24] = to[2] + Way(-116, Long[21]);
        to[22] = to[24] + Way(160 + 5 * late, Long[22]);
        to[23] = to[22] + Way(140 + 8 * late, Long[23]);
        to[7] = to[0] + new Vector2(-30, 4);
        for (int i = 0; i < 6; i++) to[8 + i] = to[7 + i] + Way(_perk[i] + 4 * near * MathF.Sin(2 * round - 0.6f * i), Long[7 + i]);
        float pat = MathF.Sin(round);
        Bend(to, 2, 14, 15, to[2] + new Vector2(62 + 9 * pat, 30 + 7 * pat), Long[13], Long[14], 1);
        Bend(to, 2, 16, 17, to[2] + new Vector2(80 - 9 * pat, 22 - 7 * pat), Long[13], Long[14], 1);
        Leg(18, 19, 25, beat + down / 2, 0);
        Leg(20, 21, 26, beat + down / 2 + 0.5f, 16 - 10 * wide);

        void Leg(int knee, int heel, int toe, float at, float ahead)
        {
            at -= MathF.Floor(at);
            float x = 288 - 8 * wide - 4 * leap + ahead, fore = x + march * down / 2, aft = x - march * down / 2;
            // Gót nhấc dần từ cuối bước, rồi hạ dần từ lúc chân còn trên không tới khi cả bàn áp xuống đất: một động tác liền, không khựng ở lúc chạm.
            float tip = 2 + 52 * (at < 0.3f ? 1 - Plate.Ramp(0.7f, 1.1f, at + 1) : Plate.Ramp(down - 0.18f, down + 0.08f, at) - Plate.Ramp(0.7f, 1.1f, at));
            if (at < down) Step(to, knee, heel, toe, new(fore + (aft - fore) * at / down, Ground - 10), tip);
            else
            {
                // Nhấc cao gối, đưa ra trước. Hai đầu cú bước chân đứng yên so với mặt đất, nên rời đất và chạm đất đều êm.
                float u = (at - down) / (1 - down), up = MathF.Sin(MathF.PI * MathF.Pow(u, 0.85f)), drift = -march * (1 - down);
                up *= up;
                float x1 = aft + (fore - aft) * u * u * (3 - 2 * u) + drift * u * (1 - u) * (1 - 2 * u);
                // Cổ chân nhấc tới gần hông thì dừng êm lại, không thì gối bị bật ngược.
                float rise = 40 * near * up * Config.SquirrelLift, over = rise + 10 + Long[24] * MathF.Sin(tip * MathF.PI / 180) - (Ground - to[0].Y - 42);
                rise -= Plate.Ramp(0, 0.4f, up) * 7 * MathF.Log(1 + MathF.Exp(over / 7));
                Step(to, knee, heel, toe, new(x1 + 34 * near * up, Ground - 10 - rise), tip);
            }
        }
    }
    static readonly float[] _perk = [190, 200, 214, 236, 258, 276]; // đuôi lúc rón rén: thấp ở gốc, chóp vểnh lên

    public static void Cling(Vector2[] to, float sway)
    {
        Fill(to, new(-4, -4, -6 + 3 * sway, 0, 0, 0, 0, 0, 0, 0, 0, 206 + 4 * sway, 5, 178, 0), sway * 0.5f);
        for (int i = 0; i < Count; i++) to[i].Y -= 24;
        Bend(to, 2, 14, 15, new(388, 316), Long[13], Long[14], 1);
        Bend(to, 2, 16, 17, new(416, 316), Long[13], Long[14], 1);
        Step(to, 18, 19, 25, new(214, 318), 30);
        Step(to, 20, 21, 26, new(240, 318), 30);
    }

}
