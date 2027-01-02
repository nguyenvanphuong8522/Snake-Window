using System.Numerics;

namespace SnakePet;

/// <summary>
/// Con sóc né tay người chơi, cùng luật với con rắn. Người đứng yên ở dáng đang có, chỉ bộ phận bị bấm né đi: đuôi thì hất sang chỗ khác, đầu thì rụt về sau và thụt xuống,
/// tay thì rụt tay, chân thì nhấc chân. Riêng bấm giữa bụng thì không có gì để rụt nên nó nhích qua một bước; đang lượn thì lạng lên hay lạng xuống.
/// Trượt đủ số lần, hay ấn dồn thật nhanh, thì mới tóm được. Mỗi dáng được tính thử trước, lấy dáng nhỏ nhất mà thật sự rời khỏi con trỏ.
/// </summary>
sealed partial class Squirrel
{
    enum Ruse { None, Tail, Head, Hand, Foot, Skip, Veer, Leap }

    // Từng bộ phận đang xoay khỏi dáng thường mấy độ, và đang muốn xoay tới đâu.
    const int Tail = 0, Neck = 1, Back = 2, Limbs = 3, Turns = 7; // từ Limbs: tay gần, tay khuất, chân gần, chân khuất
    readonly float[] _turn = new float[Turns], _turnTo = new float[Turns];
    static readonly int[][] _limb = [[14, 15], [16, 17], [18, 19, 25], [20, 21, 26]];

    Ruse _ruse;
    float _plant = 42;    // nhấc chân này thì chân kia chống xuống trước hông bao xa
    float _poised;        // còn giữ dáng né mấy giây
    float _skip, _skipFor, _skipFar; // đang nhích: đã được mấy giây trong mấy giây, và xa bao nhiêu pixel dọc theo mặt đang đứng
    float _veerFor;       // đang lạng: còn mấy giây
    Vector2 _veer;        // lạng nhanh cỡ nào
    bool _aft;            // con trỏ ở sau lưng
    float _sinceSlip = 99, _pressed = -99;
    int _slips, _mash;    // đã tóm trượt mấy lần liền; đã ấn nhanh liền tay mấy cái
    Vector2 _missed;      // chỗ vừa bị bấm
    readonly Vector2[] _joints = new Vector2[Bones.Count];
    (float A, float B) _reach; // đứng được từ đâu tới đâu trên mặt này

    public bool Dodging => _poised > 0 || _skip < _skipFor || _veerFor > 0 || Bent;
    bool Bent { get { foreach (float t in _turn) if (t != 0) return true; return false; } }
    /// <summary>Đang cười trêu.</summary>
    public bool Mocking { get; private set; }

    /// <summary>Có người bấm vào sóc. Trả về true nếu nó né được, false là tóm được nó.</summary>
    public bool Dodge(Vector2 at)
    {
        // Đang ngủ, đang ăn, còn choáng hay chưa bò dậy xong thì không né nổi.
        if (Config.DodgeTimes <= 0 || Act is Act.Held or Act.Sleep or Act.Eat || Eating || _limp || Dizzy || _rise > 0 && _prop || !Flesh.Ready) return false;
        _mash = Time - _pressed < 0.35f ? _mash + 1 : 1;
        _pressed = Time;
        if (Config.DodgeMash > 0 && _mash >= Config.DodgeMash) return false; // dồn quá nhanh, nó không kịp né
        if (_sinceSlip < 0.16f || !Touches(at)) return true;
        if (_slips >= Config.DodgeTimes) return false;
        _slips++;
        (_sinceSlip, _missed, Mocking) = (0, at, false);
        _gasp = 0.3f; // giật mình
        if (Act == Act.Air) Veer(at);
        else if (Act == Act.Leap) _ruse = Ruse.Leap; // đang nhảy vọt đi rồi
        else Evade(at);
        return true;
    }

    /// <summary>Bấm trúng người thật, chứ không phải chỗ trống nó vừa né khỏi. Tay chân mảnh nên bấm hơi trượt cũng tính, trừ lúc nó đang né.</summary>
    bool Touches(Vector2 at)
    {
        for (int i = 0; i < Bones.Count; i++) _joints[i] = Seen(Flesh.Joint(i));
        return Gap(at) < (Dodging ? 3 : 8) * _dpi;
    }

    /// <summary>Chỗ này cách da nó bao xa; âm là đang đè lên người. part là chỉ tính một bộ phận.</summary>
    float Gap(Vector2 at, int[]? part = null)
    {
        float best = float.MaxValue, ink = Unit / Plate.Scale;
        foreach (var (a, b) in Bones.Links)
        {
            if (part != null && Array.IndexOf(part, b) < 0) continue;
            var d = _joints[b] - _joints[a];
            float t = Math.Clamp(Vector2.Dot(at - _joints[a], d) / Math.Max(d.LengthSquared(), 0.01f), 0, 1);
            best = Math.Min(best, Vector2.Distance(at, _joints[a] + d * t) - ink * Thick(a, b, t));
        }
        return best;
    }

    /// <summary>Tranh vẽ phồng hơn khung xương một chút; đuôi thì xù, tai với mõm thì to hơn hẳn.</summary>
    float Thick(int a, int b, float t) => (b is >= 8 and <= 13 ? 1.25f : 1.12f) * (Flesh.Radius(a) + (Flesh.Radius(b) - Flesh.Radius(a)) * t) + (b == 6 ? 5 + 24 * t : b == 5 ? 5 + 12 * t : 5);

    float Margin => 3.5f * _dpi + 8 * Config.DodgeGap * Unit;

    bool Stands => _side == Side.Top && Act == Act.Run && _halt <= 0;

    /// <summary>Tính xem các khớp sẽ nằm đâu nếu đang ở dáng này mà né theo _turnTo; move là nhích đi bao nhiêu pixel dọc theo mặt đang đứng. Trả về false nếu có chỗ chui xuống đất.</summary>
    bool Foresee(float move = 0, bool turned = false)
    {
        if (_side == Side.Top && !Stands) Bones.Sit(_pose, 0, 0, null);
        else if (Stands) Bones.Sneak(_pose, _beat, _hop, Glance * (1 - 0.6f * _yaw));
        else if (Act == Act.Run) Bones.Gallop(_pose, Bones.Crouch + _beat, _hop, 0.3f);
        else Bones.Cling(_pose, 0);
        Twist(_turnTo);
        bool fits = true;
        if (_turnTo[Tail] != 0) for (int i = 9; i <= 13; i++) fits &= _pose[i].Y <= Bones.Ground - (i == 13 ? 30 : 1.05f) * (i == 13 ? 1 : Flesh.Radius(i));
        for (int k = 2; k < 4; k++) if (_turnTo[Limbs + k] != 0) fits &= _pose[_limb[k][1]].Y <= Bones.Ground - 6 && _pose[_limb[k][2]].Y <= Bones.Ground - 6;
        float lean = LeanOf(_side);
        var from = At + (Flat(_side) ? new Vector2(move, 0) : new(0, move));
        var plate = Plate.Of(Shot.Rig);
        for (int i = 0; i < Bones.Count; i++)
        {
            var u = plate.Unit(Build.Place(_pose, i));
            _joints[i] = from + Rotate(new Vector2(u.X * (turned ? -Facing : Facing), -u.Y) * Unit, lean);
        }
        return fits;
    }

    /// <summary>Xoay từng bộ phận của dáng trong _pose; khúc nào cũng giữ nguyên chiều dài.</summary>
    void Twist(float[] turn)
    {
        var to = _pose;
        for (int k = 8; k <= 12; k++) Around(k - 1, turn[Tail] * _share[k - 8], i => i >= k && i <= 13);
        // Lưng chỉ ngả thêm khi rụt cổ thôi chưa đủ.
        Around(1, turn[Back], i => i is >= 2 and <= 6 or >= 14 and <= 17 or >= 22 and <= 24);
        // Cổ gập ra sau, còn cái đầu gần như vẫn ngẩng thẳng: thành ra rụt về sau và thụt xuống giữa hai vai.
        Around(2, turn[Neck], i => i is >= 3 and <= 6);
        Around(3, -0.85f * turn[Neck] - 0.6f * turn[Back], i => i is >= 4 and <= 6);
        for (int k = 0; k < 4; k++)
        {
            float part = turn[Limbs + k];
            if (part == 0) continue;
            var limb = _limb[k];
            Around(k < 2 ? 2 : 0, part, i => Array.IndexOf(limb, i) >= 0);
            // Đang đi mà nhấc chân này thì chân kia phải chống xuống đất.
            if (k >= 2 && Stands) Bones.Plant(to, 5 - k, _plant, Math.Min(1, MathF.Abs(part) / 25));
        }

        void Around(int root, float degrees, Func<int, bool> which)
        {
            if (degrees == 0) return;
            var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
            var pivot = to[root];
            for (int i = 0; i < to.Length; i++)
            {
                if (!which(i)) continue;
                var d = to[i] - pivot;
                to[i] = pivot + new Vector2(d.X * cos - d.Y * sin, d.X * sin + d.Y * cos);
            }
        }
    }
    const float Wag = 13; // trêu thì đuôi ngoe nguẩy mấy độ
    static readonly float[] _share = [0.4f, 0.25f, 0.15f, 0.1f, 0.1f];
    static readonly int[] _tailPart = [9, 10, 11, 12, 13], _headPart = [4, 5, 6];
    static readonly float[] _plants = [42, 84, 8], _either = [-1, 1], _straight = [1];

    void Evade(Vector2 at)
    {
        var (a, b, along) = Flesh.Under(at);
        int limb = Array.FindIndex(_limb, l => Array.IndexOf(l, b) >= 0);
        if (limb >= 2 && !Stands && _side == Side.Top && (b is 18 or 19 or 20 or 21 || along < 0.35f)) b = limb = -1; // ngồi thì chỉ có mũi bàn chân thò ra, phần còn lại là đùi
        if (a is 0 or 2 && limb >= 0 && along < 0.45f || b == 8 && along < 0.4f) b = limb = -1; // vai, đùi, gốc đuôi thì dính liền với thân
        Array.Clear(_turnTo);
        float skip = 0;
        if (limb >= 0)
        {
            _ruse = limb < 2 ? Ruse.Hand : Ruse.Foot;
            Foresee();
            bool both = limb < 2 && Gap(at, _limb[1 - limb]) < Margin; // hai tay chụm vào nhau thì rụt cả hai
            if (limb >= 2 && Stands)
            {
                int k = 0;
                do _plant = _plants[k]; while (!Pull(Limbs + limb, _limb[limb]) && ++k < _plants.Length); // chân chống cũng phải tránh con trỏ
                if (k == _plants.Length)
                {
                    _plant = _plants[0];
                    Pull(Limbs + limb, _limb[limb]);
                }
            }
            else Pull(Limbs + limb, _limb[limb]);
            if (both) Pull(Limbs + 1 - limb, _limb[1 - limb]);
        }
        else if (b is >= 8 and <= 13) { _ruse = Ruse.Tail; Pull(Tail, _tailPart); }
        else if (b is >= 3 and <= 6) { _ruse = Ruse.Head; Duck(); }
        else { _ruse = Ruse.Skip; Sidestep(); }

        float pace = Math.Max(0.1f, Config.DodgeSpeed);
        if (skip != 0) (_skip, _skipFor, _skipFar) = (0, (0.13f + 0.0009f * MathF.Abs(skip) / Unit) / pace, skip);
        bool tired = _slips >= Config.DodgeTimes;
        _poised = tired || Config.DodgeTaunt <= 0 || _home ? 0.7f : 0.3f + Config.DodgeTaunt * Roll(0.85f, 1.15f) * (1 + 0.15f * (_slips - 1));
        if (Act == Act.Perch) _wait = Math.Max(_wait, _poised);
        if (tired) _gasp = _poised + Tired;

        // Xoay một bộ phận từ ít tới nhiều: cốt cho cả người rời con trỏ, không được thì riêng bộ phận ấy rời ra.
        bool Pull(int which, int[] part)
        {
            float most = which == Tail ? 130 : 150, own = float.NaN, best = float.MinValue, reach = 0;
            for (float turn = 4; turn <= most; turn += 4)
                foreach (float way in _either)
                {
                    _turnTo[which] = way * turn;
                    if (!Foresee()) continue;
                    float gap = Gap(at, part);
                    if (gap > best && (turn <= 45 || gap >= 0)) (best, reach) = (gap, way * turn); // bấm sát gốc thì xoay mấy cũng không rời được, chỉ giật nhẹ một cái
                    if (gap < Margin || which == Tail && !Sways(part)) continue;
                    if (float.IsNaN(own)) own = way * turn;
                    if (which != Tail && turn > MathF.Abs(own) + 30) { _turnTo[which] = own; return false; } // tay chân thì đừng vung xa quá
                    if (Gap(at) >= Margin) return true;
                }
            _turnTo[which] = float.IsNaN(own) ? reach : own;
            return false;
        }

        // Lúc trêu đuôi còn ngoe nguẩy, vẩy về bên nào cũng không được chạm con trỏ.
        bool Sways(int[] part)
        {
            float turn = _turnTo[Tail], least = float.MaxValue;
            foreach (float way in _either)
            {
                _turnTo[Tail] = turn + way * Wag;
                if (!Foresee()) least = float.MinValue; // vẩy xuống mà lún vào đất cũng không được
                least = Math.Min(least, Gap(at, part));
            }
            _turnTo[Tail] = turn;
            Foresee();
            return least >= 0.5f * Margin;
        }

        void Duck()
        {
            float cost = float.MaxValue, best = float.MinValue;
            (float Neck, float Back) pick = default, far = default;
            for (float back = 0; back <= 32; back += 4)
                for (float neck = 0; neck <= 125; neck += 5)
                {
                    float price = neck + 5 * back;
                    if (price >= cost) break;
                    (_turnTo[Neck], _turnTo[Back]) = (-neck, -back);
                    Foresee();
                    float gap = Gap(at, _headPart);
                    if (gap > best) (best, far) = (gap, (-neck, -back));
                    if (gap < Margin) continue;
                    if (Gap(at) < Margin) price += 400; // đầu thoát rồi mà con trỏ còn đè lên vai thì chỉ là tạm được
                    if (price < cost) (cost, pick) = (price, (-neck, -back));
                }
            (_turnTo[Neck], _turnTo[Back]) = cost < float.MaxValue ? pick : far;
        }

        void Sidestep()
        {
            bool turning = Pivoting || Spinning;
            for (float step = 8; step <= 170; step += 4)
                foreach (float way in _either)
                {
                    float move = way * step * Unit;
                    if (Here + move < _reach.A || Here + move > _reach.B) continue;
                    skip = move; // chỗ đứng hẹp quá thì nhích hết cỡ
                    Foresee(move);
                    if (Gap(at) < Margin) continue;
                    if (!turning) return;
                    Foresee(move, true);
                    if (Gap(at) >= Margin) return;
                }
        }
    }
    const float Tired = 2.5f; // trượt nhiều quá thì đuối, ngồi há mồm thở mấy giây, lúc này tóm được

    void Veer(Vector2 at)
    {
        const float time = 0.2f;
        for (int i = 0; i < Bones.Count; i++) _joints[i] = Flesh.Joint(i);
        for (float far = 0; far <= 110; far += 5)
            foreach (float way in far == 0 ? _straight : _either)
            {
                var move = new Vector2(0, way * far * Unit);
                if (Gap(at - move - _v * time) < Margin) continue;
                (_veer, _veerFor, _ruse) = (move / time, time, Ruse.Veer);
                return;
            }
        (_veer, _veerFor, _ruse) = (new Vector2(0, -110 * Unit / time), time, Ruse.Veer);
    }

    Vector2 Veered(float dt)
    {
        if (_veerFor <= 0) return default;
        float part = Math.Min(dt, _veerFor);
        _veerFor -= dt;
        return _veer * part;
    }

    /// <summary>Mỗi bước: xoay dần tới dáng né, giữ dáng, rồi trêu; hết giờ thì thả lỏng về dáng thường.</summary>
    void Evading(float dt)
    {
        _sinceSlip += dt;
        if (_slips > 0 && _sinceSlip > Config.DodgeForget) _slips = 0;
        if (!Dodging) return;
        if (_skip < _skipFor)
        {
            float was = Plate.Ramp(0, 1, _skip / _skipFor);
            _skip = Math.Min(_skipFor, _skip + dt);
            _rel += _skipFar * (Plate.Ramp(0, 1, _skip / _skipFor) - was);
            if (_skip >= _skipFor) _squashing = Math.Max(_squashing, 0.9f);
        }
        float ease = 1 - MathF.Exp(-dt * (_poised > 0 ? 24 * Config.DodgeSpeed * Math.Min(1, 0.25f + _sinceSlip / 0.08f) : 9)); // lấy đà một chút chứ không bật cái rụp
        for (int i = 0; i < Turns; i++)
        {
            _turn[i] += (_turnTo[i] - _turn[i]) * ease;
            if (_turnTo[i] == 0 && MathF.Abs(_turn[i]) < 0.3f) _turn[i] = 0;
        }
        if (_poised <= 0) return;
        if (Act is not (Act.Perch or Act.Run) || Begging || Eating) { Unbend(); return; }
        if (!Mocking && _sinceSlip >= 0.3f && _slips < Config.DodgeTimes && Config.DodgeTaunt > 0 && !_home)
        {
            _aft = Vector2.Dot(_missed - At, Rotate(new(Facing, 0), Lean)) < 0;
            Mocking = true;
        }
        if ((_poised -= dt) > 0) return;
        (_poised, Mocking, _aft) = (0, false, false);
        Array.Clear(_turnTo);
        if (_slips < Config.DodgeTimes) return;
        if (Act == Act.Run) _halt = Tired; else _wait = Math.Max(_wait, Tired);
    }

    /// <summary>Bỏ hết, về dáng thường ngay.</summary>
    void Unbend()
    {
        (_poised, _skip, _skipFor, _veerFor) = (0, 0, 0, 0);
        (Mocking, _aft) = (false, false);
        Array.Clear(_turn);
        Array.Clear(_turnTo);
    }

    /// <summary>Nhích đi thì người hơi nhấc khỏi mặt đất.</summary>
    float SkipLift => _skip < _skipFor ? Math.Min(9, 0.16f * MathF.Abs(_skipFar) / Unit) * MathF.Sin(MathF.PI * _skip / _skipFor) : 0;

    /// <summary>Đặt dáng né lên dáng đang đứng, thêm cái đuôi ngoe nguẩy lúc trêu.</summary>
    void Strike()
    {
        float still = _turn[Tail];
        if (Mocking) _turn[Tail] += Wag * MathF.Sin(Time * 10) * Math.Min(1, 4 * (_sinceSlip - 0.3f));
        if (Bent) Twist(_turn);
        _turn[Tail] = still;
    }
}
