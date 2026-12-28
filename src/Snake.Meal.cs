using System.Numerics;

namespace SnakePet;

/// <summary>Bữa ăn: cuốn quanh con mồi, siết, cúi xuống ngoạm, rồi vừa ngẩng đầu vừa nuốt dần con mồi đang ngậm trong miệng; nó trôi xuống làm phình bụng.</summary>
public sealed partial class Snake
{
    readonly List<Vector2> _route = new();   // đường thân đi vào vòng cuốn: thân lúc đầu, rồi đoạn nối
    readonly List<float> _routeRoll = new();
    readonly List<bool> _routeBehind = new(); // khúc nào đang khuất sau con mồi
    readonly float[] _neck = new float[Upright.Length];
    Vector2 _food;        // tâm vòng cuốn
    Vector2 _foodFrom;    // chỗ con mồi được thả
    Vector2 _served0;     // tâm vòng cuốn lúc vạch đường, để cả đường đi theo khi cửa sổ bị kéo
    float _eatTime, _biteTime, _foodWidth, _wide, _under, _foodFall, _gape, _slack, _toss;
    long _plate;          // đang nằm trên khối nào
    Box _plateBox;
    bool _served, _swallowed;

    /// <summary>Một icon trong bụng: đã ở đó bao lâu, đang nằm ở đốt nào, làm phình bao nhiêu (0..1).
    /// Size là độ to so với một icon cỡ vừa.</summary>
    record struct Morsel(float Age, float At, float Bulge, float Size);
    Morsel _gulp;                      // cái đang ở trong họng, chưa nuốt hẳn
    readonly List<Morsel> _belly = []; // cái nuốt trước nằm trước
    float _heavy;                      // bụng còn nặng cỡ nào: 0 là rỗng, 1 là chưa tiêu; giảm dần ở mấy giây cuối

    /// <summary>Con mồi đang ở ngay trước mặt: đứng lại há miệng chờ.</summary>
    public bool Begging { get; set; }
    /// <summary>Đang cuốn mà cái đầu đã vòng ra sau con mồi, phải bị nó che.</summary>
    public bool HeadBehind { get; private set; }
    /// <summary>Đốt đang ở chỗ thân gập lại để rẽ ra sau con mồi; rẽ thoai thoải thì là vô cực.</summary>
    public float Fold { get; private set; }
    int _dive;     // chỗ trên đường đi mà thân bắt đầu khuất sau con mồi
    bool _sharply; // và ở đó thân có phải gập lại không
    public float Gape => _gape;
    public Vector2 Food { get; private set; }
    public Vector2 FoodSize { get; private set; }
    /// <summary>Hàm dưới đang hạ xuống bao nhiêu, theo radian. Phần sọ không đổi hình.</summary>
    public float JawAngle { get; private set; }
    /// <summary>Khớp hàm, tính từ đốt đầu: X về phía mũi, Y về phía lưng, đơn vị là bán kính đầu.</summary>
    public static readonly Vector2 JawHinge = new(-0.35f, -0.3f);
    float HeadRadius => _radius * HeadScale;
    /// <summary>Chỗ trên thân, tính theo đốt, ứng với độ sâu này trong miệng (đo từ khớp hàm ra phía trước). Trước đốt đầu thì âm.</summary>
    public float NodeAt(float depth) => (-JawHinge.X * HeadRadius - depth) / _spacing;
    /// <summary>Từ khớp hàm tới chót mõm.</summary>
    public float JawLength => (2.56f + 0.65f * Smooth(Age * 1.15f)) * HeadRadius;
    /// <summary>Con mồi khuất hẳn khi vào sâu tới đây, tính từ khớp hàm: đó là mép tấm màng nối hai hàm.</summary>
    public float CheekDepth => (0.36f + 0.42f * Cover) * JawLength * MathF.Cos(JawAngle / 2);
    /// <summary>Tấm màng ở khoé miệng đã trùm ra phía chót mõm tới đâu, 0..1.</summary>
    public float Cover => Smooth(Engulfed) * (1 - Smooth((_biteTime - Gone) / 0.7f));
    /// <summary>Tâm con mồi cách khớp hàm bao xa, dọc theo đường giữa hai hàm.</summary>
    public float FoodDepth
    {
        get
        {
            return JawLength * MathF.Cos(JawAngle / 2) + FoodSize.Y / 2 - Sunk;
        }
    }
    /// <summary>Con mồi đã lún vào miệng bao xa, kể từ lúc vừa chạm chót mõm.</summary>
    float Sunk => Engulfed * (FoodSize.Y + JawLength * MathF.Cos(JawAngle / 2) - CheekDepth);

    /// <summary>Phần con mồi đã nằm trong miệng, 0..1.</summary>
    public float Engulfed { get; private set; }
    /// <summary>Con mồi đã bị ngậm chặt tới đâu, 0..1; ngậm chặt rồi thì nó đi theo miệng.</summary>
    public float Carried => Smooth((_biteTime - Config.ContactAt) / 0.3f);
    /// <summary>Một nấc nhích thường dài bao lâu; cú cuối bắt đầu lúc nào; nuốt hết lúc nào.</summary>
    static float Beat => Math.Max(0.01f, (LastFrom - Config.ContactAt) / Math.Max(1, Config.JawSteps - 1));
    static float LastFrom => Math.Min(Config.SwallowAt - (Config.SwallowAt - Config.ContactAt) / Config.JawSteps,
        Math.Max((Config.ContactAt + Config.BiteTime - 0.4f) / 2, Config.BiteTime - 0.4f - Config.LastGulp)); // bữa ngắn quá thì bắt đầu sớm hơn, cho nó đủ thời gian
    static float Gone => Math.Min(LastFrom + Config.LastGulp, Config.BiteTime - 0.4f);
    /// <summary>Hàm nào đang nhích tới, -1..1.</summary>
    public float Chew { get; private set; }
    /// <summary>Đang ăn dở, chưa nuốt xong.</summary>
    public bool Biting => Mode == Mode.Eating && !_swallowed;
    /// <summary>Số icon nó đang giữ, kể cả cái đang ăn dở. Cái nào vào bụng trước thì ra trước.</summary>
    public int Holding => _belly.Count + (Biting ? 1 : 0);
    /// <summary>Chưa nhận thêm được: đang ăn, hoặc bụng đã đầy.</summary>
    public bool Full => Mode == Mode.Eating || _belly.Count >= Capacity;
    /// <summary>Bụng còn đồ chưa tiêu: bò ì ạch, không nhảy và không buông mình rơi.</summary>
    public bool Digesting => _belly.Count > 0;
    /// <summary>Ăn mấy icon thì no; càng lớn càng ăn được nhiều.</summary>
    public int Capacity => Appetite.IconsAt(Age);

    float _portion = 1, _plateful = 48; // con mồi to gấp mấy lần một icon cỡ vừa, và cỡ icon lúc mới thả

    /// <summary>Thả cho ăn. icon là cỡ icon trên desktop: 32 là nhỏ, 48 là vừa, 96 là lớn.</summary>
    public bool Feed(Vector2 at, float icon = 48)
    {
        if (Full) return false;
        long seat = Mode == Mode.Crawling && _side == Side.Top ? _owner : 0;
        StartFalling();
        HeadBehind = false;
        Mode = Mode.Eating;
        _plate = seat;
        _foodFrom = Food = at;
        _portion = Math.Clamp(MathF.Sqrt(icon / 48), 0.8f, 1.5f); // đo theo bề ngang, nên icon lớn gấp đôi thì miệng há rộng hơn chừng 1,4 lần
        _plateful = Math.Clamp(icon, 24, 128) * _scale;
        FoodSize = new Vector2(_plateful);
        _served = _swallowed = false;
        _eatTime = _biteTime = _foodFall = JawAngle = Engulfed = Chew = _toss = 0;
        _gulp = default;
        return true;
    }

    /// <summary>Những gì đang trong bụng, để lưu lại lúc thoát; cái nuốt trước nằm trước.</summary>
    public IEnumerable<(float Age, float At, float Size)> Stomach => _belly.Select(m => (m.Age, m.At, m.Size));

    /// <summary>Lần trước thoát ra lúc bụng còn đồ: để lại vào chỗ cũ, tiêu tiếp từ đó.</summary>
    public void Refill(float age, float at, float size)
    {
        var m = new Morsel { Age = Math.Max(0, age), At = Math.Clamp(at, 0, 22), Size = Math.Clamp(size, 0.8f, 1.5f) };
        m.Bulge = Math.Clamp((Config.DigestSeconds - m.Age) / 10, 0, 1);
        _belly.Add(m);
    }

    /// <summary>Gọi theo thời gian thật, kể cả khi con vật đang ẩn.</summary>
    public void Digest(float dt)
    {
        _heavy = 0;
        float apart = Math.Min(6, 15f / Math.Max(1, Config.MostIcons - 1));
        for (int i = 0; i < _belly.Count; i++)
        {
            var m = _belly[i];
            m.Age += dt;
            // Trôi dần về chỗ của mình, cái trước nằm sâu hơn; cái trước tiêu xong thì cái sau dồn xuống.
            float way = 22 - apart * i - m.At;
            float push = Config.SlideSpeed * (1 + 0.7f * MathF.Sin(m.Age * 5)); // cơ bụng đẩy xuống từng nhịp
            push += 2.2f * (1 - Smooth(m.Age / 0.7f)); // vừa nuốt ực thì họng tống mạnh một cái
            m.At += Math.Clamp(way * 0.8f, -push, push) * dt;
            m.Bulge = Math.Clamp((Config.DigestSeconds - m.Age) / 10, 0, 1);
            _heavy = Math.Max(_heavy, m.Bulge);
            _belly[i] = m;
        }
        _belly.RemoveAll(m => m.Age >= Config.DigestSeconds);
    }

    /// <summary>Thân phình thêm bao nhiêu ở đốt i vì những gì trong bụng; 1 là bằng một icon cỡ vừa.</summary>
    float BulgeAt(float i)
    {
        if (_belly.Count == 0 && _gulp.Bulge <= 0) return 0;
        float most = 0, wide = Skin == Skin.Worm ? 3.2f : 2.1f;
        foreach (var m in _belly) most = Math.Max(most, Bump(m));
        return Math.Max(most, Bump(_gulp));

        float Bump(in Morsel m)
        {
            if (m.Bulge <= 0) return 0; // không có gì ở đó
            float off = (i - m.At) / (wide * m.Size * (0.7f + 0.3f * Smooth(m.Age / 3))); // còn trong miệng thì gọn, xuống bụng mới giãn ra
            return m.Bulge * m.Size * MathF.Exp(-off * off);
        }
    }

    /// <summary>Phần thân dày thêm ở đốt i vì những gì đang nằm trong đó.</summary>
    public float SwellAt(float i) => _radius * 1.2f * BulgeAt(i);

    static float Smooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Xếp vòng cuốn quanh con mồi ở gốc toạ độ. bend đưa cái cổ từ dáng ngẩng sang dáng cúi, khớp hàm ở độ cao hinge.</summary>
    void ArrangeMeal(float bend, float grip, float hinge)
    {
        var (round, deep, turns) = Girth(_slack);
        float pitch = Math.Min(1.6f * _radius, 1.2f * _foodWidth / turns), low = 0;
        ArrangeLoops(Upright, round, deep, pitch, UprightFrom, 5);
        float middle = (_coil[_neck.Length].Y - MathF.Cos(UprightFrom) * deep + _coil[^1].Y) / 2;
        for (int i = _neck.Length; i < Count; i++) low = Math.Max(low, _coil[i].Y - middle + RadiusAt(i) - SwellAt(i));
        middle -= Math.Max(0, _foodWidth / 2 - low); // vòng dưới cùng nằm ngang đáy con mồi
        for (int i = _neck.Length; i < Count; i++) _coil[i] = new Vector2(_coil[i].X * grip, _coil[i].Y - middle); // siết thì các vòng thắt lại

        Upright.CopyTo(_neck, 0);
        if (bend > 0)
        {
            // Đường giữa hai hàm chỉ thẳng xuống con mồi, nên cái sọ hơi ngửa ra phía lưng.
            float face = 270 - JawAngle * 90 / MathF.PI + 3 * Chew;
            Vector2 ahead = Heading(face), up = new(-ahead.Y, ahead.X);
            BendDown(bend, new Vector2(0, hinge) - (ahead * JawHinge.X + up * JawHinge.Y) * HeadRadius, face);
        }
        // Càng ngẩng lên thì cái đầu càng lắc rõ theo từng nhịp hàm, kéo con mồi lắc theo.
        _neck[^1] += 5 * Chew * (1 - bend) + _toss;
        _neck[^2] += 0.6f * _toss;
        _neck[^3] += 0.35f * _toss;
        _neck[^4] += 0.2f * _toss;
        for (int i = _neck.Length - 1; i >= 0; i--) _coil[i] = _coil[i + 1] + Heading(_neck[_neck.Length - 1 - i]) * _spacing;
    }

    /// <summary>Nửa bề ngang, nửa bề dày và số vòng của cuộn khi trục thân cách mép con mồi slack lần bán kính thân.</summary>
    (float Round, float Deep, float Turns) Girth(float slack)
    {
        float round = _foodWidth / 2 + slack * _radius, deep = Math.Max(1.05f * _radius, 0.22f * round);
        return (round, deep, (Count - _neck.Length) * _spacing / ((round - deep) * 1.5f + deep) / MathF.Tau);
    }

    /// <summary>
    /// Nới hay thắt cuộn một chút để chót đuôi, cũng là chỗ thân trườn vào cuộn, nằm ở hai bên con mồi.
    /// Rơi vào giữa mặt trước hay giữa lưng nó thì cái đầu phải chui ra sau ngay trên mặt con mồi.
    /// </summary>
    void FitCoil()
    {
        const float Snug = 0.6f;
        float width = _foodWidth;
        for (int k = 0; k <= 48; k++) // thử từ chỗ vừa vặn nhất ra xa dần
        {
            float off = (k + 1) / 2 * 0.02f * (k % 2 == 0 ? -1 : 1);
            _foodWidth = width * (1 + 0.15f * off);
            _slack = Snug + off;
            float end = (UprightFrom / MathF.Tau - Girth(_slack).Turns * (Count - 1 - _neck.Length) / (Count - _neck.Length)) * 360;
            end -= 360 * MathF.Floor(end / 360);
            if (end is > 42 and < 88 or > 238 and < 284) return;
        }
        (_foodWidth, _slack) = (width, Snug);
    }

    static Vector2 Stretched(Vector2 d, float length) => d * (length / Math.Max(d.Length(), 1e-3f));

    static Vector2 Heading(float degrees) => new(MathF.Cos(degrees * MathF.PI / 180), -MathF.Sin(degrees * MathF.PI / 180));

    /// <summary>Cổ vồng qua phía trên rồi chúc xuống theo hướng face, đốt đầu tới đúng chỗ head. Ghi vào _neck hướng của từng khúc.</summary>
    void BendDown(float bend, Vector2 head, float face)
    {
        const int Root = 3, Nod = 2, Samples = 48; // ba khúc sát vòng cuốn thì cong đều lên trên, hai khúc sát đầu thì theo hướng đầu
        Span<float> bent = stackalloc float[_neck.Length];
        (bent[0], bent[1], bent[2]) = (-4, 8, 40); // ngả ra ngoài, chừa chỗ cho đầu cúi xuống phía trong
        Vector2 a = _coil[_neck.Length] + (Heading(bent[0]) + Heading(bent[1]) + Heading(bent[2])) * _spacing;
        // Cổ đi từ trên xuống gần như thẳng đứng, tới gáy đầu mới ngửa ra; đi xiên theo hướng đầu thì cổ tự bắt chéo.
        Vector2 leave = Heading(72), arrive = Heading(face + (276 - face) * 0.85f);
        head -= Heading(face) * (Nod * _spacing);
        float length = (_neck.Length - Root - Nod) * _spacing, lo = 0, hi = length * 2;

        Vector2 At(float t, float pull)
        {
            float u = 1 - t;
            return a * (u * u * u) + (a + leave * pull) * (3 * u * u * t) + (head - arrive * pull) * (3 * u * t * t) + head * (t * t * t);
        }
        for (int k = 0; k < 12; k++) // vồng cao vừa đủ để cái cổ dài đúng bằng nó
        {
            float pull = (lo + hi) / 2, sum = 0;
            var from = a;
            for (int s = 1; s <= Samples; s++) { var p = At((float)s / Samples, pull); sum += Vector2.Distance(from, p); from = p; }
            if (sum < length) lo = pull; else hi = pull;
        }
        // Rải các đốt cách đều trên đường cong, rồi nắn lại cho mọi khúc dài đúng một đốt mà hai đầu vẫn ở yên chỗ.
        // Làm vậy thì đường cong nhích một chút, cái cổ cũng chỉ nhích một chút.
        int links = _neck.Length - Root - Nod;
        Span<Vector2> joint = stackalloc Vector2[links + 1];
        float walked = 0, whole = 0;
        const int Fine = Samples * 2;
        Span<Vector2> path = stackalloc Vector2[Fine + 1];
        for (int s = 0; s <= Fine; s++) { path[s] = At((float)s / Fine, lo); if (s > 0) whole += Vector2.Distance(path[s - 1], path[s]); }
        joint[0] = a;
        for (int s = 1, k = 1; s <= Fine && k < links; s++)
        {
            float step = Vector2.Distance(path[s - 1], path[s]);
            for (; k < links && walked + step >= whole * k / links; k++) joint[k] = Vector2.Lerp(path[s - 1], path[s], (whole * k / links - walked) / Math.Max(step, 1e-4f));
            walked += step;
        }
        joint[links] = head;
        for (int pass = 0; pass < 12; pass++)
        {
            for (int k = links - 1; k > 0; k--) joint[k] = joint[k + 1] + Stretched(joint[k] - joint[k + 1], _spacing);
            for (int k = 1; k <= links; k++) joint[k] = joint[k - 1] + Stretched(joint[k] - joint[k - 1], _spacing);
            joint[links] = Vector2.Lerp(joint[links], head, pass < 11 ? 1 : 0);
        }
        float before = 72;
        for (int k = 0; k < links; k++)
        {
            var d = joint[k + 1] - joint[k];
            float angle = MathF.Atan2(-d.Y, d.X) * 180 / MathF.PI;
            before = angle - 360 * MathF.Round((angle - before) / 360);
            bent[Root + k] = before;
        }
        for (int k = bent.Length - Nod; k < bent.Length; k++) bent[k] = face;
        for (int k = 0; k < bent.Length; k++) _neck[k] += (bent[k] - _neck[k]) * bend;
    }

    void Serve(World world)
    {
        _served = true;
        _foodWidth = Math.Clamp(4f * _radius, 24 * _scale, 72 * _scale) * _portion; // siết xong thì vừa với cái miệng
        FitCoil();
        ArrangeMeal(0, 1, 0);
        float top = 0;
        _wide = 0;
        _under = _foodWidth / 2;
        for (int i = 0; i < Count; i++)
        {
            _wide = Math.Max(_wide, Math.Abs(_coil[i].X) + _radius);
            top = Math.Max(top, _radius * 2 - _coil[i].Y);
            _under = Math.Max(_under, _coil[i].Y + RadiusAt(i));
        }

        // Cả vòng cuốn phải nằm trọn trong màn hình, và nằm trên mặt đang bò nếu có.
        _food = _foodFrom;
        world.Confine(ref _food, _wide);
        _food.Y = Math.Max(_foodFrom.Y, world.CeilingAt(_food) + top);
        var foot = new Vector2(_food.X, _food.Y + _under);
        world.Confine(ref foot, 0);
        _food.Y = foot.Y - _under;
        if (!Settle(world)) _plate = 0;
        LayRoute();
    }

    /// <summary>Vạch đường cho thân trườn từ dáng hiện giờ vào dáng đang xếp trong _coil.</summary>
    void LayRoute()
    {
        _served0 = _food;
        _route.Clear();
        _routeRoll.Clear();
        _routeBehind.Clear();
        // Con mồi rơi xuống phía sau cả vòng khoanh lúc ngủ; để nửa trước nửa sau thì vòng ấy chọc qua giữa nó.
        for (int i = Count - 1; i >= 0; i--) { _route.Add(_pos[i]); _routeRoll.Add(_roll[i]); _routeBehind.Add(false); }
        Vector2 a = _pos[0], d = _food + _coil[^1], going = a - _pos[1], coming = _coil[^2] - _coil[^1];
        float gap = Vector2.Distance(a, d), pull = Math.Clamp(gap * 0.6f, 3 * _spacing, 9 * _spacing);
        Vector2 b = a + going * (pull / Math.Max(going.Length(), 0.01f)), c = d - coming * (pull / Math.Max(coming.Length(), 0.01f));
        const int Fine = 160;
        Span<Vector2> way = stackalloc Vector2[Fine + 1];
        float whole = 0, walked = 0;
        for (int s = 0; s <= Fine; s++)
        {
            float t = (float)s / Fine, u = 1 - t;
            way[s] = a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t);
            if (s > 0) whole += Vector2.Distance(way[s - 1], way[s]);
        }
        int steps = Math.Max(2, (int)MathF.Round(whole / _spacing)); // chia đều để thân không bị kéo giãn
        for (int s = 1, k = 1; s <= Fine; s++)
        {
            float part = Vector2.Distance(way[s - 1], way[s]);
            for (; k < steps && walked + part >= whole * k / steps; k++)
            {
                _route.Add(Vector2.Lerp(way[s - 1], way[s], (whole * k / steps - walked) / Math.Max(part, 1e-4f)));
                _routeRoll.Add(_roll[0] + (_coilRoll[^1] - _roll[0]) * k / steps);
                _routeBehind.Add(false);
            }
            walked += part;
        }

        // Cuối đường là chỗ khuất sau con mồi thì phải khuất từ lúc còn ở ngoài vòng cuốn, chứ không chui vào từ mặt trước.
        // Còn nếu thân bò ngang qua mặt trước con mồi ra tới ngoài mép rồi mới quành lại, thì chỗ quành chính là chỗ rẽ ra sau.
        _dive = _route.Count - 1;
        bool turned = false;
        if (_coilRoll[^1] < 0)
        {
            float half = _foodWidth / 2;
            for (; _dive > 0; _dive--)
            {
                var off = _route[_dive] - _food;
                if (Math.Abs(off.X) > half + 2.4f * _radius || off.Y < -half - 2.4f * _radius) break;
                float step = _route[_dive].X - _route[_dive - 1].X;
                if (turned = step * coming.X < 0 && step * off.X > 0 && Math.Abs(off.X) > half) break;
                _routeBehind[_dive] = true;
            }
        }
        Vector2 Point(int k) => k < _route.Count ? _route[k] : _food + _coil[Math.Max(0, Count - 1 - (k - _route.Count))];
        Vector2 came = Point(_dive) - Point(Math.Max(0, _dive - 3)), goes = Point(_dive + 3) - Point(_dive);
        _sharply = turned || _dive == _route.Count - 1 && Vector2.Dot(came, goes) < 0.2f * came.Length() * goes.Length();
    }

    /// <summary>Giữ vòng cuốn nằm trên mặt đang đỡ nó, đi theo khi cửa sổ bị kéo. False nếu mặt đó không còn.</summary>
    bool Settle(World world)
    {
        if (_plate == 0 || !world.TryGet(_plate, out var s)) return false;
        if (_served && _plateBox != default) _food.X += s.Box.L - _plateBox.L;
        _plateBox = s.Box;
        var inside = _food;
        world.Confine(ref inside, _wide); // cửa sổ bị kéo ra ngoài màn hình thì không đi theo
        _food.X = inside.X;
        if (!world.Find(_plate, Side.Top, _food.X, _foodWidth, out var seg, true)) return false;
        _food.Y = seg.Line - _under;
        return true;
    }

    void Eat(float h, World world)
    {
        if (!_served) { _plateBox = default; Serve(world); }
        _eatTime += h;
        if (!Settle(world))
        {
            _plate = 0;
            if (_eatTime > Config.WrapTime) FallWithFood(h, world);
        }
        if (_eatTime > Config.WrapTime + Config.SqueezeTime && (_plate != 0 || _biteTime > 0)) _biteTime += h;

        float squeeze = Math.Clamp(_eatTime - Config.WrapTime, 0, Config.SqueezeTime), wring = MathF.Sin(squeeze / Config.SqueezeTime * MathF.PI * 2);
        float grip = 1 - 0.13f * wring * wring;
        float last = Math.Clamp((_biteTime - LastFrom) / (Gone - LastFrom), 0, 1);
        float stall = Math.Clamp(last - 0.05f, 0, 0.33f) * (Gone - LastFrom) * (1 - Smooth((_biteTime - Gone) / 1.5f)); // khựng trước cú cuối thì cái cổ cũng đứng yên, nuốt xong mới ngẩng bù
        float bend = Smooth((_eatTime - Config.WrapTime * 0.8f) / 0.8f) * (1 - Smooth((_biteTime - stall - Config.RiseAt) / Config.RiseTime)); // ngoạm chặt rồi thì vừa ngẩng đầu vừa nuốt

        // Há miệng, úp xuống ngoạm lấy, rồi hai hàm thay nhau nhích từng nấc kéo con mồi vào trong.
        // Hàm và con mồi cùng nhích, cùng dừng: không có lúc nào hàm động mà con mồi đứng yên.
        float steps = Math.Clamp((_biteTime - Config.ContactAt) / Beat, 0, Config.JawSteps - 1), step = MathF.Floor(steps);
        float tug = Math.Min(1, (steps - step) / 0.8f), part = MathF.Sin(tug * MathF.PI);
        part *= part; // hàm nới ra rồi khép lại trong một nấc
        Chew = step % 2 == 0 ? part : -part;
        // Cú cuối thì khác: hàm cắn chặt khựng lại, bung ra thật rộng, đớp gọn phần còn lại rồi hất đầu nuốt ực và gật nhẹ một cái.
        float seize = Smooth((last - 0.56f) / 0.22f), clench = Smooth(last / 0.1f) * (1 - Smooth((last - 0.36f) / 0.12f));
        float gasp = Smooth((last - 0.36f) / 0.17f) * (1 - Smooth((last - 0.62f) / 0.2f)), after = _biteTime - Gone;
        float rest = Math.Max(0.24f, 1f / Config.JawSteps);
        Engulfed = last > 0 ? 1 - rest * (1 - seize) : (step + Smooth(tug)) * (1 - rest) / Math.Max(1, Config.JawSteps - 1);
        _toss = 10 * Smooth(last / 0.2f) * (1 - Smooth((last - 0.5f) / 0.18f)) - 30 * Smooth((last - 0.54f) / 0.24f) * (1 - Smooth((after - 0.1f) / 0.55f))
            + 9 * Smooth((after - 0.35f) / 0.4f) * (1 - Smooth((after - 0.7f) / 0.7f));
        float wide = 2 * MathF.Asin(Math.Min(0.8f, _foodWidth * 0.52f / JawLength)); // vừa đủ cho con mồi lọt qua
        // Con mồi to thì hàm vốn đã há gần hết cỡ, há thêm nữa là miệng bẹt thành một đường thẳng.
        JawAngle = wide * Smooth((_biteTime - 0.3f) / 0.5f) * (1 - Smooth((last - 0.66f) / 0.24f)) * (1 + 0.12f * part + 0.2f * MathF.Sin(Engulfed * MathF.PI) - 0.22f * clench + gasp * Math.Clamp(2.3f / wide - 1.15f, 0, 0.8f * (1 - wide / 3)));
        float above = 0.5f * _foodWidth * (1 - Smooth((_biteTime - 0.65f) / (Config.ContactAt - 0.65f)));
        // Chót mõm chạm đất thì đầu dừng lại; mẩu cuối cùng trôi nốt vào trong miệng.
        float lift = Math.Max(0, JawLength * MathF.Cos(JawAngle / 2) + 0.15f * _radius - FoodDepth - _foodWidth / 2);
        lift = Math.Max(lift, 0.75f * Sunk); // mỗi nấc chủ yếu là con mồi được kéo lên, cái đầu chỉ trùm xuống thêm một chút
        // Vừa ngoạm tới là họng đã phình đón con mồi; ngậm thêm tới đâu thì chỗ phình to ra và lùi dần xuống cổ tới đó.
        if (!_swallowed) _gulp = new Morsel(0, NodeAt(JawLength * (-0.2f - 0.4f * Engulfed)), Smooth((_biteTime - Config.ContactAt + 0.1f) / 0.35f) * (0.75f + 0.25f * Smooth(Engulfed * 1.5f)), _portion);
        ArrangeMeal(bend, grip, -lift - above - FoodDepth);

        // Thân trườn dọc theo đường đã vạch cho tới khi đầu ra tới cuối.
        float end = _route.Count + Count - 1, lead = Count - 1 + (end - Count + 1) * Smooth(_eatTime / Config.WrapTime);
        for (int i = 0; i < Count; i++)
        {
            float at = Math.Max(0, lead - i);
            int k = Math.Min((int)at, (int)end - 1);
            var p = Vector2.Lerp(Way(k), Way(k + 1), at - k);
            world.Confine(ref p, RadiusAt(i));
            _pos[i] = p;
            _vel[i] = default;
            int loop = Count - 1 - (k - _route.Count);
            float roll = k < _route.Count ? _routeRoll[k] : _coilRoll[loop];
            _behind[i] = k < _route.Count ? _routeBehind[k] : roll < 0;
            _roll[i] += (roll - _roll[i]) * Math.Min(1, h * 10);
        }

        int nose = (int)(lead + 0.7f); // tính theo giữa cái đầu, nó dài hơn đốt cổ một chút
        Fold = _sharply ? lead - _dive : float.PositiveInfinity;
        HeadBehind = nose < _route.Count ? _routeBehind[nose] : nose <= end && _coilRoll[Count - 1 - (nose - _route.Count)] < 0;
        if (Fold < 2.3f) HeadBehind = false; // gập lại thì quay hẳn lên rồi mới khuất, khỏi chìm vào thân mình

        // Vòng cuốn xếp theo cỡ con mồi lúc đã thu lại, nên nó phải thu xong khi vừa rơi tới chỗ; chậm hơn thì thân đâm xuyên qua nó.
        float landed = Smooth(_eatTime / 0.5f), size = _plateful + (_foodWidth - _plateful) * landed;
        Food = Vector2.Lerp(_foodFrom, _food - new Vector2(0, lift), landed);
        FoodSize = new Vector2(size * grip, size * (2 - grip));

        if (_biteTime > Gone && !_swallowed)
        {
            _swallowed = true;
            _belly.Add(_gulp with { Bulge = 1 });
            _gulp = default;
        }
        if (_biteTime >= Config.BiteTime) { JawAngle = Engulfed = Chew = _toss = 0; LieDown(); }
    }

    Vector2 Way(int k) => k < _route.Count ? _route[k] + _food - _served0 : _food + _coil[Count - 1 - (k - _route.Count)];

    /// <summary>Cuốn xong giữa không trung thì cả vòng rơi xuống cửa sổ hoặc sàn bên dưới.</summary>
    void FallWithFood(float h, World world)
    {
        _foodFall += _gravity * h;
        float before = _food.Y + _under;
        _food.Y += _foodFall * h;
        foreach (var s in world.Segments)
        {
            if (s.Side != Side.Top || s.Tight || _food.X < s.A || _food.X > s.B || _food.Y + _under < s.Line) continue;
            if (s.Owner > 0 && before > s.Line + 2) continue;
            _plate = s.Owner;
            _plateBox = default;
            _foodFall = 0;
            Settle(world);
            return;
        }
    }
}
