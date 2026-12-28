using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using static System.Runtime.Intrinsics.Vector256;
using Reals = System.Runtime.Intrinsics.Vector256<float>;
using Ints = System.Runtime.Intrinsics.Vector256<int>;

namespace SnakePet;

/// <summary>
/// Phần tô da từng điểm ảnh, nơi tốn thời gian nhất khi con vật to: mỗi lượt tính tám điểm nằm ngang liền nhau,
/// và chỉ đi qua quãng có thân của từng hàng chứ không quét cả khung.
/// </summary>
sealed unsafe partial class SnakePainter
{
    const int Lanes = 8;

    // Điểm ảnh đang tô, gom từng nhóm tám điểm: chín thứ của cùng một nhóm nằm sát nhau cho dễ lấy.
    // Gồm: khoảng cách tới mép thân, bán kính, vị trí dọc (tính theo đốt) và ngang thân, tổng trọng số;
    // Index là khúc ghi sau cùng cộng một (0 là trống), First là khúc ghi đầu tiên, Shown là màu đã tô ra.
    const int Fields = 9;
    void* _store; // xin thẳng của Windows để khi cần to hơn thì trả lại chỗ cũ ngay, không đợi dọn rác
    int _room;    // chứa được bao nhiêu điểm
    float* _cEdge, _cRadius, _cAlong, _cAcross, _cWeight;
    int* _cIndex, _cFirst, _cState, _cShown;
    int _wide, _rows;               // số điểm mỗi hàng (chẵn tám) và số hàng của lần vẽ này
    int[] _from = [], _to = [];     // mỗi hàng có thân từ đâu tới đâu; ngoài quãng này Index luôn bằng 0

    // Trạng thái của một điểm. Kept: đã tô rồi, giữ lại chỉ để nửa trước ghi tiếp lên. Faced: mắt mũi đã vẽ lên đó.
    // Ahead: phần giữ lại nằm ở phía đầu so với nửa trước.
    const int InBack = 1, Kept = 2, Faced = 4, Ahead = 8;

    static readonly Reals Ramp = Create(0f, 1, 2, 3, 4, 5, 6, 7);

    /// <summary>Dọn những gì lần vẽ trước để lại và chuẩn bị chỗ cho khung cỡ này.</summary>
    void Reserve(int w, int h)
    {
        for (int y = 0; y < _rows; y++)
            for (int x = _from[y]; x < _to[y]; x += Lanes) Put(Ints.Zero, _cIndex + (y * _wide + x) * Fields);

        _wide = (w + Lanes - 1) / Lanes * Lanes;
        _rows = h;
        int size = _wide * h;
        if (_room < size)
        {
            FreeStore();
            int room = (size * 5 / 4 + Lanes - 1) / Lanes * Lanes;
            nuint bytes = (nuint)room * Fields * sizeof(int);
            _store = NativeMemory.AlignedAlloc(bytes, 32);
            NativeMemory.Clear(_store, bytes);
            _room = room;
            int* at = (int*)_store;
            _cIndex = at;
            _cFirst = at + Lanes;
            _cState = at + Lanes * 2;
            _cShown = at + Lanes * 3;
            _cEdge = (float*)(at + Lanes * 4);
            _cRadius = (float*)(at + Lanes * 5);
            _cAlong = (float*)(at + Lanes * 6);
            _cAcross = (float*)(at + Lanes * 7);
            _cWeight = (float*)(at + Lanes * 8);
        }
        if (_from.Length < h) (_from, _to) = (new int[h * 5 / 4], new int[h * 5 / 4]);
        Array.Fill(_from, int.MaxValue, 0, h);
        Array.Clear(_to, 0, h);
    }

    void FreeStore()
    {
        NativeMemory.AlignedFree(_store);
        _store = null;
        _room = 0;
    }

    // ------------------------------------------------------------------ mấy phép tính dùng chung

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Reals Unit(Reals x) => Min(Max(x, Reals.Zero), Reals.One);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Reals Smoothed(Reals x) { x = Unit(x); return x * x * (Create(3f) - x * 2); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Reals Part(Reals x) => x - Floor(x);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Reals Mixed(Reals a, Reals b, Reals t) => a + (b - a) * t;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool Any(Ints mask) => mask.ExtractMostSignificantBits() != 0;
    static Ints Same(Ints a, Ints b) => Vector256.Equals(a, b); // gọi trống tên Equals thì trúng nhầm Object.Equals
    static void Put(Ints value, int* at) => Vector256.Store(value, at);
    static void Put(Reals value, float* at) => Vector256.Store(value, at);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Ints Has(Ints state, int flag) => ~Same(state & Create(flag), Ints.Zero);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Ints Pick(int* table, Ints at) => Avx2.IsSupported ? Avx2.GatherVector256(table, at, 4)
        : Create(table[at[0]], table[at[1]], table[at[2]], table[at[3]], table[at[4]], table[at[5]], table[at[6]], table[at[7]]);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Reals Pick(float* table, Ints at) => Pick((int*)table, at).AsSingle();

    static Reals Asin(Reals x)
    {
        Reals size = Abs(x), half = Create(0.5f);
        var steep = GreaterThan(size, half);
        Reals z = ConditionalSelect(steep, (Reals.One - size) * half, size * size), v = ConditionalSelect(steep, Sqrt(z), size);
        Reals r = ((((z * 4.2163199048e-2f + Create(2.4181311049e-2f)) * z + Create(4.5470025998e-2f)) * z + Create(7.4953002686e-2f)) * z + Create(1.6666752422e-1f)) * z * v + v;
        r = ConditionalSelect(steep, Create(MathF.PI / 2) - r * 2, r);
        return ConditionalSelect(LessThan(x, Reals.Zero), -r, r);
    }

    /// <summary>Màu của tám điểm.</summary>
    readonly struct Tone(Reals b, Reals g, Reals r)
    {
        public readonly Reals B = b, G = g, R = r;
        public static implicit operator Tone(Vector4 c) => new(Create(c.X), Create(c.Y), Create(c.Z));
        public static Tone operator *(Tone c, Reals k) => new(c.B * k, c.G * k, c.R * k);
        public Tone To(Tone other, Reals t) => new(Mixed(B, other.B, t), Mixed(G, other.G, t), Mixed(R, other.R, t));
    }

    // ------------------------------------------------------------------ ghi từng khúc thân

    // So với từng khúc: thân chạy gần thẳng tới đó, hay đã quành ngược lại; -1 là đúng. Mỗi khúc một hàng Points số.
    int[] _straight = [], _turned = [];

    /// <summary>Chỗ chứa cho cách tô bằng CPU. Số thứ tự của khúc được ghi bằng một byte, nên một con nhiều nhất 256 khúc.</summary>
    void Room()
    {
        if (_pieces.Length >= Points) return;
        _pieces = new Piece[Points];
        (_straight, _turned) = (GC.AllocateArray<int>(Points * Points, pinned: true), GC.AllocateArray<int>(Points * Points, pinned: true));
    }

    /// <summary>Một khúc thân từ điểm I tới I+1, với những gì mọi điểm ảnh của nó dùng chung.</summary>
    struct Piece
    {
        public int I, Same;
        public float X, Y, DX, DY, Thick, Swell, Inverse, Side, Lean, Along, Stretch, Reach, Left, Right, Top, Bottom;
        public bool Mouth, Leans, Smooth, Bends;
    }

    Piece[] _pieces = [];
    readonly int[] _count = new int[MaxGroups];
    byte[] _over = [];               // mỗi nhóm tám điểm trong hàng đang tô có những khúc nào phủ lên, theo thứ tự ghi
    const int MaxGroups = 4096;      // đủ cho hàng rộng hơn ba vạn điểm

    Piece Measure(int i, bool behind)
    {
        Vector2 a = _p[i], d = _p[i + 1] - a;
        float ra = _radius[i], rb = _radius[i + 1], side = 1 / Math.Max(d.Length(), 0.01f);
        // Mang thon lại nhanh thì chỗ gần mép nhất lệch về phía to hơn; không tính vào thì mép gợn thành từng múi.
        float slope = _hood > 0 && i < Front + 8 * Sub ? Math.Clamp((rb - ra) * side, -0.8f, 0.8f) : 0;
        // Ở gần chỗ nối, và ở mẩu thân vừa quành lại trước khi khuất đi, thì các khúc liền nhau luôn là một mặt da.
        int same = !behind && Math.Abs((float)(i - Front) / Sub - _fold) < 1.5f ? 2 : 0;
        foreach (int at in _joints) if (Math.Abs(at - i) < 12) same = SameTurn;

        bool bends = false;
        var way = Vector2.Normalize(d + new Vector2(1e-5f, 0));
        for (int k = 0, row = i * Points; k < Points; k++)
        {
            float along = (_along[k] - _along[i]) * _spacing;
            _straight[row + k] = Vector2.DistanceSquared(_p[k], a) > 0.8f * along * along ? -1 : 0;
            var other = k + 1 < Points ? _p[k + 1] - _p[k] : _p[k] - _p[k - 1];
            bool turned = Vector2.Dot(way, other) < -0.1f * other.Length();
            _turned[row + k] = turned ? -1 : 0;
            bends |= turned;
        }
        int Turned(int k) => _turned[i * Points + Math.Min(k, Points - 1)];
        return new Piece
        {
            I = i, Same = same, X = a.X, Y = a.Y, DX = d.X, DY = d.Y, Thick = ra, Swell = rb - ra, Inverse = 1 / Math.Max(d.LengthSquared(), 1e-4f), Side = side,
            Leans = slope != 0, Lean = slope / MathF.Sqrt(1 - slope * slope) * side, Along = _along[i], Stretch = _along[i + 1] - _along[i],
            Reach = Math.Max(Math.Max(ra, rb), _halo) + 1, Left = Math.Min(a.X, a.X + d.X), Right = Math.Max(a.X, a.X + d.X), Top = Math.Min(a.Y, a.Y + d.Y), Bottom = Math.Max(a.Y, a.Y + d.Y),
            Mouth = _jaw > 0 && i < Front + 3 * Sub, Bends = bends,
            // Khúc vừa ghi trước đó nằm ngay sau khúc này và không gập lại: chỗ nào chỉ có nó thì khỏi phải xét xem có phải lớp da khác không.
            Smooth = Turned(i) == 0 && Turned(i + 1) == 0 && Turned(i + 2) == 0,
        };
    }

    /// <summary>
    /// Khúc đang ghi có đè lên những gì đã ghi ở điểm này thành một lớp mới không; left là bao nhiêu khúc vừa rồi không chạm tới điểm này.
    /// Các khúc được ghi lần lượt từ đuôi lên đầu, nên thân đã rời khỏi điểm này một quãng rồi mới quay lại thì chắc chắn là hai lớp da.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Ints Covers(Ints left, Ints state, Ints straight, Ints turned, bool behind)
    {
        Ints gone = GreaterThan(left, Create(2)), kept = Has(state, Kept);
        // Chỗ phình to trùm qua nhiều đốt mảnh hơn trên một đoạn thẳng thì vẫn là một mặt da.
        // Liền nhau mà quay ngoắt lại ngay thì là chỗ gập đôi, nửa sau nằm đè lên nửa trước.
        Ints within = ConditionalSelect(gone, ~straight, turned);
        Ints across = GreaterThan(left, Create(SameTurn)) | kept & (LessThan(left, Create(-NearTurn)) | gone & turned);
        return ConditionalSelect(Same(state & Create(InBack), Create(behind ? InBack : 0)), within, across);
    }

    readonly List<int> _joints = []; // chỗ nửa trước nối vào nửa sau của vòng khoanh
    float _fold;      // đốt đang ở chỗ thân gập lại để vòng ra sau con mồi

    /// <summary>
    /// Ghi các khúc đang chờ trong _pieces, xếp từ đuôi lên đầu nên khúc gần đầu nằm trên. Đi hết từng nhóm tám điểm:
    /// mọi khúc phủ lên nhóm được tính liền một mạch rồi mới cất một lần, khỏi đọc ra ghi vào cho từng khúc.
    /// </summary>
    void Stamp(Canvas canvas, int w, int h, int count, bool behind)
    {
        if (count == 0) return;
        float top = float.MaxValue, bottom = float.MinValue;
        for (int n = 0; n < count; n++) (top, bottom) = (Math.Min(top, _pieces[n].Top - _pieces[n].Reach), Math.Max(bottom, _pieces[n].Bottom + _pieces[n].Reach));
        int groups = _wide / Lanes;
        if (_over.Length < groups * Points) _over = new byte[groups * Points * 5 / 4];

        for (int y = Math.Max(0, (int)top), end = Math.Min(h - 1, (int)bottom); y <= end; y++)
        {
            int from = groups, to = -1;
            for (int n = 0; n < count; n++)
            {
                ref var s = ref _pieces[n];
                float beyond = Math.Max(0, Math.Max(s.Top - y - 0.5f, y + 0.5f - s.Bottom));
                if (beyond >= s.Reach) continue;
                float reach = MathF.Sqrt(s.Reach * s.Reach - beyond * beyond);
                int x0 = Math.Max(0, (int)(s.Left - reach)) / Lanes, x1 = Math.Min(w - 1, (int)(s.Right + reach)) / Lanes;
                (from, to) = (Math.Min(from, x0), Math.Max(to, x1));
                for (int x = x0; x <= x1; x++) _over[x * Points + _count[x]++] = (byte)n;
            }
            for (int x = from; x <= to; x++)
            {
                if (_count[x] == 0) continue;
                Fill(canvas.Pixels + y * canvas.Stride + x * Lanes, x * Lanes, y, _over.AsSpan(x * Points, _count[x]), behind);
                _count[x] = 0;
            }
        }
    }

    void Fill(uint* pixels, int x, int y, ReadOnlySpan<byte> pieces, bool behind)
    {
        int at = (y * _wide + x) * Fields;
        Ints index = Load(_cIndex + at), state = Load(_cState + at), first = Load(_cFirst + at), any = Ints.Zero;
        Reals total = Load(_cWeight + at), along = Load(_cAlong + at), across = Load(_cAcross + at), wide = Load(_cRadius + at), rim = Load(_cEdge + at);
        Reals half = Create(0.5f), column = Create((float)x) + Ramp + half;
        int* straight = (int*)Marshal.UnsafeAddrOfPinnedArrayElement(_straight, 0), turned = (int*)Marshal.UnsafeAddrOfPinnedArrayElement(_turned, 0);

        foreach (byte n in pieces)
        {
            ref var s = ref _pieces[n];
            Reals px = column - Create(s.X), py = Create(y + 0.5f - s.Y), off = px * s.DY - py * s.DX;
            Reals t = (px * s.DX + py * s.DY) * s.Inverse;
            if (s.Leans) t += Abs(off) * s.Side * s.Lean;
            t = Unit(t);
            Reals ex = px - t * s.DX, ey = py - t * s.DY, radius = Create(s.Thick) + t * s.Swell;
            Reals away = Sqrt(ex * ex + ey * ey), edge = away - radius;
            Ints mine = s.Mouth ? ~UnderLip(column, y + 0.5f) : Ints.AllBitsSet, inside = LessThan(edge, half).AsInt32();

            Ints outer = AndNot(mine, inside) & LessThan(edge + radius, Create(_halo)).AsInt32();
            if (Any(outer))
            {
                Ints under = Load((int*)pixels);
                Put(ConditionalSelect(outer & Same(under, Ints.Zero), Create(0x01000000), under), (int*)pixels);
            }
            inside &= mine;
            if (!Any(inside)) continue;

            Ints self = Create(s.I), used = AndNot(inside, Same(index, Ints.Zero)), next = state;
            if (Any(used))
            {
                Ints before = Max(index - Ints.One, Ints.Zero), left = before - self, kept = Has(state, Kept);
                Ints covered = s.Same == 0 ? used : used & (kept | GreaterThan(left, Create(s.Same)));
                if (s.Smooth) covered &= kept | GreaterThan(left.AsUInt32(), Create(2u)).AsInt32() | ~Same(state & Create(InBack), Create(behind ? InBack : 0));
                if (Any(covered)) covered &= Covers(left, state, Pick(straight + s.I * Points, before), Pick(turned + s.I * Points, before), behind);
                if (Any(covered))
                {
                    Ints finish = AndNot(covered, kept);
                    if (Any(finish)) Blend(pixels, rim, wide, along, across, finish);
                    used = AndNot(used, covered);
                }
                Ints face = used & kept & Has(state, Faced);
                (used, inside) = (AndNot(used, face), AndNot(inside, face));

                Ints ahead = ConditionalSelect(kept, LessThan(before, self), Has(state, Ahead));
                if (s.Bends) // chỗ uốn gắt: khúc gần đầu hơn lấn dần khúc phía đuôi, để vân hai bên không trộn vào nhau
                {
                    Ints fading = AndNot(used, ahead) & Pick(turned + s.I * Points, first & used);
                    total = ConditionalSelect(fading.AsSingle(), total * 0.55f, total);
                }
                next = ahead & Create(Ahead);
            }

            // Mọi khúc liền nhau phủ lên điểm này đều góp phần, khúc nào có trục gần hơn thì góp nhiều hơn;
            // chỉ lấy một khúc gần nhất thì chỗ thân phình hay uốn gắt sẽ bị xẻ thành từng mảng.
            Reals near = Max(Create(0.03f), Create(1.03f) - away / radius), weight = near * near;
            weight *= weight;
            Reals joined = used.AsSingle(), mask = inside.AsSingle(), sum = total + weight, share = weight / sum;
            Reals newAlong = Create(s.Along) + t * s.Stretch, newAcross = off * s.Side / radius;
            along = ConditionalSelect(mask, ConditionalSelect(joined, Mixed(along, newAlong, share), newAlong), along);
            across = ConditionalSelect(mask, ConditionalSelect(joined, Mixed(across, newAcross, share), newAcross), across);
            wide = ConditionalSelect(mask, ConditionalSelect(joined, Mixed(wide, radius, share), radius), wide);
            total = ConditionalSelect(mask, ConditionalSelect(joined, sum, weight), total);
            rim = ConditionalSelect(mask, ConditionalSelect(joined, Min(rim, edge), edge), rim);
            first = ConditionalSelect(AndNot(inside, used), self, first);
            index = ConditionalSelect(inside, self + Ints.One, index);
            state = ConditionalSelect(inside, next & used | Create(behind ? InBack : 0), state);
            any |= inside;
        }
        if (!Any(any)) return;

        Put(index, _cIndex + at);
        Put(first, _cFirst + at);
        Put(state, _cState + at);
        Put(rim, _cEdge + at);
        Put(wide, _cRadius + at);
        Put(along, _cAlong + at);
        Put(across, _cAcross + at);
        Put(total, _cWeight + at);
        if (x < _from[y]) _from[y] = x;
        if (x + Lanes > _to[y]) _to[y] = x + Lanes;
    }

    /// <summary>Phần đầu nằm dưới mép môi trên: chỗ của hàm dưới, khi miệng há thì không còn ở đó nữa.</summary>
    Ints UnderLip(Reals x, float y)
    {
        Reals dx = x - Create(_hinge.X), dy = Create(y - _hinge.Y);
        Reals ahead = dx * _facing.X + dy * _facing.Y, below = -(dx * _dorsal.X + dy * _dorsal.Y);
        // Trong góc giữa hai hàm; há quá một góc vuông thì hàm dưới còn chếch về phía sau.
        Reals front = GreaterThan(below, ahead * -0.03f), rear = GreaterThan(below, Reals.Zero) & LessThan(-ahead * MathF.Cos(_jaw - MathF.PI / 2), below * MathF.Sin(_jaw - MathF.PI / 2));
        return ConditionalSelect(GreaterThan(ahead, Reals.Zero), front, rear).AsInt32();
    }

    /// <summary>Tô các điểm đã ghi lên ảnh.</summary>
    void Resolve(Canvas canvas)
    {
        for (int y = 0; y < _rows; y++)
            for (int x = _from[y]; x < _to[y]; x += Lanes)
            {
                int at = (y * _wide + x) * Fields;
                Ints fresh = ~(Same(Load(_cIndex + at), Ints.Zero) | Has(Load(_cState + at), Kept));
                if (Any(fresh)) Blend(canvas.Pixels + y * canvas.Stride + x, Load(_cEdge + at), Load(_cRadius + at), Load(_cAlong + at), Load(_cAcross + at), fresh);
            }
    }

    /// <summary>
    /// Nửa sau của vòng cuốn tô xong rồi: chỉ giữ lại phần da ở sát chỗ nối để nửa trước ghi tiếp lên như một thân liền.
    /// </summary>
    void Hold(Canvas canvas)
    {
        for (int y = 0; y < _rows; y++)
            for (int x = _from[y]; x < _to[y]; x += Lanes)
            {
                int at = (y * _wide + x) * Fields;
                Ints index = Load(_cIndex + at), first = Load(_cFirst + at), close = Ints.Zero;
                foreach (int joint in _joints) close |= LessThan(index, Create(joint + SameTurn + 2)) & GreaterThan(first, Create(joint - NearTurn - 3));
                close = AndNot(close, Same(index, Ints.Zero));
                Put(index & close, _cIndex + at);
                Put(Load(_cState + at) & Create(InBack | Ahead) | Create(Kept), _cState + at);
                Put(Load((int*)canvas.Pixels + y * canvas.Stride + x), _cShown + at);
            }
    }

    /// <summary>
    /// Chỗ nào con mồi hay cái miệng vừa che lên thì nửa trước nằm trên con mồi: mép của nó là mép riêng,
    /// da nửa sau chỉ còn góp vân để hoa văn không bị cắt theo cạnh con mồi.
    /// </summary>
    void Release(Canvas canvas, bool face)
    {
        for (int y = 0; y < _rows; y++)
            for (int x = _from[y]; x < _to[y]; x += Lanes)
            {
                int at = (y * _wide + x) * Fields;
                Ints now = Load((int*)canvas.Pixels + y * canvas.Stride + x), changed = ~(Same(Load(_cIndex + at), Ints.Zero) | Same(now, Load(_cShown + at)));
                if (!Any(changed)) continue;
                Ints state = Load(_cState + at);
                Put(ConditionalSelect(changed, face ? state | Create(Faced) : state & ~Create(Faced), state), _cState + at);
                Put(ConditionalSelect(changed, now, Load(_cShown + at)), _cShown + at);
                if (!face) Put(ConditionalSelect(changed.AsSingle(), Create(9f), Load(_cEdge + at)), _cEdge + at);
            }
    }

    // ------------------------------------------------------------------ màu

    /// <summary>Tô tám điểm liền nhau; chỉ những điểm có trong mask được đổi.</summary>
    void Blend(uint* pixels, Reals edge, Reals radius, Reals along, Reals across, Ints mask)
    {
        // Góc trên mặt trụ tính từ sống lưng: 0 là lưng, 1 là giữa bụng. Roll cho biết lưng đang quay về phía nào.
        Reals node = Min(Max(along, Reals.Zero), Create(_nodes - 1.001f));
        Ints n = ConvertToInt32(Floor(node));
        Reals roll;
        fixed (float* rolls = _roll) roll = Mixed(Pick(rolls, n), Pick(rolls + 1, n), node - ConvertToSingle(n));
        across = Min(Max(across, -Reals.One), Reals.One);
        Reals around = Abs(Asin(across) / MathF.PI - roll * 0.5f);

        var color = _skin == Skin.Worm ? WormColor(along, around) : SnakeColor(edge, radius, along, around);
        Reals light = Create(1.1f) - across * across * 0.32f, full = Create(255f);
        color = new Tone(Min(color.B * light, full), Min(color.G * light, full), Min(color.R * light, full));

        Reals cover = Unit(Create(0.5f) - edge), inner = Unit(Create(0.5f - _edge) - edge);
        color = ((Tone)Edge).To(color, inner);
        if (_film > 0)
        {
            var film = Film(edge, radius, along, across, around, out var thick);
            if (Husk) (color, cover) = (film, cover * Unit(thick));
            else color = color.To(film, Unit(thick) * _film);
        }
        color *= cover;
        Ints under = Load((int*)pixels), low = Create(255);
        Reals rest = Reals.One - cover, round = Create(0.5f);
        Ints Channel(Reals value, int shift) => ShiftLeft(ConvertToInt32(Floor(Min(value + ConvertToSingle(ShiftRightLogical(under, shift) & low) * rest + round, full))), shift);
        Ints made = Channel(color.B, 0) | Channel(color.G, 8) | Channel(color.R, 16) | Channel(cover * full, 24);
        Put(ConditionalSelect(mask, made, under), (int*)pixels);
    }

    Tone SnakeColor(Reals edge, Reals radius, Reals place, Reals around)
    {
        Reals x = -place * _spacing / _headRadius;                 // vị trí trên đầu, dương là phía mũi
        Reals head = Smoothed((x + Create(2.6f)) / 1.6f), body = Reals.One - head; // 0 ở thân, 1 ở đầu: mọi thứ chuyển dần qua gáy

        bool diamond = Pattern == Pattern.Diamond;
        Marks(place, around, out var saddle, out var rim, out var spot);
        Tone dark = _saddle, color = ((Tone)_back).To(_flank, Unit((around - Create(0.3f)) * 4));
        color = color.To(_rim, rim * (diamond ? 0.8f * _age : 0.4f + 0.4f * _age) * body);
        color = color.To(dark, Max(saddle * (0.55f + 0.45f * _age), spot * (diamond ? 0.85f * _age : 0.6f + 0.3f * _age)) * body);

        // Trên đầu: đỉnh sẫm nối từ sống lưng, và một vệt chạy từ mắt ra sau gáy.
        Reals crown = Unit((Create(0.22f) - around) * 9 + Create(0.3f)) * (Reals.One - Smoothed((x - Create(1.4f)) / 1.2f));
        Reals stripe = Unit((Create(0.07f) - Abs(around - Create(0.43f))) * 30) * Smoothed((x + Create(2.8f)) / 0.9f) * Unit((Create(1.2f) - x) * 4);
        color = color.To(dark, Max(crown * 0.75f * head, stripe * 0.95f) * (0.3f + 0.7f * _age));

        // Lưng phủ lưới vảy chéo, bụng là các vảy ngang; bụng nối liền lên hàm dưới.
        Reals half = Create(0.5f), along = place * _spacing / (3.6f * _scale), girth = around * MathF.PI * radius / (3.6f * _scale);
        Reals scales = (Reals.One - head * 0.5f) * (0.08f + 0.14f * _age);
        Reals net = Max(Abs(Part(along + girth) - half), Abs(Part(along - girth) - half)) * 2;
        Reals plate = Abs(Part(along * 0.8f) - half) * 2;
        Reals belly = Unit((around - (Create(0.7f) - head * 0.12f)) * 12 + half);
        Ints hooded = _hood > 0 ? LessThan(place, Create(7f)).AsInt32() : Ints.Zero;
        bool hood = Any(hooded);
        if (hood) body = ConditionalSelect(hooded.AsSingle(), Reals.One - head * (1 - _hood), body);
        color = (color * (Reals.One - scales * net * net)).To((Tone)Belly * (Reals.One - body * plate * plate * plate * 0.22f), belly);
        return hood ? HoodColor(edge, radius, place, color, plate, hooded.AsSingle()) : color;
    }

    /// <summary>Mang nhìn từ phía trước: giữa là vảy bụng, hai bên sẫm với các nẹp xương sườn, mép ngoài sáng.</summary>
    Tone HoodColor(Reals edge, Reals radius, Reals along, Tone skin, Reals plate, Reals where)
    {
        float neck = _spacing * (Snake.Neck / 1.385f);
        Reals wide = radius - Create(neck), thick = plate * plate * plate;
        where &= GreaterThan(wide, Reals.Zero);
        Reals side = radius + edge, outer = Unit((side - Create(0.85f * neck)) / (radius - Create(0.85f * neck)));
        Tone belly = (Tone)Belly * (Reals.One - thick * 0.22f), flank = _flank;
        Tone inner = ((Tone)_back).To(_saddle, Create(0.55f + 0.25f * _age)) * (Reals.One - (Reals.One - outer) * 0.18f);
        Tone color = inner.To(flank, thick * 0.45f).To(flank, Unit((outer - Create(0.8f)) * 8));
        color = belly.To(color, Max(Unit((side - Create(0.85f * neck)) / (0.6f * _scale) + Create(0.5f)), Unit(Reals.One - along * 3))); // vành mang trên đỉnh đầu không có vảy bụng
        return skin.To(color, Unit(wide / neck * 5) * _hood & where);
    }

    /// <summary>Vân da tại một chỗ trên thân: phần sẫm, phần viền sáng, và đốm nhỏ; mỗi thứ 0..1.</summary>
    void Marks(Reals along, Reals around, out Reals saddle, out Reals rim, out Reals spot)
    {
        Reals half = Create(0.5f);
        Reals Within(Reals distance, float reach, float sharp) => Unit((Create(reach) - distance) * sharp + Create(0.5f));
        (saddle, rim, spot) = (Reals.Zero, Reals.Zero, Reals.Zero);
        switch (Pattern)
        {
            case Pattern.Net: // lưới như trăn gấm: ô thoi sáng, đường lưới sẫm, giữa ô có đốm
            {
                Reals u = along / 3.6f, v = around * 1.25f;
                Reals a = Abs(Part(u + v) - half), b = Abs(Part(u - v) - half), line = half - Max(a, b);
                saddle = Within(line, 0.085f, 14);
                rim = Within(line, 0.17f, 14) - saddle;
                spot = Within(a + b, 0.13f, 12);
                break;
            }
            case Pattern.Bands: // khoang quấn quanh thân
            {
                Reals d = Abs(Part(along / 3.4f) - half);
                saddle = Within(d, 0.19f, 16);
                rim = Within(d, 0.27f, 16) - saddle;
                break;
            }
            case Pattern.Stripes: // sọc chạy dọc: một ở sống lưng, một ở mỗi bên sườn
            {
                Reals d = Min(around, Abs(around - Create(0.4f)));
                saddle = Within(d, 0.06f, 24);
                rim = Within(d, 0.115f, 24) - saddle;
                break;
            }
            case Pattern.Spots: // hai hàng đốm tròn so le
            {
                Reals x1 = (Part(along / 2.6f) - half) * 2.6f, x2 = (Part(along / 2.6f + half) - half) * 2.6f, low = around - Create(0.42f);
                Reals d = Min(Sqrt(x1 * x1 + around * around * 30), Sqrt(x2 * x2 + low * low * 30));
                saddle = Within(d, 0.62f, 6);
                rim = Within(d, 0.88f, 6) - saddle;
                break;
            }
            case Pattern.Plain:
                break;
            default: // hoa văn thoi đổ từ sống lưng xuống sườn, có viền sáng, xen giữa là đốm nhỏ ở sườn
            {
                Reals across = Abs(Part(along / 3.4f) - half), diamond = across * 1.5f + around * 1.3f;
                Reals sx = (half - across) / 0.17f, sy = (around - Create(0.55f)) / 0.09f;
                saddle = Within(diamond, 0.7f, 7);
                rim = Within(diamond, 0.9f, 7) - saddle;
                spot = Unit((Reals.One - sx * sx - sy * sy) * 1.5f);
                break;
            }
        }
    }

    Tone WormColor(Reals place, Reals around)
    {
        Reals half = Create(0.5f), x = -place * _spacing / _headRadius;
        Reals head = Smoothed((x + Create(1.5f)) / 1.3f), body = Reals.One - head;

        Reals across = Abs(Part(place / Snake.WormSegment) - half) * 2; // 0 giữa khoang, 1 ở nếp gấp
        Tone color = ((Tone)_back).To(_flank, Unit((around - Create(0.3f)) * 4));

        // Mỗi khoang có một vạch sẫm vắt qua lưng, thon dần xuống sườn, kèm đốm hổ phách.
        Reals band = Unit((half - across * 0.95f - around * 0.75f) * 7 + half);
        color = color.To(WormBand, band * (0.25f + 0.75f * _age) * body);
        float dot = 0.4f + 0.7f * _age;
        Reals dx = across / (0.3f * dot), dy = (around - Create(0.47f)) / (0.08f * dot);
        color = color.To(WormDot, Unit((Reals.One - dx * dx - dy * dy) * 2) * body);

        // Mặt ngả dần sang nâu, đỉnh đầu sẫm nối với vạch lưng.
        color = color.To(_face, head * 0.8f);
        color = color.To(WormBand, Unit((Create(0.24f) - around) * 8 + Create(0.3f)) * 0.55f * head);

        // Da nhăn ngang rất nhẹ; bụng nối liền lên hàm dưới.
        Reals wrinkle = Abs(Part(place * _spacing / (2.4f * _scale)) - half) * 2;
        Reals belly = Unit((around - (Create(0.68f) - head * 0.05f)) * 12 + half);
        color = color.To(Belly, belly) * (Reals.One - body * wrinkle * wrinkle * 0.13f);
        return color.To(WormFold, Unit((across - Create(0.84f)) * 7) * 0.85f * body);
    }
}
