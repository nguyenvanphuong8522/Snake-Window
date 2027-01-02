using System.Numerics;

namespace SnakePet;

/// <summary>
/// Né tay người chơi: bấm vào đuôi thì đuôi thụt vào hay cong lên, bấm vào đầu thì đầu rụt lại hay ngóc lên,
/// bấm vào thân thì chỗ đó cong lên, bấm vào chỗ đang cong thì nó xẹp xuống. Trượt đủ số lần, hay ấn dồn thật nhanh cho nó không kịp phản ứng, thì mới tóm được.
/// Chỉ động đậy đúng chỗ bị bấm và vừa đủ để thoát tay: không nhảy lên, không cong ở chỗ khác.
/// Mỗi dáng được tính thử trước, chỉ dùng dáng nào thật sự rời khỏi con trỏ. Thân luôn giữ đúng chiều dài: cong lên bao nhiêu thì co ngắn bấy nhiêu.
/// </summary>
public sealed partial class Snake
{
    enum Ruse { None, Arch, Sink, Rear, TuckHead, TuckTail, Curl, Lift, Dash }

    float[] _hump = [], _humpV = [], _humpTo = []; // mỗi đốt đang nhô khỏi mặt bao nhiêu, đang nhô nhanh cỡ nào, và muốn nhô bao nhiêu
    float[] _pull = [], _pullTo = [];              // khúc này co lại thì kéo phía trước lùi về mấy phần, còn lại là kéo phía sau tới
    float[] _snug = [], _snugTo = [];              // khúc này đang co ngắn mấy phần, để thụt đầu hay đuôi vào
    bool _bent;          // thân còn đang cong vì né
    float _poised;       // còn giữ dáng né mấy giây
    float _scurry;       // né xong còn chạy vội mấy giây
    float _high;         // chỗ đang nhô cao nhất
    float _stroll;       // trêu xong còn thong thả bò mấy giây
    float _turn, _turnV, _turnTo; // đang ngoái đầu lại tới đâu, 0..1
    float _wag;          // đang vẩy đuôi mạnh cỡ nào, 0..1
    bool _taunting;      // lần né này đã bắt đầu trêu
    bool _wags;          // đuôi đang nằm chỗ thẳng nên vẩy được
    int _struck;         // đốt vừa bị bấm
    float[] _shape = []; // độ nhô đem vẽ: có thêm đuôi đang vẩy
    float _sinceSlip = 99;
    int _slips;          // đã tóm trượt mấy lần liền
    int _mash;           // đã ấn nhanh liền tay mấy cái
    float _pressed = -99; // lần ấn gần nhất
    Ruse _ruse;
    World? _around;      // các mặt ở lần mô phỏng gần nhất

    bool Dodging => _bent || _poised > 0;
    /// <summary>Đang thè lưỡi trêu tới đâu, 0..1.</summary>
    public float Tease { get; private set; }

    /// <summary>Có người bấm vào rắn. Trả về true nếu nó né được, false là tóm được nó.</summary>
    public bool Dodge(Vector2 at)
    {
        if (Config.DodgeTimes <= 0 || _around is not { } world || Mode is Mode.Eating or Mode.Held || Dizzy || _coiling || Skin != Skin.Snake || Molt is Molt.Rub or Molt.Out) return false;
        _mash = _time - _pressed < 0.35f ? _mash + 1 : 1;
        _pressed = _time;
        if (Config.DodgeMash > 0 && _mash >= Config.DodgeMash) return false; // dồn quá nhanh, nó không kịp né
        if (_sinceSlip < 0.16f || !Touches(at)) return true; // nó đang né dở, hay né khỏi tay rồi: không tính thêm lần trượt
        if (_slips >= Config.DodgeTimes) return false;
        HitTest(at, out int node);
        _slips++;
        _sinceSlip = _scurry = _stroll = 0;
        (_struck, _taunting) = (node, false);
        if (node < 2 * Nape) _turnTo = 0; // bấm vào cái đầu đang ngoái lại thì nó quay về
        if (Mode == Mode.Crawling && _anchored < Count) Regrip(world);
        if (Mode == Mode.Crawling)
        {
            // Dưới tay có khi có cả khúc đang bám lẫn khúc chưa bám: khúc nào né theo cách của khúc đó.
            int grip = Under(0, _anchored), loose = Under(_anchored, Count);
            bool lifted = loose >= 0 && Lift(at, loose, world);
            if (grip >= 0 && (Feint(at, grip, world, true) || Feint(at, grip, world, false)) || lifted) return true;
        }
        // Đang bay hay nằm vướng ở góc thì không có dáng nào né được: trượt tay, nó chuồn đi.
        _ruse = Ruse.Dash;
        if (Mode == Mode.Crawling) Away();
        return true;

        int Under(int from, int to)
        {
            int best = -1;
            float near = 0;
            for (int i = from; i < to; i++)
            {
                float d = Vector2.Distance(_pos[i], at) - RadiusAt(i) - (i == node ? 1e6f : i == 0 ? 1.2f * HeadRadius : 0.5f * _spacing);
                if (d < near) (best, near) = (i, d);
            }
            return best;
        }
    }

    /// <summary>Bấm trúng thân thật, chứ không phải chỗ trống nó vừa né khỏi.</summary>
    bool Touches(Vector2 at)
    {
        float near = 3 * _scale;
        if (Vector2.Distance(at, _pos[0]) < 1.9f * HeadRadius + near) return true;
        for (int i = 1; i < Count; i++) if (Off(at, _pos[i - 1], _pos[i]) < RadiusAt(i) + near) return true;
        return false;
    }

    /// <summary>Né xong: trượt nhiều quá thì đuối, nằm thở, lúc này tóm được. Chưa đuối thì trêu chán rồi thong thả bò đi, chưa kịp trêu thì chuồn cho nhanh.</summary>
    void Away()
    {
        if (_slips >= Config.DodgeTimes) _pause = 2.5f;
        else if (_taunting) (_pause, _stroll) = (0, 3);
        else (_pause, _scurry) = (0, 1.1f);
    }

    /// <summary>Vừa đáp xuống thì thân mới nằm trên mặt chứ chưa bám. Nếu nó đang nằm duỗi trên một mặt phẳng thì cho bám luôn, để còn cong lên được.</summary>
    void Regrip(World world)
    {
        if (_side != Side.Top || _bridging || _owner == 0) return;
        int old = (int)Math.Ceiling((_gripStart - _trailBase) / TrailStep);
        if (old >= _trail.Count) return;
        for (int k = Math.Max(0, old); k < _trail.Count; k++) if (_trail[k].Owner != _owner || _trail[k].Normal != World.Normal(Side.Top) || Over(k) != 0) return;
        if (old > 0)
        {
            _trail.RemoveRange(0, old);
            _trailBase += old * (double)TrailStep;
        }
        var first = Surface(_trail[0], world);
        int more = (int)Math.Ceiling(((Count + 1) * _spacing - (_head - _trailBase)) / TrailStep) + 1;
        float end = first.X - _dir * more * TrailStep;
        if (!world.Find(_owner, Side.Top, first.X, 4, out var seg) || end < seg.A || end > seg.B) return;
        for (int i = Math.Max(1, _anchored); i < Count; i++)
            if (Math.Abs(_pos[i].Y + RadiusAt(i) - seg.Line) > 0.6f * _radius || (_pos[i - 1].X - _pos[i].X) * _dir < 0.3f * _spacing || Math.Abs(_pos[i].X - first.X - _dir * (float)(_head - i * _spacing - _trailBase)) > 5 * _spacing) return;
        if (!world.TryGet(_owner, out var s)) return;
        var rows = new Anchor[more];
        for (int k = 0; k < more; k++)
        {
            var at = new Vector2(end + _dir * k * TrailStep, first.Y);
            bool right = at.X - s.Box.L > s.Box.R - at.X, bottom = at.Y - s.Box.T > s.Box.B - at.Y;
            var a = new Anchor(_owner, right, bottom, default, World.Normal(Side.Top), 0, 0);
            rows[k] = a with { Offset = at - Corner(s.Box, a) };
        }
        _trail.InsertRange(0, rows);
        _trailBase -= more * (double)TrailStep;
        _gripStart = _trailBase;
        for (int i = _anchored; i < Count; i++)
        {
            _along[i] = i * _spacing;
            _rise[i] = Wave(_head - _along[i]) * RadiusAt(i);
            _blend[i] = _pos[i] - Evaluate(i, world); // trôi dần về đúng chỗ chứ không nhảy
            _contact[i] = 0;
        }
        _anchored = Count;
    }

    float _loft;          // khúc thân chưa bám còn được nhấc lên mấy giây
    Vector2[] _loftTo = []; // chỗ cần nhấc tới
    float[] _loftPart = []; // mỗi đốt được nhấc mấy phần sức

    /// <summary>Khúc bị bấm chưa bám vào đâu: cơ tự nhấc khúc đó lên một lúc rồi buông xuống.</summary>
    bool Lift(Vector2 at, int node, World world)
    {
        // Đang nằm thì nhấc lên; đang thõng xuống thì vặn sang ngang, chứ nhấc dọc theo thân thì vẫn ở dưới tay.
        var up = new Vector2(0, -1);
        var line = _pos[Math.Max(0, node - 2)] - _pos[Math.Min(Count - 1, node + 2)];
        bool hangs = _contact[node] == 0 && Math.Abs(line.Y) > Math.Abs(line.X);
        if (hangs)
        {
            up = Vector2.Normalize(new Vector2(-line.Y, line.X));
            if (Vector2.Dot(_pos[node] - at, up) < 0) up = -up;
        }
        // Khúc thấp nhất dưới tay cũng phải qua khỏi con trỏ. Thân nặng kéo lại nên với cao hơn một chút.
        float need = 0;
        for (int k = _anchored; k < Count; k++)
            if (k == node || Vector2.Distance(_pos[k], at) <= RadiusAt(k) + 0.8f * _spacing) need = Math.Max(need, (hangs ? Math.Abs(Vector2.Dot(at - _pos[k], up)) : Vector2.Dot(at - _pos[k], up)) + RadiusAt(k));
        float high = Math.Min(6.5f * _radius, 1.4f * (need + Margin) + 1.2f * _radius), half = Math.Max(5, HalfWidth(high));
        if (hangs)
        {
            if (Blocked(up)) up = -up;
            if (Blocked(up)) return false;
        }
        Array.Clear(_humpTo);
        Array.Clear(_snugTo);
        _loftTo = [.. _pos];
        _loftPart = new float[Count];
        for (int k = _anchored; k < Count; k++)
        {
            // Nằm cuộn rối thì mấy khúc chồng lên nhau ở đó, khúc nào dưới tay cũng phải nhấc.
            if (k != node && Vector2.Distance(_pos[k], at) > RadiusAt(k) + 0.8f * _spacing) continue;
            for (int i = Math.Max(_anchored, (int)(k - half)); i <= Math.Min(Count - 1, k + half); i++)
                _loftPart[i] = Math.Max(_loftPart[i], 0.5f + 0.5f * MathF.Cos(MathF.PI * Math.Abs(i - k) / half));
        }
        for (int i = 0; i < Count; i++) _loftTo[i] += up * high * _loftPart[i];
        bool Blocked(Vector2 way)
        {
            Vector2 to = _pos[node] + way * high, free = to;
            world.Confine(ref to, _radius);
            if (to != free) return true;
            foreach (var s in world.Solids) if (!s.IsScreen && s.Box.Contains(free) && !s.Box.Contains(_pos[node])) return true;
            return false;
        }
        _loft = _poised = Range(0.4f, 0.7f);
        _pause = _crouch = 0;
        (_still, _framed) = (Restless, false);
        _ruse = Ruse.Lift;
        return true;
    }

    void Loft(int i, float h)
    {
        if (i >= _loftPart.Length || _loftPart[i] <= 0) return;
        float pace = 38 * Config.DodgeSpeed * MathF.Pow(_size, -0.25f), firm = Math.Min(1, 3 * _loftPart[i]);
        var way = _loftTo[i] - _pos[i];
        float far = way.Length();
        if (far > 4 * _radius) way *= 4 * _radius / far; // thân vướng lại xa chỗ cần tới thì kéo từ từ
        _vel[i] += (way * pace * pace - 1.5f * pace * _vel[i] - new Vector2(0, _gravity)) * firm * h;
    }

    /// <summary>
    /// Chọn một dáng né còn bám mặt; false nếu chỗ này không có dáng nào tránh được con trỏ.
    /// straight: chỉ dùng quãng thẳng quanh chỗ bị bấm. Không được thì mới cho cong vắt qua góc, miễn là thân không bị kéo giãn.
    /// </summary>
    bool Feint(Vector2 at, int node, World world, bool straight)
    {
        int lo = 0, hi = _anchored - 1;
        if (Flat(node, out var normal) && straight)
        {
            lo = hi = node;
            while (lo > 0 && Flat(lo - 1, out var n) && n == normal) lo--;
            while (hi < _anchored - 1 && Flat(hi + 1, out var n) && n == normal) hi++;
        }
        else if (straight) return false;
        else if (normal.LengthSquared() > 0.01f) normal = Vector2.Normalize(normal);
        else return false;

        float thick = RadiusAt(node), room = world.Room(Surface(AnchorAt(_head - _along[node]), world), normal) - 1.6f * Math.Max(_radius, thick);
        // Chỉ nhô vừa đủ để con trỏ nằm ngoài thân: thử từ thấp lên cao, thoát được là dừng.
        float lifted = Math.Max(0, _rise[node] - Wave(_head - _along[node]) * thick);
        float need = Math.Max(1.2f * thick, Vector2.Dot(at - _pos[node], normal) + lifted + thick + Margin);
        room = Math.Min(room, Math.Max(4.5f, Config.DodgeGap + 4) * _radius); // bấm liền mấy cái cũng không cong chồng lên cao mãi
        bool whole = _anchored == Count, raised = lifted > thick;

        List<Ruse> tries = raised ? [Ruse.Sink] : node <= 6 ? [Ruse.Rear, Ruse.TuckHead] : whole && node >= Count - 9 ? [Ruse.TuckTail, Ruse.Curl] : !whole && node < 12 ? [Ruse.Arch, Ruse.Rear] : [Ruse.Arch];
        if (Chance(0.5f)) tries.Reverse();
        if (tries.Count > 1 && tries[0] == _ruse) tries.Reverse(); // đừng lặp lại kiểu vừa rồi
        foreach (var other in (ReadOnlySpan<Ruse>)[Ruse.Arch, Ruse.TuckTail, Ruse.TuckHead, Ruse.Sink]) if (!tries.Contains(other)) tries.Add(other);

        if (!straight) tries.RemoveAll(r => r is Ruse.Rear or Ruse.Curl); // dựng cả đầu hay đuôi lên ngay góc thì quẹo gắt quá
        float[] humps = [.. _humpTo], pulls = [.. _pullTo], snugs = [.. _snugTo];
        float stretch = 1.35f * _spacing; // quành qua góc thì vốn đã giãn một chút
        for (int i = 1; i < _anchored; i++) stretch = Math.Max(stretch, 1.05f * Vector2.Distance(Evaluate(i, world), Evaluate(i - 1, world)));
        foreach (float more in (ReadOnlySpan<float>)(straight ? [2.5f, 6.5f] : [2.5f])) // kiểu nào cũng phải cong cao mới thoát thì mới cho cong cao
            foreach (var ruse in tries)
                for (float high = Math.Min(need, room); high <= Math.Min(room, need + more * _radius); high += 0.35f * _radius)
                    for (int go = 0; go < 12; go++)
                    {
                        Array.Clear(_humpTo);
                        Array.Clear(_snugTo);
                        if (!Shape(ruse, go, node, lo, hi, high, whole)) break;
                        if (!Clear(at, world, stretch)) continue;
                        _ruse = ruse;
                        if (!_bent) _pullTo.CopyTo(_pull, 0); // chưa co gì thì đổi phía kéo ngay được
                        _poised = Range(0.6f, 1.1f);
                        _bent = true;
                        _pause = _crouch = 0;
                        _speed *= 0.3f;
                        return true;
                    }
        humps.CopyTo(_humpTo, 0);
        pulls.CopyTo(_pullTo, 0);
        snugs.CopyTo(_snugTo, 0);
        return false;
    }

    /// <summary>Đốt này đang nằm trên đoạn thẳng, không đè lên thân mình.</summary>
    bool Flat(int node, out Vector2 normal)
    {
        int k = Math.Clamp((int)Math.Round((_head - node * _spacing - _trailBase) / TrailStep), 0, _trail.Count - 1);
        var a = _trail[k];
        normal = a.Normal;
        return Math.Abs(a.Normal.X) + Math.Abs(a.Normal.Y) is > 0.999f and < 1.001f && a.Bend.Whole <= 0 && Over(k) == 0;
    }

    /// <summary>Ghi dáng muốn có vào _humpTo và _pullTo; go là lần thử thứ mấy, mỗi lần mạnh tay hơn một chút. False nếu hết cách.</summary>
    bool Shape(Ruse ruse, int go, int node, int lo, int hi, float high, bool whole)
    {
        // Thân chưa bám hết thì phần đuôi phải nằm yên, chỉ phía đầu lùi lại.
        Array.Fill(_pullTo, whole ? ruse is Ruse.Rear or Ruse.TuckHead ? 1 : ruse is Ruse.TuckTail or Ruse.Curl ? 0 : 0.35f : 1);
        switch (ruse)
        {
            case Ruse.Arch: return go < 3 && Hump(node, go == 0 ? 0 : go == 1 ? -2 : 2, high, lo, hi);
            case Ruse.Sink: return go == 0;
            case Ruse.Rear: // vừa đáp xuống thì mới bám được một đoạn ngắn: có bao nhiêu ngóc bấy nhiêu
            {
                int many = Math.Min(Math.Max(9, node + 4) + 2 * go, hi);
                return go < 4 && lo == 0 && many >= 4 && Stand(0, 1, many, hi, high, 0);
            }
            case Ruse.Curl: return go < 4 && whole && hi == Count - 1 && Stand(Count - 1, -1, Count - 1 - node + 7 + 2 * go, hi - lo, high, 1.5f);
            case Ruse.TuckHead or Ruse.TuckTail:
            {
                // Khúc thân phía sau co ngắn lại, kéo cái đầu hay chót đuôi thụt vào. Vẫn nằm sát mặt chứ không cong chỗ nào.
                bool head = ruse == Ruse.TuckHead;
                if (head ? lo > 0 : !whole || hi < Count - 1) return false;
                int skip = head ? 3 : 1, many = Math.Min(hi - lo - skip, 34);
                float most = 0.45f, part = 1.2f * (go + 1) / (0.62f * many); // 0,62 là trung bình của Ease bên dưới
                if (many < 8 || part > most) return false;
                for (int i = 0; i < many; i++) _snugTo[head ? skip + i : Count - 2 - skip - i] = part * Ease((i + 0.5f) / many);
                return true;
                static float Ease(float u) => Smooth(u / 0.25f) * Smooth((1 - u) / 0.5f);
            }
        }
        return false;
    }

    /// <summary>Cong cao chừng này thì mỗi bên phải dài mấy đốt, để sườn không dốc quá mức thân chịu được.</summary>
    float HalfWidth(float high) => Math.Max(4, high * MathF.PI / (2 * 0.7f * _spacing));

    /// <summary>Né xong thì thân phải cách con trỏ ít nhất chừng này.</summary>
    float Margin => Config.DodgeGap * _radius + 2 * _scale;

    /// <summary>Vồng lên một khúc quanh chỗ bị bấm. Gần mép quá thì dời vào trong một chút, xa hơn thì thôi.</summary>
    bool Hump(int node, int aside, float high, int lo, int hi)
    {
        float half = HalfWidth(high);
        if (high <= 0 || hi - lo < 2 * half) return false;
        float at = Math.Clamp(node + aside, lo + half, hi - half);
        if (Math.Abs(at - node) > Math.Max(2, 0.5f * half)) return false;
        for (int i = Math.Max(lo, (int)(at - half)); i <= Math.Min(hi, at + half); i++)
            _humpTo[i] = Math.Max(_humpTo[i], high * (0.5f + 0.5f * MathF.Cos(MathF.PI * Math.Min(1, Math.Abs(i - at) / half))));
        return true;
    }

    /// <summary>Dựng một đầu thân lên khỏi mặt: bao nhiêu đốt tính từ chót, và ở chót thì nghiêng bao nhiêu radian.</summary>
    bool Stand(int tip, int step, int many, int spare, float most, float lean)
    {
        if (many > spare || most <= 0) return false;
        float y = 0;
        for (int i = many - 1; i >= 0; i--)
        {
            float u = (many - i) / (float)many; // 0 ở gốc, 1 ở chót
            float angle = 1.25f * Smooth(u / 0.45f);
            if (u > 0.5f) angle += (lean - angle) * Smooth((u - 0.5f) / 0.45f);
            _humpTo[tip + i * step] = y += MathF.Sin(angle) * _spacing;
        }
        if (y > most) for (int i = 0; i < many; i++) _humpTo[tip + i * step] *= most / y;
        return true;
    }

    /// <summary>Vào dáng đang muốn rồi thì con trỏ có nằm ngoài thân không, mà thân không bị kéo giãn.</summary>
    bool Clear(Vector2 at, World world, float stretch)
    {
        float[] along = [.. _along], rise = [.. _rise];
        Flatten();
        Raise(_humpTo, _pullTo, _snugTo);
        LookBack(_turnTo);
        float gap = float.MaxValue;
        var last = Evaluate(0, world);
        float skull = HeadRadius;
        for (int i = 1; i < _anchored; i++) // khúc chưa bám thì Lift lo
        {
            var p = Evaluate(i, world);
            if (i == 1)
            {
                var ahead = last - p;
                if (ahead.LengthSquared() > 0.01f) gap = Off(at, last, last + Vector2.Normalize(ahead) * 1.6f * skull) - 1.15f * skull; // cả cái mõm
            }
            if (Vector2.Distance(last, p) > stretch) gap = 0;
            gap = Math.Min(gap, Off(at, last, p) - Math.Max(RadiusAt(i), RadiusAt(i - 1)));
            last = p;
        }
        along.CopyTo(_along, 0);
        rise.CopyTo(_rise, 0);
        return gap > Margin;
    }

    static float Off(Vector2 p, Vector2 a, Vector2 b)
    {
        var d = b - a;
        float t = Math.Clamp(Vector2.Dot(p - a, d) / Math.Max(1e-3f, d.LengthSquared()), 0, 1);
        return Vector2.Distance(p, a + d * t);
    }

    /// <summary>Dáng nằm bình thường, chưa tính chỗ cong vì né.</summary>
    void Flatten()
    {
        for (int i = 0; i < Count; i++)
        {
            _along[i] = i * _spacing;
            _rise[i] = Wave(_head - i * _spacing) * RadiusAt(i);
        }
    }

    /// <summary>Nhô các đốt lên, và co thân lại đúng bằng phần chiều dài đã dùng để đi lên đi xuống.</summary>
    void Raise(float[] hump, float[] pull, float[] snug)
    {
        float back = 0, taken = 0;
        for (int i = 0; i < Count - 1; i++) back += Shrink(i) * pull[i];
        for (int i = 0; i < Count; i++)
        {
            _along[i] += back - taken;
            _rise[i] += Math.Max(0, hump[i]);
            if (i < Count - 1) taken += Shrink(i);
        }
        float Shrink(int i)
        {
            float up = Math.Max(0, hump[i + 1]) - Math.Max(0, hump[i]);
            float link = _spacing * (1 - snug[i]);
            return _spacing - MathF.Sqrt(Math.Max(0.04f * _spacing * _spacing, link * link - up * up));
        }
    }

    /// <summary>Mỗi đốt bật tới chỗ nó muốn như lò xo, quá đà một chút rồi mới yên; hết giờ giữ dáng thì hạ xuống từ từ.</summary>
    void Writhe(float h)
    {
        _sinceSlip += h;
        _loft = Math.Max(0, _loft - h);
        if (_slips > 0 && _sinceSlip > Config.DodgeForget) _slips = 0;
        if (_poised > 0 && !_taunting && _sinceSlip > 0.3f && _slips < Config.DodgeTimes && Config.DodgeTaunt > 0) Taunt();
        bool tease = _poised > 0 && _taunting && _sinceSlip > 0.45f;
        Tease = Math.Clamp(Tease + (tease ? h / 0.12f : -h / 0.15f), 0, 1);
        if (!Dodging) return;
        if (_poised > 0 && (_poised -= h) <= 0)
        {
            Array.Clear(_humpTo);
            Array.Clear(_snugTo);
            _turnTo = 0;
            Away();
        }
        float pace = (_poised > 0 ? 42 * Config.DodgeSpeed : 15) * MathF.Pow(_size, -0.25f), damp = _poised > 0 ? 0.72f : 0.9f, most = 0, drawn = 0;
        // Khúc đang co sẵn mà đổi phía kéo thì đổi từ từ, không thì nửa thân trượt giật một phát.
        float quick = 1 - MathF.Exp(-h * pace), draw = 1 - MathF.Exp(-h * pace * 0.7f), slow = 1 - MathF.Exp(-h * 7);
        for (int i = 0; i < Count; i++)
        {
            _humpV[i] += ((_humpTo[i] - _hump[i]) * pace * pace - 2 * damp * pace * _humpV[i]) * h;
            _hump[i] += _humpV[i] * h;
            if (_hump[i] < 0) _hump[i] = _humpV[i] = 0;
            bool straight = i == Count - 1 || Math.Abs(_hump[i + 1] - _hump[i]) < 0.15f * _spacing && _snug[i] < 0.03f;
            _pull[i] += (_pullTo[i] - _pull[i]) * (straight ? quick : slow);
            _snug[i] += (_snugTo[i] - _snug[i]) * (_poised > 0 ? draw : slow);
            most = Math.Max(most, _hump[i] + Math.Abs(_humpV[i]) * 0.02f);
            drawn = Math.Max(drawn, _snug[i]);
        }
        Slope(_hump);
        _high = most;
        float swing = 9 * MathF.Pow(_size, -0.2f); // ngoái đầu thong thả chứ không giật
        _turnV += ((_turnTo - _turn) * swing * swing - 1.8f * swing * _turnV) * h;
        _turn = Math.Max(0, _turn + _turnV * h);
        _wag = Math.Clamp(_wag + (_poised > 0 && _taunting && _wags ? h / 0.3f : -h / 0.3f), 0, 1);
        if (_poised <= 0 && most < 0.05f && drawn < 0.001f && _turn < 0.003f && _wag <= 0) { Unbend(); return; }
        _hump.CopyTo(_shape, 0);
        if (_wag > 0 && _anchored == Count)
        {
            // Vẩy chót đuôi: nhấc lên đập xuống, chót trễ hơn gốc.
            for (int i = Count - Tail; i < Count; i++)
            {
                float t = (i - Count + Tail + 1f) / Tail;
                _shape[i] += _wag * 2.2f * _radius * t * t * (0.5f - 0.5f * MathF.Cos(_time * 15 - t * 1.6f));
                _pull[i - 1] += (0 - _pull[i - 1]) * quick; // đuôi vẩy thì đuôi co, thân không nhúc nhích
            }
        }
        Slope(_shape);
        Raise(_shape, _pull, _snug);
        LookBack(_turn * (1 + 0.05f * _wag * MathF.Sin(_time * 6))); // lắc lư cái đầu
    }

    /// <summary>Sườn dốc tới đâu cũng không được dài hơn chính khúc thân đó.</summary>
    void Slope(float[] hump)
    {
        for (int i = 1; i < Count; i++) hump[i] = Math.Min(hump[i], hump[i - 1] + 0.97f * _spacing);
        for (int i = Count - 2; i >= 0; i--) hump[i] = Math.Min(hump[i], hump[i + 1] + 0.97f * _spacing);
    }

    // ------------------------------------------------------------------ trêu

    /// <summary>Né được rồi thì đứng lại ngoái nhìn con trỏ, thè lưỡi, vẩy đuôi.</summary>
    void Taunt()
    {
        _taunting = _bent = true;
        _wags = _anchored == Count && Flat(Count - 1, out _);
        for (int i = Count - Tail - 3; i < Count - 1 && _wags; i++) _wags = Flat(i, out var n) && n == AnchorAt(_head - (Count - 1) * _spacing).Normal;
        _poised = Config.DodgeTaunt * Range(0.85f, 1.15f) * (1 + 0.15f * (_slips - 1));
        if (_ruse is Ruse.Rear or Ruse.TuckHead || _struck < 2 * Nape || _anchored <= Nape + BackRoom || _around is not { } world) return; // bị bấm ngay đầu thì nó đang nhìn sẵn
        // Đầu vòng ra tới phía trên chỗ sau gáy, nên cả quãng đó phải thẳng, không thì đầu quành theo góc mà giật.
        if (!Flat(0, out var nose)) return;
        for (int i = 1; i <= Nape + BackRoom; i++) if (!Flat(i, out var n) || n != nose || i <= Nape && _humpTo[i] > 0.1f * _radius) return;
        if (world.Room(_pos[0], nose) < 6 * _radius) return;
        _turnTo = 1;
    }

    const int Tail = 9; // vẩy chừng này đốt chót
    const int BackRoom = 7; // quãng thẳng cần có ở sau gáy, tính theo đốt
    /// <summary>Ngoái lại thì cổ uốn từ đốt này.</summary>
    int Nape => (int)MathF.Ceiling(7 * _radius / _spacing) + 2;

    /// <summary>Cổ nhấc lên rồi vòng ngược về phía sau, mặt nhìn xuống chỗ vừa bị bấm. Từng khúc chỉ xoay nên thân không dài ra.</summary>
    void LookBack(float turn)
    {
        if (turn <= 0) return;
        int nape = Nape;
        if (nape >= Count) return;
        float x = _along[nape], y = _rise[nape], wasX = x, wasY = y;
        for (int i = nape - 1; i >= 0; i--)
        {
            float ahead = wasX - _along[i], up = _rise[i] - wasY;
            (wasX, wasY) = (_along[i], _rise[i]);
            var (sin, cos) = MathF.SinCos(turn * 3.2f * Smooth((nape - i) / (float)(nape - 1)));
            _along[i] = x -= ahead * cos - up * sin;
            _rise[i] = y += ahead * sin + up * cos;
        }
    }

    void Unbend()
    {
        _bent = false;
        _poised = _loft = _high = _turn = _turnV = _turnTo = _wag = 0;
        Array.Clear(_hump);
        Array.Clear(_humpV);
        Array.Clear(_humpTo);
        Array.Clear(_snug);
        Array.Clear(_snugTo);
    }
}
