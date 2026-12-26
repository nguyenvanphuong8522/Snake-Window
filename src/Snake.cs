using System.Numerics;

namespace SnakePet;

public enum Mode
{
    Crawling, // đầu đang bám một bề mặt và bò
    Falling,  // rơi tự do
    Leaping,  // đầu bay theo quỹ đạo tới chỗ đáp
    Held,     // đang bị chuột nắm
}

/// <summary>
/// Mô phỏng con rắn. Khi bò, đầu để lại một "vệt" các điểm bám gắn vào cửa sổ, thân đi đúng theo vệt đó.
/// Phần thân không có chỗ bám là một sợi dây vật lý chịu trọng lực.
/// </summary>
public sealed class Snake
{
    public const int Count = 41;
    public const float Neck = 0.6f;       // cổ rắn, so với bán kính chỗ to nhất
    public const float WormSegment = 3.4f; // số đốt mô phỏng trong một khoang thân sâu
    const float TrailStep = 2f;

    /// <summary>Điểm bám, lưu theo góc gần nhất của cửa sổ để đi theo khi cửa sổ di chuyển hay đổi cỡ.</summary>
    readonly record struct Anchor(long Owner, bool Right, bool Bottom, Vector2 Offset, Vector2 Normal, float Lift);

    // Thông số theo pixel, đã nhân với tỉ lệ màn hình.
    readonly float _scale, _gravity;
    float _size, _wantSize, _spacing, _radius, _crawlSpeed, _waveLength; // thay đổi khi con vật lớn lên
    readonly Random _rng;

    readonly Vector2[] _pos = new Vector2[Count], _prev = new Vector2[Count], _vel = new Vector2[Count];
    readonly Vector2[] _blend = new Vector2[Count]; // sai lệch còn lại khi vừa chuyển từ rơi sang bám
    readonly float[] _roll = new float[Count];      // lưng quay về phía nào của thân: -1 hoặc 1, 0 là đang lật
    readonly Vector2[] _bump = new Vector2[Count]; // hướng dội ra khi vừa đập vào cạnh bên, đáy cửa sổ hoặc mép trên màn hình
    readonly long[] _contact = new long[Count];     // khối mà đốt thân đang nằm lên
    readonly Dictionary<long, Box> _lastBoxes = new();

    // Vệt bò
    readonly List<Anchor> _trail = new();
    double _trailBase;   // quãng đường ứng với _trail[0]
    double _gripStart;   // thân chỉ bám được từ quãng đường này trở đi
    double _head;        // quãng đường của đầu
    int _anchored;       // số đốt đang bám, tính từ đầu

    // Trạng thái ở cuối vệt, dùng để bò tiếp
    long _owner;
    Side _side;
    int _dir = 1;
    float _lift, _liftHold;
    bool _bridging;

    float _speed, _pause, _nextPause, _nextLeap, _crouch, _fallTime, _ghost, _time;


    // Cú nhảy
    Vector2 _leapFrom, _leapVel, _leapAim;
    float _leapT, _leapDuration, _leapApex;
    Anchor _leapTarget;
    Side _leapSide;

    int _heldNode;
    Vector2 _heldAt;

    public Mode Mode { get; private set; } = Mode.Falling;
    public ReadOnlySpan<Vector2> Nodes => _pos;
    public ReadOnlySpan<float> Rolls => _roll;
    public Skin Skin { get; }
    public float Scale => _scale;               // tỉ lệ của màn hình
    public float BodyScale => _scale * _size;    // tỉ lệ của thân, gồm cả mức lớn
    public float Radius => _radius;
    public float Spacing => _spacing;
    public float Time => _time;
    public bool Paused => Mode == Mode.Crawling && _pause > 0;

    /// <summary>Đứng yên hoàn toàn, có thể giảm nhịp vẽ.</summary>
    public bool Resting => Paused && _speed < 1 && _anchored == Count && _pause > 0.1f;

    public Snake(float scale, Vector2 start, Skin skin, float size, int? seed = null)
    {
        Skin = skin;
        _scale = scale;
        SetSize(size);
        _gravity = 2200 * scale;
        _rng = seed is int s ? new Random(s) : new Random();
        Drop(start);
    }

    void SetSize(float size)
    {
        bool worm = Skin == Skin.Worm;
        _size = _wantSize = size;
        _spacing = (worm ? 5.6f : 9) * BodyScale;
        _radius = (worm ? 7.6f : 6.5f) * BodyScale;
        _waveLength = (worm ? 66 : 108) * BodyScale;
        _crawlSpeed = (worm ? 65 : 95) * _scale * MathF.Sqrt(size); // con bé bò chậm hơn
    }

    /// <summary>Đặt kích thước cần đạt tới; thân sẽ lớn dần lên trong lúc bò.</summary>
    public void Grow(float size) => _wantSize = size;

    void ApplyGrowth()
    {
        if (_wantSize < _size * 1.001f || Mode == Mode.Leaping) return;
        float want = _wantSize, next = Math.Min(want, _size * 1.002f);
        if (Mode == Mode.Crawling)
        {
            // Đợi cả thân đã bám và vệt bò phía sau còn đủ dài cho cái đuôi mới.
            if (_anchored < Count || _head - Count * _spacing * 1.01 < _gripStart) return;
            // Dời gốc quãng đường về gần đầu, để đổi bước sóng không làm thân giật.
            double shift = Math.Floor(_head / _waveLength) * _waveLength;
            _head -= shift;
            _trailBase -= shift;
            _gripStart -= shift;
        }
        SetSize(next);
        _wantSize = want;
    }

    /// <summary>Con non có đầu to hơn so với thân.</summary>
    public float HeadScale => 1 + 0.4f * Math.Clamp((1 - _size) / 0.55f, 0, 1);

    /// <summary>Bán kính của đốt thứ i: đầu to, cổ thắt lại, bụng phình rồi thon dài về đuôi. i có thể lẻ.</summary>
    public float RadiusAt(float i)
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
        var next = new Snake(_scale, _pos[0], skin, size);
        for (int i = 0; i < Count; i++)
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
        HitTest(at, out _heldNode);
        _heldAt = at;
        StartFalling();
        Mode = Mode.Held;
    }

    public void MoveHeld(Vector2 at) => _heldAt = at;

    public void Release()
    {
        if (Mode != Mode.Held) return;
        StartFalling();
    }

    float Range(float a, float b) => a + (float)_rng.NextDouble() * (b - a);
    bool Chance(float p) => _rng.NextDouble() < p;

    void StartFalling()
    {
        Mode = Mode.Falling;
        _anchored = 0;
        _trail.Clear();
        _fallTime = 0;
        _speed = 0;
        _crouch = 0;
        Array.Clear(_blend);
        Array.Clear(_contact);
    }

    // ------------------------------------------------------------------ vòng lặp chính

    public void Step(float dt, World world)
    {
        if (dt <= 0 || world.Screens.Count == 0) return;
        dt = Math.Min(dt, 0.05f);
        _time += dt;
        ApplyGrowth();

        FollowWindows(dt, world);

        int n = Math.Max(1, (int)MathF.Ceiling(dt * 240));
        float h = dt / n;
        for (int i = 0; i < n; i++) Substep(h, world);

        UpdateRoll(dt);
        TrimTrail();
    }

    /// <summary>Lưng luôn quay ra xa mặt đang bám; phần đang rơi thì giữ nguyên theo khúc phía trước.</summary>
    void UpdateRoll(float dt)
    {
        float rate = Math.Min(1, dt * 12);
        for (int i = 0; i < Count; i++)
        {
            var forward = _pos[Math.Max(0, i - 1)] - _pos[Math.Min(Count - 1, i + 1)];
            Vector2 up;
            if (i < _anchored) up = AnchorAt(_head - i * _spacing).Normal;
            else if (_contact[i] != 0) up = new Vector2(0, -1);
            else
            {
                if (i > 0) _roll[i] += (_roll[i - 1] - _roll[i]) * rate;
                else _roll[0] += ((_roll[0] < 0 ? -1 : 1) - _roll[0]) * rate;
                continue;
            }
            float side = forward.X * up.Y - forward.Y * up.X;
            if (Math.Abs(side) < forward.Length() * 0.3f) continue; // thân gần vuông góc với mặt: chưa rõ phía
            _roll[i] += (Math.Sign(side) - _roll[i]) * rate;
        }
    }

    /// <summary>Xử lý việc cửa sổ di chuyển, đóng lại hoặc bị che từ khung hình trước.</summary>
    void FollowWindows(float dt, World world)
    {
        // Đốt thân đang nằm trên cửa sổ nào thì đi theo cửa sổ đó.
        for (int i = _anchored; i < Count; i++)
        {
            if (_contact[i] <= 0) continue;
            if (world.TryGet(_contact[i], out var s) && _lastBoxes.TryGetValue(_contact[i], out var old))
            {
                var d = new Vector2(s.Box.L - old.L, s.Box.T - old.T);
                if (d.Length() < 90) _pos[i] += d;
            }
        }
        PushByWindows(world);

        if (Mode == Mode.Crawling)
        {
            // Đầu mất chỗ bám, hoặc cửa sổ bị giật quá mạnh: rơi.
            var a = AnchorAt(_head);
            bool shaken = false;
            if (a.Owner > 0 && world.TryGet(a.Owner, out var s) && _lastBoxes.TryGetValue(a.Owner, out var old))
                shaken = (Corner(s.Box, a) - Corner(old, a)).Length() > Math.Max(90, 5000 * dt);
            if (shaken || !Holds(a, world))
            {
                StartFalling();
                _ghost = 0;
            }
            else CheckGrip(world);
        }

        _lastBoxes.Clear();
        foreach (var seg in world.Segments)
            if (seg.Owner > 0 && world.TryGet(seg.Owner, out var s)) _lastBoxes[seg.Owner] = s.Box;
    }

    /// <summary>Cửa sổ bị kéo quét vào phần thân đang ở ngoài nó thì đẩy thân đi theo.</summary>
    void PushByWindows(World world)
    {
        if (Mode is Mode.Held or Mode.Leaping) return;
        foreach (var s in world.Solids)
        {
            if (s.IsScreen || !_lastBoxes.TryGetValue(s.Id, out var old) || old == s.Box) continue;
            var d = new Vector2(s.Box.L - old.L, s.Box.T - old.T);
            if (d.Length() >= 90) continue;
            for (int i = _anchored; i < Count; i++)
                if (_contact[i] != s.Id && s.Box.Contains(_pos[i]) && !old.Contains(_pos[i])) _pos[i] += d;
        }
    }

    /// <summary>Chỗ bám giữa thân biến mất hoặc bị kéo xa thì từ đó trở xuống đuôi buông ra.</summary>
    void CheckGrip(World world)
    {
        int at = Math.Clamp((int)((_head - _trailBase) / TrailStep), 0, _trail.Count - 1);
        // Đoạn đã vạch sẵn phía trước đầu cũng phải còn nguyên.
        for (int k = at + 1; k < _trail.Count; k++)
            if (!Holds(_trail[k], world)) { StartFalling(); return; }

        int lowest = Math.Max(0, (int)Math.Ceiling((_gripStart - _trailBase) / TrailStep));
        var last = Center(_trail[at], _radius, world);
        for (int k = at - 1; k >= lowest; k--)
        {
            var p = Center(_trail[k], _radius, world);
            if (Holds(_trail[k], world) && Vector2.Distance(p, last) < _spacing * 1.2f) { last = p; continue; }
            _gripStart = _trailBase + (k + 1) * (double)TrailStep;
            _anchored = Math.Min(_anchored, 1 + (int)((_head - _gripStart) / _spacing));
            return;
        }
    }

    void Substep(float h, World world)
    {
        _pos.CopyTo(_prev, 0);
        _ghost = Math.Max(0, _ghost - h);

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

        float target = _pause > 0 || _crouch > 0 ? 0 : _crawlSpeed * (1 + 0.18f * MathF.Sin(_time * 5));
        _speed += (target - _speed) * Math.Min(1, h * 7);
        double next = _head + _speed * h;

        while (_trailBase + (_trail.Count - 1) * TrailStep < next)
        {
            var r = Extend(world);
            if (r == Reach.Ok) continue;
            if (r == Reach.Lost) { StartFalling(); return; }

            // Hết đường: nhảy, buông mình rơi, hoặc quay đầu.
            next = _trailBase + (_trail.Count - 1) * TrailStep;
            bool onFloor = world.TryGet(_owner, out var s) && s.IsScreen && _side == Side.Top;
            if (!onFloor && Chance(0.5f)) { if (!QueueLeap(world)) LetGo(); }
            else TurnBack(world);
            break;
        }
        _head = Math.Max(_head, next);
        if (Mode != Mode.Crawling) return;

        float fade = MathF.Exp(-h / 0.07f);
        for (int i = 0; i < Count; i++)
        {
            if (_head - i * _spacing < _gripStart) { _anchored = i; break; }
            var p = Evaluate(i, world);
            if (i >= _anchored) { _blend[i] = _pos[i] - p; _anchored = i + 1; }
            _blend[i] *= fade;
            _pos[i] = p + _blend[i];
            _contact[i] = 0;
        }
    }

    void Behave(float h, World world)
    {
        if (_crouch > 0)
        {
            _crouch -= h;
            if (_crouch <= 0) Launch(world);
            return;
        }
        if (_pause > 0) { _pause -= h; return; }

        _nextPause -= h;
        _nextLeap -= h;
        if (_nextPause <= 0)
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
        _lift = _liftHold = 0;
        _bridging = false;
        _trail.Clear();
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
        var a = new Anchor(_owner, right, bottom, default, normal, _lift);
        _trail.Add(a with { Offset = surface - Corner(s.Box, a) });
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
        double s = _head - node * _spacing;
        double f = Math.Clamp((s - _trailBase) / TrailStep, 0, _trail.Count - 1);
        int i = Math.Min((int)f, Math.Max(0, _trail.Count - 2));
        int j = Math.Min(i + 1, _trail.Count - 1);

        // Sóng uốn lượn đứng yên so với mặt đường: thân trườn xuyên qua các khúc uốn.
        float lift = RadiusAt(node) + Wave(s);
        var p = Vector2.Lerp(Center(_trail[i], lift, world), Center(_trail[j], lift, world), (float)(f - i));
        world.Confine(ref p, RadiusAt(node)); // khe hẹp sát mép màn hình
        return p;
    }

    float Wave(double s) => (float)(0.5 - 0.5 * Math.Cos(s / _waveLength * Math.Tau)) * _radius * 0.7f;

    static Vector2 Center(in Anchor a, float lift, World world) => Surface(a, world) + a.Normal * (lift + a.Lift);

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

        if (!world.Find(_owner, _side, t, _bridging ? BridgeGap + _radius * 2 : 6, out var seg)) return Reach.Lost;
        if (t >= seg.A && t <= seg.B) _bridging = false;

        // Phần thân bò đè lên chính nó sau khi quay đầu.
        if (_liftHold > 0) _liftHold -= TrailStep;
        else if (_lift > 0) _lift = Math.Max(0, _lift - 0.5f);

        var normal = World.Normal(_side);
        int outward = (int)(normal.X + normal.Y);
        float next = t + _dir * TrailStep;
        float end = _dir > 0 ? seg.B : seg.A;

        // Mặt đứng chắn phía trước: tường, hoặc cạnh của cửa sổ khác.
        // Đầu đang cách mặt bò bao nhiêu thì rẽ sang mặt đứng ở đúng khoảng cách ấy, để không bị giật.
        float clear = RadiusAt(0) + _lift + Wave(_trailBase + _trail.Count * (double)TrailStep);
        if (!_bridging)
            foreach (var w in world.Segments)
            {
                if (w.Horizontal == horizontal) continue;
                var wn = World.Normal(w.Side);
                if ((int)(wn.X + wn.Y) != -_dir) continue;

                float ahead = (w.Line - _dir * clear - t) * _dir;
                bool blocks = Math.Abs(w.Line - end) <= 4 || w.Owner < 0;
                if (ahead > TrailStep || ahead < (blocks ? -clear - 4 : -1.5f)) continue;

                // Khoảng cách từ mặt đang bò tới phần gần nhất và xa nhất của mặt đứng.
                float d1 = (w.A - seg.Line) * outward, d2 = (w.B - seg.Line) * outward;
                float near = Math.Min(d1, d2), far = Math.Max(d1, d2);
                if (near > BridgeGap || far < _radius * 4) continue;
                if (!blocks && !Chance(0.6f)) continue;

                float along = seg.Line + outward * clear;
                _owner = w.Owner;
                _side = w.Side;
                _dir = outward;
                _bridging = near > clear;
                Append(world, horizontal ? new Vector2(w.Line, along) : new Vector2(along, w.Line), wn);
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

        // Góc lồi của cửa sổ: vòng qua góc.
        float realEnd = horizontal ? (_dir > 0 ? solid.Box.R : solid.Box.L) : (_dir > 0 ? solid.Box.B : solid.Box.T);
        if (!solid.IsScreen && Math.Abs(realEnd - end) < 2 && Chance(0.85f))
        {
            var side = horizontal ? (_dir > 0 ? Side.Right : Side.Left) : (_dir > 0 ? Side.Bottom : Side.Top);
            if (world.Find(_owner, side, seg.Line, 3, out var around) && around.Length > _radius * 4)
            {
                var corner = OnSide(horizontal, seg.Line, end);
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
        for (int k = 1; k <= steps; k++)
        {
            float a = MathF.PI * k / steps;
            _lift = baseLift + _radius * (1 - MathF.Cos(a));
            Append(world, OnSide(horizontal, line, Math.Clamp(t + _dir * _radius * MathF.Sin(a), seg.A, seg.B)), normal);
        }
        _dir = -_dir;
        _liftHold = Count * _spacing;
    }

    // ------------------------------------------------------------------ nhảy

    bool QueueLeap(World world)
    {
        if (!PickLeap(world)) return false;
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
            if (s.Side == Side.Bottom || s.Length < _radius * 6) continue;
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
                var a = new Anchor(s.Owner, right, bottom, default, World.Normal(s.Side), 0);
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
                if (s.Side != Side.Top || _pos[0].X < s.A || _pos[0].X > s.B || gap < -2 || gap > _radius * 5) continue;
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
        if (_anchored == Count) { UpdateVelocities(h); return; }

        float drag = MathF.Exp(-h * 0.6f);
        for (int i = _anchored; i < Count; i++)
        {
            if (Pinned(i)) continue;
            _vel[i].Y += _gravity * h;
            _vel[i] *= drag;
            _pos[i] += _vel[i] * h;
        }
        if (Mode == Mode.Held)
        {
            var d = _heldAt - _pos[_heldNode];
            float max = 6000 * _scale * h;
            _pos[_heldNode] += d.Length() > max ? Vector2.Normalize(d) * max : d;
            world.Confine(ref _pos[_heldNode], RadiusAt(_heldNode));
        }

        Array.Clear(_bump);
        int first = Math.Max(0, _anchored - 1);
        for (int iter = 0; iter < 12; iter++)
        {
            for (int i = first; i < Count - 1; i++) Link(i, i + 1, _spacing * 0.85f, _spacing);
            for (int i = first; i < Count - 2; i++) Link(i, i + 2, _spacing * 1.6f, float.MaxValue);
            for (int i = _anchored; i < Count; i++) if (!Pinned(i)) Collide(i, world);
        }

        UpdateVelocities(h);
        for (int i = _anchored; i < Count; i++)
            if (_contact[i] != 0 && !Pinned(i)) _vel[i].X *= MathF.Exp(-h * 14); // ma sát
    }

    void UpdateVelocities(float h)
    {
        float max = 3200 * _scale;
        for (int i = 0; i < Count; i++)
        {
            var v = (_pos[i] - _prev[i]) / h;
            float len = v.Length();
            if (len > max) v *= max / len;
            // Đập mạnh vào cạnh thì dội lại một phần.
            float into = Vector2.Dot(_vel[i], _bump[i]);
            if (into < -120 * _scale) v -= _bump[i] * into * 0.3f;
            _bump[i] = default;
            _vel[i] = v;
        }
    }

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
        if (_ghost <= 0 && !taut && Mode != Mode.Held)
            foreach (var s in world.Solids)
            {
                // Đang bay thì chỉ va vào cửa sổ đích, còn các cửa sổ khác bay ngang phía trước.
                if (s.IsScreen || Mode == Mode.Leaping && s.Id != _leapTarget.Owner) continue;
                if (HitWindow(ref _pos[i], _prev[i], r, s, world, out var n))
                {
                    if (n.Y < -0.7f) contact = s.Id;
                    else _bump[i] = n;
                }
            }

        var free = _pos[i];
        bool floor = world.Confine(ref _pos[i], r);
        if (_pos[i].Y > free.Y) _bump[i] = new Vector2(0, 1); // đập mép trên màn hình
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
