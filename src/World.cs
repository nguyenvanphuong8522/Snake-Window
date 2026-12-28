using System.Numerics;

namespace SnakePet;

/// <summary>Cạnh của một khối. Pháp tuyến luôn hướng ra ngoài khối.</summary>
public enum Side { Top, Right, Bottom, Left }

[Flags]
public enum Edges { None = 0, Top = 1, Right = 2, Bottom = 4, Left = 8, All = 15 }

public readonly record struct Box(float L, float T, float R, float B)
{
    public float Width => R - L;
    public float Height => B - T;
    public bool Contains(Vector2 p, float inset = 0) =>
        p.X > L + inset && p.X < R - inset && p.Y > T + inset && p.Y < B - inset;
}

/// <summary>Một khối rắn có thể bám: cửa sổ ứng dụng, hoặc sàn/tường/trần của màn hình.</summary>
public readonly record struct Solid(long Id, Box Box, Edges Edges, bool IsScreen);

/// <summary>Đoạn cạnh đang nhìn thấy được. Line là toạ độ cố định, [A,B] là khoảng dọc theo cạnh.
/// Tight: cạnh trên của cửa sổ đã sát mép trên màn hình, không đủ chỗ để leo lên, nhưng ai đang ở sẵn đó thì vẫn bám được.</summary>
public readonly record struct Segment(long Owner, Side Side, float Line, float A, float B, bool Tight = false)
{
    public bool Horizontal => Side is Side.Top or Side.Bottom;
    public float Length => B - A;
}

/// <summary>Ảnh chụp hình học của desktop trong một khung hình (toạ độ pixel, trục Y hướng xuống).</summary>
public sealed class World
{
    readonly List<Solid> _solids = new();      // cửa sổ xếp từ trên xuống dưới theo z-order
    readonly Dictionary<long, int> _index = new();
    float _clearance = -1;
    readonly List<(float A, float B)> _spans = new(), _tmp = new();

    /// <summary>Kéo cửa sổ lên hết cỡ thì cạnh trên của nó còn vượt quá mép màn hình chừng này.</summary>
    public const float Beyond = 80;

    public List<Solid> Solids => _solids;
    public List<Segment> Segments { get; } = new();
    public List<Box> Screens { get; } = new(); // vùng làm việc của từng màn hình (đã trừ taskbar)

    public static Vector2 Normal(Side s) => s switch
    {
        Side.Top => new(0, -1),
        Side.Bottom => new(0, 1),
        Side.Left => new(-1, 0),
        _ => new(1, 0),
    };

    public void Clear()
    {
        _solids.Clear();
        _index.Clear();
        Segments.Clear();
        Screens.Clear();
        _clearance = -1;
    }

    /// <summary>Tính lại các đoạn cạnh cho con vật cần chừng này chỗ, nếu lần trước tính cho con cỡ khác.</summary>
    public void MakeRoom(float clearance)
    {
        if (clearance != _clearance) Build(clearance);
    }

    /// <summary>Thêm cửa sổ theo thứ tự từ trên cùng xuống.</summary>
    public void AddWindow(long id, Box box) => Add(new Solid(id, box, Edges.All, false));

    public void AddScreen(Box wa)
    {
        const float Thick = 10000;
        long id = -(Screens.Count * 4 + 1);
        Screens.Add(wa);
        Add(new Solid(id, new Box(wa.L, wa.B, wa.R, wa.B + Thick), Edges.Top, true));            // sàn
        Add(new Solid(id - 1, new Box(wa.L - Thick, wa.T, wa.L, wa.B), Edges.Right, true));      // tường trái
        Add(new Solid(id - 2, new Box(wa.R, wa.T, wa.R + Thick, wa.B), Edges.Left, true));       // tường phải
        Add(new Solid(id - 3, new Box(wa.L, wa.T - Thick, wa.R, wa.T), Edges.Bottom, true));     // cạnh trên, bò treo ngược
    }

    void Add(Solid s)
    {
        _index[s.Id] = _solids.Count;
        _solids.Add(s);
    }

    public bool TryGet(long id, out Solid s)
    {
        if (_index.TryGetValue(id, out int i)) { s = _solids[i]; return true; }
        s = default;
        return false;
    }

    /// <summary>Tính các đoạn cạnh nhìn thấy được. clearance là khoảng trống rắn cần ở phía ngoài cạnh.</summary>
    public void Build(float clearance)
    {
        Segments.Clear();
        _clearance = clearance;
        for (int i = 0; i < _solids.Count; i++)
        {
            var s = _solids[i];
            if (s.Edges.HasFlag(Edges.Top)) AddEdge(i, Side.Top, s.Box.T, s.Box.L, s.Box.R, clearance);
            if (s.Edges.HasFlag(Edges.Bottom)) AddEdge(i, Side.Bottom, s.Box.B, s.Box.L, s.Box.R, clearance);
            if (s.Edges.HasFlag(Edges.Left)) AddEdge(i, Side.Left, s.Box.L, s.Box.T, s.Box.B, clearance);
            if (s.Edges.HasFlag(Edges.Right)) AddEdge(i, Side.Right, s.Box.R, s.Box.T, s.Box.B, clearance);
        }
    }

    void AddEdge(int index, Side side, float line, float a, float b, float clearance)
    {
        var solid = _solids[index];
        bool horizontal = side is Side.Top or Side.Bottom;

        if (solid.IsScreen)
        {
            // Bỏ tường nằm giữa hai màn hình kề nhau.
            if (!horizontal)
            {
                var probe = new Vector2(line + (side == Side.Right ? -8 : 8), (a + b) / 2);
                foreach (var w in Screens) if (w.Contains(probe)) return;
            }
            if (side == Side.Bottom) { AddCeiling(solid.Id, line, a, b); return; }
            Segments.Add(new Segment(solid.Id, side, line, a, b));
            return;
        }

        _spans.Clear();
        _spans.Add((a, b));
        for (int j = 0; j < index && _spans.Count > 0; j++)
        {
            var o = _solids[j];
            if (o.IsScreen) continue;
            var (lo, hi, from, to) = horizontal
                ? (o.Box.T, o.Box.B, o.Box.L, o.Box.R)
                : (o.Box.L, o.Box.R, o.Box.T, o.Box.B);
            if (line <= lo || line >= hi) continue;

            _tmp.Clear();
            foreach (var (sa, sb) in _spans)
            {
                if (to <= sa || from >= sb) { _tmp.Add((sa, sb)); continue; }
                if (from > sa) _tmp.Add((sa, from));
                if (to < sb) _tmp.Add((to, sb));
            }
            _spans.Clear();
            _spans.AddRange(_tmp);
        }

        foreach (var (sa, sb) in _spans)
            foreach (var w in Screens)
            {
                bool room = side switch
                {
                    Side.Top => line - clearance >= w.T && line <= w.B - 2,
                    Side.Bottom => line + clearance <= w.B && line >= w.T,
                    Side.Left => line - clearance >= w.L && line <= w.R,
                    _ => line + clearance <= w.R && line >= w.L,
                };
                bool tight = !room && side == Side.Top && line > w.T - Beyond && line - clearance < w.T
                    && !AnyScreenAt((sa + sb) / 2, w.T - 8);
                if (!room && !tight) continue;
                float ca = Math.Max(sa, horizontal ? w.L : w.T), cb = Math.Min(sb, horizontal ? w.R : w.B);
                if (cb - ca >= 12) Segments.Add(new Segment(solid.Id, side, line, ca, cb, tight));
            }
    }

    /// <summary>Cạnh trên của màn hình; quãng nào có màn hình khác nằm ngay phía trên thì không có gì để bám.</summary>
    void AddCeiling(long id, float line, float a, float b)
    {
        _spans.Clear();
        _spans.Add((a, b));
        foreach (var w in Screens)
        {
            if (line - 8 < w.T || line - 8 > w.B) continue;
            _tmp.Clear();
            foreach (var (sa, sb) in _spans)
            {
                if (w.R <= sa || w.L >= sb) { _tmp.Add((sa, sb)); continue; }
                if (w.L > sa) _tmp.Add((sa, w.L));
                if (w.R < sb) _tmp.Add((w.R, sb));
            }
            _spans.Clear();
            _spans.AddRange(_tmp);
        }
        foreach (var (sa, sb) in _spans) if (sb - sa >= 12) Segments.Add(new Segment(id, Side.Bottom, line, sa, sb));
    }

    /// <summary>Điểm trên khối này có còn lộ ra (không bị cửa sổ khác che) hay không.</summary>
    public bool IsExposed(long owner, Vector2 p)
    {
        if (!_index.TryGetValue(owner, out int i)) return false;
        if (_solids[i].IsScreen) return true;
        for (int j = 0; j < i; j++)
            if (!_solids[j].IsScreen && _solids[j].Box.Contains(p, 4)) return false;
        foreach (var w in Screens)
            if (w.Contains(p, -2) || p.Y <= w.T && p.Y > w.T - Beyond && p.X > w.L - 2 && p.X < w.R + 2) return true;
        return false;
    }

    /// <summary>Tìm đoạn cạnh của owner gần toạ độ t nhất, trong phạm vi tolerance.</summary>
    public bool Find(long owner, Side side, float t, float tolerance, out Segment found, bool tight = false)
    {
        found = default;
        float best = tolerance;
        bool ok = false;
        foreach (var s in Segments)
        {
            if (s.Owner != owner || s.Side != side || s.Tight && !tight) continue;
            float d = Math.Max(0, Math.Max(s.A - t, t - s.B));
            if (d <= best) { best = d; found = s; ok = true; if (d == 0) break; }
        }
        return ok;
    }

    /// <summary>Giữ một điểm nằm trong màn hình. Trả về true nếu chạm sàn.</summary>
    public bool Confine(ref Vector2 p, float radius)
    {
        if (Screens.Count == 0) return false;
        Box best = Screens[0];
        float bestD = float.MaxValue;
        foreach (var w in Screens)
        {
            float dx = Math.Max(0, Math.Max(w.L - p.X, p.X - w.R));
            float dy = Math.Max(0, Math.Max(w.T - p.Y, p.Y - w.B));
            float d = dx * dx + dy * dy;
            if (d < bestD) { bestD = d; best = w; }
        }
        if (p.X < best.L + radius && !AnyScreenAt(best.L - 8, p.Y)) p.X = best.L + radius;
        if (p.X > best.R - radius && !AnyScreenAt(best.R + 8, p.Y)) p.X = best.R - radius;
        if (p.Y < best.T + radius && !AnyScreenAt(p.X, best.T - 8)) p.Y = best.T + radius;
        if (p.Y > best.B - radius) { p.Y = best.B - radius; return true; }
        return false;
    }

    /// <summary>Mép trên của màn hình chứa điểm p.</summary>
    public float CeilingAt(Vector2 p)
    {
        foreach (var w in Screens) if (w.Contains(p, -2)) return w.T;
        return Screens[0].T;
    }

    /// <summary>Khoảng trống từ một mặt tới mép màn hình, đo theo pháp tuyến của mặt đó.</summary>
    public float Room(Vector2 p, Vector2 normal)
    {
        foreach (var w in Screens)
            if (w.Contains(p, -2))
                return normal.Y < -0.5f ? p.Y - w.T : normal.Y > 0.5f ? w.B - p.Y : normal.X < 0 ? p.X - w.L : w.R - p.X;
        return 0;
    }

    bool AnyScreenAt(float x, float y)
    {
        foreach (var w in Screens)
            if (x >= w.L && x <= w.R && y >= w.T && y <= w.B) return true;
        return false;
    }
}
