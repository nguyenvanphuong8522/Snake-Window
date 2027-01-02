using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>Những bức tranh có sẵn của con sóc, trong thư mục art.</summary>
/// <remarks>Rig không phải một bức tranh mà là bộ xương ghép từ các phần rời: dùng lúc ngồi, ăn, chạy, nhảy, bị nắm, bị quăng.</remarks>
enum Shot { Rig, Glide, Sleep }

/// <summary>Vẻ mặt: thường, trợn mắt há mồm, nhắm tịt mắt la hét, nhăn mặt vì đau, choáng, hờn vì bị xách mãi.</summary>
enum Mood { Calm, Gasp, Scream, Ouch, Dizzy, Sulk, Wonder, Munch, Sneak, Mock }

/// <summary>
/// Số đo trên một bức tranh, tính bằng điểm ảnh của tranh. Foot là chỗ chạm đất, trùng với chỗ con sóc đang đứng.
/// Đuôi quay quanh một trục; vùng nào quay theo thì nằm giữa hai mốc X và hai mốc Y: ở mốc đầu là đứng yên, tới mốc sau là quay trọn.
/// </summary>
sealed record Plate(string Name, Size Size, Vector2 Foot, Vector2 Head, Vector2 Tail, Vector2 Mouth, Vector2 Cheek)
{
    public const float Scale = 3.54f; // một đơn vị của con sóc bằng mấy điểm ảnh của tranh

    public record struct Hinge(Vector2 Pivot, Vector2 X, Vector2 Y, float Degrees);
    public Hinge Wag { get; init; }
    public float Breath { get; init; }
    /// <summary>Giữa thân: càng xa chỗ này thì da thịt càng mềm.</summary>
    public Vector2 Core { get; init; }
    /// <summary>Từng khớp xương nằm ở đâu trên tranh, theo thứ tự của Joint: nắm trúng đâu thì biết là phần nào, và dáng này chuyển liền sang dáng kia.</summary>
    public Vector2[] Marks { get; init; } = [];
    public Vector2 FarCheek { get; init; }
    public float MouthSize { get; init; }

    /// <summary>Từ điểm trên tranh ra hệ của con sóc: gốc ở chân, x về phía trước, y lên trên.</summary>
    public Vector2 Unit(Vector2 p) => new((p.X - Foot.X) / Scale, (Foot.Y - p.Y) / Scale);

    static readonly Vector2 All = new(-2, -1);

    public static float Ramp(float from, float to, float x)
    {
        x = Math.Clamp((x - from) / (to - from), 0, 1);
        return x * x * (3 - 2 * x);
    }

    /// <summary>Quay một điểm quanh bản lề, điểm nào nằm ngoài vùng của nó thì đứng yên.</summary>
    public static Vector2 Swing(Vector2 p, in Hinge hinge, float sway)
    {
        if (hinge.Degrees == 0 || sway == 0) return p;
        float weight = Plate.Ramp(hinge.X.X, hinge.X.Y, p.X) * Plate.Ramp(hinge.Y.X, hinge.Y.Y, p.Y);
        if (weight == 0) return p;
        var (sin, cos) = MathF.SinCos(hinge.Degrees * sway * weight * MathF.PI / 180);
        var d = p - hinge.Pivot;
        return hinge.Pivot + new Vector2(d.X * cos - d.Y * sin, d.X * sin + d.Y * cos);
    }

    static readonly Plate[] _all =
    [
        new("rig", new(520, 350), new(280, 330), new(385, 140), new(-20, 182), new(434, 191), new(345, 175)) { Breath = 0.008f, Marks = Bones.Rest, Core = new(270, 240) },
        new("glide", new(640, 420), new(315, 372), new(440, 158), new(100, 200), new(500, 199), new(409, 192))
        { Wag = new(new(215, 230), new(215, 90), All, 7), MouthSize = 30, Core = new(320, 210),
            Marks = [new(240, 235), new(300, 215), new(355, 196), new(398, 185), new(440, 160), new(516, 174), new(362, 92), new(222, 232), new(190, 215), new(150, 205), new(110, 200), new(70, 198), new(40, 202), new(12, 212),
                new(410, 270), new(414, 335), new(352, 112), new(338, 62), new(190, 300), new(172, 355), new(195, 150), new(164, 112), new(340, 160), new(308, 145), new(385, 165), new(170, 385), new(158, 98)] },
        new("sleep", new(425, 350), new(215, 340), new(330, 150), new(100, 180), new(370, 205), new(265, 150)) { Breath = 0.016f, Core = new(215, 260),
            Marks = [new(140, 220), new(180, 185), new(225, 190), new(260, 180), new(300, 120), new(375, 185), new(265, 50), new(110, 230), new(70, 240), new(90, 285), new(150, 310), new(220, 300), new(300, 270), new(390, 255),
                new(250, 205), new(295, 208), new(320, 205), new(360, 215), new(150, 230), new(190, 235), new(150, 235), new(195, 240), new(195, 135), new(175, 105), new(215, 150), new(205, 240), new(210, 245)] },
    ];
    public static Plate Of(Shot shot) => _all[(int)shot];

    /// <summary>Các phần rời của bộ xương. Head là lúc bình thường, Gasp là lúc hoảng.</summary>
    public static readonly Plate Face = new("head", new(253, 230), default, default, default, new(173, 172), new(83, 155)) { MouthSize = 26 }, Gasp = new("gasp", new(253, 230), default, default, default, new(175, 177), new(83, 155)) { MouthSize = 24 },
        // Giữa cú quay đầu: mặt chéo và mặt nhìn thẳng. Hai tranh này cắt từ tranh ngồi trong art/cu.
        Turn = Loose("turn", 273, 230) with { Mouth = new(188, 159), MouthSize = 26 }, Front = Loose("front", 280, 230),
        Tail_ = Loose("tail", 270, 195), Torso = Loose("torso", 285, 150), Leg = Loose("leg", 205, 105), Haunch = Loose("haunch", 118, 122), Arm = Loose("arm", 163, 95), Scarf = Loose("scarf", 110, 77);
    static Plate Loose(string name, int w, int h) => new(name, new(w, h), default, default, default, new(-999, -999), default);
}

/// <summary>
/// Vẽ con sóc từ tranh có sẵn: tranh được thu nhỏ đúng cỡ một lần rồi giữ lại, sau đó mỗi khung hình căng nó lên tấm lưới da thịt đang uốn éo.
/// </summary>
sealed partial class SquirrelPainter : IDisposable
{
    public const int NaturalFur = 0xB06535, NaturalScarf = 0xD8392B;
    const int Kept = 100; // giữ nhiều nhất mấy tranh đã thu nhỏ

    int? _fur, _scarf;
    public int? Fur { get => _fur; set { if (_fur != value) { _fur = value; Forget(); } } }
    public int? Scarf { get => _scarf; set { if (_scarf != value) { _scarf = value; Forget(); } } }
    /// <summary>Icon đang ôm; vết cắn được khoét thẳng vào hình.</summary>
    public Bitmap? Food { get; set; }

    record struct Key(Plate Plate, int Puff, bool Blink, bool Dark, Mood Mood = Mood.Calm, int Beat = 0)
    {
        public int Ear { get; init; } // lúc quay đầu: 1 là tranh bỏ tai xa, 2 là chỉ có tai xa
    }
    sealed record Skin(int[] Pixels, int Width, int Height);
    readonly Dictionary<Key, Skin> _frames = [];
    readonly Dictionary<Plate, (int[] Pixels, int Width, int Height)> _sources = [];
    float _age = 0.5f; // tuổi đang dùng để nhuộm lông, đi từng nấc
    float _size, _fine; // cỡ vẽ ra, và cỡ của tranh trước khi thu nhỏ lần cuối; so với tranh gốc

    /// <summary>Vẽ con sóc với bàn chân đặt ở feet.</summary>
    public void Draw(Graphics g, Squirrel s, Vector2 feet)
    {
        float size = s.Unit / Plate.Scale;
        if (MathF.Abs(size - _size) > 0.002f) { Forget(); (_size, _fine) = (size, Math.Min(1, 2 * size)); }
        float age = MathF.Round(s.Age * 24) / 24;
        if (age != _age) { _age = age; Forget(); }
        var plate = Plate.Of(s.Flesh.Shot);
        int puff = (int)MathF.Round(Math.Clamp(s.Puff, 0, 4));
        var shift = feet - s.At;
        bool over = s.HandsUp || s.Scared && s.Flesh.ArmsByHead; // dốc ngược thì tay thõng xuống trước mặt
        if (s.Flesh.Shot != Shot.Rig) Drape(g, Frame(new(plate, puff, false, false)), s.Flesh, shift);
        else Assemble(g, s, puff, shift, over ? false : null);
        Hug(g, s, shift);
        if (s.Flesh.Shot == Shot.Rig && over) Assemble(g, s, puff, shift, true); // hai cánh tay đè lên icon và đè lên má
    }

    void Hug(Graphics g, Squirrel s, Vector2 shift)
    {
        if (!s.Eating || s.FoodSize <= 0 || Food == null) return;

        var state = g.Save();
        var at = s.FoodPlace + shift;
        g.TranslateTransform(at.X, at.Y);
        g.RotateTransform(s.FoodAngle);
        float h = s.FoodSize * s.Unit / 2;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.DrawImage(Food, -h, -h, 2 * h, 2 * h);
        g.Restore(state);
    }

    // ------------------------------------------------------------------ căng tranh lên lưới

    int[] _sheet = [];
    GCHandle _pin;
    Bitmap? _paper;
    int _across, _down;

    void Reserve(int w, int h)
    {
        if (w <= _across && h <= _down) return;
        Tear();
        (_across, _down) = (Math.Max(w, _across) + 32, Math.Max(h, _down) + 32);
        _sheet = GC.AllocateUninitializedArray<int>(_across * _down);
        _pin = GCHandle.Alloc(_sheet, GCHandleType.Pinned);
        _paper = new Bitmap(_across, _down, _across * 4, PixelFormat.Format32bppPArgb, _pin.AddrOfPinnedObject());
    }

    void Tear()
    {
        _paper?.Dispose();
        _paper = null;
        if (_pin.IsAllocated) _pin.Free();
    }

    void Drape(Graphics g, Skin skin, Flesh flesh, Vector2 shift)
    {
        if (Spread(flesh, shift) is not { } paper) return;
        var (left, top, w, h) = (paper.X, paper.Y, paper.Width, paper.Height);
        var mesh = flesh.Mesh;
        int across = mesh.Columns + 1;
        var move = shift - new Vector2(left, top);
        for (int cell = 0; cell < mesh.Full.Length; cell++)
        {
            if (!mesh.Full[cell]) continue;
            int a = cell / mesh.Columns * across + cell % mesh.Columns, b = a + 1, c = a + across, d = c + 1;
            Patch(skin, flesh.At[a] + move, flesh.At[b] + move, flesh.At[c] + move, mesh.Rest[a] * _size, mesh.Rest[b] * _size, mesh.Rest[c] * _size, w, h);
            Patch(skin, flesh.At[b] + move, flesh.At[d] + move, flesh.At[c] + move, mesh.Rest[b] * _size, mesh.Rest[d] * _size, mesh.Rest[c] * _size, w, h);
        }
        g.DrawImage(_paper!, paper, 0, 0, w, h, GraphicsUnit.Pixel);
    }

    /// <summary>Trải một tờ giấy trống vừa đủ chứa cả thân; trả về chỗ của nó.</summary>
    Rectangle? Spread(Flesh flesh, Vector2 shift)
    {
        var (low, high) = flesh.Bounds();
        int left = (int)MathF.Floor(low.X + shift.X), top = (int)MathF.Floor(low.Y + shift.Y);
        int w = (int)MathF.Ceiling(high.X + shift.X) - left + 1, h = (int)MathF.Ceiling(high.Y + shift.Y) - top + 1;
        if (w <= 0 || h <= 0 || w > 4000 || h > 4000) return null;
        Reserve(w + 2, h + 2);
        for (int y = 0; y < h + 2; y++) Array.Clear(_sheet, y * _across, w + 2); // dư ra một viền trống, kẻo lúc phóng to dính vệt của khung trước
        return new(left, top, w, h);
    }

    // ------------------------------------------------------------------ ghép các phần theo bộ xương

    /// <summary>
    /// Một phần rời: tấm hình được phủ lưới, mỗi nút lưới bám vào các khúc xương gần nó nhất, nên khớp gập thì da ở khớp cong theo chứ không gãy.
    /// </summary>
    sealed class Part
    {
        public readonly Plate Plate;
        public readonly bool Far;
        readonly float _fat, _plump; // vẽ béo hơn tranh gốc bao nhiêu, lúc thường và lúc ngồi
        /// <summary>Từng khúc còn béo thêm bao nhiêu nữa.</summary>
        public float[] Girth = [];
        public readonly int Columns, Rows;
        public readonly Vector2[] Rest;
        readonly (int A, int B)[] _bones;
        readonly float[] _long;
        readonly (Vector2 Local, float Weight)[] _hold; // nút này nằm ở đâu so với từng khúc xương, và nghe theo nó bao nhiêu
        readonly Vector2[] _place;

        public Part(Plate plate, bool far, float fat, float plump, int[] joints, params Vector2[] on)
        {
            float cell = plate.Size.Width < 210 ? 8 : 15; // tay chân gập gắt nên cần lưới mịn hơn
            (Plate, Far, _fat, _plump) = (plate, far, fat, plump);
            _bones = [.. joints.Skip(1).Select((j, i) => (joints[i], j))];
            _long = [.. _bones.Select((_, i) => Vector2.Distance(on[i], on[i + 1]))];
            (Columns, Rows) = ((int)MathF.Ceiling(plate.Size.Width / cell), (int)MathF.Ceiling(plate.Size.Height / cell));
            Rest = new Vector2[(Columns + 1) * (Rows + 1)];
            _place = new Vector2[Rest.Length];
            _hold = new (Vector2, float)[Rest.Length * _bones.Length];
            for (int i = 0; i < Rest.Length; i++)
            {
                var p = Rest[i] = new((float)(i % (Columns + 1)) / Columns * plate.Size.Width, (float)(i / (Columns + 1)) / Rows * plate.Size.Height);
                float all = 0;
                for (int k = 0; k < _bones.Length; k++)
                {
                    var along = (on[k + 1] - on[k]) / _long[k];
                    var d = p - on[k];
                    Vector2 local = new(Vector2.Dot(d, along), along.X * d.Y - along.Y * d.X);
                    float away = Vector2.DistanceSquared(d, along * Math.Clamp(local.X, 0, _long[k])), weight = 1 / ((away + 170) * (away + 170));
                    _hold[i * _bones.Length + k] = (local, weight);
                    all += weight;
                }
                for (int k = 0; k < _bones.Length; k++) _hold[i * _bones.Length + k].Weight /= all;
            }
        }

        /// <summary>Cái đầu đang quay thì đặt cứng: centre của tranh rơi vào giữa đầu, tilt là đang ngẩng cúi bao nhiêu, flip là quay mặt ra sau.</summary>
        public Vector2[] Stiff(Vector2 middle, Vector2 centre, float tilt, float lean, float size, float facing, float flip)
        {
            var (sin, cos) = MathF.SinCos(tilt);
            var (sl, cl) = MathF.SinCos(lean);
            for (int i = 0; i < _place.Length; i++)
            {
                var d = (Rest[i] - centre) * size;
                float x = (d.X * cos - d.Y * sin) * facing * flip, y = d.X * sin + d.Y * cos;
                _place[i] = middle + new Vector2(x * cl - y * sl, x * sl + y * cl);
            }
            return _place;
        }

        /// <summary>Đặt các nút lưới theo bộ xương lúc này.</summary>
        public Vector2[] Place(Vector2[] joints, float size, float facing, float seated, float wide = 1)
        {
            float fat = (_fat + (_plump - _fat) * seated) * wide;
            Array.Clear(_place);
            for (int k = 0; k < _bones.Length; k++)
            {
                var a = joints[_bones[k].A];
                var d = joints[_bones[k].B] - a;
                float far = Math.Max(d.Length(), 0.01f), stretch = Math.Clamp(far / _long[k], 0.7f * size, 1.35f * size) / far;
                Vector2 along = d * stretch, across = new Vector2(-d.Y, d.X) * (size * fat * (k < Girth.Length ? Girth[k] : 1) * facing / far);
                for (int i = 0; i < _place.Length; i++)
                {
                    var (local, weight) = _hold[i * _bones.Length + k];
                    _place[i] += (a + along * local.X + across * local.Y) * weight;
                }
            }
            return _place;
        }
    }

    readonly Part _frontHead = new(Plate.Front, false, Bones.Noggin, Bones.Noggin, [3, 4, 5], _faceOn);

    static readonly Vector2[] _haunchOn = [new(46, 104), new(94, 106)], _legOn = [new(158, 47), new(92, 52), new(50, 68), new(14, 91)], _armOn = [new(25, 27), new(80, 48), new(142, 69)], _faceOn = [new(100, 175), new(123, 120), new(216, 145)];
    static readonly float[] _armGirth = [1.36f, 1.08f], _legGirth = [1, 1.3f, 1.08f]; // bắp tay với ống chân trong tranh hơi gầy
    // Theo thứ tự vẽ: phần sau đè lên phần trước.
    readonly Part[] _parts =
    [
        new(Plate.Tail_, false, 1.17f, 1.32f, [7, 8, 9, 10, 11, 12, 13], new(262, 133), new(222, 115), new(180, 100), new(135, 92), new(90, 85), new(45, 78), new(10, 75)),
        new(Plate.Leg, true, 1.08f, 1.08f, [0, 20, 21, 26], _legOn) { Girth = _legGirth }, new(Plate.Haunch, true, 0.55f, 1, [21, 26], _haunchOn), new(Plate.Arm, true, 1.08f, 1.15f, [2, 16, 17], _armOn) { Girth = _armGirth },
        new(Plate.Torso, false, 1.16f, 1.45f, [0, 1, 2, 3], new(50, 90), new(125, 90), new(198, 66), new(232, 35)),
        new(Plate.Leg, false, 1.08f, 1.08f, [0, 18, 19, 25], _legOn) { Girth = _legGirth }, new(Plate.Haunch, false, 0.55f, 1, [19, 25], _haunchOn), new(Plate.Arm, false, 1.08f, 1.15f, [2, 14, 15], _armOn) { Girth = _armGirth },
        new(Plate.Scarf, false, 1, 1, [24, 22, 23], new(83, 42), new(36, 40), new(-4, 40)),
        new(Plate.Face, false, Bones.Noggin, Bones.Noggin, [3, 4, 5], _faceOn), new(Plate.Gasp, false, Bones.Noggin, Bones.Noggin, [3, 4, 5], _faceOn),
    ];

    /// <summary>arms: chỉ vẽ hai tay, hay chỉ vẽ phần còn lại; null là vẽ hết.</summary>
    void Assemble(Graphics g, Squirrel s, int puff, Vector2 shift, bool? arms)
    {
        if (Spread(s.Flesh, shift) is not { } paper) return;
        var move = shift - new Vector2(paper.X, paper.Y);
        float axis = s.Axis + move.X, noggin = Bones.Noggin * s.Build.Head;
        _fluff = s.Build.Fluff;
        foreach (var piece in _parts)
        {
            var part = piece;
            if (arms is { } only && only != (part.Plate == Plate.Arm)) continue;
            if (part.Plate == (s.Sitting ? Plate.Leg : Plate.Haunch)) continue; // ngồi thì đùi gập tròn, bàn chân đặt phẳng
            if (part.Plate == (s.Mood is Mood.Calm or >= Mood.Sulk ? Plate.Gasp : Plate.Face)) continue;
            bool face = part.Plate.Cheek != default;
            float spin = s.Spinning ? part.Plate == Plate.Tail_ ? s.TailSpin : s.BodySpin : 0;
            float view = face ? s.View : 0; // 0 là nhìn tới trước, 2 là nhìn thẳng ra ngoài, 4 là quay hẳn ra sau
            int side = face ? s.HeadSide : s.Facing;
            float way = view > 2 ? -side : side;
            Key key = !face ? new(part.Plate, 0, false, part.Far && spin < 0.01f) : s.Mood == Mood.Calm ? new(part.Plate, puff, s.Blink, false)
                : s.Mood >= Mood.Wonder ? new(part.Plate, puff, s.Blink, false, s.Mood, s.Look) : new(part.Plate, 0, false, false, s.Mood, s.Mood switch { Mood.Dizzy => (int)(s.Time * 14) % Swirls, Mood.Scream => (int)(s.Time * 9) % 2, _ => 0 });
            var skin = Frame(key);
            var at = part.Place(s.Flesh.At, _size, side * (face ? 1 + 0.09f * s.Rush * MathF.Sin(s.Time * 41) : 1), s.Seated, face ? s.Build.Head : part.Plate == Plate.Tail_ ? s.Build.Fluff : 1);
            float zoom = _size;
            if (!face && spin >= 0.01f)
            {
                Spin(skin, part, at, move, paper.Width, paper.Height, axis, s.Facing, spin);
                if (part.Plate != Plate.Torso || arms != null) continue;
                // Xoay ra trước thì tay chân bên khuất cũng lộ ra trước bụng.
                _front = true;
                foreach (var far in _parts)
                    if (far.Far && far.Plate != (s.Sitting ? Plate.Leg : Plate.Haunch))
                        Spin(Frame(new(far.Plate, 0, false, false)), far, far.Place(s.Flesh.At, _size, s.Facing, s.Seated), move, paper.Width, paper.Height, axis, s.Facing, spin);
                _front = false;
                continue;
            }
            if (view > 0.02f)
            {
                var snout = s.Flesh.At[5] - s.Flesh.At[4];
                var (sl, cl) = MathF.SinCos(s.Lean);
                float turn = view > 2 ? 4 - view : view; // quá nửa thì là tranh bên này lật lại
                var pin = new Vector2(123, 120);
                if (turn > 0.02f)
                {
                    skin = Between(key, turn, out pin, out zoom);
                    part = _frontHead;
                }
                float tilt = MathF.IEEERemainder(MathF.Atan2(snout.Y * cl - snout.X * sl, (snout.X * cl + snout.Y * sl) * s.Facing) - MathF.Atan2(25, 93), MathF.Tau);
                if (s.Rolling)
                {
                    // Đang lăn người thì đỉnh đầu luôn chĩa ra xa cổ, mặt quay quanh trục đó.
                    var crown = s.Flesh.At[4] - s.Flesh.At[3];
                    tilt = MathF.IEEERemainder(MathF.Atan2(crown.Y * cl - crown.X * sl, (crown.X * cl + crown.Y * sl) * side) - MathF.Atan2(-55, 23 * MathF.Max(0, MathF.Min(1, 2 - turn))), MathF.Tau);
                    at = part.Stiff(s.Flesh.At[4], pin, tilt, s.Lean, _size * noggin, side, 1);
                }
                else if (s.Aloft)
                {
                    // Người đang dốc mà xoay thì đỉnh đầu cũng đảo theo trục đứng.
                    var (sa, ca) = MathF.SinCos(s.Lean + s.Facing * tilt);
                    at = part.Stiff(s.Flesh.At[4], pin, 0, MathF.Atan2(sa * MathF.Cos(view * MathF.PI / 4), ca), _size * noggin, s.Facing, view > 2 ? -1 : 1);
                }
                else at = part.Stiff(s.Flesh.At[4], pin, tilt * (turn < 1 ? 1 - 0.4f * turn : 0.6f * (2 - turn)), s.Lean, _size * noggin, s.Facing, view > 2 ? -1 : 1);
            }
            // Người đang xoay thì cái đầu đi theo cổ.
            var drift = face && spin > 0 ? new Vector2(s.Seen(s.Flesh.At[4]).X - s.Flesh.At[4].X, 0) : default;
            Lay(skin, part, at, move + drift, paper.Width, paper.Height, zoom, (int)way);
        }
        g.DrawImage(_paper!, paper, 0, 0, paper.Width, paper.Height, GraphicsUnit.Pixel);
    }

    void Lay(Skin skin, Part part, Vector2[] at, Vector2 move, int w, int h, float zoom, int way)
    {
        for (int cell = 0; cell < part.Columns * part.Rows; cell++)
        {
            int a = cell / part.Columns * (part.Columns + 1) + cell % part.Columns, b = a + 1, c = a + part.Columns + 1, d = c + 1;
            Patch(skin, at[a] + move, at[b] + move, at[c] + move, part.Rest[a] * zoom, part.Rest[b] * zoom, part.Rest[c] * zoom, w, h, way);
            Patch(skin, at[b] + move, at[d] + move, at[c] + move, part.Rest[b] * zoom, part.Rest[d] * zoom, part.Rest[c] * zoom, w, h, way);
        }
    }

    /// <summary>Chép một miếng tam giác của tranh ra chỗ của nó trên lưới.</summary>
    void Patch(Skin skin, Vector2 a, Vector2 b, Vector2 c, Vector2 ta, Vector2 tb, Vector2 tc, int w, int h, int way = 0)
    {
        float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
        if (MathF.Abs(area) < 0.01f || area * way < 0) return; // khớp gập sâu thì miếng da lật ngược bị nếp gấp che mất
        // Đi sang phải một điểm, hay xuống một điểm, thì trên tranh đi bao nhiêu.
        Vector2 e = tb - ta, f = tc - ta;
        Vector2 dx = (e * (c.Y - a.Y) - f * (b.Y - a.Y)) / area, dy = (f * (b.X - a.X) - e * (c.X - a.X)) / area;
        int top = Math.Max(0, (int)MathF.Ceiling(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - 0.5f)), bottom = Math.Min(h - 1, (int)MathF.Floor(Math.Max(a.Y, Math.Max(b.Y, c.Y)) - 0.5f));
        int stepU = (int)(dx.X * 65536), stepV = (int)(dx.Y * 65536);
        uint most = (uint)(skin.Width - 1), deep = (uint)(skin.Height - 1);
        var from = skin.Pixels;
        for (int y = top; y <= bottom; y++)
        {
            float at = y + 0.5f, lo = float.MaxValue, hi = float.MinValue;
            Cross(a, b); Cross(b, c); Cross(c, a);
            void Cross(Vector2 p, Vector2 q)
            {
                if (p.Y > q.Y) (p, q) = (q, p);
                if (at < p.Y || at > q.Y || q.Y - p.Y < 1e-5f) return;
                float x = p.X + (q.X - p.X) * (at - p.Y) / (q.Y - p.Y);
                (lo, hi) = (Math.Min(lo, x), Math.Max(hi, x));
            }
            int left = Math.Max(0, (int)MathF.Ceiling(lo - 0.502f)), right = Math.Min(w - 1, (int)MathF.Floor(hi - 0.498f));
            if (left > right) continue;
            var t = ta + dx * (left + 0.5f - a.X) + dy * (at - a.Y) - new Vector2(0.5f);
            int u = (int)(t.X * 65536), v = (int)(t.Y * 65536), to = y * _across + left;
            for (int x = left; x <= right; x++, to++, u += stepU, v += stepV)
            {
                int px = u >> 16, py = v >> 16;
                if ((uint)px >= most || (uint)py >= deep) continue;
                int i = py * skin.Width + px;
                uint p = (uint)from[i], q = (uint)from[i + 1], r = (uint)from[i + skin.Width], s = (uint)from[i + skin.Width + 1];
                if ((p | q | r | s) == 0) continue;
                uint fu = (uint)u >> 8 & 255, color = Mix(Mix(p, q, fu), Mix(r, s, fu), (uint)v >> 8 & 255), alpha = color >> 24;
                if (alpha == 255 || _sheet[to] == 0) { if (alpha != 0) _sheet[to] = (int)color; }
                else _sheet[to] = (int)Over(color, (uint)_sheet[to], 256 - alpha); // hai miếng gập lên nhau
            }
        }
    }

    static uint Mix(uint a, uint b, uint f) =>
        ((a & 0xFF00FF) * (256 - f) + (b & 0xFF00FF) * f >> 8 & 0xFF00FF) | ((a >> 8 & 0xFF00FF) * (256 - f) + (b >> 8 & 0xFF00FF) * f & 0xFF00FF00);

    static uint Over(uint color, uint under, uint left)
    {
        uint rest = ((under & 0xFF00FF) * left >> 8 & 0xFF00FF) | ((under >> 8 & 0xFF00FF) * left & 0xFF00FF00), all = 0;
        for (int shift = 0; shift < 32; shift += 8) all |= Math.Min(255, (color >> shift & 255) + (rest >> shift & 255)) << shift;
        return all;
    }

    // ------------------------------------------------------------------ dựng khung hình

    Skin Frame(Key key)
    {
        if (_frames.TryGetValue(key, out var kept)) return kept;
        if (_frames.Count >= Kept) _frames.Clear();
        var plate = key.Plate;
        using var bent = Bend(key, plate);
        var frame = Shrink(bent, (int)MathF.Round(plate.Size.Width * _size), (int)MathF.Round(plate.Size.Height * _size));
        if (plate == Plate.Face || plate == Plate.Gasp || key.Mood == Mood.Dizzy) Act(frame, key);
        if (key.Ear > 0)
        {
            using var g = Graphics.FromImage(frame);
            using var ear = new GraphicsPath();
            g.ScaleTransform(_size, _size);
            ear.AddPolygon(plate == Plate.Turn ? _turnEar : _frontEar);
            g.SetClip(ear, key.Ear == 1 ? CombineMode.Replace : CombineMode.Exclude);
            g.Clear(Color.Transparent);
        }
        var skin = new Skin(Lift(frame), frame.Width, frame.Height);
        if (key.Dark) // tay chân bên khuất tối hơn một chút
            for (int i = 0; i < skin.Pixels.Length; i++)
            {
                uint c = (uint)skin.Pixels[i];
                skin.Pixels[i] = (int)(c & 0xFF000000 | ((c & 0xFF00FF) * 208 >> 8 & 0xFF00FF) | ((c >> 8 & 0xFF) * 208 & 0xFF00));
            }
        frame.Dispose();
        return _frames[key] = skin;
    }

    static int[] Lift(Bitmap bitmap)
    {
        var pixels = new int[bitmap.Width * bitmap.Height];
        var data = bitmap.LockBits(new(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        bitmap.UnlockBits(data);
        return pixels;
    }


    const int Swirls = 8; // con mắt xoáy có mấy khung cho một vòng
    static readonly float[] _jaw = [0, 6, 12, 2]; // há miệng mấy nấc lúc nhai: ngậm, hé, há, ngậm lệch sang bên
    /// <summary>Hàm dưới hạ xuống bao nhiêu ở vẻ mặt này.</summary>
    static float Jaw(Key key) => key.Mood switch { Mood.Munch => _jaw[key.Beat & 3], Mood.Scream => key.Beat == 0 ? 14 : 9, Mood.Gasp => 7, _ => 0 };
    // Con mắt nhìn nghiêng: hẹp bề ngang, sát về phía mũi.
    static readonly PointF[] _ball = [new(136, 119), new(139, 104), new(149, 94), new(161, 96), new(171, 108), new(176, 125), new(174, 141), new(163, 148), new(148, 146), new(138, 134)];

    /// <summary>
    /// Vẽ mắt và miệng lên cái đầu nhìn nghiêng; tranh cái đầu chỉ có mõm trơn. Toạ độ là điểm ảnh của tranh, miệng luôn chạy ra tới mép mõm ở quanh (217, 161).
    /// Beat của Munch là nấc há miệng, cộng 4 nếu đang híp mắt vì ngon; của Sneak là con ngươi ở đâu, 0 là liếc hẳn ra sau, 6 là nhìn thẳng tới trước, 7 cũng nhìn thẳng mà mím môi.
    /// </summary>
    void Act(Bitmap frame, Key key)
    {
        Color deep = Color.FromArgb(112, 34, 20), pink = Color.FromArgb(238, 108, 92), white = Color.FromArgb(252, 236, 214), bone = Color.FromArgb(252, 246, 232);
        using var ink = new Pen(Color.FromArgb(74, 36, 20), 5) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(deep);
        using var g = Graphics.FromImage(frame);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(_size, _size);

        // Mắt. top, low là hai mí ở cao độ nào; slant là mí trên chúc về phía mũi bao nhiêu.
        void Eye(float look, float down, float top, float slant, float low)
        {
            using var ring = new GraphicsPath();
            ring.AddClosedCurve(_ball, 0.4f);
            using var gap = new GraphicsPath();
            gap.AddPolygon([new PointF(118, top), new(184, top + slant), new(184, low), new(118, low)]);
            g.SetClip(ring);
            g.SetClip(gap, CombineMode.Intersect);
            fill.Color = white;
            g.FillPath(fill, ring);
            fill.Color = ink.Color;
            g.FillEllipse(fill, 146 + 9 * look, 103 + down, 20, 40);
            fill.Color = white;
            g.FillEllipse(fill, 155 + 9 * look, Math.Max(108 + down, top + slant * 0.6f + 6), 7, 10);
            g.FillEllipse(fill, 151 + 9 * look, 130 + down, 4, 5);
            g.SetClip(gap);
            ink.Width = 4;
            g.DrawPath(ink, ring);
            g.ResetClip();
            ink.Width = 5.5f;
            if (top > 85) g.DrawLine(ink, 134, top + slant * 16 / 66, 179, top + slant * 61 / 66);
            ink.Width = 3.5f;
            if (low < 145) g.DrawCurve(ink, [new PointF(141, low + 2), new(158, low - 1), new(175, low + 1)], 0.5f);
        }
        void Closed(bool happy) // mắt nhắm: cong lên là khoái, cong xuống là chớp
        {
            ink.Width = 6.5f;
            g.DrawCurve(ink, happy ? [new PointF(140, 129), new(148, 114), new(159, 111), new(173, 126)] : [new PointF(141, 124), new(151, 133), new(162, 134), new(174, 126)], 0.5f);
        }
        void Line(float width, params PointF[] line) { ink.Width = width; g.DrawCurve(ink, line, 0.5f); }
        void Open(PointF[] mouth, RectangleF tongue, RectangleF tooth)
        {
            fill.Color = deep;
            g.FillClosedCurve(fill, mouth, FillMode.Winding, 0.4f);
            using (var inside = new GraphicsPath())
            {
                inside.AddClosedCurve(mouth, 0.4f);
                g.SetClip(inside);
                fill.Color = pink;
                g.FillEllipse(fill, tongue);
                fill.Color = bone;
                g.FillRectangle(fill, tooth);
                g.ResetClip();
            }
            ink.Width = 4.5f;
            g.DrawClosedCurve(ink, mouth, 0.4f, FillMode.Winding);
        }
        void Tooth(float x, float y) // răng cửa của loài gặm nhấm
        {
            fill.Color = bone;
            PointF[] tooth = [new(x - 5, y), new(x + 6, y - 2), new(x + 5, y + 8), new(x - 3, y + 9)];
            g.FillPolygon(fill, tooth);
            ink.Width = 3;
            g.DrawPolygon(ink, tooth);
        }

        void Spiral(float x, float y, float wide, float tall) // mắt xoáy lúc choáng
        {
            fill.Color = bone;
            g.FillEllipse(fill, x - wide, y - tall, 2 * wide, 2 * tall);
            ink.Width = 5;
            g.DrawEllipse(ink, x - wide, y - tall, 2 * wide, 2 * tall);
            var swirl = new PointF[22];
            for (int i = 0; i < swirl.Length; i++)
            {
                float t = i / (swirl.Length - 1f);
                var (sin, cos) = MathF.SinCos(t * MathF.Tau * 1.8f - key.Beat * MathF.Tau / Swirls);
                swirl[i] = new(x + cos * t * wide * 0.8f, y + sin * t * tall * 0.82f);
            }
            Line(5.5f, swirl);
        }

        float drop = Jaw(key);
        switch (key.Mood)
        {
            case Mood.Calm: // mắt tròn xoe, miệng cười hé
                if (key.Blink) Closed(false); else Eye(0.6f, 1, 80, 0, 160);
                Open([new(170.5f, 159), new(182, 166), new(195.5f, 167), new(192, 178), new(184, 187), new(175, 185), new(170.5f, 173)], new(172.5f, 174, 17, 20), default);
                Tooth(204.5f, 167);
                Line(5, new(170.5f, 158), new(182, 166), new(199, 167), new(217, 160));
                Line(3.5f, new(162, 163), new(168, 157), new(175, 154));
                break;
            case Mood.Gasp:
                Eye(0.5f, 2, 80, 0, 160);
                Open([new(173.5f, 170), new(185, 163), new(202, 164), new(215, 160), new(211.5f, 172 + drop * 0.5f), new(199, 179 + drop), new(183, 182 + drop), new(173.5f, 178 + drop * 0.5f)], new(177, 172 + drop, 26, 18), new(201, 155, 12, 16));
                break;
            case Mood.Scream: // há to há nhỏ liên tục, như đang la
                ink.Width = 8;
                g.DrawLines(ink, [new PointF(140, 103), new(172, 122), new(142, 141)]);
                Open([new(167, 164), new(182, 159), new(202, 160), new(216, 158), new(213.5f, 172 + drop * 0.6f), new(200, 180 + drop), new(182, 184 + drop), new(169, 177 + drop * 0.7f)], new(172.5f, 170 + drop, 32, 24), new(201, 150, 13, 17));
                break;
            case Mood.Ouch: // nhắm tịt mắt, nghiến răng
                ink.Width = 8;
                g.DrawLines(ink, [new PointF(140, 103), new(172, 122), new(142, 141)]);
                PointF[] teeth = [new(169, 172), new(173.5f, 162), new(196.5f, 161), new(215, 159), new(212.5f, 173), new(199, 180), new(177, 184), new(170, 180)];
                fill.Color = bone;
                g.FillClosedCurve(fill, teeth, FillMode.Winding, 0.3f);
                ink.Width = 3.5f;
                g.DrawLine(ink, 170, 175, 213, 167);
                for (int i = 0; i < 4; i++) g.DrawLine(ink, 178 + i * 9, 163 - i, 179 + i * 9, 182 - i * 2.5f);
                ink.Width = 5;
                g.DrawClosedCurve(ink, teeth, 0.3f, FillMode.Winding);
                break;
            case Mood.Dizzy:
                if (key.Plate == Plate.Turn) { Spiral(203, 113, 9, 17); Spiral(151, 113, 22, 28); break; }
                if (key.Plate == Plate.Front) { Spiral(168, 111, 17, 26); Spiral(112, 111, 17, 26); break; }
                Spiral(155, 121, 22, 28);
                // Miệng méo xệch, lưỡi thè ra.
                fill.Color = pink;
                PointF[] tongue = [new(194.5f, 169), new(210, 165), new(213.5f, 180), new(208, 192), new(198.5f, 186)];
                g.FillClosedCurve(fill, tongue, FillMode.Winding, 0.5f);
                ink.Width = 4;
                g.DrawClosedCurve(ink, tongue, 0.5f, FillMode.Winding);
                Line(5.5f, new(170, 172), new(178, 166), new(186.5f, 172), new(196.5f, 166), new(206.5f, 169), new(217, 161));
                break;
            case Mood.Sulk: // mắt lườm, miệng mếu
                Eye(0.6f, 4, 98, 13, 160);
                Line(5, new(174, 181), new(182, 171), new(195.5f, 167), new(207, 168), new(217, 162));
                break;
            case Mood.Wonder: // tròn mắt nhìn món lạ, miệng chúm lại
                if (key.Blink) Closed(false); else Eye(0.9f, key.Beat == 0 ? 6 : -3, 80, 0, 160);
                fill.Color = deep;
                ink.Width = 4.5f;
                g.FillEllipse(fill, 199, 160, 13, 14);
                g.DrawEllipse(ink, 199, 160, 13, 14);
                break;
            case Mood.Sneak:
                if (key.Blink) Closed(false); else Eye(key.Beat == 7 ? 1 : key.Beat / 3f - 1, 1, 101, 10, 142);
                if (key.Beat is < 2 or 7) { Line(5, new(181.5f, 172), new(190.5f, 168), new(202, 170), new(217, 161)); break; } // ngó ra sau: mím môi nín thở
                // Cười nhếch mép, lòi cái răng.
                Tooth(204.5f, 169);
                Line(5, new(167, 156), new(172.5f, 167), new(186, 172), new(202, 170), new(217, 160));
                Line(3.5f, new(161, 160), new(167, 155), new(173, 154));
                break;
            case Mood.Mock: // trêu: nháy mắt, cười nhếch mép
                if (key.Beat == 0) Eye(1, 1, 101, 6, 142); else Closed(true);
                Tooth(204.5f, 169);
                Line(5, new(167, 156), new(172.5f, 167), new(186, 172), new(202, 170), new(217, 160));
                Line(3.5f, new(161, 160), new(167, 155), new(173, 154));
                break;
            default: // Munch
                if ((key.Beat & 4) != 0) Closed(true);
                else if (key.Blink) Closed(false);
                else Eye(0.9f, 7, 80, 0, 160);
                int bite = key.Beat & 3;
                if (bite == 0) { Line(5, new(168, 161), new(178, 170), new(193, 172), new(206.5f, 168), new(217, 161)); break; }
                if (bite == 3) { Line(5, new(171.5f, 170), new(182, 167), new(194.5f, 172), new(206.5f, 169), new(217, 163)); break; }
                float open = drop * 1.2f;
                Open([new(169, 162), new(184, 166), new(202, 164), new(215, 159), new(212.5f, 167 + open * 0.7f), new(200, 173 + open), new(184, 174 + open), new(171.5f, 170 + open * 0.6f)], new(173.5f, 169 + open * 0.6f, 28, 20), new(200, 152, 13, 18));
                break;
        }
    }

    static Vector2 Swell(Vector2 p, Vector2 at, float radius, float how)
    {
        if (at == default) return p;
        var d = p - at;
        float far = d.LengthSquared() / (radius * radius);
        return far >= 1 ? p : at + d * (1 - how * (1 - far) * (1 - far));
    }

    /// <summary>Bơm hai má: đi ngược từ điểm ở hình mới về điểm ở hình cũ.</summary>
    Bitmap Bend(Key key, Plate plate)
    {
        var (from, w, h) = Source(plate);
        var to = new int[w * h];
        float puff = key.Puff * 0.155f, back = 1 / _fine, jaw = Jaw(key);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var p = new Vector2(x, y) * back;
                if (puff > 0) p = Swell(Swell(p, plate.Cheek, 92, puff), plate.FarCheek, 62, puff * 0.7f);
                if (jaw > 0) p.Y -= jaw * Plate.Ramp(158, 198, p.Y) * Plate.Ramp(95, 150, p.X) * Plate.Ramp(262, 226, p.X); // hàm dưới hạ xuống
                p *= _fine;
                int left = (int)MathF.Floor(p.X), top = (int)MathF.Floor(p.Y);
                if (left < 0 || top < 0 || left >= w - 1 || top >= h - 1) continue;
                int i = top * w + left, a = from[i], b = from[i + 1], c = from[i + w], d = from[i + w + 1];
                if ((a | b | c | d) == 0) continue;
                int fx = (int)((p.X - left) * 256), fy = (int)((p.Y - top) * 256);
                int wa = (256 - fx) * (256 - fy), wb = fx * (256 - fy), wc = (256 - fx) * fy, wd = fx * fy, mixed = 0;
                for (int shift = 0; shift < 32; shift += 8)
                    mixed |= (int)(((uint)((a >>> shift & 255) * wa + (b >>> shift & 255) * wb + (c >>> shift & 255) * wc + (d >>> shift & 255) * wd) + 32768) >> 16) << shift;
                to[y * w + x] = mixed;
            }
        return Wrap(to, w, h);
    }

    /// <summary>Tranh gốc, đã nhuộm màu và thu nhỏ gần tới cỡ cần vẽ.</summary>
    (int[] Pixels, int Width, int Height) Source(Plate plate)
    {
        if (_sources.TryGetValue(plate, out var ready)) return ready;
        using var file = typeof(SquirrelPainter).Assembly.GetManifestResourceStream("squirrel-" + plate.Name)!;
        using var whole = new Bitmap(file);
        using var small = Shrink(whole, (int)MathF.Round(plate.Size.Width * _fine), (int)MathF.Round(plate.Size.Height * _fine));
        var pixels = Lift(small);
        if (Fur != null || Scarf != null || _age != 0.5f) Dye(pixels, small.Width, plate);
        _sources[plate] = (pixels, small.Width, small.Height);
        return (pixels, small.Width, small.Height);
    }

    /// <summary>Đổi màu lông và màu khăn, giữ nguyên nét vẽ, mảng kem ở mặt với bụng, và cái miệng.</summary>
    void Dye(int[] pixels, int width, Plate plate)
    {
        var mouth = plate.Mouth * _fine;
        float open = plate.MouthSize * _fine;
        for (int i = 0; i < pixels.Length; i++)
        {
            int alpha = pixels[i] >>> 24;
            if (alpha < 8 || Vector2.DistanceSquared(new(i % width, i / width), mouth) < open * open) continue;
            float k = 255f / alpha, r = (pixels[i] >> 16 & 255) * k, g = (pixels[i] >> 8 & 255) * k, b = (pixels[i] & 255) * k;
            float most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b)), value = most / 255, rich = most == 0 ? 0 : (most - least) / most;
            float hue = most - least < 1 ? 0 : 60 * (g - b) / (most - least); // chỉ cần đúng quanh màu đỏ tới vàng
            float scarf = Plate.Ramp(15, 11, hue) * Plate.Ramp(0.62f, 0.74f, rich) * Plate.Ramp(0.5f, 0.6f, value), fur = (1 - scarf) * Plate.Ramp(0.5f, 0.6f, rich) * Plate.Ramp(0.86f, 0.77f, value) * Plate.Ramp(9, 14, hue);
            float light = 0.3f * r + 0.59f * g + 0.11f * b;
            var color = new Vector3(r, g, b);
            if (Scarf is { } s) color = Vector3.Lerp(color, Tint(s, light / 102), scarf);
            if (Fur is { } f) color = Vector3.Lerp(color, Tint(f, light / 118), fur);
            color = Vector3.Lerp(color, Aged(color), fur);
            color = Vector3.Clamp(color / k, Vector3.Zero, new(alpha));
            pixels[i] = alpha << 24 | (int)color.X << 16 | (int)color.Y << 8 | (int)color.Z;
        }
        // Lông con non sáng và ngả vàng mật, con già thì sẫm lại.
        Vector3 Aged(Vector3 c) => _age < 0.5f ? Vector3.Min(Vector3.Lerp(c, c * 1.16f + new Vector3(22, 26, 16), 1 - 2 * _age), new(255)) : Vector3.Lerp(c, c * new Vector3(0.74f, 0.68f, 0.66f), 2 * _age - 1);
        static Vector3 Tint(int rgb, float light) => Vector3.Min(new Vector3(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255) * light, new(255));
    }

    static Bitmap Wrap(int[] pixels, int w, int h)
    {
        var bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        bitmap.UnlockBits(data);
        return bitmap;
    }

    static Bitmap Shrink(Bitmap from, int w, int h)
    {
        var to = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(to);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(from, new Rectangle(0, 0, to.Width, to.Height), 0, 0, from.Width, from.Height, GraphicsUnit.Pixel);
        return to;
    }

    /// <summary>Khoét một miếng ở chỗ này (0..1, từ góc trên bên trái), trả về màu ở đó để làm vụn.</summary>
    public Color Bite(Vector2 at)
    {
        if (Food == null) return default;
        int x = Math.Clamp((int)(at.X * Food.Width), 0, Food.Width - 1), y = Math.Clamp((int)(at.Y * Food.Height), 0, Food.Height - 1);
        var color = Food.GetPixel(x, y);
        using var g = Graphics.FromImage(Food);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.CompositingMode = CompositingMode.SourceCopy;
        using var none = new SolidBrush(Color.Transparent);
        float r = Food.Width * 0.15f;
        g.FillEllipse(none, x - r, y - r * 1.25f, 2 * r, 2.3f * r);
        return color;
    }

    /// <summary>Bỏ các tranh đã căng sẵn cho đỡ tốn bộ nhớ; cần thì làm lại.</summary>
    public void Forget()
    {
        _frames.Clear();
        _sources.Clear();
    }

    public void Dispose()
    {
        Tear();
        Food?.Dispose();
    }
}
