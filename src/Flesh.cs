using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>Lưới ô vuông phủ lên một bức tranh; ô nào trống trơn thì bỏ, nhờ vậy đuôi và đầu không dính nhau qua khoảng trống ở giữa.</summary>
sealed class Mesh
{
    const float Cell = 38; // cạnh một ô, tính bằng điểm ảnh của tranh

    public readonly int Columns, Rows;       // số ô
    public readonly float Wide, Tall;        // cỡ một ô
    public readonly Vector2[] Rest;          // các nút, trên tranh
    public readonly bool[] Full;             // ô có hình
    public readonly int[] Used;              // các nút có dùng tới
    public readonly int[][] Near;            // quanh mỗi nút, kể cả chính nó
    public readonly int[] Skull;             // cái đầu: giật mạnh cỡ nào mặt cũng không méo
    public readonly float[] Soft;            // 0 là chắc như giữa thân, 1 là mềm như chóp đuôi

    static readonly Mesh?[] _all = new Mesh?[3];
    public static Mesh Of(Shot shot) => _all[(int)shot] ??= shot == Shot.Rig ? new() : new(Plate.Of(shot));
    /// <summary>Không phải lưới phủ lên tranh mà là bộ xương.</summary>
    public readonly bool Boned;

    Mesh()
    {
        Boned = true;
        (Rest, Soft, Used) = (Bones.Rest, Bones.Soft, [.. Enumerable.Range(0, Bones.Count)]);
        (Full, Near, Skull) = ([], [], []);
    }

    Mesh(Plate plate)
    {
        (Columns, Rows) = ((int)MathF.Ceiling(plate.Size.Width / Cell), (int)MathF.Ceiling(plate.Size.Height / Cell));
        (Wide, Tall) = ((float)plate.Size.Width / Columns, (float)plate.Size.Height / Rows);
        Full = new bool[Columns * Rows];
        using (var file = typeof(Mesh).Assembly.GetManifestResourceStream("squirrel-" + plate.Name)!)
        using (var picture = new Bitmap(file))
        {
            int w = picture.Width, h = picture.Height;
            var pixels = new int[w * h];
            var data = picture.LockBits(new(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            picture.UnlockBits(data);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (pixels[y * w + x] >>> 24 > 12) Full[Math.Min(Rows - 1, (int)(y / Tall)) * Columns + Math.Min(Columns - 1, (int)(x / Wide))] = true;
        }

        int across = Columns + 1, nodes = across * (Rows + 1);
        Rest = new Vector2[nodes];
        Soft = new float[nodes];
        var near = new HashSet<int>[nodes];
        for (int i = 0; i < nodes; i++)
        {
            Rest[i] = new(i % across * Wide, i / across * Tall);
            Soft[i] = Plate.Ramp(50, 270, Vector2.Distance(Rest[i], plate.Core));
            near[i] = [];
        }
        for (int cell = 0; cell < Full.Length; cell++)
        {
            if (!Full[cell]) continue;
            int a = cell / Columns * across + cell % Columns;
            int[] corners = [a, a + 1, a + across, a + across + 1];
            foreach (int i in corners) near[i].UnionWith(corners);
        }
        Near = [.. near.Select(n => n.ToArray())];
        Used = [.. Enumerable.Range(0, nodes).Where(i => near[i].Count > 0)];
        var face = (plate.Head + plate.Cheek + plate.Mouth) / 3;
        Skull = [.. Used.Where(i => Vector2.Distance(Rest[i], face) < 105)];
    }
}

/// <summary>
/// Da thịt của con sóc: mỗi nút lưới có vị trí và vận tốc riêng, bị kéo về dáng đang đứng bằng lò xo, chỗ xa thân thì lò xo mềm hơn.
/// Lúc bị nắm thì không còn dáng nào kéo cả, chỉ có chỗ bị nắm dính vào tay và các ô giữ hình dạng cho nhau, nên nắm chỗ nào thì võng từ chỗ đó.
/// </summary>
sealed class Flesh
{
    public Shot Shot { get; private set; } = Shot.Glide;
    public Mesh Mesh { get; private set; } = Mesh.Of(Shot.Glide);
    /// <summary>Các nút đang ở đâu trên màn hình.</summary>
    public Vector2[] At { get; private set; } = [];
    /// <summary>Một đơn vị của con sóc bằng mấy pixel.</summary>
    public float Unit { get; set; } = 1;
    float Ink => Unit / Plate.Scale; // một điểm ảnh của tranh bằng mấy pixel
    Vector2[] _speed = [], _shape = [], _goal = [], _was = [], _pull = [];
    int[] _votes = [];
    public bool Ready => At.Length > 0;
    /// <summary>Đã về đúng dáng, không còn rung.</summary>
    public bool Settled { get; private set; }
    /// <summary>Thành màn hình và mặt sàn quanh nó, nút nào cũng không được lọt qua; và cú đập mạnh nhất trong bước vừa rồi.</summary>
    public Box Room { get; set; } = new(float.MinValue, float.MinValue, float.MaxValue, float.MaxValue);
    public float Hit { get; private set; }

    Build _build = Build.Of(0.5f);
    float[] _long = Bones.Long, _radius = Bones.Radius, _reach = Bones.Reach, _least = [.. Bones.Stops.Select(s => s.Least)];
    /// <summary>Vóc dáng theo tuổi: đầu, đuôi dài ngắn, to nhỏ cỡ nào thì các khớp cũng phải theo cỡ ấy.</summary>
    public Build Build
    {
        get => _build;
        set
        {
            if (_build == value) return;
            _build = value;
            _long = [.. Bones.Links.Select((l, i) => Bones.Long[i] * value.Long(l.A, l.B))];
            _radius = [.. Bones.Radius.Select((r, i) => r * value.Wide(i))];
            _reach = [.. Bones.Reach.Select((r, i) => r * MathF.Max(value.Wide(i), 0.85f))];
            _least = [.. Bones.Stops.Select(s => s.Least * (s.B is >= 8 and <= 13 ? value.Tail : 1))];
            if (_pin is { } pin) _spread = Bones.Spread(pin.A, pin.B, _long);
        }
    }
    public float Radius(int joint) => _radius[joint];

    public Vector2 Middle
    {
        get
        {
            Vector2 sum = default;
            foreach (int i in Mesh.Used) sum += At[i];
            return sum / Mesh.Used.Length;
        }
    }

    /// <summary>Cả thân đang bay nhanh cỡ nào.</summary>
    public Vector2 Drift
    {
        get
        {
            Vector2 sum = default;
            foreach (int i in Mesh.Used) sum += _speed[i];
            return sum / Mesh.Used.Length;
        }
    }

    public void Push(Vector2 more)
    {
        foreach (int i in Mesh.Used) _speed[i] += more;
    }

    /// <summary>Cho cả thân xoay quanh giữa người nhanh ít nhất chừng này radian mỗi giây; đang xoay nhanh hơn rồi thì thôi. Rate 0 là hãm lại. Phải đang là bộ xương.</summary>
    public void Whirl(float rate)
    {
        Vector2 middle = default, drift = default;
        float all = 0, turn = 0, heavy = 0;
        for (int i = 0; i < Bones.Count; i++) (middle, drift, all) = (middle + At[i] * Bones.Mass[i], drift + _speed[i] * Bones.Mass[i], all + Bones.Mass[i]);
        (middle, drift) = (middle / all, drift / all);
        for (int i = 0; i < Bones.Count; i++)
        {
            Vector2 r = At[i] - middle, v = _speed[i] - drift;
            turn += (r.X * v.Y - r.Y * v.X) * Bones.Mass[i];
            heavy += r.LengthSquared() * Bones.Mass[i];
        }
        float more = rate - turn / Math.Max(heavy, 1);
        if (rate != 0 && more * rate <= 0) return;
        for (int i = 0; i < Bones.Count; i++) _speed[i] += new Vector2(middle.Y - At[i].Y, At[i].X - middle.X) * more;
    }

    /// <summary>Lần thả lỏng vừa rồi cái đầu    /// <summary>Lần thả lỏng vừa rồi cái đầu húc ngang vào tường nhanh cỡ nào; dương là tường bên phải.</summary>
    public float Butt { get; private set; }

    public void Forget() => At = [];

    /// <summary>Nút này không lọt khỏi Room. goal là chỗ dáng đứng muốn nó ở: đứng sát mép mà đuôi thò ra ngoài màn hình thì cứ để thò, đừng ép bẹp.</summary>
    void Bump(int i, float bounce, Vector2? goal = null)
    {
        var Room = goal is { } g ? new Box(Math.Min(this.Room.L, g.X), Math.Min(this.Room.T, g.Y), Math.Max(this.Room.R, g.X), Math.Max(this.Room.B, g.Y)) : this.Room;
        ref var p = ref At[i];
        ref var v = ref _speed[i];
        if (p.X < Room.L || p.X > Room.R)
        {
            p.X = Math.Clamp(p.X, Room.L, Room.R);
            if (p.X == Room.L ? v.X < 0 : v.X > 0) { Hit = Math.Max(Hit, MathF.Abs(v.X)); v = new(-bounce * v.X, v.Y * 0.9f); }
        }
        if (p.Y < Room.T || p.Y > Room.B)
        {
            p.Y = Math.Clamp(p.Y, Room.T, Room.B);
            if (p.Y == Room.T ? v.Y < 0 : v.Y > 0) { Hit = Math.Max(Hit, MathF.Abs(v.Y)); v = new(v.X * 0.86f, -bounce * v.Y); }
        }
    }

    /// <summary>Một điểm trên tranh đang ở đâu trên màn hình.</summary>
    public Vector2 Find(Vector2 p)
    {
        if (Mesh.Boned)
        {
            var (bone, along, _) = Closest(Mesh.Rest, p, 0);
            return Vector2.Lerp(At[Bones.Links[bone].A], At[Bones.Links[bone].B], along);
        }
        var (a, u, v) = Spot(p);
        int across = Mesh.Columns + 1;
        return Vector2.Lerp(Vector2.Lerp(At[a], At[a + 1], u), Vector2.Lerp(At[a + across], At[a + across + 1], u), v);
    }

    /// <summary>Nằm yên tại chỗ: bỏ đà cũ, để dáng mới bắt đầu từ đúng chỗ này.</summary>
    public void Calm()
    {
        At.CopyTo(_was, 0);
        for (int i = 0; i < _speed.Length; i++) _speed[i] *= 0.2f;
    }

    /// <summary>Tay đang duỗi về phía đầu, tức là che hay bị che bởi cái đầu.</summary>
    public bool ArmsByHead
    {
        get
        {
            var head = At[4] - At[2];
            var arms = (At[15] + At[17]) / 2 - At[2];
            return Vector2.Dot(head, arms) > 0.35f * head.Length() * arms.Length();
        }
    }

    /// <summary>Khớp thứ i đang ở đâu, dù đang là tranh hay là bộ xương.</summary>
    public Vector2 Joint(int i) => Mesh.Boned ? At[i] : Find(Plate.Of(Shot).Marks[i]);

    /// <summary>Khúc xương nào nằm gần chỗ này nhất, ở quãng nào của khúc đó. ink là một điểm ảnh của tranh bằng mấy pixel, để khúc nào dày thì dễ trúng hơn.</summary>
    (int Bone, float Along, Vector2 On) Closest(ReadOnlySpan<Vector2> joints, Vector2 p, float ink)
    {
        (int, float, Vector2) found = default;
        float best = float.MaxValue;
        for (int i = 0; i < Bones.Links.Length; i++)
        {
            var (a, b) = Bones.Links[i];
            var d = joints[b] - joints[a];
            float t = Math.Clamp(Vector2.Dot(p - joints[a], d) / Math.Max(d.LengthSquared(), 0.01f), 0, 1);
            var on = joints[a] + d * t;
            float far = Vector2.Distance(p, on) / Math.Max(8 * ink, ink * (_radius[a] + (_radius[b] - _radius[a]) * t) + 0.001f);
            if (ink == 0) far = Vector2.Distance(p, on);
            if (far < best) (best, found) = (far, (i, t, on));
        }
        return found;
    }

    (int Node, float U, float V) Spot(Vector2 p)
    {
        float x = Math.Clamp(p.X / Mesh.Wide, 0, Mesh.Columns), y = Math.Clamp(p.Y / Mesh.Tall, 0, Mesh.Rows);
        int column = Math.Min((int)x, Mesh.Columns - 1), row = Math.Min((int)y, Mesh.Rows - 1);
        // Ô trống không có da thịt để bám: tìm ô có hình gần nhất.
        if (!Mesh.Full[row * Mesh.Columns + column])
        {
            float best = float.MaxValue;
            for (int i = 0; i < Mesh.Full.Length; i++)
            {
                if (!Mesh.Full[i]) continue;
                float far = Vector2.DistanceSquared(new(i % Mesh.Columns + 0.5f, i / Mesh.Columns + 0.5f), new(x, y));
                if (far < best) (best, column, row) = (far, i % Mesh.Columns, i / Mesh.Columns);
            }
            (x, y) = (Math.Clamp(x, column, column + 1), Math.Clamp(y, row, row + 1));
        }
        return (row * (Mesh.Columns + 1) + column, x - column, y - row);
    }

    /// <summary>Đang quay người quanh trục đứng nào.</summary>
    public float? Axis { get; set; }

    public (Vector2 Low, Vector2 High) Bounds()
    {
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (int i in Mesh.Used)
        {
            var room = new Vector2(Mesh.Boned ? _reach[i] * Ink : 0);
            (low, high) = (Vector2.Min(low, At[i] - room), Vector2.Max(high, At[i] + room));
        }
        if (Axis is { } x) // đang xoay thì sẽ quét qua cả hai bên
        {
            float wide = Math.Max(x - low.X, high.X - x);
            (low.X, high.X) = (x - wide, x + wide);
        }
        return (low, high);
    }

    /// <summary>Đổi sang bức tranh khác mà không giật: đầu, đuôi, chân, miệng của hình mới xuất phát từ đúng chỗ của hình cũ rồi mới nảy về dáng mới.</summary>
    public void Wear(Shot shot, Func<Shot, Vector2, int, Vector2> stand)
    {
        if (Ready && shot == Shot) return;
        var marks = Plate.Of(shot).Marks;
        var shift = new Vector2[marks.Length];
        Vector2 drift = default;
        if (Ready)
        {
            for (int i = 0; i < marks.Length; i++) shift[i] = Joint(i) - stand(shot, marks[i], i);
            foreach (int i in Mesh.Used) drift += _speed[i] / Mesh.Used.Length;
        }
        (Shot, Mesh) = (shot, Mesh.Of(shot));
        int n = Mesh.Rest.Length;
        (At, _speed, _shape, _goal, _was, _pull, _votes) = (new Vector2[n], new Vector2[n], new Vector2[n], new Vector2[n], new Vector2[n], new Vector2[n], new int[n]);
        for (int i = 0; i < n; i++)
        {
            _was[i] = stand(shot, Mesh.Rest[i], i);
            At[i] = _was[i] + (Mesh.Boned ? shift[i] : Blend(Mesh.Rest[i], marks, shift));
            _speed[i] = drift;
        }
    }

    /// <summary>Trộn các độ lệch đo được ở mấy điểm mốc, mốc nào gần thì nghe theo nhiều hơn.</summary>
    public static Vector2 Blend(Vector2 p, Vector2[] marks, Vector2[] shift)
    {
        Vector2 sum = default;
        float all = 0;
        for (int i = 0; i < marks.Length; i++)
        {
            float weight = 1 / (Vector2.DistanceSquared(p, marks[i]) + 900);
            weight *= weight;
            sum += shift[i] * weight;
            all += weight;
        }
        return sum / all;
    }

    /// <summary>Quay mặt sang bên kia: lật các nút qua trục thân, co hẹp lại một chút rồi để lò xo bung ra. swap là lật trọn vẹn: tay chân bên gần thành bên khuất.</summary>
    public void Mirror(Vector2 at, Vector2 along, float narrow, bool swap = false)
    {
        if (!Ready) return;
        for (int i = 0; i < At.Length; i++)
        {
            At[i] -= along * Vector2.Dot(At[i] - at, along) * (1 + narrow); // sang bên kia, còn chừng này bề ngang
            _was[i] -= along * Vector2.Dot(_was[i] - at, along) * 2;
            _speed[i] -= along * Vector2.Dot(_speed[i], along) * (swap ? 2 : 1.5f);
        }
        if (swap) foreach (var part in new[] { At, _was, _speed }) Bones.Swap(part);
    }

    /// <summary>Đi theo dáng đang đứng. shape là dáng ấy khi chưa đặt vào màn hình, floor là mặt sàn (nếu có) để thân không lún qua.</summary>
    public void Follow(float dt, Func<Vector2, int, Vector2> shape, Vector2 at, float lean, float firm, float? floor, float unit, float slack = 60)
    {
        var (sin, cos) = MathF.SinCos(lean);
        foreach (int i in Mesh.Used)
        {
            var s = _shape[i] = shape(Mesh.Rest[i], i);
            _goal[i] = at + new Vector2(s.X * cos - s.Y * sin, s.X * sin + s.Y * cos);
        }
        int parts = Math.Max(1, (int)MathF.Ceiling(dt / 0.0101f));
        float step = dt / parts, worst = 0, most = slack * unit;
        for (int part = 1; part <= parts; part++)
        {
            foreach (int i in Mesh.Used)
            {
                float soft = Mesh.Soft[i], k = (950 + (170 - 950) * soft) * firm, drag = 2 * (0.62f - 0.27f * soft) * MathF.Sqrt(k);
                var goal = Vector2.Lerp(_was[i], _goal[i], (float)part / parts);
                var moving = (_goal[i] - _was[i]) / dt * 0.8f; // không theo kịp hẳn, nên chạy nhanh thì đuôi với đầu bị bỏ lại một chút
                _speed[i] = (_speed[i] + (k * (goal - At[i]) + drag * moving) * step) / (1 + drag * step);
                At[i] += _speed[i] * step;
                var off = At[i] - goal;
                float far = off.Length();
                if (far > most) At[i] = goal + off * (most / far);
                Bump(i, 0, floor == null ? null : _goal[i]);
                if (floor is { } line)
                {
                    float low = line + Math.Max(0, _goal[i].Y - at.Y);
                    if (At[i].Y > low) (At[i].Y, _speed[i].Y) = (low, Math.Min(0, _speed[i].Y));
                }
            }
            if (Mesh.Boned)
            {
                Join(slack > 60 ? 8 : 3);
                for (int k = 0; k < _least.Length; k++) if (Bones.Stops[k].B is >= 8 and <= 13) Link(Bones.Stops[k].A, Bones.Stops[k].B, _least[k] * Ink, false); // đuôi quật mạnh cũng không gãy gập
            }
            else Knit(0.22f, step);
        }
        foreach (int i in Mesh.Used)
        {
            worst = Math.Max(worst, Vector2.DistanceSquared(At[i], _goal[i]));
            _was[i] = _goal[i];
        }
        Settled = worst < 9;
        if (float.IsFinite(worst)) return;
        _goal.CopyTo(At, 0);
        Array.Clear(_speed);
    }

    // ------------------------------------------------------------------ thả lỏng: bị nắm, bị quăng

    (int A, int B, float Along, Vector2 Off)? _pin;
    (int From, int To, float Long)[] _spread = [];
    Vector2[] _before = [];

    /// <summary>Tay vừa đặt vào chỗ này: tìm đúng khúc xương bên dưới, dù đang là tranh nào.</summary>
    public (int A, int B, float Along) Under(Vector2 hand)
    {
        var joints = new Vector2[Bones.Count];
        for (int i = 0; i < joints.Length; i++) joints[i] = Joint(i);
        var (bone, along, _) = Closest(joints, hand, Ink);
        return (Bones.Links[bone].A, Bones.Links[bone].B, along);
    }

    /// <summary>Dính khúc xương này vào tay. Phải đang là bộ xương.</summary>
    public void Hold((int A, int B, float Along) bone, Vector2 hand)
    {
        _pin = (bone.A, bone.B, bone.Along, hand - Vector2.Lerp(At[bone.A], At[bone.B], bone.Along));
        _spread = Bones.Spread(bone.A, bone.B, _long);
    }

    public void LetGo() => _pin = null;

    /// <summary>
    /// Cả thân thả lỏng theo sức nặng: chỗ bị nắm dính vào tay, phần còn lại lủng lẳng ở khớp; không ai nắm thì bay theo đà, đập đâu dội đấy.
    /// Trả về thân đang ở đâu, nghiêng bao nhiêu.
    /// </summary>
    public (Vector2 At, float Lean) Loose(float dt, Func<Vector2, int, Vector2> shape, Vector2 handWas, Vector2 hand, float gravity)
    {
        (Hit, Butt) = (0, 0);
        int n = Bones.Count;
        if (_before.Length != n) _before = new Vector2[n];
        for (int i = 0; i < n; i++) _shape[i] = shape(Mesh.Rest[i], i);
        int parts = Math.Max(1, (int)MathF.Ceiling(dt / 0.0067f));
        float step = dt / parts, calm = MathF.Exp((_pin == null ? -0.6f : -2) * step), most = 0.64f * gravity; // không khúc nào văng nhanh hơn con rắn
        for (int part = 1; part <= parts; part++)
        {
            At.CopyTo(_before, 0);
            for (int i = 0; i < n; i++)
            {
                _speed[i] = _speed[i] * calm + new Vector2(0, gravity * step);
                At[i] += _speed[i] * step;
            }
            foreach (var (nodes, firm) in Bones.Groups) Agree(nodes, firm);
            var now = Vector2.Lerp(handWas, hand, (float)part / parts);
            for (int again = 0; again < 10; again++)
            {
                Join(1);
                for (int k = 0; k < _least.Length; k++) Link(Bones.Stops[k].A, Bones.Stops[k].B, _least[k] * Ink, false);
                Pin(now);
                for (int i = 0; i < n; i++) At[i] = Inside(i);
            }
            Pin(now);
            if (_pin != null)
                foreach (var (from, to, far) in _spread) // vung nhanh cỡ nào các khúc cũng không rời nhau
                {
                    var d = At[to] - At[from];
                    float length = d.Length(), limit = far * Ink * 1.04f;
                    if (length > limit) At[to] = At[from] + d * (limit / length);
                }
            for (int i = 0; i < n; i++)
            {
                var into = _speed[i];
                var v = (At[i] - _before[i]) / step;
                float fast = v.Length();
                if (fast > most) v *= most / fast;
                float room = _radius[i] * Ink + 0.5f;
                if (At[i].Y >= Room.B - room) { if (into.Y > 0) (Hit, v.Y) = (Math.Max(Hit, into.Y), into.Y > 0.12f * gravity ? -0.28f * into.Y : v.Y); v.X *= MathF.Exp(-14 * step); }
                else if (At[i].Y <= Room.T + room && into.Y < 0) (Hit, v.Y) = (Math.Max(Hit, -into.Y), -0.35f * into.Y);
                if (i is 4 or 5 && MathF.Abs(into.X) > MathF.Abs(Butt) && (At[i].X <= Room.L + room && into.X < 0 || At[i].X >= Room.R - room && into.X > 0)) Butt = into.X;
                if (At[i].X <= Room.L + room && into.X < 0 || At[i].X >= Room.R - room && into.X > 0) (Hit, v.X) = (Math.Max(Hit, MathF.Abs(into.X)), -0.3f * into.X);
                _speed[i] = v;
            }
            // Khúc này kéo khúc kia: các khớp không rung riêng từng cái một.
            foreach (var (a, b) in Bones.Links)
            {
                float whole = Bones.Mass[a] + Bones.Mass[b];
                var gap = (_speed[b] - _speed[a]) * (1 - MathF.Exp(-6 * step));
                _speed[a] += gap * (Bones.Mass[b] / whole);
                _speed[b] -= gap * (Bones.Mass[a] / whole);
            }
        }

        // Bay nhanh nhất cũng chỉ bằng con rắn, dù vừa được vung mạnh cỡ nào.
        if (_pin == null && Drift is var drift && drift.Length() is var pace && pace > 0.64f * gravity) Push(drift * (0.64f * gravity / pace - 1));

        // Tay nắm dịch dần về giữa khúc xương, khỏi thấy nó giật một cái lúc vừa nắm.
        if (_pin is { } pin) _pin = pin with { Off = pin.Off * MathF.Exp(-7 * dt) };

        // Thân gần giống dáng gốc quay đi bao nhiêu độ, để lúc đứng dậy đi tiếp từ đúng tư thế ấy.
        Vector2 middle = default, rest = default;
        foreach (int i in Bones.Trunk) (middle, rest) = (middle + At[i] / Bones.Trunk.Length, rest + _shape[i] / Bones.Trunk.Length);
        float dot = 0, cross = 0;
        foreach (int i in Bones.Trunk)
        {
            Vector2 p = At[i] - middle, r = _shape[i] - rest;
            dot += Vector2.Dot(r, p);
            cross += r.X * p.Y - r.Y * p.X;
        }
        float lean = MathF.Atan2(cross, dot);
        var (sin, cos) = MathF.SinCos(lean);
        Vector2 Out(Vector2 s) => new(s.X * cos - s.Y * sin, s.X * sin + s.Y * cos);
        var at = middle - Out(rest);
        for (int i = 0; i < n; i++) _was[i] = at + Out(_shape[i]);
        Settled = false;
        if (float.IsFinite(at.X + at.Y + lean)) return (at, lean);
        for (int i = 0; i < n; i++) At[i] = _was[i] = hand + _shape[i];
        Array.Clear(_speed);
        return (hand, 0);
    }

    Vector2 Inside(int i)
    {
        float room = _radius[i] * Ink;
        var p = At[i];
        if (Room.R - Room.L > 2 * room) p.X = Math.Clamp(p.X, Room.L + room, Room.R - room);
        if (Room.B - Room.T > 2 * room) p.Y = Math.Clamp(p.Y, Room.T + room, Room.B - room);
        return p;
    }

    void Pin(Vector2 hand)
    {
        if (_pin is not { } pin) return;
        float u = 1 - pin.Along, v = pin.Along;
        var pull = (hand - pin.Off - At[pin.A] * u - At[pin.B] * v) / (u * u + v * v);
        At[pin.A] += pull * u;
        At[pin.B] += pull * v;
    }

    /// <summary>Giữ các khúc xương đúng chiều dài và cái đầu nguyên khối.</summary>
    void Join(int times)
    {
        for (; times > 0; times--)
        {
            Agree(Bones.Head, 1);
            for (int i = 0; i < Bones.Links.Length; i++) Link(Bones.Links[i].A, Bones.Links[i].B, _long[i] * Ink, true);
        }
    }

    void Link(int a, int b, float far, bool exact)
    {
        var d = At[b] - At[a];
        float length = d.Length();
        if (length < 0.001f || !exact && length >= far) return;
        d *= (length - far) / length / (Bones.Mass[a] + Bones.Mass[b]);
        At[a] += d * Bones.Mass[b];
        At[b] -= d * Bones.Mass[a];
    }

    /// <summary>Nhóm khớp này nhích về dáng gốc của nó, xoay hướng nào cũng được.</summary>
    void Agree(int[] nodes, float how)
    {
        Vector2 middle = default, rest = default;
        float all = 0, dot = 0, cross = 0;
        foreach (int i in nodes)
        {
            float mass = Bones.Mass[i];
            (middle, rest, all) = (middle + At[i] * mass, rest + _shape[i] * mass, all + mass);
        }
        (middle, rest) = (middle / all, rest / all);
        foreach (int i in nodes)
        {
            Vector2 p = At[i] - middle, r = _shape[i] - rest;
            dot += (r.X * p.X + r.Y * p.Y) * Bones.Mass[i];
            cross += (r.X * p.Y - r.Y * p.X) * Bones.Mass[i];
        }
        float size = MathF.Sqrt(dot * dot + cross * cross);
        if (size < 1e-6f) return;
        float cos = dot / size, sin = cross / size;
        foreach (int i in nodes)
        {
            var r = _shape[i] - rest;
            At[i] += (middle + new Vector2(r.X * cos - r.Y * sin, r.X * sin + r.Y * cos) - At[i]) * how;
        }
    }

    /// <summary>Mỗi nhóm nút cạnh nhau muốn giữ hình dạng gốc, chỉ được xoay với dời: nhờ vậy da thịt uốn cong được mà không nhàu nát.</summary>
    void Knit(float how, float step)
    {
        foreach (int i in Mesh.Used) (_pull[i], _votes[i]) = (default, 0);
        foreach (int c in Mesh.Used) Agree(Mesh.Near[c], 1);
        Agree(Mesh.Skull, 12);
        foreach (int i in Mesh.Used)
        {
            if (_votes[i] == 0) continue;
            var move = (_pull[i] / _votes[i] - At[i]) * (_votes[i] > 9 ? Math.Min(0.8f, how * 2.5f) : how);
            At[i] += move;
            _speed[i] += move / step;
        }

        void Agree(int[] near, int votes)
        {
            Vector2 middle = default, rest = default;
            foreach (int i in near) (middle, rest) = (middle + At[i], rest + _shape[i]);
            (middle, rest) = (middle / near.Length, rest / near.Length);
            float dot = 0, cross = 0;
            foreach (int i in near)
            {
                Vector2 p = At[i] - middle, r = _shape[i] - rest;
                dot += r.X * p.X + r.Y * p.Y;
                cross += r.X * p.Y - r.Y * p.X;
            }
            float size = MathF.Sqrt(dot * dot + cross * cross);
            if (size < 1e-6f) return;
            float cos = dot / size, sin = cross / size;
            foreach (int i in near)
            {
                var r = _shape[i] - rest;
                _pull[i] += (middle + new Vector2(r.X * cos - r.Y * sin, r.X * sin + r.Y * cos)) * votes;
                _votes[i] += votes;
            }
        }
    }
}
