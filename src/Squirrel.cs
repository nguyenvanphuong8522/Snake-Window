using System.Numerics;

namespace SnakePet;

enum Act { Perch, Run, Leap, Air, Held, Eat, Sleep }
/// <summary>Một bữa: đưa icon vào tay, ngắm nghía, gặm thử, nhét vào má, chạy ra góc, lôi ra, ăn nốt, nuốt.</summary>
enum Meal { Bring, Look, Taste, Stuff, Flee, Unpack, Finish, Swallow }
enum Noise { None, Whee, Tune, Huh, Pop }

/// <summary>
/// Con sóc bay: chạy nhảy trên sàn và cạnh cửa sổ, trèo tường, tới chỗ cao thì dang màng lượn xuống; ôm icon gặm như gặm hạt dẻ.
/// Chỉ tính toán, không vẽ. Toạ độ là pixel màn hình, trục y hướng xuống; At là chỗ bàn chân.
/// </summary>
sealed partial class Squirrel
{
    public const int Bites = 26; // một icon gặm mấy miếng thì hết
    const int Tasted = 4;         // gặm thử mấy miếng rồi mới nhét vào má
    const float BringTime = 0.32f, LookTime = 1.7f, StuffTime = 0.6f, NibbleTime = 0.17f, ChewTime = 1.3f, TurnTime = 0.07f, LookBackTime = 0.36f, PivotTime = 0.42f, TailLate = 1.24f, WhiskTime = 0.3f, StandTime = 0.55f, BoltTime = 0.22f, RollTime = 0.85f, RiseTime = 1.7f, NapTime = 1.3f, SitTime = 0.42f; // bò dậy sau khi bị quăng, sau khi ngủ, và ngồi xuống lúc đang chạy

    readonly Random _dice;
    readonly float _dpi;

    public Act Act { get; private set; } = Act.Air;
    public Vector2 At { get; private set; }
    public Shot Shot { get; private set; } = Shot.Glide;
    /// <summary>Đuôi đang vẫy tới đâu, -1..1; má phồng cỡ nào, 0..4; nhấc khỏi mặt đất bao nhiêu; ngửa người mấy độ.</summary>
    public float Sway { get; private set; }
    public float Puff { get; private set; }
    public float Lift { get; private set; }
    public float Pitch { get; private set; }
    public bool Blink { get; private set; }
    /// <summary>Hướng "lên trên" của thân, tính theo góc quay từ chiều thẳng đứng, radian.</summary>
    public float Lean { get; private set; }
    /// <summary>Đang quay mặt sang đâu: 1 là phải, -1 là trái.</summary>
    public int Facing { get; private set; } = 1;
    public Flesh Flesh { get; } = new();
    /// <summary>Đang hoảng: há mồm trợn mắt.</summary>
    public bool Scared => Act == Act.Held || _limp;
    /// <summary>Vẻ mặt lúc này.</summary>
    public Mood Mood { get; private set; }
    /// <summary>Đang bị vung nhanh cỡ nào, 0..1: má rung theo.</summary>
    public float Rush { get; private set; }
    float _dizzy, _ouch, _whirl, _gasp; // còn choáng, còn nhăn mặt vì đau mấy giây; tay đang xoay nó được bao nhiêu radian; còn trợn mắt mấy giây
    public bool Dizzy => _dizzy > 0;

    void Feel(float dt)
    {
        float speed = (Act == Act.Held ? _pace : _limp ? _v : default).Length() / _dpi;
        Rush += (Math.Clamp((speed - 300) / 900, 0, 1) - Rush) * (1 - MathF.Exp(-dt * 12));
        (_ouch, _gasp) = (_ouch - dt, _gasp - dt);
        if (Eating) _dizzy = 0;
        else if (!Scared) _dizzy = Math.Max(0, _dizzy - dt); // như con rắn: đáp xuống rồi mới tính giờ
        bool fast = speed > (Mood == Mood.Scream ? 450 : 800);
        if (Scared && fast) _gasp = 1.1f;
        bool sneaking = Act == Act.Run && _side == Side.Top && !Dashing && _poised <= 0;
        // Rón rén thì ngó tới trước một lúc, rồi liếc ra sau xem có ai không.
        float glance = 0, since = 0;
        if (sneaking)
        {
            since = -(_peek -= dt); // từ lúc bắt đầu ngó ra sau
            glance = since is > 0 and < PeekTime ? -1 : 0.7f + 0.3f * MathF.Sin(Time * 2);
            if (since > PeekTime) _peek = Config.SquirrelPeek * Roll(0.7f, 1.3f);
        }
        else _peek = Math.Max(_peek, 0.8f);
        if (_poised > 0) glance = Glance; // đang né thì người giữ nguyên dáng
        Glance += (glance - Glance) * (1 - MathF.Exp(-dt * 9));
        // Mắt liếc trước, đầu quay theo sau.
        bool round = Pivoting && _pivot < 0.5f; // sắp quay người thì đầu quay trước
        _yaw = Scared || _limp ? 0 : Math.Clamp(_yaw + (round ? dt * 0.36f / LookBackTime : since is > 0.22f and < PeekTime || Mocking && _aft ? dt : -dt) / 0.36f, 0, 1);
        Mood = Eating && !Scared ? Act == Act.Eat ? Stage is Meal.Bring or Meal.Look ? Mood.Wonder : Mood.Munch : sneaking ? Mood.Sneak : Mood.Calm
            : _ouch > 0 ? Mood.Ouch
            : Scared && fast ? Mood.Scream
            : _dizzy > 0 ? Mood.Dizzy
            : _gasp > 0 ? Mood.Gasp
            : Act == Act.Held ? Mood.Sulk : _limp ? Mood.Gasp : Mocking ? Mood.Mock : sneaking ? Mood.Sneak : Mood.Calm;
        Look = Mood switch
        {
            Mood.Sneak => _yaw > 0.8f ? since < 1.35f ? 7 : 6 : _yaw > 0 ? 3 : (int)MathF.Round((Glance + 1) * 3), // quay ra sau: nín thở nhìn, thấy không có ai thì cười
            Mood.Wonder => _course % 0.9f < 0.5f ? 0 : 1, // nhìn xuống nhìn lên
            Mood.Munch => Chew(),
            Mood.Mock => (int)(Time * 1.6f) % 2,
            _ => 0,
        };
    }

    const float PeekTime = 2.1f; // một lần ngó ra sau
    float _peek = 5, _yaw;
    /// <summary>Đầu đang quay tới góc nào: 0 là nhìn tới trước, 1 chéo, 2 nhìn thẳng ra ngoài, 3 chéo bên kia, 4 là hẳn ra sau.</summary>
    public float View => 4 * (_roll > 0 ? MathF.Acos(MathF.Min(1, MathF.Abs(_headRoll))) / MathF.PI : Spinning && _whisk > 0 ? MathF.Max(_yaw, Plate.Ramp(0.2f, 1, _whisk)) : _yaw);

    /// <summary>Thân đang xoay quanh trục đứng: còn phải xoay bao nhiêu (radian) nữa mới tới đúng bên Facing. Đuôi xoay theo sau thân.</summary>
    public float BodySpin => _whisk > 0 ? MathF.PI * Plate.Ramp(0, 1, _whisk) : Left(Plate.Ramp(0, 1, _pivot));
    public float TailSpin => _whisk > 0 ? MathF.PI * Plate.Ramp(0, 0.8f, _whisk) : Left(Plate.Ramp(0.06f, TailLate, _pivot));
    float Left(float done) => MathF.PI * (_pivot < 0.5f ? done : 1 - done);
    public bool Spinning => (_pivot > 0 || _whisk > 0) && Flesh.Shot == Shot.Rig;
    /// <summary>Đang xoay giữa không trung, người có thể đang dốc; trục xoay khi ấy đi qua giữa thân.</summary>
    public bool Aloft => _whisk > 0 && _high;
    bool _high;
    public float Axis => Aloft ? Flesh.Middle.X : At.X;
    /// <summary>Một điểm trên đầu, trên thân giờ nhìn thấy ở đâu, khi người đang xoay.</summary>
    public Vector2 Seen(Vector2 p) => Spinning ? new(Axis + (p.X - Axis) * MathF.Cos(BodySpin), p.Y) : p;
    float _bodyRoll = 1, _headRoll = 1; // đang lăn từ nằm ngửa sang nằm sấp: cosin của góc đã quay
    public bool Rolling => _roll > 0;
    /// <summary>Cái đầu đang quay mặt về bên nào; chỉ khác Facing lúc lăn người, vì đầu quay trước.</summary>
    public int HeadSide => _roll > 0 && _headRoll < 0 != _bodyRoll < 0 ? -Facing : Facing;
    float _pivot; // đang quay người tới đâu, 0..1, rồi cái đuôi còn quét nốt tới TailLate; nửa đầu còn quay mặt về hướng cũ
    float _whisk; // quay phắt: Facing đổi ngay, còn hình thì xoay nốt từ 1 về 0
    /// <summary>Đang đứng dưới đất mà phải quay ra sau thì quay từ từ; đang ôm đồ ăn hay đang bay thì quay phắt.</summary>
    bool Pivoting => _pivot is > 0 and < 1 || _dir != Facing && _side == Side.Top && Act is Act.Run or Act.Perch && !Eating && !Begging && !_limp && Flesh.Shot == Shot.Rig;
    /// <summary>Đang ngó tới trước (1) hay liếc ra sau (-1).</summary>
    public float Glance { get; private set; }
    /// <summary>Mắt và miệng đang ở nấc nào của vẻ mặt này, xem SquirrelPainter.Act.</summary>
    public int Look { get; private set; }

    /// <summary>Miệng lúc ăn: cắn thì há ra ngậm vào theo từng miếng, ngừng cắn thì ngậm miệng nhai, mắt híp lại.</summary>
    int Chew()
    {
        if (Nibbling) return _nibble < NibbleTime * 0.35f ? 2 : _nibble < NibbleTime * 0.65f ? 1 : 0;
        if (Stage is Meal.Stuff or Meal.Unpack) return _course is > 0.08f and < StuffTime * 0.75f ? 2 : 0;
        float t = Time * 2.4f % 1;
        return 4 + (t < 0.3f ? 1 : t < 0.5f ? 0 : t < 0.8f ? 3 : 0);
    }

    /// <summary>Choáng tới lúc vừa ngồi dậy xong là tỉnh.</summary>
    void Stun() { if (Config.DizzySeconds > 0) _dizzy = RiseTime - 0.6f + 0.6f * Config.DizzySeconds; }
    /// <summary>Hai tay đang giơ lên: ôm icon, xin ăn hay chùi mặt.</summary>
    public bool HandsUp { get; private set; }
    static readonly Vector2 Hug = new(31, 48); // ôm icon ở đâu, so với bàn chân
    bool _seated, _prop; // _prop là phải chống tay bò dậy
    readonly Vector2[] _lay = new Vector2[Bones.Count]; // dáng lúc bắt đầu ngồi dậy
    float _riseFor = 1;
    bool _back; // đang nằm ngửa
    /// <summary>Đã ngồi hẳn xuống chưa, 0..1: ngồi thì bụng xệ, đùi phè ra, đuôi xù.</summary>
    public float Seated { get; private set; }
    public bool Sitting => _seated && Seated > 0.4f;
    readonly Vector2[] _pose = new Vector2[Bones.Count]; // bộ xương đang muốn đứng dáng nào
    public float Squash { get; private set; }
    /// <summary>Một đơn vị của dáng bằng mấy pixel.</summary>
    public float Unit => 0.88f * _dpi * _size;
    public float Dpi => _dpi;
    /// <summary>Chỗ cần trống phía trên một cạnh thì nó mới đứng được.</summary>
    public float Clearance => 70 * Unit;
    public float Time { get; private set; }

    float _beat, _hop, _halt; // đang ở đâu trong cú nhảy, 0..1; cú này xa bao nhiêu; còn đứng khựng ngó nghiêng mấy giây
    int _hops, _way;
    float _flung, _size = 1, _t, _wait = 1, _open, _spin, _knock, _squashing, _turning, _stand, _roll, _calm, _rise, _hush;
    int _dir = 1;
    Vector2 _v;
    long _owner;
    Side _side = Side.Top;
    float _rel;               // chỗ đang đứng, tính từ góc của khối
    float _goal;              // chạy tới đâu trên cạnh này
    Action<World>? _then;     // tới nơi thì làm gì
    (long Owner, Side Side, float Rel) _land; // chỗ sắp nhảy tới
    float _leapFor;
    bool _sitting = true, _clings, _home, _voyage, _limp, _reeling, _rose;
    Vector2? _aim;            // đang bay chéo màn hình tới chỗ này
    Noise _noise;

    /// <summary>0 là con non, 1 là con già.</summary>
    public float Age { get; private set; }
    public float Size => _size;
    public Build Build => Flesh.Build;

    public Squirrel(float dpi, float size, int? seed = null, float age = 0.5f)
    {
        (_dpi, _size, Age) = (dpi, size, age);
        Flesh.Build = Build.Of(age);
        _dice = seed is { } s ? new Random(s) : new Random();
        Flesh.Unit = Unit;
        Flesh.Wear(Shot, Stand);
    }

    float Roll(float a, float b) => a + (b - a) * _dice.NextSingle();
    static Vector2 Up(float lean) => new(MathF.Sin(lean), -MathF.Cos(lean));
    static float LeanOf(Side side) => side switch { Side.Top => 0, Side.Right => MathF.PI / 2, Side.Left => -MathF.PI / 2, _ => MathF.PI };

    /// <summary>Từ hệ của dáng (y lên) ra màn hình.</summary>
    public Vector2 Out(Vector2 p)
    {
        Vector2 n = Up(Lean), t = new(-n.Y, n.X);
        return At + (t * p.X * Facing + n * p.Y) * Unit;
    }

    /// <summary>Một điểm trên tranh nằm ở đâu khi đứng đúng dáng, chân ở gốc, chưa nghiêng: đuôi vẫy, đầu gật, thở, co duỗi khi chạy, ngửa người đều tính ở đây.</summary>
    Vector2 Pose(Shot shot, Vector2 p, int joint)
    {
        var plate = Plate.Of(shot);
        p = shot == Shot.Rig ? Build.Place(_pose, joint) : Build.Warp(plate, p);
        p = Plate.Swing(p, plate.Wag, -1.7f * Sway);
        if (plate.Breath != 0) p.Y = plate.Foot.Y + (p.Y - plate.Foot.Y) * (1 + plate.Breath * Sway);
        if (Pitch != 0)
        {
            var (sin, cos) = MathF.SinCos(-Pitch * MathF.PI / 180);
            Vector2 middle = new(plate.Size.Width * 0.5f, plate.Size.Height * 0.55f), d = p - middle;
            p = middle + new Vector2(d.X * cos - d.Y * sin, d.X * sin + d.Y * cos);
        }
        var u = plate.Unit(p);
        float wide = u.X * (1 - 0.3f * Math.Min(1, _turning / TurnTime));
        return new Vector2(wide * (1 + 0.6f * Squash) * Facing, -(u.Y * (1 - Squash) + Lift)) * Unit;
    }

    /// <summary>Ngược lại: một điểm trên màn hình thì ứng với chỗ nào trên tranh lúc đứng thẳng.</summary>
    Vector2 Unpose(Vector2 p)
    {
        p = Rotate(p - At, -Lean) / Unit;
        var plate = Plate.Of(Shot.Rig);
        return plate.Foot + new Vector2(p.X * Facing, p.Y) * Plate.Scale;
    }

    static Vector2 Rotate(Vector2 p, float lean)
    {
        var (sin, cos) = MathF.SinCos(lean);
        return new(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos);
    }

    Vector2 Stand(Shot shot, Vector2 p, int joint) => At + Rotate(Pose(shot, p, joint), Lean);

    /// <summary>Icon đang cầm nằm ở đâu trên màn hình và xoay mấy độ; nó đi theo bàn tay (hay cái miệng) đang rung lắc.</summary>
    public Vector2 FoodPlace
    {
        get
        {
            var plate = Plate.Of(Flesh.Shot);
            if (Act == Act.Eat && Flesh.Shot == Shot.Rig) return At + Rotate(new Vector2(Food.X * Facing, -Food.Y) * Unit, Lean) + Flesh.Joint((int)Joint.Snout) - Stand(Shot.Rig, default, (int)Joint.Snout);
            if (Flesh.Shot == Shot.Rig) return Seen(Vector2.Lerp(Flesh.Joint((int)Joint.Snout), Flesh.Joint((int)Joint.Neck), 0.25f));
            var grip = plate.Mouth;
            return Stand(Flesh.Shot, plate.Foot + new Vector2(Food.X, -Food.Y) * Plate.Scale, 0) + Flesh.Find(grip) - Stand(Flesh.Shot, grip, 0);
        }
    }
    public float FoodAngle => (Lean * 180 / MathF.PI) - FoodTurn * Facing;

    Vector2 In(Vector2 screen)
    {
        Vector2 n = Up(Lean), t = new(-n.Y, n.X), d = (screen - At) / Unit;
        return new(Vector2.Dot(d, t) * Facing, Vector2.Dot(d, n));
    }

    public void Grow(float size, float age)
    {
        _size = size;
        if (MathF.Abs(age - Age) < 0.002f && age is > 0 and < 1 || age == Age) return;
        Age = age;
        Flesh.Build = Build.Of(age);
    }

    /// <summary>Nhớ lại dáng đang có, để dáng mới bắt đầu từ đó.</summary>
    void Recall()
    {
        for (int i = 0; i < Bones.Count; i++) _lay[i] = Unpose(Flesh.Joint(i));
        Build.Undo(_lay);
    }

    // ------------------------------------------------------------------ ra vào, cho ngủ

    public void Drop(Vector2 at)
    {
        At = at;
        _dir = _dice.Next(2) * 2 - 1;
        Fall(default);
        Lean = 0;
        Flesh.Forget();
        Flesh.Wear(Shot, Stand);
    }

    /// <summary>Bật thì về góc màn hình cuộn tròn lại ngủ, tắt thì dậy.</summary>
    public void Rest(bool on)
    {
        _home = on;
        if (Act == Act.Sleep && !on) Perch(1, true);
        if (on) _voyage = false;
        if (on && Act == Act.Run && !Eating) Perch(0, false); // bỏ chuyện đang làm dở mà về ngủ luôn
        if (Act == Act.Perch) _wait = 0;
    }

    /// <summary>Ngủ ở đâu, tính theo x.</summary>
    public float Home { get; set; }
    public bool Asleep => Act == Act.Sleep && _t > 1.5f;
    /// <summary>Đứng yên, chỉ có đuôi ve vẩy: vẽ thưa được.</summary>
    public bool Quiet => Act == Act.Perch && !Begging && _t > 0.8f && _rise <= 0 && _dizzy <= 0 && !Spinning && !Dodging || Asleep;

    /// <summary>Làm mẫu trong cửa sổ chính: ngồi yên hay ngủ, chỉ chớp mắt và ve vẩy đuôi. Không có dt là vào dáng ngay.</summary>
    public void Model(bool asleep, World world, float? dt = null)
    {
        var act = asleep ? Act.Sleep : Act.Perch;
        if (Act != act)
        {
            Attach(world, -1, Side.Top, 1500, 10);
            Perch(1, true);
            (Act, Lean, _dir, Facing) = (act, 0, 1, 1);
            Flesh.Forget();
        }
        // Bước dài quá thì cái nhún người bị giật quá đà. Lúc nào cũng còn phải đợi, kẻo nó hết kiên nhẫn mà đứng dậy bỏ đi.
        for (float left = Math.Min(dt ?? 2, 2); left > 0; left -= 0.02f)
        {
            _wait = 1;
            Step(Math.Min(left, 0.02f), world);
        }
    }

    // ------------------------------------------------------------------ bị nắm

    Vector2 _hand, _grip, _gripSpeed, _pace; // con trỏ; chỗ đang nắm, vận tốc của nó, và vận tốc ấy đã làm mượt
    /// <summary>Tay thấy nặng cỡ nào, tính như con rắn: 1 là rắn cỡ 1.</summary>
    float Heft => 1.45f * Config.HeldWeight * MathF.Pow(Unit / (0.88f * _dpi), 0.35f);
    /// <summary>Rơi nặng như con rắn.</summary>
    float Weight => Config.Gravity * _dpi;

    public void Grab(Vector2 at)
    {
        // Nắm trúng tay, chân, đuôi hay đầu thì dính đúng chỗ ấy, phần còn lại lủng lẳng bên dưới.
        var bone = Flesh.Under(at);
        (Act, Shot, _limp) = (Act.Held, Shot.Rig, false);
        (Sway, Lift, Pitch, Squash, _squashing, _turning, _rise) = (0, 0, 0, 0, 0, 0, 0);
        Bones.Fill(_pose, Bones.Limp, 0);
        Flesh.Wear(Shot.Rig, Stand);
        Flesh.Hold(bone, at);
        _hand = _grip = at;
        _gripSpeed = _pace = default;
        (_t, _spin, _then) = (0, 0, null);
        (_whirl, _gasp, _reeling, _pivot, _whisk, _roll) = (0, 1.1f, false, 0, 0, 0);
        (Begging, _aim, _voyage, _soar, _climbs) = (false, null, false, false, false);
        (_slips, _mash) = (0, 0);
        Unbend();
    }

    public void MoveHeld(Vector2 at) => _hand = at;

    public void Release()
    {
        if (Act != Act.Held) return;
        // Bay theo chỗ đang nắm chứ không theo con trỏ: nó nặng nên trễ theo tay, phải vung thật sự mới bay xa.
        float most = 3200 * _dpi, speed = _pace.Length();
        // Nhấc lên đủ cao rồi thả, dù nhấc nhanh, thì nó tự bung màng mà lượn. Thấp quá, quăng mạnh sang ngang, dộng xuống, hay đang choáng thì rơi.
        bool gentle = _dizzy <= 0 && _above >= Config.SquirrelGlideHeight * _dpi && new Vector2(_pace.X, _pace.Y < 0 ? 0.35f * _pace.Y : _pace.Y).Length() < Config.SquirrelGlideThrow * _dpi;
        if (speed > Config.DizzyThrow * _dpi && !gentle) Stun();
        var v = speed > most ? _pace * (most / speed) : _pace;
        Fall(v);
        if (gentle)
        {
            Flesh.LetGo();
            (_soar, _spin, _t, _v) = (true, 0, 0.1f, v * 0.5f);
            _dir = MathF.Abs(v.X) > 250 * _dpi ? Math.Sign(v.X) : Facing;
            return;
        }
        // Buông ra là cả thân mềm oặt bay theo đà, lát sau mới gượng lại được.
        (_limp, _spin) = (true, 0);
        Flesh.LetGo();
        Flesh.Push((v - Flesh.Drift) * (0.9f * Math.Clamp((speed / _dpi - 250) / 750, 0, 1)));
    }

    float _above; // đang bị xách cách chỗ đứng bên dưới bao xa
    bool _soar; // vừa được thả nhẹ: xoay người lại cho bụng xuống dưới rồi lượn
    float _slack = 60; // khớp được trễ xa dáng đang theo tối đa chừng này; vừa thả tay ra thì thân còn đang treo nên cho rộng
    bool _climbs; // vừa ăn xong: trèo lên thành gần nhất

    // ------------------------------------------------------------------ ăn

    /// <summary>Icon đang ở ngay trước mặt: đứng lên giơ tay xin.</summary>
    public bool Begging { get; set; }
    public bool Eating { get; private set; }
    /// <summary>Đã gặm mấy miếng.</summary>
    public int Bitten { get; private set; }
    /// <summary>Icon đang ở đâu, trong hệ của dáng; to cỡ nào; xoay mấy độ.</summary>
    public Vector2 Food { get; private set; }
    public float FoodSize { get; private set; }
    public float FoodTurn { get; private set; }
    public Meal Stage { get; private set; }
    /// <summary>Đang ngắm cái icon lạ, dấu hỏi trên đầu hiện tới đâu, 0..1; âm là không có.</summary>
    public float Wonder => Eating && Act == Act.Eat && Stage == Meal.Look ? Math.Min(1, _course / LookTime) : -1;
    float _plate, _nibble, _course, _portion;
    Vector2 _from;

    readonly List<(float Age, float Size)> _belly = [];
    public IReadOnlyList<(float Age, float Size)> Stomach => _belly;
    public int Holding => _belly.Count + (Eating ? 1 : 0);
    public bool Full => Eating || _belly.Count >= Config.MostIcons;

    public void Refill(float age, float size) => _belly.Add((Math.Max(0, age), size));

    /// <summary>Thả cho ăn ở chỗ này; icon là cỡ icon trên desktop.</summary>
    public bool Feed(Vector2 at, float icon)
    {
        if (Full || Act == Act.Held) return false;
        Eating = true;
        _portion = icon;
        _plate = Math.Clamp(icon * _dpi / Unit * 0.72f, 26, 46);
        (_nibble, _course, Stage, Bitten) = (0, 0, Meal.Bring, 0);
        _from = at;
        FoodSize = _plate;
        Begging = false;
        if (Act is Act.Perch or Act.Run or Act.Sleep && _side == Side.Top) StartEating();
        else if (Act is Act.Perch or Act.Run) Fall(Up(LeanOf(_side)) * 160 * Unit); // đang bám tường: ngậm lấy rồi lượn xuống ăn
        return true;
    }

    void StartEating() => (Act, _t, _then, _sitting) = (Act.Eat, 0, null, true);

    /// <summary>Ăn nốt ngay lập tức, để cất nó đi mà không bỏ dở bữa.</summary>
    public void Gobble()
    {
        if (!Eating) return;
        Swallow();
        if (Act is Act.Eat or Act.Run) Perch(1, true);
    }

    void Swallow()
    {
        Eating = false;
        FoodSize = 0;
        _belly.Add((0, _portion));
    }

    /// <summary>Gọi theo thời gian thật, kể cả khi đang ẩn.</summary>
    public void Digest(float dt)
    {
        for (int i = 0; i < _belly.Count; i++) _belly[i] = (_belly[i].Age + dt, _belly[i].Size);
        _belly.RemoveAll(m => m.Age >= Config.DigestSeconds);
    }

    // ------------------------------------------------------------------ một bước

    public void Step(float dt, World world)
    {
        Time += dt;
        _t += dt;
        Flesh.Unit = Unit;
        Evading(dt);
        switch (Act)
        {
            case Act.Held: Dangle(dt, world); break;
            case Act.Leap: Hop(dt, world); break;
            case Act.Air: Fly(dt, world); break;
            default: Stay(dt, world); break;
        }
        Feel(dt);
        Animate(dt);
        Flesh.Axis = null;
        if (Act == Act.Held || _limp) return;
        Flesh.Wear(Shot, Stand);
        bool standing = _side == Side.Top && Act is Act.Perch or Act.Run or Act.Eat or Act.Sleep;
        Flesh.Room = Around(world, At - new Vector2(0, 40 * Unit));
        _slack = _soar ? 400 : Math.Max(60, _slack - 1400 * dt);
        Flesh.Follow(dt, (p, i) => Pose(Shot, p, i), At, Lean, _poised > 0 ? 2.4f : _seated ? 1.4f : Shot == Shot.Rig ? _soar ? 0.12f + 0.6f * Plate.Ramp(0.1f, 0.34f, _t) : 2.4f : Act == Act.Air ? 0.4f + 0.5f * _open : 1, standing ? At.Y : null, Unit, _slack);
        if (Spinning) Flesh.Axis = Axis;
    }

    /// <summary>Quanh chỗ này có những thành màn hình nào, để thân đập vào thì bẹp lại chứ không lọt qua.</summary>
    static Box Around(World world, Vector2 at)
    {
        float left = float.MinValue, top = float.MinValue, right = float.MaxValue;
        // Lỡ văng quá góc màn hình thì tính theo chỗ gần nhất bên trong.
        Vector2 inside = at;
        float best = float.MaxValue;
        foreach (var screen in world.Screens)
        {
            var near = Vector2.Clamp(at, new(screen.L + 2, screen.T + 2), new(screen.R - 2, screen.B - 2));
            float far = Vector2.DistanceSquared(near, at);
            if (far < best) (best, inside) = (far, near);
        }
        at = inside;
        float y = at.Y;
        foreach (var s in world.Segments)
        {
            if (s.Owner >= 0) continue;
            if (s.Side == Side.Right && s.Line <= at.X + 2 && y >= s.A && y <= s.B) left = Math.Max(left, s.Line);
            else if (s.Side == Side.Left && s.Line >= at.X - 2 && y >= s.A && y <= s.B) right = Math.Min(right, s.Line);
            else if (s.Side == Side.Bottom && s.Line <= y && at.X >= s.A && at.X <= s.B) top = Math.Max(top, s.Line);
        }
        return new(left, top, right, float.MaxValue);
    }

    /// <summary>Đang đứng trên một cạnh nào đó: đi theo nó khi cửa sổ bị kéo, hết chỗ đứng thì rơi.</summary>
    void Stay(float dt, World world)
    {
        if (!Hold(world, out var ground)) { Fall(default); return; }
        if (Eating && (Act == Act.Perch || Act == Act.Run && Stage != Meal.Flee))
        {
            // Vừa đáp xuống với món ăn trên miệng: ngồi xuống ăn, đang bám tường thì bay xuống đã.
            if (_side == Side.Top) StartEating(); else Fall(Up(LeanOf(_side)) * 160 * Unit);
            return;
        }
        switch (Act)
        {
            case Act.Run: Run(dt, world, ground); break;
            case Act.Eat: Dine(dt, ground); break;
            case Act.Sleep: break;
            default:
                if (Begging) { _wait = Math.Max(_wait, 0.8f); _sitting = true; }
                if ((_wait -= dt) <= 0 && _rise <= 0 && _dizzy <= 0 && Shot != Shot.Sleep) Decide(world, ground); // ngồi dậy xong đã rồi mới tính chuyện khác
                break;
        }
    }

    static bool Flat(Side side) => side is Side.Top or Side.Bottom;

    bool Hold(World world, out Segment ground)
    {
        ground = default;
        if (!world.TryGet(_owner, out var solid)) return false;
        float t = _rel + (Flat(_side) ? solid.Box.L : solid.Box.T);
        if (!world.Find(_owner, _side, t, 10 * _dpi, out ground)) return false;
        t = Math.Clamp(t, ground.A, ground.B);
        At = Flat(_side) ? new(t, ground.Line) : new(ground.Line, t);
        _reach = (ground.A + 14 * Unit, ground.B - 14 * Unit);
        return true;
    }

    float Here => Flat(_side) ? At.X : At.Y;

    bool Attach(World world, long owner, Side side, float t, float tolerance)
    {
        if (!world.TryGet(owner, out var solid) || !world.Find(owner, side, t, tolerance, out var seg)) return false;
        t = Math.Clamp(t, seg.A, seg.B);
        (_owner, _side, _rel) = (owner, side, t - (Flat(side) ? solid.Box.L : solid.Box.T));
        At = Flat(side) ? new(t, seg.Line) : new(seg.Line, t);
        return true;
    }

    void Perch(float wait, bool sit)
    {
        (Act, _t, _wait, _sitting, _then) = (Act.Perch, 0, wait, sit && _side == Side.Top, null);
    }

    /// <summary>Xong một việc dưới đất: nghỉ một lát, hay làm việc khác luôn mà không ngồi xuống.</summary>
    void Next(World world, bool sit = true)
    {
        if (Config.SquirrelIdle <= 0 && _side == Side.Top && Hold(world, out var ground)) Decide(world, ground);
        else Perch(Idle(), sit);
    }

    /// <summary>Ngồi nghỉ bao lâu; không cho nghỉ thì chỉ kịp lấy lại thăng bằng.</summary>
    float Idle() => Config.SquirrelIdle <= 0 ? 0.1f : Roll(0.35f, 1) * Config.SquirrelIdle;

    void Fall(Vector2 v)
    {
        (Act, _t, _v, _open, _then, _pivot, _whisk, _roll) = (Act.Air, 0, v, 0, null, 0, 0, 0);
        (_aim, _voyage, _limp, _reeling, _soar) = (null, false, false, false, false);
        Unbend();
        _clings = _dice.Next(2) == 0;
        if (MathF.Abs(v.X) > 30 * _dpi) _dir = Math.Sign(v.X);
        _spin = v.Length() > 1500 * _dpi ? _dir * 9 : 0;
    }

    // ------------------------------------------------------------------ nghĩ xem làm gì

    void Decide(World world, Segment ground)
    {
        if (_side != Side.Top) { Kick(world); return; }
        bool floor = world.TryGet(_owner, out var solid) && solid.IsScreen;
        float inset = (floor ? 60 : 34) * Unit, left = ground.A + inset, right = ground.B - inset;
        if (_home)
        {
            bool reachable = floor && Home > ground.A && Home < ground.B;
            if (!reachable && !floor) { LeapOff(ground, Home > At.X ? 1 : -1); return; }
            RunTo(reachable ? Math.Clamp(Home, left, Math.Max(left, right)) : At.X, _ => (Act, _t, _dir) = (Act.Sleep, 0, -1));
            return;
        }
        if (_climbs)
        {
            _climbs = false;
            if (floor && Voyage(world, ground, true)) return;
        }
        if (right <= left) { if (floor) Perch(3, true); else LeapOff(ground, _dice.Next(2) * 2 - 1); return; }

        float whim = _dice.NextSingle();
        if (whim < 0.3f && Config.SquirrelIdle > 0) { Perch(Idle(), true); return; }
        if (whim < 0.58f) { Wander(left, right); return; }
        if (floor) { if (whim > 0.58f + Config.SquirrelFly || !Voyage(world, ground)) Climb(world, ground, left, right); return; }
        if (whim < 0.7f && HopUp(world)) return;
        LeapOff(ground, _dice.Next(2) * 2 - 1);
    }

    /// <summary>Đi tới một chỗ khác, đủ xa để ra một chuyến đi chứ không nhích tới nhích lui.</summary>
    void Wander(float left, float right)
    {
        float goal = Roll(left, right), least = Math.Min(220 * Unit, (right - left) / 3);
        for (int i = 0; i < 6 && MathF.Abs(goal - At.X) < least; i++) goal = Roll(left, right);
        RunTo(goal, w => Next(w, _dice.Next(3) > 0));
    }

    /// <summary>Chạy tới một cạnh đứng với tới được rồi trèo lên.</summary>
    void Climb(World world, Segment ground, float left, float right)
    {
        float reach = 190 * Unit;
        var ways = world.Segments.Where(s => s.Side is Side.Left or Side.Right && s.Length > 110 * Unit && s.B > ground.Line - reach && s.A < ground.Line - 150 * Unit
            && s.Line > ground.A - 2 && s.Line < ground.B + 2).ToList();
        if (_dice.Next(3) == 0 && HopUp(world) || ways.Count == 0) { if (Act == Act.Perch) Wander(left, right); return; }
        var way = ways[_dice.Next(ways.Count)];
        float away = way.Side == Side.Left ? -1 : 1, hang = Math.Min(way.B - 12 * Unit, ground.Line - 46 * Unit);
        world.TryGet(way.Owner, out var solid);
        float rel = hang - solid.Box.T;
        RunTo(Math.Clamp(way.Line + away * 46 * Unit, left, right), w =>
        {
            LeapTo(w, way.Owner, way.Side, rel, w2 =>
            {
                if (!Hold(w2, out var wall)) return;
                float top = wall.A + 40 * Unit;
                bool crest = !solid.IsScreen && w2.TryGet(_owner, out var box) && wall.A - box.Box.T < 4 && w2.Find(_owner, Side.Top, wall.Line, 30 * Unit, out _);
                float goal = crest ? top : Math.Max(top + 50 * Unit, wall.A + wall.Length * Roll(0.08f, 0.5f));
                RunTo(goal, w3 =>
                {
                    if (!crest || !w3.TryGet(_owner, out var b)) { Perch(Roll(0.6f, 2.2f), false); return; }
                    LeapTo(w3, _owner, Side.Top, (_side == Side.Left ? 1 : -1) * 44 * Unit + (_side == Side.Left ? 0 : b.Box.Width), _ => Perch(Idle(), true));
                });
            });
        });
    }

    /// <summary>Trèo thành màn hình lên gần góc trên, chừa chỗ cho mấy nút của cửa sổ, rồi bay chéo xuống góc dưới bên kia.</summary>
    bool Voyage(World world, Segment ground, bool nearest = false)
    {
        var walls = world.Segments.Where(s => s.Owner < 0 && s.Side is Side.Left or Side.Right && s.Length > 430 * Unit && s.B > ground.Line - 60 * Unit
            && (MathF.Abs(s.Line - ground.A) < 4 || MathF.Abs(s.Line - ground.B) < 4)).ToList();
        if (walls.Count == 0) return false;
        var wall = nearest ? walls.MinBy(s => MathF.Abs(s.Line - At.X)) : walls[_dice.Next(walls.Count)];
        world.TryGet(wall.Owner, out var solid);
        float away = wall.Side == Side.Left ? -1 : 1, rel = ground.Line - 60 * Unit - solid.Box.T;
        float foot = wall.Line + away * 46 * Unit;
        if (nearest && (At.X - foot) * away < 24 * Unit) foot = At.X; // đang ở ngay chân tường rồi thì nhảy lên luôn
        RunTo(foot, w => LeapTo(w, wall.Owner, wall.Side, rel, w2 =>
        {
            if (!Hold(w2, out var now)) return;
            RunTo(now.A + 48 * _dpi + 85 * Unit, _ => { Perch(1, false); _voyage = true; });
        }));
        return true;
    }

    /// <summary>Nhảy vọt lên một cạnh trên ở gần.</summary>
    bool HopUp(World world)
    {
        var tops = world.Segments.Where(s => s.Side == Side.Top && !s.Tight && s.Owner != _owner && s.Length > 90 * Unit
            && s.Line < At.Y - 40 * Unit && s.Line > At.Y - 330 * Unit && s.A < At.X + 260 * Unit && s.B > At.X - 260 * Unit).ToList();
        if (tops.Count == 0) return false;
        var top = tops[_dice.Next(tops.Count)];
        if (!world.TryGet(top.Owner, out var solid)) return false;
        float x = Math.Clamp(At.X + Roll(-200, 200) * Unit, top.A + 36 * Unit, top.B - 36 * Unit);
        LeapTo(world, top.Owner, Side.Top, x - solid.Box.L, _ => Perch(Idle(), true));
        return true;
    }

    /// <summary>Chạy ra mép rồi lao xuống lượn.</summary>
    void LeapOff(Segment ground, int dir) => RunTo(dir > 0 ? ground.B - 6 * Unit : ground.A + 6 * Unit, _ =>
    {
        _dir = dir;
        Fall(new Vector2(dir * 300, -330) * Unit);
    });

    /// <summary>Đạp khỏi tường rồi lượn ra xa.</summary>
    void Kick(World world)
    {
        int away = _side == Side.Left ? -1 : 1;
        _dir = away;
        At += new Vector2(away * 4 * Unit, 0);
        bool far = _voyage;
        var from = At;
        Fall(new Vector2(away * 330, -260) * Unit);
        if (!far) return;
        // Nhắm vào cạnh màn hình phía đối diện, thấp hơn chỗ này một quãng.
        Segment? wall = null;
        foreach (var s in world.Segments)
            if (s.Owner < 0 && s.Side == (away > 0 ? Side.Left : Side.Right) && s.Length > 300 * Unit && from.Y > s.A && from.Y < s.B && (s.Line - from.X) * away > 300 * Unit
                && (wall is not { } w || MathF.Abs(s.Line - from.X) < MathF.Abs(w.Line - from.X))) wall = s;
        if (wall is { } goal) _aim = new(goal.Line - away * Nose, Math.Min(from.Y + (goal.B - from.Y) * Roll(0.3f, 0.6f), goal.B - 150 * Unit));
    }

    /// <summary>Vừa nhét đồ ăn đầy má: phóng bốn chân ra góc chứ không rón rén.</summary>
    bool Dashing => Act == Act.Run && _side == Side.Top && Eating && Stage == Meal.Flee;
    float _standFor = StandTime;

    void RunTo(float goal, Action<World> then)
    {
        (Act, _t, _goal, _then, _sitting) = (Act.Run, 0, goal, then, false);
        (_beat, _hop, _hops, _halt) = (1, 0, 0, 0);
    }

    void Run(float dt, World world, Segment ground)
    {
        if (Begging && _side == Side.Top) { Perch(1, true); return; }
        if (_poised > 0) return;
        float goal = Math.Clamp(_goal, ground.A, ground.B), left = goal - Here;
        if (_halt > 0) { _halt -= dt; return; }
        bool hurry = Eating || _home, flat = Flat(_side) && !Dashing;
        if (_beat >= 1)
        {
            // Hết một vòng: tới nơi thì thôi, chưa tới thì thêm vòng nữa. Dưới đất rón rén hai chân, trên tường leo bốn chân.
            float far = MathF.Abs(left) / Unit;
            if (far > 0.5f)
            {
                if (Config.SquirrelIdle > 0 && _hops >= 4 && far > 200 && !hurry && flat && _dice.NextSingle() < 0.3f) // sóc hay chạy một đoạn rồi khựng lại ngó
                {
                    (_hops, _halt) = (0, 0.5f + 0.7f * _dice.NextSingle());
                    return;
                }
                float most = flat ? Bones.Pace * (_hops == 0 ? 0.6f * Config.SquirrelStride : hurry ? MathF.Max(Config.SquirrelStride, MathF.Min(1.15f * Config.SquirrelStride, 1.8f)) : Config.SquirrelStride) : Dashing ? _hops == 0 ? 120 : Bones.Stride : _hops == 0 ? 115 : 130;
                (_beat, _hop, _way) = (_beat < 2 ? _beat - 1 : 0, far / MathF.Ceiling(far / most), Math.Sign(left));
                _hops++;
                // Trên tường, "sang phải" của thân là đi xuống hay đi lên tuỳ bên.
                _dir = _side == Side.Left ? -_way : _way;
            }
        }
        if (_side == Side.Top && _beat < 1 && (_stand > 0 || Pivoting)) return; // còn đang đứng dậy, đang quay người thì chưa bước
        if (_beat < 1)
        {
            float rate = flat ? Config.SquirrelSteps / 2 * (hurry ? Config.SquirrelHurry : 1) : (Dashing ? 2.6f * Config.SquirrelDash : hurry ? 2.6f : 2.05f) * (1.35f - 0.35f * Math.Min(1, _hop / Bones.Stride)), part = Math.Min(rate * dt * (flat ? 1.2f - 0.65f * MathF.Cos(2 * MathF.Tau * _beat) : 1), 1 - _beat); // rón rén: chân nhấc cao thì khựng một nhịp, rồi mới bước tới
            _beat += part;
            if (left * _way > 0) _rel += _way * Math.Min(MathF.Abs(left), _hop * Unit * part);
            return;
        }
        var then = _then;
        _then = null;
        if (then == null) Next(world);
        else then(world);
    }

    // ------------------------------------------------------------------ trên không

    Action<World>? _landed;
    float Pull => 3000 * Unit;

    void LeapTo(World world, long owner, Side side, float rel, Action<World> landed)
    {
        if (!Spot(world, owner, side, rel, out var to)) { Perch(1, true); return; }
        var way = to - At;
        _leapFor = Math.Clamp(way.Length() / (740 * Unit), 0.22f, 0.56f);
        _v = new Vector2(way.X / _leapFor, way.Y / _leapFor - Pull * _leapFor / 2);
        if (MathF.Abs(way.X) > 4) _dir = Math.Sign(way.X);
        (Act, _t, _land, _landed, _then) = (Act.Leap, 0, (owner, side, rel), landed, null);
    }

    static bool Spot(World world, long owner, Side side, float rel, out Vector2 at)
    {
        at = default;
        if (!world.TryGet(owner, out var solid)) return false;
        float t = rel + (Flat(side) ? solid.Box.L : solid.Box.T);
        if (!world.Find(owner, side, t, 60, out var seg)) return false;
        t = Math.Clamp(t, seg.A, seg.B);
        at = Flat(side) ? new(t, seg.Line) : new(seg.Line, t);
        return true;
    }

    void Hop(float dt, World world)
    {
        _v.Y += Pull * dt;
        At += _v * dt;
        if (_t < _leapFor) return;
        var (owner, side, rel) = _land;
        if (!Spot(world, owner, side, rel, out var to) || Vector2.Distance(to, At) > 90 * Unit || !world.TryGet(owner, out var solid)
            || !Attach(world, owner, side, rel + (Flat(side) ? solid.Box.L : solid.Box.T), 60)) { Fall(_v * 0.3f); return; }
        Touch(Flat(side) ? MathF.Abs(_v.Y) : 0);
        var landed = _landed;
        _landed = null;
        landed?.Invoke(world);
    }

    /// <summary>Vừa bị quăng: thân là một khối mềm bay theo đà, đập đâu bẹp đấy rồi dội lại; lắng xuống thì đứng dậy, còn đang trên cao thì bung màng lượn.</summary>
    void Tumble(float dt, World world)
    {
        var middle = Flesh.Middle;
        var floor = Below(world, middle);
        Flesh.Room = Around(world, middle) with { B = floor?.Line ?? float.MaxValue };
        (At, Lean) = Flesh.Loose(dt, (p, i) => Pose(Shot.Rig, p, i), default, default, Weight);
        _v = Flesh.Drift;
        _hush -= dt;
        if (_reeling)
        {
            // Giữ đà ngửa cho tới khi lưng đã ngả hẳn ra sau, rồi hãm lại kẻo lộn luôn một vòng.
            var trunk = Flesh.Joint((int)Joint.Skull) - Flesh.Joint((int)Joint.Hip);
            float back = -trunk.X * Facing / trunk.Length();
            bool laid = back > 0 && trunk.Y > -0.08f * trunk.Length(); // lưng nằm ngang hẳn, không thì mông chạm đất trước lại hất người ngồi dậy
            if (floor is not { } below || below.Line - middle.Y > 50 * Unit) Flesh.Whirl(laid ? 0 : -Facing * ReelRate);
            else if (back is > -0.3f and < 0.75f) Flesh.Whirl(-Facing * 0.7f * ReelRate); // chạm đất mà mới ngả một nửa thì đổ nốt về phía lưng
            if (_flung > 0 && (_flung -= dt) <= 0) Bones.Fill(_pose, Bones.Limp, 0);
        }
        else if (MathF.Abs(Flesh.Butt) > 450 * Unit)
        {
            // Bị quăng mà mặt húc thẳng vào tường thì cũng bật ngửa. Đang chúc đầu hay quay lưng vào tường thì thôi.
            Vector2 skull = Flesh.Joint((int)Joint.Skull), face = Flesh.Joint(5) - skull, trunk = skull - Flesh.Joint((int)Joint.Hip);
            int wall = Math.Sign(Flesh.Butt);
            if (Facing == wall && face.X * wall > 0.5f * face.Length() && trunk.Y < 0.5f * trunk.Length() && trunk.X * wall > -0.3f * trunk.Length())
            {
                float into = MathF.Abs(Flesh.Butt);
                Flesh.Calm();
                Flesh.Push(new Vector2(-wall * Math.Min(0.35f * into, 420 * Unit), -ReelLift) - Flesh.Drift);
                Reel();
            }
        }
        if (Flesh.Hit > 700 * Unit) _ouch = 0.32f;
        if (Flesh.Hit > 420 * Unit && _hush <= 0) (_knock, _hush) = (Math.Max(_knock, Math.Clamp(Flesh.Hit / (2200 * _dpi), 0.1f, 1)), 0.16f); // cả thân đập một lượt thì kêu một tiếng
        middle = Flesh.Middle;
        float high = (floor?.Line ?? float.MaxValue) - middle.Y;
        bool lost = !world.Screens.Any(s => s.Contains(middle, -2));
        _calm = high < 80 * Unit && _v.Length() < 150 * Unit ? _calm + dt : 0;
        if (floor is { } ground && (_calm > 0.3f || high < 110 * Unit && _t > 4))
        {
            _limp = false;
            if (!Attach(world, ground.Owner, Side.Top, middle.X, 40 * Unit)) return;
            (_spin, Lean, _rose, _turning) = (0, 0, true, 0);
            // Nằm sấp thì chống tay bò dậy; nằm ngửa thì gập bụng ngồi bật lên, mặt quay về phía chân. Đằng nào cũng không phải lật người.
            float ahead = Flesh.Joint((int)Joint.Skull).X - Flesh.Joint((int)Joint.Hip).X;
            _back = ahead * Facing < -12 * Unit;
            _dir = Facing; // nằm ra đó một lát rồi mới lồm cồm bò dậy
            Perch(RiseTime + (_home ? 0.3f : Idle()), true);
            return;
        }
        if (!lost && _t < 8) return;
        _limp = false;
        _t = 0.23f;
        _dir = MathF.Abs(_v.X) > 40 * Unit ? Math.Sign(_v.X) : Facing;
    }

    void Fly(float dt, World world)
    {
        if (_limp) { Tumble(dt, world); return; }
        // Vừa rơi thì còn giãy, một lát sau mới bung màng.
        bool ready = _t > 0.22f && _v.Y > -120 * Unit;
        float folded = _open;
        _open = Math.Clamp(_open + (ready ? dt / 0.22f : -dt / 0.2f), 0, 1);
        if (folded < 0.5f && _open >= 0.5f) _noise = _aim != null ? Noise.Tune : Noise.Whee;
        _v.Y += Pull * (1 - 0.8f * _open) * dt;
        if (_open > 0)
        {
            float ease = 1 - MathF.Exp(-dt * 5 * _open);
            float sink = 175 * Unit, along = 380 * Unit;
            if (_aim is { } aim)
            {
                // Chỉnh độ dốc dần để hạ đúng góc bên kia.
                along = 540 * Unit;
                sink = Math.Clamp((aim.Y - At.Y) / Math.Max(MathF.Abs(aim.X - At.X) / along, 0.15f), 40 * Unit, 700 * Unit);
                _v.Y += (sink - _v.Y) * ease;
            }
            _v.X += (_dir * along - _v.X) * ease * 0.6f;
            if (_v.Y > sink) _v.Y += (sink - _v.Y) * ease;
        }
        _v.Y = Math.Min(_v.Y, 2600 * _dpi);
        Vector2 was = At, now = At + _v * dt + Veered(dt);
        if (_aim is { } edge && (now.X - edge.X) * _dir >= 0) { At = now; Crash(); return; }

        // Chạm cạnh trên nào trước thì đáp xuống đó.
        Segment? found = null;
        foreach (var s in world.Segments)
        {
            if (_aim != null && s.Owner >= 0) continue; // bay chéo màn hình thì lướt qua trước mọi cửa sổ
            if (s.Side == Side.Top && !s.Tight && _v.Y > 0 && was.Y <= s.Line + 1 && now.Y >= s.Line && now.X > s.A - 4 && now.X < s.B + 4 && (found is not { Side: Side.Top } f || s.Line < f.Line)) found = s;
            if (found != null || s.Side is not (Side.Left or Side.Right) || !(s.Side == Side.Left ? _v.X > 0 && was.X <= s.Line + 1 && now.X >= s.Line : _v.X < 0 && was.X >= s.Line - 1 && now.X <= s.Line)) continue;
            bool wall = world.TryGet(s.Owner, out var solid) && solid.IsScreen;
            float y = now.Y - 30 * Unit;
            if (y > s.A && y < s.B && s.Length > 110 * Unit && (wall || _clings && _open > 0.5f)) found = s;
        }
        if (found is { } hit)
        {
            float into = hit.Side == Side.Top ? _v.Y : MathF.Abs(_v.X);
            if (Attach(world, hit.Owner, hit.Side, hit.Side == Side.Top ? now.X : now.Y - 30 * Unit, 40 * Unit)) { Settle(world, into); return; }
        }
        At = now;
        if (world.Screens.Count == 0) return;
        if (_soar)
        {
            // Thả sát mép màn hình thì nhích vào, kẻo nửa người phía sau nằm ngoài mép.
            var room = Around(world, At);
            At = At with { X = _dir > 0 ? Math.Max(At.X, Math.Min(room.L + 50 * Unit, room.R - 50 * Unit)) : Math.Min(At.X, Math.Max(room.R - 50 * Unit, room.L + 50 * Unit)) };
        }
        var p = At;
        if (!world.Confine(ref p, 1)) { At = p; return; }
        // Thả ngay trên thanh taskbar thì đã ở dưới sàn: nhấc lên lại.
        At = p;
        foreach (var s in world.Segments)
            if (s.Side == Side.Top && s.Owner < 0 && p.X >= s.A - 2 && p.X <= s.B + 2 && MathF.Abs(s.Line - p.Y) < 6 && Attach(world, s.Owner, Side.Top, p.X, 6)) { Settle(world, _v.Y); return; }
    }

    float Nose => 72 * Unit; // lúc lượn thì mũi vươn xa chân chừng này

    float ReelLift => MathF.Sqrt(2 * Weight * 85 * Unit); // nảy lên đủ cao để kịp ngửa ra
    float ReelRate => 2.7f * Weight / (2 * ReelLift);     // xoay đủ nhanh để lúc rơi xuống thì lưng đã ngả ra sau

    /// <summary>Húc đầu vào tường: cả người bật ngửa ra sau.</summary>
    void Reel()
    {
        (_reeling, _flung) = (true, 0.6f);
        Bones.Fill(_pose, Bones.Reel, 0);
        Flesh.Whirl(-Facing * ReelRate);
    }

    /// <summary>Lượn đâm sầm vào cạnh màn hình: bật ngửa ra, hoa mắt, rồi cả thân mềm oặt rơi xuống.</summary>
    void Crash()
    {
        float into = MathF.Abs(_v.X);
        Fall(new(-_dir * 0.35f * into, -200 * Unit));
        (_limp, _spin, _knock, _ouch) = (true, 0, Math.Max(_knock, 0.75f), 0.45f);
        (Shot, Lift, Pitch, Squash, _squashing, _seated) = (Shot.Rig, 0, 0, 0, 0, false);
        Bones.Fill(_pose, Bones.Limp, 0);
        Flesh.Wear(Shot.Rig, Stand);
        Flesh.LetGo();
        Flesh.Calm();
        Flesh.Push(_v - Flesh.Drift);
        Reel();
        Stun();
    }

    void Settle(World world, float into)
    {
        Touch(into);
        (_spin, _soar) = (0, false);
        if (_side == Side.Top) { if (Eating) StartEating(); else Perch(_home ? 0.3f : Idle(), false); return; }
        if (Eating || _home || !Hold(world, out var wall)) { Perch(0.3f, false); return; }
        // Bám được tường thì có khi trèo thêm một quãng rồi mới bay tiếp.
        RunTo(Math.Max(wall.A + 60 * Unit, At.Y - Roll(0, 260) * Unit), _ => Perch(Roll(0.6f, 2), false));
    }

    void Touch(float speed)
    {
        Squash = Math.Max(Squash, 0.05f);
        _squashing = Math.Clamp(speed / (900 * Unit), 0, 1) * 2.6f;
        if (speed > 420 * Unit) _knock = Math.Clamp(speed / (2200 * _dpi), 0.1f, 1);
    }

    /// <summary>Vừa đáp mạnh cỡ nào, 0 là không; đọc xong thì hết.</summary>
    public float TakeKnock()
    {
        float knock = _knock;
        _knock = 0;
        return knock;
    }

    /// <summary>Vừa kêu tiếng gì; đọc xong thì hết.</summary>
    public Noise TakeNoise()
    {
        var noise = _noise;
        _noise = Noise.None;
        return noise;
    }

    // ------------------------------------------------------------------ bị nắm, đung đưa

    /// <summary>Vừa bị nhấc lên thì đạp tay chân loạn xạ, một lúc sau mới chịu treo yên.</summary>
    void Struggle()
    {
        float how = Math.Clamp(1.6f - _t * 0.7f, 0.12f, 1), kick = 34 * how, beat = Time * 15;
        Bones.Fill(_pose, Bones.Limp with
        {
            ArmN = 70 + kick * MathF.Sin(beat), HandN = 84 + kick * MathF.Sin(beat - 0.9f), ArmF = 58 - kick * MathF.Sin(beat), HandF = 74 - kick * MathF.Sin(beat - 0.9f),
            LegN = 80 - kick * MathF.Sin(beat), ShinN = 128 - kick * MathF.Sin(beat - 0.9f), LegF = 68 + kick * MathF.Sin(beat), ShinF = 116 + kick * MathF.Sin(beat - 0.9f),
        }, Time * 4);
    }

    /// <summary>
    /// Tay kéo nó qua một cái lò xo như kéo con rắn: nặng nên ì, trễ theo tay và trĩu xuống; cả thân đang văng về đâu thì ghì tay về đó.
    /// Trả về chỗ nắm ở khung trước.
    /// </summary>
    Vector2 Heave(float dt, World world)
    {
        var was = _grip;
        float pull = Math.Min(90, 28 / Math.Max(0.1f, Heft)), most = 6000 * _dpi;
        var to = _hand + new Vector2(0, Math.Min(0.5f * Weight / (pull * pull), 14 * Unit));
        var body = Flesh.Drift;
        int parts = Math.Max(1, (int)MathF.Ceiling(dt / 0.004f));
        float h = dt / parts;
        for (int i = 0; i < parts; i++)
        {
            _gripSpeed += ((to - _grip) * pull * pull - _gripSpeed * 1.6f * pull + (body - _gripSpeed) * 5) * h;
            if (_gripSpeed.Length() is var fast && fast > most) _gripSpeed *= most / fast;
            var from = _grip;
            _grip += _gripSpeed * h;
            world.Confine(ref _grip, 10 * Unit); // văng quá đà cũng không lôi nó ra ngoài màn hình
            _gripSpeed = (_grip - from) / h;
            _pace += (_gripSpeed - _pace) * (1 - MathF.Exp(-h / 0.04f));
        }
        return was;
    }

    void Dangle(float dt, World world)
    {
        var turn = _gripSpeed;
        var was = Heave(dt, world);
        // Xoay tròn hay lắc qua lắc lại đủ nhiều thì chóng mặt.
        _whirl *= MathF.Exp(-dt / 0.6f);
        if (Math.Min(turn.Length(), _gripSpeed.Length()) > 400 * _dpi)
            _whirl += MathF.Abs(MathF.Atan2(turn.X * _gripSpeed.Y - turn.Y * _gripSpeed.X, Vector2.Dot(turn, _gripSpeed)));
        if (_whirl > Config.DizzySpins * MathF.Tau) Stun();
        var room = Around(world, _grip);
        foreach (var s in world.Segments)
            if (s.Owner < 0 && s.Side == Side.Top && s.Line >= _grip.Y - 2 && _grip.X >= s.A && _grip.X <= s.B) room = room with { B = Math.Min(room.B, s.Line) };
        Flesh.Room = room;
        Struggle();
        (At, Lean) = Flesh.Loose(dt, (p, i) => Pose(Shot.Rig, p, i), was, _grip, Weight);
        float lowest = float.MinValue;
        for (int i = 0; i < Bones.Count; i++) if (i is < 8 or > 13) lowest = Math.Max(lowest, Flesh.Joint(i).Y); // không tính cái đuôi
        _above = (Below(world, Flesh.Middle)?.Line ?? float.MaxValue) - lowest;
    }

    /// <summary>Chỗ đứng được gần nhất ngay bên dưới.</summary>
    Segment? Below(World world, Vector2 middle)
    {
        Segment? floor = null;
        foreach (var s in world.Segments)
            if (s.Side == Side.Top && !s.Tight && middle.X >= s.A && middle.X <= s.B && s.Line >= middle.Y - 6 * Unit && (floor is not { } f || s.Line < f.Line)) floor = s;
        return floor;
    }

    // ------------------------------------------------------------------ gặm

    void Course(Meal next)
    {
        (Stage, _course, _nibble) = (next, 0, 0);
        if (next == Meal.Look) _noise = Noise.Huh;
        if (next is Meal.Stuff or Meal.Unpack) _noise = Noise.Pop;
    }

    void Dine(float dt, Segment ground)
    {
        _course += dt;
        switch (Stage)
        {
            case Meal.Bring: if (_course >= BringTime) Course(Meal.Look); break;
            case Meal.Look: if (_course >= LookTime) Course(Meal.Taste); break;
            case Meal.Taste: if (Gnaw(dt, Tasted)) Course(Meal.Stuff); break;
            case Meal.Stuff: if (_course >= StuffTime) Course(Meal.Flee); break;
            case Meal.Flee: Flee(ground); break;
            case Meal.Unpack: if (_course >= StuffTime) Course(Meal.Finish); break;
            case Meal.Finish: if (Gnaw(dt, Bites)) Course(Meal.Swallow); break;
            default:
                if (_course < ChewTime) break;
                Swallow();
                _climbs = true;
                Perch(0.35f, true);
                break;
        }
    }

    /// <summary>Gặm một tràng rồi dừng, ngó quanh, xoay icon gặm tiếp; đủ chừng này miếng thì xong.</summary>
    bool Gnaw(float dt, int until)
    {
        if (Bitten >= until) return (_nibble += dt) > 0.4f;
        if (Nibbling && (_nibble += dt) >= NibbleTime) (_nibble, Bitten) = (Bitten + 1 < until ? _nibble - NibbleTime : 0, Bitten + 1);
        return false;
    }

    bool Nibbling => Act == Act.Eat && (Stage == Meal.Taste && Bitten < Tasted || Stage == Meal.Finish && Bitten < Bites && _course % 3 <= 1.5f); // cắn một tràng rồi ngừng mà nhai

    /// <summary>Phồng má chạy ra góc gần nhất, ngồi đó mới lôi ra ăn tiếp.</summary>
    void Flee(Segment ground)
    {
        float left = ground.A + 42 * Unit, right = ground.B - 42 * Unit;
        if (right - left < 120 * Unit) { Course(Meal.Unpack); return; }
        float goal = At.X - left < right - At.X ? left : right;
        if (MathF.Abs(goal - At.X) < 70 * Unit) goal = goal == left ? right : left;
        RunTo(goal, _ => { StartEating(); Course(Meal.Unpack); });
    }

    // ------------------------------------------------------------------ dáng và nét mặt

    float _blinkAt = 2;

    void Animate(float dt)
    {
        float sway = MathF.Sin(Time * 1.7f), lift = 0, pitch = 0;
        var want = Shot.Rig;
        Vector2? hands = null; // so với bàn chân
        switch (Act)
        {
            case Act.Run:
                want = Shot.Rig;
                break;
            case Act.Leap: want = Shot.Rig; break;
            case Act.Air:
                if (_limp) { want = Shot.Rig; sway = 0; break; }
                want = _open > 0.4f && _whisk <= 0 ? Shot.Glide : Shot.Rig;
                sway = MathF.Sin(Time * 6);
                if (_aim != null && _open >= 1) { lift = 5 * MathF.Sin(Time * 3); pitch = 5 * MathF.Sin(Time * 3 + 1); } // bay xa thì nhấp nhô cho vui
                break;
            case Act.Held:
                want = Shot.Rig;
                sway = 0;
                break;
            case Act.Eat:
                var hold = Vector2.Distance(Food, Hug) < 26 && FoodSize > 0 ? Food : Hug;
                hands = new Vector2(hold.X - 5, 5 - hold.Y);
                break;
            case Act.Sleep: want = Shot.Sleep; break;
            default:
                if (Begging) hands = new(37, -43 - 3 * MathF.Sin(Time * 9));
                break;
        }
        lift += SkipLift;
        float reel = _dizzy > 0 && _side == Side.Top && Act == Act.Perch ? Math.Min(1, _dizzy * 1.5f) : 0; // ngồi mà lảo đảo
        if (reel > 0) pitch += 7 * reel * MathF.Sin(Time * 5.2f);
        bool seated = want == Shot.Rig && _side == Side.Top && (Act is Act.Perch or Act.Eat || Act == Act.Run && _halt > 0);
        HandsUp = seated && hands != null;
        if (seated && (!_seated || _rose) && Flesh.Ready)
        {
            // Bắt đầu từ đúng dáng đang có rồi mới ngồi dậy dần.
            _prop = _rose || Shot == Shot.Sleep;
            _back &= _rose;
            _rise = _riseFor = _rose ? RiseTime : _prop ? NapTime : SitTime;
            Recall();
            if (Flesh.Shot == Shot.Rig && _prop) Flesh.Calm();
            if (_back) { (_roll, _bodyRoll, _headRoll) = (RollTime, 1, 1); if (_dizzy > 0) _dizzy += RollTime; }
        }
        else if ((want != Shot || seated != _seated) && Act != Act.Held && !_limp && !Eating) _squashing += 0.7f; // đổi dáng thì nhún một cái, đang ăn thì thôi
        bool walks = Act == Act.Run && !seated && _side == Side.Top && want == Shot.Rig;
        if (walks && _seated && Flesh.Shot == Shot.Rig && Flesh.Ready)
        {
            _stand = _standFor = Dashing ? BoltTime : StandTime;
            Recall();
        }
        _stand = walks ? Math.Max(0, _stand - dt) : 0;
        if (_roll > 0)
        {
            _roll = seated ? Math.Max(0, _roll - dt) : 0;
            float over = 1 - _roll / RollTime;
            pitch = 0;
            _headRoll = MathF.Cos(MathF.PI * Plate.Ramp(0, 1.08f, over));
            bool before = _bodyRoll > 0;
            _bodyRoll = MathF.Cos(MathF.PI * Plate.Ramp(0.16f, 1.16f, over));
            if (before && _bodyRoll <= 0)
            {
                // Lưng quay lên trên: các khớp vẫn nằm đúng chỗ, chỉ là giờ nó quay mặt về bên kia.
                (_dir, _turning) = (Facing = -Facing, 0);
                float foot = 2 * Plate.Of(Shot.Rig).Foot.X;
                for (int i = 0; i < Bones.Count; i++) _lay[i].X = foot - _lay[i].X;
            }
            if (_roll <= 0)
            {
                _back = false;
                Recall();
            }
        }
        else _rise = seated ? Math.Max(0, _rise - dt) : 0;
        (_seated, _rose) = (seated, _rose && _limp);
        float up = 1 - _rise / _riseFor;
        Seated += ((seated ? _prop ? Plate.Ramp(0.5f, 0.9f, up) : up : 0) - Seated) * (1 - MathF.Exp(-dt * 14));
        (Shot, Lift, Pitch, Sway) = (want, lift, MathF.Abs(pitch) < 0.05f ? 0 : pitch, sway);

        if (want == Shot.Rig && Act != Act.Held && !_limp)
        {
            if (Act == Act.Run && !seated && _side == Side.Top) 
            {
                if (Dashing) Bones.Gallop(_pose, Bones.Crouch + (_beat < 1 ? _beat : 0), _hop, 1);
                else Bones.Sneak(_pose, _beat, _hop, Glance * (1 - 0.6f * _yaw));
                if (_stand > 0) Bones.StandUp(_pose, _lay, 1 - _stand / _standFor);
            }
            else if (Act == Act.Run && !seated) Bones.Gallop(_pose, Bones.Crouch + _beat, _hop, 0.3f);
            else if (seated)
            {
                Bones.Sit(_pose, sway, reel > 0 ? 13 * reel * MathF.Sin(Time * 5.2f - 1.1f) : Act == Act.Eat ? Mood == Mood.Munch ? 3 + 1.8f * MathF.Sin(Time * 15) : 3 : 4 * MathF.Sin(Time * 0.6f) * MathF.Sin(Time * 0.23f) + 9 * Glance * (1 - 0.6f * _yaw), hands * Plate.Scale);
                Strike();
                if (_roll > 0) Bones.RollOver(_pose, _lay, _bodyRoll, _headRoll);
                else if (_rise > 0) Bones.GetUp(_pose, _lay, up, _prop);
            }
            else if (Act == Act.Perch) Bones.Cling(_pose, sway);
            else Bones.Fill(_pose, Bones.Flying, Time * 9);
            if (!seated) Strike();
        }

        // Quay người, nghiêng theo mặt đang đứng hay theo hướng bay.
        _whisk = Math.Max(0, _whisk - dt / (Act == Act.Leap ? MathF.Min(WhiskTime, 0.8f * _leapFor) : WhiskTime));
        if (Act is Act.Air or Act.Leap || _side != Side.Top || want != Shot.Rig) _pivot = 0;
        if (Act is not (Act.Air or Act.Leap) && _side != Side.Top || want != Shot.Rig) _whisk = 0;
        if (Act != Act.Held && !_limp)
        {
            if (_pivot >= 1 && (_pivot += dt / PivotTime) >= TailLate) _pivot = 0;
            if (_pivot >= 1) { }
            else if (Pivoting)
            {
                // Đầu quay hẳn ra sau rồi người mới quay theo; tới giữa chừng thì đổi bên.
                _turning = 0;
                if (_yaw >= 1 || _pivot > 0)
                {
                    bool before = _pivot < 0.5f;
                    _pivot += dt / PivotTime;
                    if (before && _pivot >= 0.5f)
                    {
                        About();
                        _yaw = 0;
                    }
                }
            }
            else if (_dir == Facing) _turning = 0;
            else if (Act is Act.Air or Act.Leap && Flesh.Shot == Shot.Rig && want == Shot.Rig)
            {
                // Trên không thì người đang dốc kiểu nào cũng được: soi gương qua trục đứng giữa thân, rồi hình xoay nốt.
                float middle = Flesh.Middle.X;
                Flesh.Mirror(new(middle, 0), new(1, 0), 1, true);
                Bones.Swap(_lay);
                At = new(2 * middle - At.X, At.Y);
                (Facing, Lean, _turning, _whisk, _high) = (-Facing, -Lean, 0, _whisk > 0 && _whisk < 1 ? 1 - _whisk : 1, true);
            }
            else if (_side == Side.Top && Act is not (Act.Air or Act.Leap) && Flesh.Shot == Shot.Rig && MathF.Abs(Lean) < 0.2f)
            {
                About();
                (_turning, _whisk, _high) = (0, 1 - _whisk, false);
                if (_whisk <= 0) _whisk = 1;
            }
            else if ((_turning += dt) >= TurnTime)
            {
                Flesh.Mirror(At, new(MathF.Cos(Lean), MathF.Sin(Lean)), 0.72f);
                (Facing, _turning) = (_dir, 0);
            }
            float lean = 0;
            if (Act == Act.Air) lean = _spin != 0 && _open < 1 ? Lean + _spin * dt : Math.Clamp(MathF.Atan2(_v.Y * _dir, MathF.Abs(_v.X) + 200 * Unit), -0.6f, 0.6f) * (0.35f + 0.65f * _open);
            else if (Act == Act.Leap) lean = LeanOf(_land.Side) * Math.Clamp(_t / _leapFor, 0, 1);
            else lean = LeanOf(_side);
            float leant = Lean;
            if (Act == Act.Air && _spin != 0 && _open < 1) Lean = lean;
            else Lean += MathF.IEEERemainder(lean - Lean, MathF.Tau) * (1 - MathF.Exp(-dt * (Act == Act.Air ? 9 : 20)));
            if (_soar) At += Rotate(new(0, -60 * Unit), leant) - Rotate(new(0, -60 * Unit), Lean); // xoay quanh giữa thân chứ không quanh bàn chân
            Lean = MathF.IEEERemainder(Lean, MathF.Tau);
        }
        // Đáp xuống thì lún người rồi nảy lại.
        _squashing += (-Squash * 420 - _squashing * 24) * dt;
        Squash = Math.Clamp(Squash + _squashing * dt, -0.2f, 0.3f);

        if (Time > _blinkAt + 0.14f) _blinkAt = Time + Roll(1.6f, 5);
        Blink = Time > _blinkAt && !Begging;

        float full = Math.Min(2, _belly.Count * 0.7f);
        if (Eating) full = Stage switch
        {
            Meal.Stuff => _course > 0.15f ? 4 : 1,
            Meal.Flee => 4,
            Meal.Unpack => 4 - 3 * Math.Min(1, _course / StuffTime),
            Meal.Swallow => 1.6f + 1.4f * MathF.Sin(Time * 17),
            _ => Nibbling ? 1 + MathF.Sin(Time * 36) : 0.5f,
        };
        Puff += (full - Puff) * (1 - MathF.Exp(-dt * 18));
        if (Eating) Carry();
    }

    /// <summary>Đổi bên mà hình không nhúc nhích: dáng lật trọn vẹn, tay chân bên gần thành bên khuất, nhịp bước lệch đi nửa vòng theo.</summary>
    void About()
    {
        Flesh.Mirror(At, new(MathF.Cos(Lean), MathF.Sin(Lean)), 1, true);
        Bones.Swap(_lay);
        Facing = -Facing;
        if (_beat < 1 && !Dashing) _beat = (_beat + 0.5f) % 1;
    }

    /// <summary>Icon bay từ chỗ được thả vào tay, nằm trong tay, chui vào má rồi lại chui ra; càng gặm thì phần còn lại càng được đẩy lên miệng.</summary>
    void Carry()
    {
        float into = Math.Clamp(_course / (StuffTime * 0.7f), 0, 1);
        FoodSize = _plate * Stage switch { Meal.Stuff => 1 - into * into, Meal.Flee or Meal.Swallow => 0, Meal.Unpack => into, _ => 1 };
        if (FoodSize <= 0) return;
        if (Act != Act.Eat) { var plate = Plate.Of(Shot); Food = plate.Unit(plate.Mouth) + new Vector2(7, -9); return; }
        float snout = 17 * (Build.Head - 1); // đầu to thì cái miệng nhô ra xa hơn
        Vector2 mouth = new(23 + snout, 60), held = Hug;
        switch (Stage)
        {
            case Meal.Bring:
                float t = Ease(_course / BringTime);
                Food = Vector2.Lerp(In(_from), held, t) + new Vector2(0, 26 * MathF.Sin(MathF.PI * t));
                FoodTurn = 200 * (1 - t);
                return;
            case Meal.Look: // giơ ra xa một chút mà ngắm
                Food += (held + new Vector2(9, -4) - Food) * 0.2f;
                FoodTurn = 12 * MathF.Sin(_course * 4.2f);
                return;
            case Meal.Stuff or Meal.Unpack:
                Food = Vector2.Lerp(held, mouth, Stage == Meal.Stuff ? into : 1 - into);
                return;
        }
        var bite = BiteAt(Math.Min(Bitten, Bites - 1));
        // Chỗ sắp cắn kề vào miệng chứ không che mất miệng; lúc nhai thì hạ xuống một chút.
        var aim = new Vector2(31 + snout + (0.5f - bite.X) * 0.35f * _plate, 57 + (0.8f * bite.Y - 0.5f) * _plate) + (Nibbling ? default : new Vector2(3, -8));
        Food += (aim - Food) * 0.25f;
        FoodTurn += ((Bitten / 5 % 2 == 0 ? 5 : -7) - FoodTurn) * 0.2f;
    }

    static float Ease(float x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    /// <summary>Miếng thứ i cắn vào đâu trên icon, 0..1 tính từ góc trên bên trái; gặm qua gặm lại từ trên xuống.</summary>
    public static Vector2 BiteAt(int i)
    {
        int row = i / 5, column = row % 2 == 0 ? i % 5 : 4 - i % 5;
        return new((column + 0.5f) / 5, (row + 0.35f) / 5.2f);
    }
}
