using System.Numerics;

namespace SnakePet;

public enum Mode
{
    Crawling, // đầu đang bám một bề mặt và bò
    Falling,  // rơi tự do
    Leaping,  // đầu bay theo quỹ đạo tới chỗ đáp
    Held,     // đang bị chuột nắm
    Eating,   // đang cuốn quanh mồi và nuốt
}

/// <summary>
/// Mô phỏng con rắn. Khi bò, đầu để lại một "vệt" các điểm bám gắn vào cửa sổ, thân đi đúng theo vệt đó.
/// Phần thân không có chỗ bám là một sợi dây vật lý chịu trọng lực.
/// </summary>
public sealed partial class Snake
{
    /// <summary>Số đốt. Lớn tới cỡ Stout thì thân thôi dày thêm, từ đó dài ra bằng cách mọc thêm đốt.</summary>
    public int Count { get; private set; }
    public const int Least = 41;
    const int MostLinks = 120; // con mười lăm mét; dài hơn nữa thì ngoài desktop chỉ còn con số tăng, để khỏi kín màn hình và nặng máy
    static float Stout => (float)Config.AdultSize;
    public const float Neck = 0.78f;      // cổ rắn, so với bán kính chỗ to nhất
    public const float WormSegment = 3.4f; // số đốt mô phỏng trong một khoang thân sâu
    const float TrailStep = 2f;
    const float MaxSpeed = 3200;

    // Lift là độ nâng lên để thân đè qua chính nó sau khi quay đầu; phần bị đè nằm trên vệt ở phía sau, cách Back.
    /// <summary>Điểm bám, lưu theo góc gần nhất của cửa sổ để đi theo khi cửa sổ di chuyển hay đổi cỡ.</summary>
    readonly record struct Anchor(long Owner, bool Right, bool Bottom, Vector2 Offset, Vector2 Normal, float Lift, float Back, bool Behind = false, Bend Bend = default);

    /// <summary>
    /// Đang đè lên thân mình mà rẽ sang mặt đứng thì rẽ sớm hơn bình thường một đoạn đúng bằng độ nâng. Phần bị đè rút đi, thân hạ xuống,
    /// thì những điểm quanh góc phải dồn theo Slide về phía góc, không thì ở đó hở ra một nấc. Back là chỗ bị đè, Whole là lúc rẽ còn đè mấy phần.
    /// </summary>
    readonly record struct Bend(Vector2 Slide, float Back, float Whole);

    // Thông số theo pixel, đã nhân với tỉ lệ màn hình.
    readonly float _scale;
    float _length, _wantLength, _size, _spacing, _radius, _waveLength; // thay đổi khi con vật lớn lên
    readonly Random _rng;

    Vector2[] _pos = [], _prev = [], _vel = [];
    Vector2[] _blend = []; // sai lệch còn lại khi vừa chuyển từ rơi sang bám
    float[] _roll = [];      // lưng quay về phía nào của thân: -1 hoặc 1, 0 là đang lật
    Vector2[] _bump = []; // hướng dội ra khi vừa đập vào cạnh bên, đáy cửa sổ hoặc mép trên màn hình
    long[] _contact = [];     // khối mà đốt thân đang nằm lên
    readonly Dictionary<long, Box> _lastBoxes = new();

    // Vệt bò
    readonly List<Anchor> _trail = new();
    double _trailBase;   // quãng đường ứng với _trail[0]
    double _gripStart;   // thân chỉ bám được từ quãng đường này trở đi
    double _head;        // quãng đường của đầu
    float _crept;        // đầu vừa tiến được bao nhiêu trong bước mô phỏng này
    float _still;        // phần thân chưa bám đã nằm yên tới đâu: 1 là giữ nguyên dáng, chỉ còn trườn theo dáng ấy; âm là còn chờ xem có rơi tiếp không
    const float Restless = -0.8f;
    float _unfolding;    // đã gỡ rối cho cái bụng no được mấy giây
    bool _folded;        // chỗ bụng phình đang bị gập đôi hoặc nằm ngược
    int _ground;         // dấu của các mặt đang có, để biết khi nào chỗ nằm thay đổi
    int _anchored;       // số đốt đang bám, tính từ đầu

    // Trạng thái ở cuối vệt, dùng để bò tiếp
    long _owner;
    Side _side;
    int _dir = 1;
    float _lift, _liftHold, _back;
    Bend _folding;            // góc vừa rẽ qua, đang dồn dần cho các điểm sau nó
    int _foldLeft, _foldReach;
    bool _bridging;

    float _slipAt, _slipping; // bò trên cạnh trên màn hình tới lúc nào thì tuột, 1 là vừa đủ thời gian trung bình; đang tuột được mấy giây
    const float SlipTime = 0.9f;

    float _speed, _pause, _nextPause, _nextLeap, _crouch, _fallTime, _ghost, _time;


    // Dáng thân khi bám: mỗi đốt cách đầu bao xa dọc theo mặt, và nhô lên khỏi mặt bao nhiêu
    float[] _along = [], _rise = [];

    // Bước của sâu đo: chân trước bám, đuôi co lên sát đầu làm lưng cong thành vòng, rồi đuôi bám, đầu vươn tới.
    const int ForeLegs = 5, Arch = 30; // số khúc phần chân trước, và phần lưng cong lên; còn lại là chân sau
    enum Gait { Flat, Gather, Reach }
    Gait _gait;
    float _stride, _strideT, _gather, _ripple = 1;
    double _strideFrom, _nextLook;
    bool _reblend;

    // Nghỉ: về góc dưới bên phải, bò theo một đường xoắn ốc cho tới khi cả thân cuộn tròn
    bool _home, _coiling;  // muốn nghỉ; vệt bò đã có đường xoắn ốc
    int _homeDir;          // đi về phía nào để tới chỗ cuộn
    double _coilEnd;
    float _soft;           // vừa rời vòng khoanh, các đốt còn sít nhau: 1 rồi giảm về 0, để thân giãn ra từ từ chứ không bung lên
    Vector2[] _coil = []; // chỗ nằm của từng đốt, tính từ chót đuôi
    float[] _coilRoll = [];  // rắn khoanh: lưng của từng đốt quay về đâu; âm là khúc đang vòng ra phía sau
    bool[] _behind = [];

    // Cú nhảy
    bool _tight; // đang nằm trên cửa sổ đã bị kéo lên sát mép trên màn hình
    Vector2 _leapFrom, _leapVel, _leapAim;
    float _leapT, _leapDuration, _leapApex;
    Anchor _leapTarget;
    Side _leapSide;

    int _heldNode;
    Vector2 _heldAt, _hand, _handWas; // chỗ con trỏ, chỗ tay nắm trong bước này, và ở khung trước
    Vector2 _handSpeed;               // vận tốc vung tay, đã làm mượt
    bool _thrown;
    float _dizzy, _spin; // còn choáng bao nhiêu giây; tay đang xoay nó được bao nhiêu radian
    readonly HashSet<long> _passing = new(); // cửa sổ mà thân đang ở phía trước lúc bị ném, bay qua không vướng viền

    public Mode Mode { get; private set; } = Mode.Falling;
    public ReadOnlySpan<Vector2> Nodes => _pos;
    public ReadOnlySpan<float> Rolls => _roll;
    /// <summary>Đốt nào đang nằm ở nửa sau của vòng khoanh, phải vẽ trước.</summary>
    public ReadOnlySpan<bool> Behind => _behind;
    public Skin Skin { get; }
    public float Age { get; private set; }      // mức trưởng thành 0..1, quyết định ngoại hình
    public float Scale => _scale;               // tỉ lệ của màn hình
    public float BodyScale => _scale * _size;    // tỉ lệ của thân, gồm cả mức lớn
    public float Radius => _radius;
    public float Spacing => _spacing;
    public float Time => _time;
    /// <summary>Chỉ cho thời gian trôi, thân giữ nguyên dáng; dùng cho con mẫu trong cửa sổ chính.</summary>
    public void Wait(float dt) => _time += dt;
    public bool Paused => Mode == Mode.Crawling && _pause > 0;
    /// <summary>Đầu đang áp sát mặt mà nó bò, chứ không dựng lên hay lơ lửng.</summary>
    public bool HeadDown => Mode == Mode.Crawling && !_coiling;

    /// <summary>Đang choáng: mắt xoáy, sao bay quanh đầu, nằm yên một chỗ.</summary>
    public bool Dizzy => _dizzy > 0;

    /// <summary>Đứng yên hoàn toàn, có thể giảm nhịp vẽ.</summary>
    public bool Resting => Paused && !Dodging && _speed < 1 && _anchored == Count && _pause > 0.1f;

    /// <summary>Đã cuộn tròn xong và đang ngủ: không cử động gì cho tới khi được gọi dậy.</summary>
    public bool Asleep => _home && _coiling && Mode == Mode.Crawling && _anchored == Count && _head >= _coilEnd - 0.05;

    /// <summary>Rắn ngủ thì quay mặt ra trước và bành mang: 0 là đang nhìn ngang, 1 là đã bành hết.</summary>
    public float Hood { get; private set; }

    /// <summary>Chỗ ngủ cách góc phải bao xa, để cả đàn không nằm chồng lên nhau.</summary>
    public float HomeShift { get; set; }

    /// <summary>Bật thì về góc màn hình cuộn tròn lại ngủ, tắt thì dậy bò tiếp.</summary>
    public void Rest(bool on)
    {
        _home = on;
        _still = Restless;
        _homeDir = 0;
        _pause = _crouch = 0;
    }

    public Snake(float scale, Vector2 start, Skin skin, float size, int? seed = null)
    {
        Skin = skin;
        _scale = scale;
        SetSize(size);
        _rng = seed is int s ? new Random(s) : new Random();
        Drop(start);
    }

    float _gravity => Config.Gravity * _scale;
    float _crawlSpeed => (Skin == Skin.Worm ? 65 : Config.CrawlSpeed) * _scale * MathF.Sqrt(_size); // con bé bò chậm hơn

    /// <summary>Con dài chừng này thì có mấy khúc.</summary>
    static int LinksFor(float length) => length <= Stout ? Least - 1 : Math.Min(MostLinks, (int)((Least - 1) * length / Stout));

    void SetSize(float length)
    {
        bool worm = Skin == Skin.Worm;
        _length = _wantLength = length;
        _size = Math.Min(length, Stout);
        int links = LinksFor(length);
        SetCount(links + 1);
        _spacing = (worm ? 5.6f : 9) * BodyScale;
        if (length > Stout) _spacing *= Math.Min((Least - 1) * length / Stout, MostLinks) / links;
        _radius = (worm ? 7.6f : 6.5f) * BodyScale;
        _waveLength = (worm ? 66 : 108) * BodyScale;
        for (int i = 0; i < Count; i++) _along[i] = i * _spacing;
    }

    /// <summary>Thêm đốt ở chót đuôi, hay bớt đi.</summary>
    void SetCount(int count)
    {
        int had = Count;
        if (count == had) return;
        Count = count;
        Array.Resize(ref _pos, count); Array.Resize(ref _prev, count); Array.Resize(ref _vel, count);
        Array.Resize(ref _blend, count); Array.Resize(ref _roll, count); Array.Resize(ref _bump, count); Array.Resize(ref _contact, count);
        Array.Resize(ref _along, count); Array.Resize(ref _rise, count);
        Array.Resize(ref _coil, count); Array.Resize(ref _coilRoll, count); Array.Resize(ref _behind, count);
        Array.Resize(ref _frame, count); Array.Resize(ref _rest, count); Array.Resize(ref _sink, count); Array.Resize(ref _stuffed, count);
        Array.Resize(ref _hump, count); Array.Resize(ref _humpV, count); Array.Resize(ref _humpTo, count); Array.Resize(ref _pull, count); Array.Resize(ref _pullTo, count); Array.Resize(ref _snug, count); Array.Resize(ref _snugTo, count); Array.Resize(ref _shape, count);
        Array.Resize(ref _lax, count); Array.Resize(ref _wall, count); Array.Resize(ref _touched, count);
        if (had == 0) return;
        for (int i = had; i < count; i++) (_pos[i], _prev[i], _vel[i], _roll[i]) = (_pos[had - 1], _prev[had - 1], _vel[had - 1], _roll[had - 1]);
        if (_anchored >= had || _anchored > count) _anchored = count;
        _heldNode = Math.Min(_heldNode, count - 1);
    }

    /// <summary>Đặt kích thước cần đạt tới; thân sẽ lớn dần lên, hoặc gầy dần đi, trong lúc bò.</summary>
    public void Grow(float size, float age)
    {
        _wantLength = size;
        Age = age;
    }

    void ApplyGrowth()
    {
        if (Math.Abs(_wantLength - _length) < _length * 0.001f || Mode is Mode.Leaping or Mode.Eating || _coiling || Dodging || Molt is Molt.Rub or Molt.Out) return; // đang cuộn thì đợi dậy rồi lớn
        float want = _wantLength, next = Math.Clamp(want, _length * 0.998f, _length * 1.002f); // bé lại là vì chết trong đấu trường
        if (Mode != Mode.Crawling && LinksFor(next) != Count - 1) return; // đang rơi hay đang bị nắm thì chưa mọc thêm đốt
        if (Mode == Mode.Crawling)
        {
            // Đợi cả thân đã bám và vệt bò phía sau còn đủ dài cho cái đuôi mới.
            if (_anchored < Count || _head - Count * _spacing * 1.01 < _gripStart) return;
            // Dời gốc quãng đường về gần đầu, để đổi bước sóng không làm thân giật.
            double shift = Math.Floor(_head / _waveLength) * _waveLength;
            _head -= shift;
            _trailBase -= shift;
            _gripStart -= shift;
            _strideFrom -= shift;
            _nextLook -= shift;
            _coilEnd -= shift;
        }
        SetSize(next);
        _wantLength = want;
    }

    /// <summary>Con non có đầu to hơn so với thân.</summary>
    public float HeadScale => 1 + 0.4f * Math.Clamp((1 - _size) / 0.55f, 0, 1);

    /// <summary>Bán kính của đốt thứ i: đầu to, cổ thắt lại, bụng phình rồi thon dài về đuôi. i có thể lẻ.</summary>
    public float RadiusAt(float i)
    {
        // Bụng phình ở chỗ con mồi vừa nuốt, như con trăn.
        return SlimAt(i) + SwellAt(i);
    }

    float SlimAt(float i)
    {
        float t = i / (Count - 1);
        if (Skin == Skin.Worm)
        {
            float fold = MathF.Abs(i / WormSegment - MathF.Floor(i / WormSegment) - 0.5f) * 2; // phồng giữa khoang, thắt ở nếp gấp
            float end = Math.Clamp((Count - 1 - i) / 6, 0, 1);
            if (i < 1) return _radius * HeadScale; // đầu
            return _radius * (1 - 0.12f * fold * fold) * (0.55f + 0.45f * MathF.Sqrt(end));
        }
        if (i < 2.5f) return _radius * (0.92f * HeadScale + (Neck - 0.92f * HeadScale) * i / 2.5f);
        float body = t < 0.32f ? Neck + (1 - Neck) * MathF.Sin(t / 0.32f * MathF.PI / 2)
            : t < 0.5f ? 1
            : 1 - 0.88f * MathF.Pow((t - 0.5f) / 0.5f, 1.4f);
        return _radius * body;
    }

    /// <summary>Thả rắn rơi từ vị trí cho trước.</summary>
    public void Drop(Vector2 at)
    {
        // Thân nằm vắt ngang phía sau đầu, hơi lượn sóng, ở ngay dưới mép trên màn hình.
        for (int i = 0; i < Count; i++)
        {
            _pos[i] = at + new Vector2(-i * _spacing * 0.9f, MathF.Sin(i * 0.5f) * _spacing * 0.7f);
            _vel[i] = default;
            _roll[i] = -1; // đầu hướng sang phải, lưng ở phía trên
        }
        StartFalling();
    }

    /// <summary>Đổi skin hoặc cỡ tại chỗ: thân mới nằm đúng theo dáng thân cũ rồi rơi.</summary>
    public Snake Remake(Skin skin, float size)
    {
        var next = new Snake(_scale, _pos[0], skin, size) { Age = Age, _home = _home, _dizzy = _dizzy };
        next._belly.AddRange(_belly);
        for (int i = 0; i < next.Count; i++)
        {
            float at = Math.Min(i * next._spacing / _spacing, Count - 1);
            int k = Math.Min((int)at, Count - 2);
            next._pos[i] = Vector2.Lerp(_pos[k], _pos[k + 1], at - k) + new Vector2(0, i * 0.01f);
            next._roll[i] = _roll[k];
        }
        return next;
    }

    public bool HitTest(Vector2 p, out int node)
    {
        node = 0;
        float reach = Math.Max(_radius * 2.2f, 14 * _scale), best = reach;
        for (int i = 0; i < Count; i++)
        {
            float d = Vector2.Distance(p, _pos[i]);
            if (d < best) { best = d; node = i; }
        }
        return best < reach;
    }

    public void Grab(Vector2 at)
    {
        if (Mode == Mode.Eating) return; // đang ăn thì đừng quấy
        HitTest(at, out _heldNode);
        _heldAt = _hand = _handWas = at;
        _slips = _mash = 0;
        _handSpeed = default;
        _spin = 0;
        StartFalling();
        Seize();
        Mode = Mode.Held;
    }

    public void MoveHeld(Vector2 at) => _heldAt = at;

    public void Release()
    {
        if (Mode != Mode.Held) return;
        StartFalling();

        // Vung càng mạnh thì cả thân càng bay đều theo tay, để phần đuôi trễ hơn không ghì chỗ đang nắm lại.
        // Con nặng thì trễ theo tay, nên phải vung lâu hơn mới bay nhanh bằng con nhẹ.
        float speed = _handSpeed.Length(), pace = _gripSpeed.Length(), max = MaxSpeed * _scale;
        var fly = pace > max ? _gripSpeed * (max / pace) : _gripSpeed;
        float share = 0.9f * Math.Clamp((pace / _scale - 250) / 750, 0, 1);
        for (int i = 0; i < Count; i++) _vel[i] = Vector2.Lerp(_vel[i], fly, share);
        _thrown = speed > 600 * _scale;
        if (speed > Config.DizzyThrow * _scale) _dizzy = Config.DizzySeconds;
    }

    float Range(float a, float b) => a + (float)_rng.NextDouble() * (b - a);
    bool Chance(float p) => _rng.NextDouble() < p;

    void StartFalling()
    {
        if (_coiling || _bent || Mode == Mode.Eating) _soft = 1;
        Mode = Mode.Falling;
        _anchored = 0;
        _trail.Clear();
        _fallTime = 0;
        _speed = 0;
        _crouch = _slipping = 0;
        Array.Clear(_blend);
        Array.Clear(_contact);
        _thrown = false;
        _passing.Clear();
        ResetStride();
        Unbend();
        _coiling = false;
        _homeDir = 0;
    }

    // ------------------------------------------------------------------ vòng lặp chính

    public void Step(float dt, World world)
    {
        if (dt <= 0 || world.Screens.Count == 0) return;
        dt = Math.Min(dt, 0.05f);
        _time += dt;
        _around = world;
        if (Mode != Mode.Eating) JawAngle = _gape * 0.95f;
        _gape += ((Begging && Mode != Mode.Eating ? 0.6f : 0) - _gape) * (1 - MathF.Exp(-dt / 0.06f));
        ApplyGrowth();
        Hood = Asleep && !Begging && Skin == Skin.Snake ? Math.Min(1, Hood + dt / 0.8f) : Math.Max(0, Hood - dt / (Mode == Mode.Held ? 0.1f : 0.25f));

        FollowWindows(world);
        FindPassing(world);
        var ground = new HashCode();
        foreach (var s in world.Segments) ground.Add(s);
        int now = ground.ToHashCode();
        if (now != _ground) (_ground, _still) = (now, Restless);
        if (Mode == Mode.Held)
        {
            var was = _handSpeed;
            _handSpeed += ((_heldAt - _handWas) / dt - _handSpeed) * (1 - MathF.Exp(-dt / 0.04f));
            Swing(was, dt);
        }
        // Trên không thì chưa hết choáng, đáp xuống rồi mới tính giờ.
        if (Mode == Mode.Eating) _dizzy = 0;
        else if (Mode is Mode.Crawling or Mode.Held) _dizzy = Math.Max(0, _dizzy - dt);

        int n = Math.Max(1, (int)MathF.Ceiling(dt * 240));
        float h = dt / n;
        for (int i = 0; i < n; i++)
        {
            // Rải đều quãng con trỏ vừa đi ra các bước nhỏ, thay vì nhảy một phát rồi đứng khựng.
            _hand = Vector2.Lerp(_handWas, _heldAt, (i + 1f) / n);
            Substep(h, world);
        }
        _handWas = _heldAt;
        ListenKnock(dt);
        Molting(dt, world);

        UpdateRoll(dt);
        TrimTrail();
    }

    /// <summary>Cộng dồn góc mà tay đổi hướng khi đang vung nhanh; xoay tròn hay lắc qua lắc lại đủ nhiều thì chóng mặt.</summary>
    void Swing(Vector2 was, float dt)
    {
        _spin *= MathF.Exp(-dt / 0.6f);
        float slow = 400 * _scale;
        if (was.Length() > slow && _handSpeed.Length() > slow)
            _spin += MathF.Abs(MathF.Atan2(was.X * _handSpeed.Y - was.Y * _handSpeed.X, Vector2.Dot(was, _handSpeed)));
        if (_spin > Config.DizzySpins * MathF.Tau) _dizzy = Config.DizzySeconds;
    }

    /// <summary>Bị ném từ phía trước một cửa sổ thì cả thân bay qua cửa sổ đó, tới khi ra hẳn ngoài mới va chạm lại.</summary>
    void FindPassing(World world)
    {
        if (_thrown)
        {
            _thrown = false;
            foreach (var s in world.Solids) if (!s.IsScreen && Covers(s)) _passing.Add(s.Id);
        }
        else if (_passing.Count > 0) _passing.RemoveWhere(id => !world.TryGet(id, out var s) || !Covers(s));
    }

    bool Covers(in Solid s)
    {
        foreach (var p in _pos) if (s.Box.Contains(p)) return true;
        return false;
    }

    /// <summary>Lưng luôn quay ra xa mặt đang bám; phần đang rơi thì giữ nguyên theo khúc phía trước.</summary>
    void UpdateRoll(float dt)
    {
        if (Mode == Mode.Eating) return;
        float rate = Math.Min(1, dt * (Mode == Mode.Held ? 45 : 12)); // đang vặn mình trong tay thì cả thân lật theo đầu cho nhanh
        for (int i = 0; i < Count; i++)
        {
            // Lưng sâu đo cong dựng đứng, nên lấy hướng của cả thân.
            var forward = _gather > 0 ? _pos[0] - _pos[^1] : _pos[Math.Max(0, i - 1)] - _pos[Math.Min(Count - 1, i + 1)];
            var on = i < _anchored ? AnchorAt(_head - _along[i]) : default;
            _behind[i] = on.Behind;
            if (i < _anchored && on.Normal == default && _coiling)
            {
                // Rắn khoanh thì theo từng chỗ trên vòng. Sâu cuộn bụng vào trong.
                int node = Math.Clamp((int)((_coilEnd - _head + _along[i]) / _spacing + 0.5), 0, Count - 1);
                float want = Skin == Skin.Worm ? _dir : _coilRoll[node];
                _roll[i] += (want - _roll[i]) * Math.Min(1, dt * (Skin == Skin.Worm ? 4 : 8));
                continue;
            }
            Vector2 up;
            if (i < _anchored) up = AnchorAt(_head - _along[i]).Normal;
            else if (_contact[i] != 0) up = new Vector2(0, -1);
            else
            {
                if (i == 0 && Mode == Mode.Held && _facing != 0) _roll[0] += (-_facing - _roll[0]) * rate; // ngóc đầu nhìn quanh thì lưng ở phía trên
                else if (i > 0) _roll[i] += (_roll[i - 1] - _roll[i]) * rate;
                else _roll[0] += ((_roll[0] < 0 ? -1 : 1) - _roll[0]) * rate;
                continue;
            }
            float side = forward.X * up.Y - forward.Y * up.X;
            if (Math.Abs(side) < forward.Length() * 0.3f) continue; // thân gần vuông góc với mặt: chưa rõ phía
            _roll[i] += (Math.Sign(side) - _roll[i]) * rate;
        }
    }

    /// <summary>Xử lý việc cửa sổ di chuyển, đóng lại hoặc bị che từ khung hình trước.</summary>
    void FollowWindows(World world)
    {
        // Đốt thân đang nằm trên cửa sổ nào thì đi theo cửa sổ đó.
        for (int i = _anchored; i < Count; i++)
        {
            if (_contact[i] <= 0) continue;
            if (world.TryGet(_contact[i], out var s) && _lastBoxes.TryGetValue(_contact[i], out var old))
            {
                var d = new Vector2(s.Box.L - old.L, s.Box.T - old.T);
                if (d.Length() < Tow(old, s.Box)) _pos[i] += d;
            }
        }

        if (Mode == Mode.Crawling)
        {
            // Đầu mất chỗ bám, hoặc cửa sổ bị giật quá mạnh: rơi.
            var a = AnchorAt(_head);
            bool shaken = false;
            if (a.Owner > 0 && world.TryGet(a.Owner, out var s) && _lastBoxes.TryGetValue(a.Owner, out var old))
            {
                var move = Corner(s.Box, a) - Corner(old, a);
                if (Math.Abs(move.X) > 90 && a.Normal == World.Normal(Side.Top) && Tow(old, s.Box) == 90)
                {
                    StayPut(old, s.Box); // vừa phóng to hay thu nhỏ: giữ nguyên chỗ nằm chứ không trượt theo góc
                    a = AnchorAt(_head);
                    move.X = 0;
                }
                shaken = move.Length() > Tow(old, s.Box);
            }
            if (shaken || !Holds(a, world))
            {
                StartFalling();
                _ghost = 0;
            }
            else CheckGrip(world);
        }
        PushByWindows(world);
        _tight = Mode == Mode.Crawling && _owner > 0 && _side == Side.Top
            && world.Find(_owner, _side, _pos[0].X, 40, out var on, true) && on.Tight;
        if (_tight) { CancelStride(); _pause = _crouch = 0; }

        _lastBoxes.Clear();
        foreach (var seg in world.Segments)
            if (seg.Owner > 0 && world.TryGet(seg.Owner, out var s)) _lastBoxes[seg.Owner] = s.Box;
    }

    /// <summary>Cửa sổ dời một phát bao xa thì con vật còn đi theo: kéo bằng chuột có thể rất nhanh, còn đổi cỡ đột ngột thì không.</summary>
    static float Tow(Box old, Box now) =>
        Math.Abs(old.Width - now.Width) < 2 && Math.Abs(old.Height - now.Height) < 2 ? 500 : 90;

    /// <summary>Cửa sổ đổi cỡ đột ngột: ghi lại điểm bám ở cạnh trên theo góc mới, sao cho thân không dời ngang.</summary>
    void StayPut(Box old, Box now)
    {
        int at = Math.Clamp((int)((_head - _trailBase) / TrailStep), 0, _trail.Count - 1);
        for (int k = _trail.Count - 1; k >= 0; k--)
        {
            var a = _trail[k];
            float x = Corner(old, a).X + a.Offset.X;
            if (a.Owner == _owner && a.Normal == World.Normal(Side.Top) && x >= now.L && x <= now.R)
            {
                bool right = x - now.L > now.R - x;
                _trail[k] = a with { Right = right, Offset = new Vector2(x - (right ? now.R : now.L), a.Offset.Y) };
            }
            else if (k > at) _trail.RemoveRange(k, _trail.Count - k);
            else { _gripStart = Math.Max(_gripStart, _trailBase + (k + 1) * (double)TrailStep); break; }
        }
        _gripStart = Math.Min(_gripStart, _head);
        CancelStride();
    }

    /// <summary>Cửa sổ quét qua phần thân đang ở ngoài nó thì hất thân ra trước cạnh đang tiến tới, dù nó đi nhanh cỡ nào.</summary>
    void PushByWindows(World world)
    {
        if (_home || Mode is Mode.Held or Mode.Leaping or Mode.Eating) return;
        foreach (var s in world.Solids)
        {
            if (s.IsScreen || _passing.Contains(s.Id) || !_lastBoxes.TryGetValue(s.Id, out var old) || old == s.Box) continue;
            Box b = s.Box;
            var d = new Vector2(b.L - old.L, b.T - old.T);
            if (d.Length() >= Tow(old, b)) continue;
            for (int i = _anchored; i < Count; i++)
            {
                var p = _pos[i];
                float r = RadiusAt(i);
                bool across = p.X > b.L && p.X < b.R, beside = p.Y > b.T && p.Y < b.B;
                Vector2 to, edge;
                if (across && p.Y <= old.T && p.Y > b.T - r) { edge = new(p.X, b.T); to = new(p.X, b.T - r); }
                else if (across && p.Y >= old.B && p.Y < b.B + r) { edge = new(p.X, b.B); to = new(p.X, b.B + r); }
                else if (beside && p.X <= old.L && p.X > b.L - r) { edge = new(b.L, p.Y); to = new(b.L - r, p.Y); }
                else if (beside && p.X >= old.R && p.X < b.R + r) { edge = new(b.R, p.Y); to = new(b.R + r, p.Y); }
                else continue;
                if (!world.IsExposed(s.Id, edge)) continue;
                _pos[i] = to;
                var n = Vector2.Normalize(to - edge);
                _vel[i] -= n * Math.Min(0, Vector2.Dot(_vel[i], n));
            }
        }
    }

    /// <summary>Chỗ bám giữa thân biến mất hoặc bị kéo xa thì từ đó trở xuống đuôi buông ra.</summary>
    void CheckGrip(World world)
    {
        int at = Math.Clamp((int)((_head - _trailBase) / TrailStep), 0, _trail.Count - 1);
        // Đoạn đã vạch sẵn phía trước đầu cũng phải còn nguyên.
        for (int k = at + 1; k < _trail.Count; k++)
        {
            if (Holds(_trail[k], world)) continue;
            // Sâu đo vạch đường khá xa: đoạn thẳng phía trước bị che thì chỉ bỏ đoạn đó.
            bool straight = true;
            for (int j = at; j < _trail.Count; j++) straight &= _trail[j].Owner == _owner && _trail[j].Normal == World.Normal(_side);
            if (Skin != Skin.Worm || !straight) { StartFalling(); return; }
            _trail.RemoveRange(k, _trail.Count - k);
            CancelStride();
            break;
        }

        int lowest = Math.Max(0, (int)Math.Ceiling((_gripStart - _trailBase) / TrailStep));
        var last = Center(at, _radius, world);
        for (int k = at - 1; k >= lowest; k--)
        {
            var p = Center(k, _radius, world);
            bool joint = (_trail[k].Normal == default) != (_trail[k + 1].Normal == default); // chỗ từ sàn chuyển sang vòng xoắn
            if (Holds(_trail[k], world) && (joint || Vector2.Distance(p, last) < _spacing * 1.2f)) { last = p; continue; }
            _gripStart = _trailBase + (k + 1) * (double)TrailStep;
            CancelStride();
            _anchored = Math.Min(_anchored, 1 + (int)((_head - _gripStart) / _spacing));
            (_still, _framed) = (Restless, false); // dáng nằm đã ghi không có đoạn vừa buông
            return;
        }
    }

    void Substep(float h, World world)
    {
        _pos.CopyTo(_prev, 0);
        _ghost = Math.Max(0, _ghost - h);
        if (Mode == Mode.Eating) { Eat(h, world); return; }
        if (Mode != Mode.Crawling) Writhe(h); // đang bò thì gọi lúc tạo dáng
        _crept = 0;

        switch (Mode)
        {
            case Mode.Crawling: Crawl(h, world); break;
            case Mode.Leaping: Leap(h, world); break;
        }

        SolveBody(h, world);

        if (Mode == Mode.Falling) TryLand(h, world);
    }

    // ------------------------------------------------------------------ bò

    void Crawl(float h, World world)
    {
        Behave(h, world);
        if (Mode != Mode.Crawling) return;
        if (_home && !_coiling && !Dizzy && !(_owner < 0 && _side == Side.Top)) { LetGo(); return; } // xuống sàn trước đã

        if (Molt == Molt.Seek && (_owner > 0 || OnCeiling) && _anchored == Count && _crouch <= 0 && !Dizzy) { LetGo(); return; } // sắp lột da: xuống sàn mà nằm

        if (_coiling && !_home && Skin == Skin.Snake) { LieDown(); return; }
        if ((OnCeiling || _slipping > 0) && Slip(h)) return;

        float target = _pause > 0 || _crouch > 0 ? 0 : _crawlSpeed * (1 + 0.18f * MathF.Sin(_time * 5));
        if (_coiling) target = _crawlSpeed * 2 * (_home ? Math.Clamp((float)(_coilEnd - _head) / (8 * _spacing), 0.12f, 1) : 1);
        else if (_home) target = _crawlSpeed * 3.5f;
        else if (_tight) target = _crawlSpeed * 3; // bị ép sát mép trên màn hình: bò nhanh ra chỗ khác cho khỏi che thanh tiêu đề
        target *= Dizzy || Begging && !_coiling ? 0 : 1 + (Config.FullSpeed - 1) * _heavy; // thấy mồi thì đứng chờ; chưa tiêu hết thì bò ì ạch
        if (_poised > 0 || _high > 0.4f * _radius || _turn > 0.04f) target = 0; // đang giữ dáng né thì đứng lại nhìn; hạ xuống rồi mới chạy, kẻo cong mà quành qua góc thì giật
        else if (_scurry > 0) { _scurry -= h; target *= Config.DodgeScurry; }
        else if (_stroll > 0) { _stroll -= h; target *= 0.7f; } // trêu xong thì thong thả bò đi
        if (Molt == Molt.Rub || _slipping > 0) target = 0;
        else if (Molt == Molt.Out && !_home) target *= 0.8f + 0.5f * MathF.Sin(_time * 3.4f); // rướn từng nhịp ra khỏi da cũ
        else target *= 1 - 0.25f * Cloud;
        _speed += (target - _speed) * Math.Min(1, h * 7);
        double from = _head;
        if (!Stride(h, world) && !Advance(h, world)) return;
        _crept = (float)(_head - from);

        Pose(h);
        float fade = MathF.Exp(-h / 0.07f);
        for (int i = 0; i < Count; i++)
        {
            if (_head - _along[i] < _gripStart) { _anchored = i; break; }
            var p = Evaluate(i, world);
            if (i >= _anchored || _reblend) _blend[i] = _pos[i] - p;
            if (i >= _anchored) _anchored = i + 1;
            _blend[i] *= fade;
            _pos[i] = p + _blend[i];
            _contact[i] = 0;
        }
        _reblend = false;
    }

    /// <summary>Đầu đang ở cạnh trên của màn hình, thân treo ngược.</summary>
    bool OnCeiling => _owner < 0 && _side == Side.Bottom;

    /// <summary>
    /// Bò trên cạnh trên lâu lâu lại tuột: đuôi rời ra trước, thõng xuống, rồi cả thân nặng quá kéo nốt cái đầu rơi theo.
    /// Trả về true nếu vừa buông hẳn.
    /// </summary>
    bool Slip(float h)
    {
        if (_slipping <= 0)
        {
            if (Config.CeilingSlip <= 0) return false;
            if (_slipAt <= 0) _slipAt = Range(0.4f, 1.6f);
            _slipAt -= h / Config.CeilingSlip;
            // Hơn nửa thân đã sang cạnh trên thì mới tuột, chứ đang còn bám tường thì chưa.
            if (_slipAt > 0) return false;
            _slipAt = 1e-6f;
            if (_anchored < Count || _coiling || Begging || AnchorAt(_head - (Count / 2) * _spacing).Normal.Y < 0.99f) return false;
            _slipAt = 0;
            CancelStride();
        }
        _slipping += h;
        _pause = 0;
        _still = Restless;
        float t = _slipping / SlipTime;
        if (t >= 1)
        {
            StartFalling();
            _ghost = 0.12f;
            return true;
        }
        _gripStart = Math.Max(_gripStart, _head - _along[^1] * (1 - 0.85 * t * t));
        return false;
    }

    /// <summary>Đầu tiến đều dọc theo mặt. Trả về false nếu không còn bám nữa.</summary>
    bool Advance(float h, World world)
    {
        double next = _head + _speed * h;
        if (_coiling && _home) next = Math.Min(next, _coilEnd);

        while (_trailBase + (_trail.Count - 1) * TrailStep < next)
        {
            if (_coiling) { Uncoil(world); continue; }
            if (_home && AtHome(world)) { Coil(world); continue; }
            var r = Extend(world);
            if (r == Reach.Ok) continue;
            if (r == Reach.Lost) { StartFalling(); return false; }

            // Hết đường: nhảy, buông mình rơi, hoặc quay đầu.
            next = _trailBase + (_trail.Count - 1) * TrailStep;
            bool onFloor = world.TryGet(_owner, out var s) && s.IsScreen && _side == Side.Top;
            if ((Digesting || Molt != Molt.None) && !_tight) TurnBack(world); // bụng nặng thì không nhảy
            else if (!onFloor && Chance(0.5f)) { if (!QueueLeap(world)) LetGo(); }
            else TurnBack(world);
            break;
        }
        _head = Math.Max(_head, next);
        return Mode == Mode.Crawling;
    }

    // ------------------------------------------------------------------ nghỉ

    /// <summary>
    /// Xếp thân thành vòng xoắn từ đầu ở giữa ra tới đuôi ở ngoài cùng, vòng sau áp khít vòng trước.
    /// Toạ độ tính từ chót đuôi, là điểm thấp nhất của vòng, nơi con vật từ mặt sàn bò vào. dir là hướng bò tới.
    /// </summary>
    void ArrangeCoil(int dir)
    {
        if (Skin == Skin.Snake) { ArrangeCobra(); return; }
        Span<float> angle = stackalloc float[Count], reach = stackalloc float[Count];
        reach[0] = _radius * 1.9f;
        for (int i = 1, inner = 0; i < Count; i++)
        {
            angle[i] = angle[i - 1] + _spacing / reach[i - 1];
            float under = angle[i] - MathF.Tau;
            if (under < 0) { reach[i] = reach[0] + _radius * 1.9f * angle[i] / MathF.Tau; continue; }
            while (angle[inner + 1] < under) inner++;
            float t = (under - angle[inner]) / (angle[inner + 1] - angle[inner]);
            reach[i] = reach[inner] + (reach[inner + 1] - reach[inner]) * t + (RadiusAt(inner + t) + RadiusAt(i)) * 0.95f;
        }
        float turn = MathF.PI / 2 - angle[Count - 1], low = float.MinValue;
        for (int i = 0; i < Count; i++)
        {
            _coil[i] = new Vector2(MathF.Cos(angle[i] + turn) * dir, MathF.Sin(angle[i] + turn)) * reach[i];
            low = Math.Max(low, _coil[i].Y + RadiusAt(i));
        }
        float x = _coil[Count - 1].X;
        for (int i = 0; i < Count; i++) _coil[i] -= new Vector2(x, low); // chỗ thấp nhất vừa chạm sàn
    }

    /// <summary>
    /// Rắn nghỉ kiểu hổ mang: thân nằm thành một vòng rộng nhìn hơi từ trên xuống, đuôi vòng thêm phía dưới,
    /// cổ từ mép trong bên phải vòng vào giữa rồi dựng thẳng lên để quay mặt ra trước.
    /// </summary>
    void ArrangeCobra()
    {
        int rise = Standing.Length;
        float round = 3.8f * _radius, deep = 1.7f * _radius, angle = -1.9f, height = 0, low = float.MinValue;
        for (int i = rise; i < Count; i++)
        {
            var (sin, cos) = MathF.SinCos(angle);
            _coil[i] = new Vector2(-sin * round, cos * deep + height);
            _coilRoll[i] = Math.Clamp(cos * 1.4f, -1, 1);
            float step = _spacing / round;
            angle -= step;
            height += step / MathF.Tau * 1.1f * _radius;
            round += step / MathF.Tau * 0.5f * _radius;
        }
        for (int i = rise - 1; i >= 0; i--)
        {
            float a = Standing[rise - 1 - i] * MathF.PI / 180;
            _coil[i] = _coil[i + 1] + new Vector2(MathF.Cos(a), -MathF.Sin(a)) * _spacing;
            _coilRoll[i] = 1;
        }
        // Vòng to nằm trên sàn; đuôi thon thì hạ dần xuống cho chạm sàn rồi nằm dọc theo đó.
        for (int i = 0; i < Count - 10; i++) low = Math.Max(low, _coil[i].Y + RadiusAt(i));
        for (int i = Count - 10; i < Count; i++)
            _coil[i].Y = Math.Min(_coil[i].Y + (_radius - RadiusAt(i)) * Math.Max(0, _coilRoll[i]), low - RadiusAt(i));
        float x = _coil[Count - 1].X;
        for (int i = 0; i < Count; i++) _coil[i] -= new Vector2(x, low);
    }

    // Như Upright, cho dáng ngủ: từ bên phải vòng vào giữa rồi thẳng đứng.
    static readonly float[] Standing = [250, 208, 172, 136, 108, 93, 90, 90, 90, 90];

    // Hướng của từng khúc cổ lúc ăn, từ chỗ rời vòng khoanh lên tới đầu, tính bằng độ: 180 là sang trái, 90 là lên trên.
    // Cổ vươn ra từ nửa sau của vòng, về bên phải, rồi mới dựng lên: không phải quành gắt, và lúc cúi xuống thì có chỗ cho cằm.
    static readonly float[] Upright = [5, 32, 66, 96, 116, 118, 108, 102, 125, 160, 180];
    const float UprightFrom = -2.5f; // góc trên vòng mà cổ rời ra

    /// <summary>
    /// Các vòng khoanh chồng lên nhau rồi tới cái cổ dựng lên. Tâm vòng trên cùng là gốc toạ độ.
    /// round là nửa bề ngang của vòng, deep là nửa bề dày khi nhìn hơi từ trên xuống, pitch là quãng giữa hai vòng.
    /// from là góc trên vòng mà cổ rời ra, twist là số khúc cổ để da xoay dần từ hướng của vòng sang hướng của cổ.
    /// </summary>
    void ArrangeLoops(ReadOnlySpan<float> neck, float round, float deep, float pitch, float from, int twist)
    {
        int rise = neck.Length;
        float angle = from, height = 0;
        for (int i = rise; i < Count; i++)
        {
            // Hai đầu vòng bo tròn bằng bề dày thân để hoa văn không bị gãy.
            float sin = MathF.Sin(angle), flat = round - deep;
            _coil[i] = new Vector2(-(sin * (1.5f - 0.5f * sin * sin) * flat + sin * deep), MathF.Cos(angle) * deep + height);
            _coilRoll[i] = Math.Clamp(MathF.Cos(angle) * 1.4f, -1, 1);
            float step = _spacing / (flat * 1.5f + deep);
            angle -= step;
            height += step / MathF.Tau * pitch * (0.3f + 0.7f * (RadiusAt(i) - SwellAt(i)) / _radius); // khúc đuôi mảnh thì các vòng xếp sát hơn
        }
        for (int i = rise - 1; i >= 0; i--)
        {
            float a = neck[rise - 1 - i] * MathF.PI / 180;
            _coil[i] = _coil[i + 1] + new Vector2(MathF.Cos(a), -MathF.Sin(a)) * _spacing;
            _coilRoll[i] = _coilRoll[rise] + (1 - _coilRoll[rise]) * Smooth((float)(rise - i) / twist);
        }
    }

    /// <summary>Quãng còn phải bò trên sàn tới chỗ bắt đầu cuộn; tính cả việc chọn hướng đi.</summary>
    float HomeAhead(World world)
    {
        if (!world.TryGet(_owner, out var floor)) return 0;
        float at = Surface(_trail[^1], world).X;
        if (_homeDir == 0) _homeDir = at <= HomeSpot(1, floor.Box) ? 1 : -1;
        return (HomeSpot(_homeDir, floor.Box) - at) * _homeDir;
    }

    float HomeSpot(int dir, Box floor)
    {
        ArrangeCoil(dir);
        float right = 0;
        for (int i = 0; i < Count; i++) right = Math.Max(right, _coil[i].X + RadiusAt(i));
        return Math.Max(floor.L + right, floor.R - right - 6 * _scale - HomeShift);
    }

    bool AtHome(World world)
    {
        float ahead = HomeAhead(world);
        if (_dir != _homeDir) { TurnBack(world); return false; }
        return ahead <= TrailStep;
    }

    /// <summary>Vạch tiếp vệt bò theo đường xoắn ốc, dài đúng bằng thân nên khi đầu tới giữa thì đuôi cũng vừa vào.</summary>
    void Coil(World world)
    {
        ArrangeCoil(_dir);
        var from = Surface(_trail[^1], world);
        float length = (Count - 1) * _spacing;
        double start = _trailBase + (_trail.Count - 1) * (double)TrailStep;
        for (float s = TrailStep; s < length + 2 * TrailStep; s += TrailStep)
        {
            float node = Count - 1 - s / _spacing;
            int k = Math.Clamp((int)node, 0, Count - 2);
            var p = Vector2.Lerp(_coil[k + 1], _coil[k], k + 1 - node);
            if (Skin == Skin.Snake) p.Y += (-RadiusAt(0) - _coil[^1].Y) * Math.Max(0, 1 - s / (5 * _spacing)); // từ mặt sàn lên dần
            Append(world, from + p, default);
            if (Skin == Skin.Snake) _trail[^1] = _trail[^1] with { Behind = _coilRoll[Math.Clamp((int)(node + 0.5f), 0, Count - 1)] < 0 };
        }
        _coilEnd = start + length + 0.5; // dư một chút để chót đuôi chắc chắn nằm trong phần bám được
        _coiling = true;
    }

    /// <summary>Rắn dậy: cổ đang dựng thì ngả về phía trước xuống sàn, chạm sàn rồi bò đi, kéo các vòng khoanh duỗi ra.</summary>
    void LieDown()
    {
        float floor = _pos[^1].Y;
        StartFalling();
        _hush = 1.5f;
        for (int i = 0; i < Count; i++) _vel[i] = new Vector2(-Math.Max(0, floor - _pos[i].Y) * 3.5f, 0);
    }

    /// <summary>Sâu dậy: đầu từ giữa vòng vươn qua thân, xuống sàn phía bên trái rồi bò đi, thân tự duỗi ra theo.</summary>
    void Uncoil(World world)
    {
        _coiling = false;
        _homeDir = 0;
        if (!world.TryGet(_owner, out var floor) || _trail.Count < 2) return;
        var a = Surface(_trail[^1], world);
        var heading = Vector2.Normalize(a - Surface(_trail[^2], world));
        float left = a.X;
        for (int k = 0; k < _trail.Count; k++) if (_trail[k].Normal == default) left = Math.Min(left, Surface(_trail[k], world).X);
        var d = new Vector2(Math.Max(left - _radius * 9, floor.Box.L + _radius * 4), floor.Box.T - RadiusAt(0));
        float pull = Vector2.Distance(a, d) * 0.55f;
        Vector2 b = a + heading * pull * 0.6f, c = d + new Vector2(pull, 0), last = a;
        for (int k = 1; k <= 600; k++)
        {
            float t = k / 600f, u = 1 - t;
            var p = a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t);
            if (Vector2.Distance(p, last) < TrailStep) continue;
            Append(world, p, default);
            last = p;
        }
        _side = Side.Top;
        _dir = -1;
        Append(world, new Vector2(d.X, floor.Box.T), World.Normal(Side.Top));
        _nextPause = Range(6, 14);
        _nextLeap = Range(6, 12);
    }

    // ------------------------------------------------------------------ bước của sâu đo

    /// <summary>Đi một phần của bước. Trả về false nếu chỗ này không bước được, khi đó sâu trườn sát mặt.</summary>
    bool Stride(float h, World world)
    {
        if (Skin != Skin.Worm || _gait == Gait.Flat && !BeginStride(world)) return false;

        _strideT = Math.Min(1, _strideT + _speed * 2 * h / _stride);
        float k = _strideT * _strideT * (3 - 2 * _strideT);
        if (_gait == Gait.Gather) _gather = _stride * k;
        else
        {
            _head = _strideFrom + _stride * k;
            _gather = _stride * (1 - k);
        }
        if (_strideT >= 1)
        {
            _gait = _gait == Gait.Gather ? Gait.Reach : Gait.Flat;
            _strideT = 0;
        }
        return true;
    }

    /// <summary>Chỉ bước khi cả thân nằm trên đoạn thẳng và phía trước còn đường, vì vòng cung cao không quành qua góc được.</summary>
    bool BeginStride(World world)
    {
        double tail = _head - (Count - 1) * _spacing;
        if (_coiling || _anchored < Count || _bridging || _head < _nextLook || tail - TrailStep < _gripStart) return false;

        int first = Math.Max(0, (int)((tail - _trailBase) / TrailStep)), here = (int)((_head - _trailBase) / TrailStep);
        var from = _trail[first];
        bool Straight(int k) => _trail[k].Owner == from.Owner && _trail[k].Normal == from.Normal && Over(k) == 0;

        bool blocked = false;
        int far = first;
        while (far + 1 < _trail.Count && Straight(far + 1)) far++;
        if (Over(first) != 0 || far < here) { _nextLook = _head + _radius; return false; }

        float want = Arch * _spacing * Range(0.5f, 0.63f);
        if (_home) want = Math.Min(want, (float)(_trailBase + (_trail.Count - 1) * (double)TrailStep - _head) + (AtHome(world) ? 0 : HomeAhead(world)) - 2 * TrailStep);
        while (far == _trail.Count - 1 && _trailBase + far * (double)TrailStep < _head + want + TrailStep)
        {
            if (Extend(world) != Reach.Ok) { blocked = true; break; }
            while (far + 1 < _trail.Count && Straight(far + 1)) far++;
        }

        _stride = Math.Min(want, (float)(_trailBase + far * (double)TrailStep - _head) - TrailStep);
        float room = world.Room(Surface(_trail[here], world), from.Normal) - _radius * 2.5f;
        while (_stride > _radius * 3 && ArchHeight(_stride) > room) _stride *= 0.85f;
        if (_stride <= _radius * 3)
        {
            // Hết đường thì trườn nốt tới cuối rồi mới tính tiếp.
            _nextLook = blocked ? _trailBase + (_trail.Count - 1) * (double)TrailStep : _head + _radius * 2;
            return false;
        }
        _strideFrom = _head;
        _strideT = 0;
        _gait = Gait.Gather;
        return true;
    }

    void ResetStride()
    {
        _gait = Gait.Flat;
        _gather = _strideT = 0;
        _nextLook = 0;
        _reblend = false;
    }

    void CancelStride()
    {
        if (_gait == Gait.Flat) return;
        ResetStride();
        _reblend = true;
    }

    /// <summary>
    /// Lưng cong theo góc nghiêng a·sin(2πu), nên hai đầu vòng cung luôn áp phẳng xuống mặt.
    /// Độ dài hình chiếu của nó đúng bằng hàm Bessel J0(a); tìm a để thân co lại đúng một đoạn gather.
    /// </summary>
    float ArchAngle(float gather)
    {
        float want = 1 - gather / (Arch * _spacing), lo = 0, hi = 2;
        for (int i = 0; i < 16; i++)
        {
            float a = (lo + hi) / 2, q = a * a / 4;
            float j0 = 1 - q + q * q / 4 - q * q * q / 36 + q * q * q * q / 576;
            if (j0 > want) lo = a; else hi = a;
        }
        return lo;
    }

    float ArchHeight(float gather)
    {
        float a = ArchAngle(gather), y = 0;
        for (int i = 0; i < Arch / 2; i++) y += MathF.Sin(a * MathF.Sin((i + 0.5f) / Arch * MathF.Tau));
        return y * _spacing;
    }

    void Pose(float h)
    {
        if (Skin != Skin.Worm)
        {
            Flatten();
            Writhe(h);
            if (Molt == Molt.Rub) Nuzzle();
            return;
        }

        _ripple += ((_gait == Gait.Flat ? 1 : 0) - _ripple) * Math.Min(1, h * 8);
        float a = _gather > 0 ? ArchAngle(_gather) : 0, x = 0, y = 0;
        float peek = _gait == Gait.Reach ? MathF.Sin(_strideT * MathF.PI) * _radius * 1.3f : 0; // nhấc đầu lên lúc vươn tới
        float phase = (float)(_head / _waveLength % 1);
        for (int i = 0; i < Count; i++)
        {
            float front = Math.Max(0, 1 - i / 8f);
            // Lúc trườn sát mặt thì có gợn nhỏ chạy từ đuôi lên đầu, như sâu bướm.
            float wave = (0.5f - 0.5f * MathF.Cos((i / 13f + phase) * MathF.Tau)) * _radius * 0.4f * Math.Min(1, i / 6f);
            _along[i] = x;
            _rise[i] = y + peek * front * front + wave * _ripple;
            float turn = i >= ForeLegs && i < ForeLegs + Arch ? a * MathF.Sin((i - ForeLegs + 0.5f) / Arch * MathF.Tau) : 0;
            x += MathF.Cos(turn) * _spacing;
            y += MathF.Sin(turn) * _spacing;
        }
    }

    void Behave(float h, World world)
    {
        if (Dizzy) { _pause = 0; return; } // hết choáng là bò luôn
        if (_home || _coiling || _tight || Begging || Dodging) return;
        if (_crouch > 0)
        {
            _crouch -= h;
            if (_crouch <= 0) Launch(world);
            return;
        }
        if (Molt != Molt.None) { _pause = 0; return; }
        if (_pause > 0) { _pause -= h; return; }

        _nextPause -= h;
        if (!Digesting) _nextLeap -= h;
        if (_nextPause <= 0 && !OnCeiling) // cạnh trên hay có thanh tiêu đề và các nút của cửa sổ: bò qua chứ không nằm lại đó
        {
            _pause = Range(1.2f, 4.5f);
            _nextPause = Range(6, 16);
        }
        if (_nextLeap <= 0 && _anchored == Count && !_bridging)
        {
            _nextLeap = Range(6, 14);
            QueueLeap(world);
        }
    }

    void LetGo()
    {
        var n = World.Normal(_side);
        StartFalling();
        for (int i = 0; i < Count; i++) _vel[i] = n * 120 * _scale;
        _ghost = 0.12f;
    }

    void Attach(World world, long owner, Side side, Vector2 surface, int dir)
    {
        _owner = owner;
        _side = side;
        _dir = dir;
        _lift = _liftHold = _back = 0;
        _foldLeft = 0;
        _bridging = false;
        _still = Restless;
        _unfolding = 0;
        _trail.Clear();
        _passing.Clear();
        ResetStride();
        _coiling = false;
        _homeDir = 0;
        _trailBase = _gripStart = _head = 0;
        _anchored = 0;
        _speed = 0;
        _pause = Range(0.25f, 0.7f);
        _nextPause = Range(5, 14);
        _nextLeap = Math.Max(_nextLeap, Range(4, 9));
        Append(world, surface, World.Normal(side));
        Mode = Mode.Crawling;
    }

    // ------------------------------------------------------------------ vệt bò

    static Vector2 Corner(Box b, in Anchor a) => new(a.Right ? b.R : b.L, a.Bottom ? b.B : b.T);

    void Append(World world, Vector2 surface, Vector2 normal)
    {
        if (!world.TryGet(_owner, out var s)) return;
        bool right = surface.X - s.Box.L > s.Box.R - surface.X, bottom = surface.Y - s.Box.T > s.Box.B - surface.Y;
        var a = new Anchor(_owner, right, bottom, default, normal, _lift, _back);
        if (_foldLeft > 0)
        {
            _foldLeft--;
            a = a with { Bend = new Bend(_folding.Slide * (_foldLeft / (float)_foldReach), _folding.Back + (_foldReach - _foldLeft) * TrailStep, _folding.Whole) };
        }
        _trail.Add(a with { Offset = surface - Corner(s.Box, a) });
        if (_liftHold <= 0) return;
        _liftHold -= TrailStep;
        _back += 2 * TrailStep;
        if (_liftHold <= 0) _lift = _back = 0;
    }

    static Vector2 Surface(in Anchor a, World world) =>
        world.TryGet(a.Owner, out var s) ? Corner(s.Box, a) + a.Offset : default;

    static bool Holds(in Anchor a, World world) =>
        world.TryGet(a.Owner, out _) && world.IsExposed(a.Owner, Surface(a, world));

    Anchor AnchorAt(double s)
    {
        int i = (int)Math.Round((s - _trailBase) / TrailStep);
        return _trail[Math.Clamp(i, 0, _trail.Count - 1)];
    }

    /// <summary>Vị trí tâm của đốt thứ i trên vệt bò.</summary>
    Vector2 Evaluate(int node, World world)
    {
        double s = _head - _along[node];
        double f = Math.Clamp((s - _trailBase) / TrailStep, 0, _trail.Count - 1);
        int i = Math.Min((int)f, Math.Max(0, _trail.Count - 2));
        int j = Math.Min(i + 1, _trail.Count - 1);

        float lift = RadiusAt(node) + _rise[node];
        var p = Vector2.Lerp(Center(i, lift, world), Center(j, lift, world), (float)(f - i));
        world.Confine(ref p, RadiusAt(node)); // khe hẹp sát mép màn hình
        return p;
    }

    /// <summary>
    /// Sóng uốn lượn của rắn, tính theo bề dày thân. Nó đứng yên so với mặt đường: thân trườn xuyên qua các khúc uốn.
    /// Phần lớn sóng lấn nhẹ vào trong mép thay vì tách ra ngoài, để nhìn lúc nào cũng áp sát.
    /// </summary>
    float Wave(double s) => Skin == Skin.Worm ? 0 : (float)(0.5 - 0.5 * Math.Cos(s / _waveLength * Math.Tau)) * 0.5f - 0.35f;

    /// <summary>Độ nâng thật ở điểm bám thứ k: đuôi rút khỏi chỗ bên dưới rồi thì thân hạ xuống sát mặt.</summary>
    float Over(int k)
    {
        var a = _trail[k];
        if (a.Lift == 0) return 0;
        double under = _trailBase + k * (double)TrailStep - a.Back, tail = _head - _along[^1];
        return a.Lift * (float)Math.Clamp((under - tail) / (6 * _spacing), 0, 1);
    }

    static Vector2 Center(in Anchor a, float lift, World world) => Surface(a, world) + a.Normal * lift;

    /// <summary>Tâm của thân ở điểm bám thứ k, tính cả đoạn thân nó đang đè lên.</summary>
    Vector2 Center(int k, float lift, World world)
    {
        var a = _trail[k];
        var p = Center(a, lift + Over(k), world);
        if (a.Bend.Whole <= 0) return p;
        double tail = _head - _along[^1];
        return p + a.Bend.Slide * (a.Bend.Whole - Math.Min(a.Bend.Whole, (float)Math.Clamp((_trailBase + k * (double)TrailStep - a.Bend.Back - tail) / (6 * _spacing), 0, 1)));
    }

    /// <summary>Vừa rẽ qua góc lúc đang đè lên thân: các điểm trước góc dồn tới, các điểm sau góc dồn lui, càng xa góc càng ít.</summary>
    void FoldCorner(Vector2 ahead, Vector2 after, float back, float whole)
    {
        int corner = _trail.Count - 1, reach = (int)(8 * _spacing / TrailStep), far = 0;
        while (far < reach && corner - far > 0 && _trail[corner - far - 1].Bend.Whole <= 0) far++;
        for (int n = 0; n < far; n++)
        {
            int k = corner - 1 - n;
            _trail[k] = _trail[k] with { Bend = new Bend(ahead * (1 - n / (float)far), back - (n + 1) * TrailStep, whole) };
        }
        (_folding, _foldLeft, _foldReach) = (new Bend(-after, back, whole), reach, reach);
        _trail[corner] = _trail[corner] with { Bend = _folding };
    }

    void TrimTrail()
    {
        if (Mode != Mode.Crawling) return;
        int spare = (int)((_head - (Count + 2) * _spacing - _trailBase) / TrailStep);
        if (spare < 400) return;
        _trail.RemoveRange(0, spare);
        _trailBase += spare * (double)TrailStep;
        _gripStart = Math.Max(_gripStart, _trailBase);
    }

    enum Reach { Ok, Lost, End }

    /// <summary>Kéo dài vệt bò thêm ít nhất một bước, tự chọn đường ở các góc và chỗ giao nhau.</summary>
    Reach Extend(World world)
    {
        var last = _trail[^1];
        if (!world.TryGet(_owner, out var solid)) return Reach.Lost;
        var at = Surface(last, world);
        bool horizontal = _side is Side.Top or Side.Bottom;
        float t = horizontal ? at.X : at.Y;

        if (!world.Find(_owner, _side, t, _bridging ? BridgeGap + _radius * 2 : 6, out var seg, true)) return Reach.Lost;
        if (t >= seg.A && t <= seg.B) _bridging = false;

        var normal = World.Normal(_side);
        int outward = (int)(normal.X + normal.Y);
        float next = t + _dir * TrailStep;
        float end = _dir > 0 ? seg.B : seg.A;

        // Mặt đứng chắn phía trước: tường, hoặc cạnh của cửa sổ khác.
        // Đầu đang cách mặt bò bao nhiêu thì rẽ sang mặt đứng ở đúng khoảng cách ấy, để không bị giật.
        float whole = Math.Clamp(((Count - 1) * _spacing - _back) / (6 * _spacing), 0, 1), over = _lift * whole;
        float clear = RadiusAt(0) * (1 + Wave(_trailBase + _trail.Count * (double)TrailStep)) + over;
        if (!_bridging)
            foreach (var w in world.Segments)
            {
                if (w.Horizontal == horizontal || w.Tight) continue;
                var wn = World.Normal(w.Side);
                if ((int)(wn.X + wn.Y) != -_dir || (_home || Molt != Molt.None) && (w.Owner > 0 || w.Side == Side.Bottom)) continue; // đang về chỗ nghỉ hay sắp lột da thì không leo lên cửa sổ hay cạnh trên màn hình

                float ahead = (w.Line - _dir * clear - t) * _dir;
                bool blocks = Math.Abs(w.Line - end) <= 4 || w.Owner < 0;
                if (ahead > TrailStep || ahead < (blocks ? -clear - 4 : -1.5f)) continue;

                // Khoảng cách từ mặt đang bò tới phần gần nhất và xa nhất của mặt đứng.
                float d1 = (w.A - seg.Line) * outward, d2 = (w.B - seg.Line) * outward;
                float near = Math.Min(d1, d2), far = Math.Max(d1, d2);
                if (near > BridgeGap || far < _radius * 4) continue;
                if (!blocks && !Chance(0.6f)) continue;

                float along = seg.Line + outward * clear;
                var onward = OnSide(horizontal, 0, _dir);
                _owner = w.Owner;
                _side = w.Side;
                _dir = outward;
                _bridging = near > clear;
                (float lift, float back) = (_lift, _back);
                Append(world, horizontal ? new Vector2(w.Line, along) : new Vector2(along, w.Line), wn);
                if (over > 0) FoldCorner(onward * lift, normal * lift, back, whole);
                return Reach.Ok;
            }

        if ((end - next) * _dir >= 0 || _bridging)
        {
            Append(world, OnSide(horizontal, seg.Line, next), normal);
            return Reach.Ok;
        }

        // Bò tiếp sang mặt khác nằm thẳng hàng (hai màn hình cạnh nhau, hai cửa sổ xếp khít).
        foreach (var o in world.Segments)
        {
            float probe = end + _dir * 5;
            if (o.Side != _side || Math.Abs(o.Line - seg.Line) > 5 || probe < o.A || probe > o.B) continue;
            _owner = o.Owner;
            Append(world, OnSide(horizontal, o.Line, next), normal);
            return Reach.Ok;
        }

        // Ở sát mép trên màn hình mà gặp tường: men theo tường đi xuống.
        if (seg.Tight)
            foreach (var w in world.Segments)
            {
                if (w.Owner >= 0 || w.Horizontal || (int)World.Normal(w.Side).X != -_dir || Math.Abs(w.Line - end) > 12) continue;
                _owner = w.Owner;
                _side = w.Side;
                float top = Math.Max(at.Y, w.A);
                int turn = Math.Max(3, (int)(clear * MathF.PI / 2 / TrailStep));
                for (int k = 1; k <= turn; k++)
                    Append(world, new Vector2(w.Line, top + clear * (1 + 0.5f * k / turn)), World.Normal(w.Side));
                _dir = 1;
                return Reach.Ok;
            }

        // Góc lồi của cửa sổ: vòng qua góc.
        float realEnd = horizontal ? (_dir > 0 ? solid.Box.R : solid.Box.L) : (_dir > 0 ? solid.Box.B : solid.Box.T);
        if (!solid.IsScreen && Math.Abs(realEnd - end) < 2 && Chance(0.85f))
        {
            var side = horizontal ? (_dir > 0 ? Side.Right : Side.Left) : (_dir > 0 ? Side.Bottom : Side.Top);
            float brink = seg.Tight ? Math.Max(seg.Line, world.CeilingAt(_pos[0])) : seg.Line; // cạnh trên có khi nằm quá mép màn hình
            if (world.Find(_owner, side, brink, 3, out var around) && around.Length > _radius * 4)
            {
                var corner = OnSide(horizontal, brink, end);
                var to = World.Normal(side);
                int steps = Math.Max(3, (int)(clear * MathF.PI / 2 / TrailStep));
                for (int k = 1; k <= steps; k++)
                {
                    float angle = MathF.PI / 2 * k / steps;
                    Append(world, corner, normal * MathF.Cos(angle) + to * MathF.Sin(angle));
                }
                _side = side;
                _dir = -outward;
                return Reach.Ok;
            }
        }
        return Reach.End;
    }

    float BridgeGap => 48 * _scale;

    static Vector2 OnSide(bool horizontal, float line, float t) => horizontal ? new(t, line) : new(line, t);

    void TurnBack(World world)
    {
        bool horizontal = _side is Side.Top or Side.Bottom;
        var at = Surface(_trail[^1], world);
        float t = horizontal ? at.X : at.Y, line = horizontal ? at.Y : at.X;
        if (!world.Find(_owner, _side, t, 8, out var seg)) { StartFalling(); return; }

        var normal = World.Normal(_side);
        float baseLift = Math.Min(_lift, _radius * 2);
        int steps = (int)(_radius * MathF.PI / TrailStep);
        _liftHold = 0;
        for (int k = 1; k <= steps; k++)
        {
            float a = MathF.PI * k / steps;
            _lift = baseLift + _radius * (1 - MathF.Cos(a));
            _back = k * TrailStep;
            Append(world, OnSide(horizontal, line, Math.Clamp(t + _dir * _radius * MathF.Sin(a), seg.A, seg.B)), normal);
        }
        _dir = -_dir;
        _liftHold = Count * _spacing / 2; // xa hơn nữa thì đuôi đã rút đi trước khi đầu tới
    }

    // ------------------------------------------------------------------ nhảy

    bool QueueLeap(World world)
    {
        if (Digesting || !PickLeap(world)) return false;
        _crouch = 0.35f;
        return true;
    }

    /// <summary>Chọn ngẫu nhiên một chỗ đáp vừa sức nhảy, ưu tiên cửa sổ.</summary>
    bool PickLeap(World world)
    {
        var from = _pos[0];
        float total = 0;
        bool found = false;
        foreach (var s in world.Segments)
        {
            if (s.Side == Side.Bottom || s.Tight || s.Length < _radius * 6) continue;
            if (s.Owner == _owner && s.Side == _side) continue;
            if (s.Owner < 0 && (s.Side != Side.Top || _side == Side.Top)) continue;

            for (int k = 0; k < 6; k++)
            {
                float margin = _radius * 2, t = Range(s.A + margin, s.B - margin);
                var surface = OnSide(s.Horizontal, s.Line, t);
                var aim = surface + World.Normal(s.Side) * _radius;
                var d = aim - from;
                float dist = d.Length();
                if (dist < 90 * _scale || Math.Abs(d.X) > 750 * _scale || -d.Y > 560 * _scale) continue;
                if (s.Side == Side.Left && d.X < 40 || s.Side == Side.Right && d.X > -40) continue;
                // Đang bám cạnh đứng thì chỉ nhảy ra phía ngoài.
                if (_side == Side.Left && d.X > -20 || _side == Side.Right && d.X < 20) continue;

                float rise = -d.Y, room = from.Y - world.CeilingAt(from) - _radius * 1.5f;
                float apex = Math.Min(Math.Max(rise, 0) + Range(45, 100) * _scale, room);
                if (apex < rise + 8 * _scale || apex < 8 * _scale || !ClearPath(world, from, aim, apex, s.Owner)) continue;

                float weight = (s.Owner > 0 ? 3f : 1f) * (s.Side == Side.Top ? 1.5f : 1f);
                total += weight;
                if (!Chance(weight / total)) continue;

                found = true;
                world.TryGet(s.Owner, out var solid);
                bool right = surface.X - solid.Box.L > solid.Box.R - surface.X;
                bool bottom = surface.Y - solid.Box.T > solid.Box.B - surface.Y;
                var a = new Anchor(s.Owner, right, bottom, default, World.Normal(s.Side), 0, 0);
                _leapTarget = a with { Offset = surface - Corner(solid.Box, a) };
                _leapSide = s.Side;
                _leapApex = apex;
            }
        }
        return found;
    }

    /// <summary>Đường bay không được cắt qua cửa sổ đang đứng hay cửa sổ đích, vì chúng là vật rắn.</summary>
    bool ClearPath(World world, Vector2 from, Vector2 aim, float apex, long target)
    {
        var (v, duration) = Ballistic(from, aim, apex);
        for (int k = 1; k < 24; k++)
        {
            float t = duration * k / 24;
            var p = from + v * t + new Vector2(0, 0.5f * _gravity * t * t);
            if (world.TryGet(_owner, out var a) && !a.IsScreen && a.Box.Contains(p)) return false;
            if (world.TryGet(target, out var b) && !b.IsScreen && b.Box.Contains(p, k < 20 ? -_radius * 0.8f : 0)) return false;
        }
        return true;
    }

    (Vector2 Velocity, float Duration) Ballistic(Vector2 from, Vector2 aim, float apex)
    {
        float up = MathF.Sqrt(2 * _gravity * apex);
        float duration = up / _gravity + MathF.Sqrt(2 * (apex - (from.Y - aim.Y)) / _gravity);
        return (new Vector2((aim.X - from.X) / duration, -up), duration);
    }

    void Launch(World world)
    {
        if (!Holds(_leapTarget, world)) return;
        var from = _pos[0];
        var aim = Center(_leapTarget, _radius, world);
        var (velocity, duration) = Ballistic(from, aim, Math.Max(_leapApex, from.Y - aim.Y + 4));

        StartFalling();
        _leapFrom = from;
        _leapAim = aim;
        _leapVel = velocity;
        _leapDuration = duration;
        _leapT = 0;
        // Cả thân được đẩy đi một phần, phần đuôi trễ hơn đầu.
        for (int i = 0; i < Count; i++) _vel[i] = _leapVel * (0.85f - 0.45f * i / Count);
        Mode = Mode.Leaping;
    }

    void Leap(float h, World world)
    {
        _leapT = Math.Min(_leapT + h, _leapDuration);
        bool alive = Holds(_leapTarget, world);
        // Cửa sổ đích có thể đang di chuyển: chỉnh dần quỹ đạo theo nó.
        var drift = alive ? Center(_leapTarget, _radius, world) - _leapAim : default;
        if (drift.Length() > 250 * _scale) alive = false;
        if (!alive)
        {
            var v = _leapVel + new Vector2(0, _gravity * _leapT);
            StartFalling();
            _vel[0] = v;
            return;
        }

        float k = _leapT / _leapDuration;
        _pos[0] = _leapFrom + _leapVel * _leapT + new Vector2(0, 0.5f * _gravity * _leapT * _leapT) + drift * k * k;
        world.Confine(ref _pos[0], RadiusAt(0));
        if (_leapT < _leapDuration) return;

        int dir = _leapSide == Side.Top ? (_leapVel.X >= 0 ? 1 : -1) : (Chance(0.8f) ? -1 : 1);
        Attach(world, _leapTarget.Owner, _leapSide, Surface(_leapTarget, world), dir);
    }

    void TryLand(float h, World world)
    {
        _fallTime += h;
        long owner = _contact[0];
        if (owner != 0 && _ghost <= 0)
        {
            var surface = _pos[0] + new Vector2(0, RadiusAt(0));
            if (world.Find(owner, Side.Top, surface.X, 6, out var seg))
            {
                // Còn đang lao nhanh thì trượt trên mặt cho chậm lại đã; bám ngay sẽ giật cả thân.
                float drift = 0;
                foreach (var v in _vel) drift += v.X / Count;
                if (Math.Max(Math.Abs(_vel[0].X), Math.Abs(drift)) > 260 * _scale) return;

                int dir = _pos[0].X >= _pos[2].X ? 1 : -1;
                Attach(world, owner, Side.Top, new Vector2(Math.Clamp(surface.X, seg.A, seg.B), seg.Line), dir);
                return;
            }
        }
        // Nằm rối trên mặt phẳng, đầu gác lên thân: cho đầu tìm xuống mặt gần nhất để bò tiếp.
        if (_fallTime > 1 && _vel[0].Length() < 60 * _scale)
            foreach (var s in world.Segments)
            {
                float gap = s.Line - _pos[0].Y - RadiusAt(0);
                if (s.Side != Side.Top || s.Tight || _home && s.Owner > 0 || _pos[0].X < s.A || _pos[0].X > s.B || gap < -2 || gap > _radius * 5) continue;
                Attach(world, s.Owner, Side.Top, new Vector2(_pos[0].X, s.Line), _pos[0].X >= _pos[2].X ? 1 : -1);
                return;
            }
        // Thân vắt ngang một cửa sổ, đầu lơ lửng mãi không chạm đâu: cho tuột xuống.
        if (_fallTime > 1.5f) { _ghost = 0.5f; _fallTime = 0; }
    }

    // ------------------------------------------------------------------ vật lý của sợi dây thân

    bool Pinned(int i) => i < _anchored || i == 0 && Mode == Mode.Leaping || Mode == Mode.Held && i == _heldNode;

    void SolveBody(float h, World world)
    {
        if (_anchored == Count)
        {
            (_still, _framed) = (Restless, false); // dáng nằm ghi từ trước không còn đúng nữa
            UpdateVelocities(h);
            return;
        }

        bool stuffed = Stuffed();
        Array.Clear(_lax);
        bool slither = Mode == Mode.Crawling && Skin == Skin.Snake, buried = slither && Buried(world);
        if (buried)
        {
            slither = _framed = false; // để phần đầu lôi đoạn đó ra khỏi khung
            _still = Restless;
        }
        if (slither)
        {
            _folded = stuffed && Folded();
            if (_still >= 1 && !_folded)
            {
                SlideAlong();
                for (int i = _anchored; i < Count; i++) { _prev[i] = _pos[i]; Collide(i, world); }
                for (int i = Math.Max(1, _anchored); i < Count; i++) Follow(i, i - 1, 1.15f * _spacing, world);
                for (int i = _anchored; i < Count; i++) _prev[i] = _pos[i];
                UpdateVelocities(h);
                return;
            }
            _framed = false;
            Slither();
        }
        if (slither ? _folded : buried && stuffed) Unfold(h, buried);
        bool held = Mode == Mode.Held;
        if (held) Strain(h, world);
        else if (Mode == Mode.Falling) _firm = Math.Max(0, _firm - h / 0.3f);
        else _firm = 0;
        float drag = MathF.Exp(-h * (held ? 1.6f + 2 * (1 - _panic) : !slither ? 0.6f : stuffed ? 8 : 3));
        for (int i = _anchored; i < Count; i++)
        {
            if (Pinned(i)) continue;
            _vel[i].Y += _gravity * h;
            if (_loft > 0) Loft(i, h);
            _vel[i] *= drag;
            _pos[i] += _vel[i] * h;
        }
        if (held) Heave(h, world);
        if (_firm > 0) Flex(h);

        Array.Clear(_bump);
        _soft = Math.Max(0, _soft - h / 1.2f);
        float firm = 1 - _soft, kink = 1.6f + 0.33f * _firm * Math.Min(1, Config.HeldFirm);
        int first = Math.Max(0, _anchored - 1);
        for (int iter = 0; iter < 12; iter++)
        {
            for (int i = first; i < Count - 1; i++) Link(i, i + 1, _spacing * 0.85f * firm, _spacing);
            for (int i = first; i < Count - 2; i++) if (!_lax[i + 1]) Link(i, i + 2, _spacing * kink * firm, float.MaxValue);
            if (stuffed) Stiffen(firm);
            for (int i = _anchored; i < Count; i++) if (!Pinned(i)) Collide(i, world);
        }
        if (Mode is Mode.Held or Mode.Leaping)
        {
            // Vung nhanh thì các vòng lặp trên không kịp kéo cả thân theo: siết lại từ chỗ nắm ra hai đầu, để thân không giãn như dây thun.
            int lead = Mode == Mode.Held ? _heldNode : 0;
            float slack = _spacing * (Mode == Mode.Held ? 1.02f : 1.5f);
            for (int i = lead + 1; i < Count; i++) Follow(i, i - 1, slack, world);
            for (int i = lead - 1; i >= 0; i--) Follow(i, i + 1, slack, world);
        }

        else if (_loft > 0) for (int i = Math.Max(1, _anchored); i < Count; i++) Follow(i, i - 1, 1.25f * _spacing, world); // tự nhấc mình lên cũng không được giãn ra

        if (slither) CalmDown(h, stuffed, world);
        UpdateVelocities(h);
        if (slither && _still > 0) for (int i = _anchored; i < Count; i++) _vel[i] *= 1 - _still * _still;
        for (int i = _anchored; i < Count; i++)
            if (_contact[i] != 0 && !Pinned(i)) _vel[i].X *= MathF.Exp(-h * 14); // ma sát
    }

    /// <summary>
    /// Phần thân chưa bám trườn theo chính dáng nó đang nằm: đốt sau đi đúng chỗ đốt trước vừa đi, như rắn thật bò ra khỏi vòng cuộn.
    /// Không có bước này thì cái đầu lôi cả búi đi như kéo dây thừng, vòng xoắn cứ giật theo từng đốt.
    /// Quãng trườn không tính vào vận tốc, nên phần vật lý phía sau chỉ còn lo rơi và va chạm.
    /// </summary>
    void Slither()
    {
        float t = Math.Min(1, _crept / _spacing);
        if (t <= 0) return;
        for (int i = Math.Max(1, _anchored); i < Count; i++)
        {
            Vector2 at = _prev[i], ahead = _prev[i - 1], back = i + 1 < Count ? _prev[i + 1] : at * 2 - ahead, far = i > 1 ? _prev[i - 2] : ahead * 2 - at;
            _pos[i] = at - t / 6 * (2 * back + 3 * at - 6 * ahead + far) + 0.5f * t * t * (ahead - 2 * at + back);
            if (_contact[i] != 0) _pos[i].Y += (RadiusAt(i - 1) - RadiusAt(i)) * t; // về phía đuôi thân mảnh dần, vẫn phải áp sát mặt
        }
        for (int i = Math.Max(1, _anchored); i < Count; i++) _prev[i] = _pos[i];
    }

    /// <summary>Cửa sổ con rắn đang bám vừa bị kéo trùm lên một đoạn thân: đoạn đó đang nằm lọt trong khung.</summary>
    bool Buried(World world)
    {
        for (int i = _anchored; i < Count; i++)
        {
            if (_owner > 0 && world.TryGet(_owner, out var s) && s.Box.Contains(_pos[i])) return true;
            if (_contact[i] <= 0 || _contact[i] == _owner || !world.TryGet(_contact[i], out s)) continue;
            for (int j = _anchored; j < Count; j++) if (s.Box.Contains(_pos[j])) return true;
        }
        return false;
    }

    Vector2[] _frame = []; // dáng thân lúc vừa nằm yên
    float[] _rest = [];      // bề dày của đốt đang áp mặt ở chỗ đó; 0 là không áp mặt
    float[] _sink = [];      // chỗ đó phải hạ xuống bao nhiêu
    float _slid;                                    // từ lúc đó tới giờ đã trườn được mấy đốt
    bool _framed;

    /// <summary>Thân đã nằm yên: các đốt trượt đúng theo dáng đã ghi lại, không cộng dồn sai số nên thân không giãn dần ra.</summary>
    void SlideAlong()
    {
        if (!_framed)
        {
            _framed = true;
            _slid = 0;
            for (int i = 0; i < Count; i++)
            {
                _frame[i] = _prev[i];
                _rest[i] = _contact[i] != 0 || i < _anchored && AnchorAt(_head - _along[i]).Normal.Y < -0.7f ? RadiusAt(i) : 0;
            }
        }
        _slid += _crept / _spacing;
        // Khúc dày đi qua rồi thì khúc mảnh hơn phía sau phải hạ xuống cho áp sát mặt; đoạn vắt ở trên hạ theo hai đầu của nó.
        int last = -1;
        for (int k = 0; k < Count; k++)
        {
            if (_rest[k] <= 0) continue;
            float node = Math.Min(k + _slid, Count - 1);
            _sink[k] = _rest[k] - RadiusAt(node);
            for (int j = last + 1; j < k; j++) _sink[j] = last < 0 ? _sink[k] : _sink[last] + (_sink[k] - _sink[last]) * (j - last) / (k - last);
            last = k;
        }
        for (int j = last + 1; j < Count; j++) _sink[j] = last < 0 ? 0 : _sink[last];
        for (int i = _anchored; i < Count; i++)
        {
            float at = Math.Max(0, i - _slid);
            int k = Math.Min((int)at, Count - 2);
            float t = at - k, u = 1 - t;
            Vector2 b = _frame[k], c = _frame[k + 1], a = k > 0 ? _frame[k - 1] : b * 2 - c, d = k + 2 < Count ? _frame[k + 2] : c * 2 - b;
            _pos[i] = 0.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
            _pos[i].Y += _sink[k] * u + _sink[k + 1] * t;
        }
    }

    /// <summary>Thân rơi xuống, hết đung đưa rồi thì ghì dần cho yên hẳn, để các vòng xoắn không rung trong lúc trườn qua.</summary>
    void CalmDown(float h, bool stuffed, World world)
    {
        float most = 0, sum = 0, cap = stuffed && _unfolding > 0 ? 1.4f * Brisk * h : float.MaxValue;
        for (int i = _anchored; i < Count; i++)
        {
            var d = _pos[i] - _prev[i];
            if (d.Length() > cap) _pos[i] = _prev[i] + d * (cap / d.Length()); // vòng thắt tuột ra thì tuột từ từ, không bật một phát
            float v = Vector2.Distance(_pos[i], _prev[i]) / h;
            most = Math.Max(most, v);
            sum += v;
        }
        if (cap < float.MaxValue) for (int i = Math.Max(1, _anchored); i < Count; i++) Follow(i, i - 1, 1.15f * _spacing, world);
        float slow = 60 * _scale * MathF.Sqrt(_size);
        bool calm = _ghost <= 0 && sum < slow * (Count - _anchored) && most < 5 * slow && !_folded;
        _still = Math.Clamp(_still + (calm ? h / 0.35f : -h / 0.15f), Restless, 1);
        if (_still < 1) return;
        for (int i = Math.Max(1, _anchored); i < Count; i++)
            if (Vector2.Distance(_pos[i], _pos[i - 1]) > 1.15f * _spacing) { _still = 0.95f; return; } // đang bị kéo căng thì chưa ghi lại dáng này
    }

    /// <summary>Chỗ bụng phình có đang bị gập đôi hoặc nằm ngược không. Gỡ ra hẳn rồi mới thôi, để không gỡ rồi gập lại liên tục.</summary>
    bool Folded()
    {
        if (_unfolding > UnfoldTime || _home || _side != Side.Top) return false; // gỡ mãi không ra thì thôi, để nó trườn ra dần
        float back = _anchored < 3 ? 0 : MathF.Sign(_pos[_anchored - 1].X - _pos[Math.Max(0, _anchored - 5)].X), open = _folded ? 1.5f : 1.1f;
        for (int i = Math.Max(3, _anchored - 3); i < Count - 3; i++)
        {
            if (_stuffed[i] < 0.5f * _radius) continue;
            int k = Math.Min(Math.Min(i, Count - 1 - i), (int)MathF.Ceiling((_stuffed[i] + _radius) / _spacing));
            var d = _pos[i + k] - _pos[i - k];
            if (d.Length() < open * k * _spacing || d.X * back < 0) return true;
        }
        return false;
    }

    const float UnfoldTime = 2.5f;
    float Brisk => 170 * _scale * MathF.Sqrt(_size); // gỡ rối vừa đủ nhanh, không hất tung cái đuôi lên

    float[] _stuffed = [];
    bool[] _lax = []; // đốt được phép gập hẳn lại trong lúc gỡ rối

    /// <summary>Đo xem khúc nào đang có mồi bên trong.</summary>
    bool Stuffed()
    {
        bool any = false;
        for (int i = 0; i < Count; i++) any |= (_stuffed[i] = SwellAt(i)) > 0.25f * _radius;
        return any;
    }

    /// <summary>Bụng nặng mà thân còn rối sau lưng cái đầu đang bò thì đẩy phần rối duỗi ra phía sau, để chỗ phình khỏi bị kéo lê trong tư thế gập đôi.</summary>
    void Unfold(float h, bool buried)
    {
        if (Mode != Mode.Crawling || _side != Side.Top || _anchored < 3 || _home || !buried && _unfolding > UnfoldTime) return;
        // Đang lọt trong khung cửa sổ thì gỡ hết sức, tới khi ra khỏi khung mới thôi.
        float brisk = buried ? float.MaxValue : Brisk, lift = buried ? float.MaxValue : 4 * _radius;
        if (!buried) _unfolding += h;
        int root = _anchored - 1;
        float back = MathF.Sign(_pos[root].X - _pos[Math.Max(0, root - 4)].X);
        for (int i = _anchored; i < Count; i++)
        {
            float late = 0.8f * (i - root) - (_pos[i].X - _pos[root].X) * back / _spacing; // còn thiếu mấy đốt nữa mới duỗi hết
            if (late <= 0) continue;
            if (_vel[i].X * back < brisk) _vel[i].X += back * _gravity * 1.6f * Math.Min(1, late / 3) * h;
            // Khúc đang nằm ngược thì nhấc lên cho nó lật qua, không thì ba lớp đè nhau khoá cứng lại.
            float turned = (_pos[Math.Max(0, i - 2)].X - _pos[Math.Min(Count - 1, i + 2)].X) * back / (4 * _spacing);
            if (turned <= 0) continue;
            if (_vel[i].Y > -brisk && _pos[root].Y - _pos[i].Y < lift) _vel[i].Y -= _gravity * 2.2f * Math.Min(1, turned * 2) * h;
            _lax[i] = _stuffed[i] < 0.5f * _radius; // vòng thắt nút chỉ tuột ra được khi có chỗ chịu gập hẳn
        }
    }

    /// <summary>Khúc đang có mồi thì cứng lại: càng phình càng khó gập, nên hai nửa của chỗ phình không gập đè lên nhau.</summary>
    void Stiffen(float firm)
    {
        for (int i = Math.Max(1, _anchored - 2); i < Count - 1; i++)
        {
            float swell = _stuffed[i];
            if (swell <= 0.25f * _radius) continue;
            float hard = Math.Min(1, swell / _radius) * firm;
            int most = Math.Min(Math.Min(i, Count - 1 - i), (int)MathF.Ceiling((swell + _radius) / _spacing) + 1);
            for (int k = 2; k <= most; k++) Link(i - k, i + k, 2 * k * _spacing * 0.82f * hard, float.MaxValue);
        }
    }

    void Follow(int i, int lead, float slack, World world)
    {
        var d = _pos[i] - _pos[lead];
        float len = d.Length();
        if (len <= slack) return;
        _pos[i] = _pos[lead] + d * (slack / len);
        world.Confine(ref _pos[i], RadiusAt(i));
    }

    void UpdateVelocities(float h)
    {
        float max = MaxSpeed * _scale;
        for (int i = 0; i < Count; i++)
        {
            var v = (_pos[i] - _prev[i]) / h;
            float len = v.Length();
            if (len > max) v *= max / len;
            Knock(i);
            // Đập mạnh vào cạnh thì dội lại một phần.
            float into = Vector2.Dot(_vel[i], _bump[i]);
            if (into < -120 * _scale) v -= _bump[i] * into * 0.3f;
            _bump[i] = default;
            _vel[i] = v;
        }
    }

    Vector2[] _wall = [];   // hướng đẩy ra của mặt mà đốt vừa đụng, trong bước này
    float[] _touched = [];    // lúc gần nhất đốt đó còn đụng mặt nào
    float _knock, _knockAge, _loose, _hush;
    bool _leapt;

    /// <summary>
    /// Cú đập vừa rồi mạnh cỡ nào, 0..1; 0 là không có. Đầu với thân thường đụng cách nhau vài khung hình,
    /// nên chờ một chút rồi mới báo, lấy cú mạnh nhất.
    /// </summary>
    public float TakeKnock()
    {
        if (_knockAge < 0.04f) return 0;
        float knock = _knock;
        _knock = _knockAge = 0;
        return knock;
    }

    void ListenKnock(float dt)
    {
        if (_knock > 0) _knockAge += dt;
        // Tự nhảy thì mỗi cú nhảy kêu một tiếng; bò và trườn bình thường thì im, không thì kêu suốt ngày.
        _leapt = Mode == Mode.Leaping && (_leapt || _knock > 0);
        // Vừa ăn xong hay vừa dậy thì vòng cuộn bung ra tại chỗ, cũng không phải va đập.
        _hush = Mode == Mode.Held ? 0 : _hush - dt;
        _loose = _hush > 0 ? 0 : Mode is Mode.Falling or Mode.Held ? 1.5f : _loose - dt;
    }

    void Knock(int i)
    {
        if (_wall[i] == default) return;
        float into = -Vector2.Dot(_vel[i], _wall[i]) / _scale;
        _wall[i] = default;
        // Khúc đuôi mảnh thì nhẹ nên đập cũng khẽ hơn.
        if (_time - _touched[i] > 0.2f && into > SoftHit && _hush <= 0 && (_loose > 0 || Mode == Mode.Leaping && !_leapt)) _knock = Math.Max(_knock, Math.Clamp((into - SoftHit) / (HardHit - SoftHit), 0.02f, 1) * Math.Min(1, 0.3f + 0.7f * RadiusAt(i) / _radius));
        _touched[i] = _time;
    }
    const float SoftHit = 350, HardHit = 2600; // pixel mỗi giây: chậm hơn thì không nghe gì, từ mức sau thì to hết cỡ

    void Link(int a, int b, float min, float max)
    {
        bool fixA = Pinned(a), fixB = Pinned(b);
        if (fixA && fixB) return;
        var d = _pos[b] - _pos[a];
        float len = d.Length();
        if (len < 1e-4f) { d = new Vector2(0.01f, 1); len = d.Length(); }
        float want = Math.Clamp(len, min, max);
        if (want == len) return;
        var fix = d * ((len - want) / len);
        if (fixA) _pos[b] -= fix;
        else if (fixB) _pos[a] += fix;
        else { _pos[a] += fix * 0.5f; _pos[b] -= fix * 0.5f; }
    }

    void Collide(int i, World world)
    {
        float r = RadiusAt(i);
        long contact = 0;
        // Đốt bị phần thân phía trước kéo quá căng thì tuột khỏi cạnh, để thân không bị giãn hay mắc kẹt.
        bool taut = i > 0 && Vector2.DistanceSquared(_prev[i], _prev[i - 1]) > _spacing * _spacing * 2.6f;
        if (_ghost <= 0 && !taut && Mode != Mode.Held && !(_home && Mode != Mode.Leaping))
            foreach (var s in world.Solids)
            {
                // Đang bay thì chỉ va vào cửa sổ đích, còn các cửa sổ khác bay ngang phía trước.
                if (s.IsScreen || Mode == Mode.Leaping && s.Id != _leapTarget.Owner || _passing.Contains(s.Id)) continue;
                if (HitWindow(ref _pos[i], _prev[i], r, s, world, out var n))
                {
                    if (n.Y < -0.7f) contact = s.Id;
                    else _bump[i] = n;
                    _wall[i] = n;
                }
            }

        var free = _pos[i];
        bool floor = world.Confine(ref _pos[i], r);
        if (_pos[i].Y > free.Y) _bump[i] = new Vector2(0, 1); // đập mép trên màn hình
        if (_pos[i] != free) _wall[i] = Vector2.Normalize(_pos[i] - free);
        if (floor)
            foreach (var s in world.Segments)
                if (s.Owner < 0 && s.Side == Side.Top && _pos[i].X >= s.A && _pos[i].X <= s.B
                    && Math.Abs(_pos[i].Y + r - s.Line) < 2) { contact = s.Owner; break; }
        _contact[i] = contact != 0 ? contact : StillTouching(i, r, world);
    }

    /// <summary>
    /// Đẩy một đốt tròn ra khỏi viền ngoài cửa sổ. Đốt vốn đã nằm phía trong khung thì coi như ở trước cửa sổ, bỏ qua.
    /// </summary>
    static bool HitWindow(ref Vector2 p, Vector2 prev, float r, in Solid s, World world, out Vector2 normal)
    {
        var b = s.Box;
        normal = default;
        if (p.X <= b.L - r || p.X >= b.R + r || p.Y <= b.T - r || p.Y >= b.B + r || b.Contains(prev)) return false;

        Vector2 edge;
        if (b.Contains(p))
        {
            // Tâm đã lọt qua viền: đẩy ngược về phía nó đi vào.
            float best = float.MaxValue;
            edge = p;
            if (prev.X <= b.L && p.X - b.L < best) { best = p.X - b.L; edge = new(b.L, p.Y); normal = new(-1, 0); }
            if (prev.X >= b.R && b.R - p.X < best) { best = b.R - p.X; edge = new(b.R, p.Y); normal = new(1, 0); }
            if (prev.Y <= b.T && p.Y - b.T < best) { best = p.Y - b.T; edge = new(p.X, b.T); normal = new(0, -1); }
            if (prev.Y >= b.B && b.B - p.Y < best) { edge = new(p.X, b.B); normal = new(0, 1); }
        }
        else
        {
            edge = new Vector2(Math.Clamp(p.X, b.L, b.R), Math.Clamp(p.Y, b.T, b.B));
            var d = p - edge;
            float len = d.Length();
            if (len >= r || len < 1e-3f) return false;
            normal = d / len;
        }
        if (normal == default || !world.IsExposed(s.Id, edge)) return false; // chỗ này đang bị cửa sổ khác che
        p = edge + normal * r;
        return true;
    }
    /// <summary>Đốt đang nằm sát trên mặt (không bị đẩy ra ở vòng lặp này) vẫn tính là tiếp xúc.</summary>
    long StillTouching(int i, float r, World world)
    {
        if (_contact[i] == 0) return 0;
        return world.Find(_contact[i], Side.Top, _pos[i].X, 0, out var s) && Math.Abs(_pos[i].Y + r - s.Line) < 1.5f
            ? _contact[i] : 0;
    }
}
