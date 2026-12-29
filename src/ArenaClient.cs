using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Numerics;
using System.Text.Json;

namespace SnakePet;

/// <summary>Một vệt bò: điểm cuối danh sách là điểm mới nhất.</summary>
sealed class Track
{
    readonly List<(Vector2 At, float Far)> _points = [];
    public float Length { get; set; } = 360; // giữ lại chừng này là đủ cho cả thân

    public void Clear() => _points.Clear();
    public bool Empty => _points.Count == 0;
    public Vector2 Last => _points[^1].At;

    public void Add(Vector2 at)
    {
        float far = Empty ? 0 : _points[^1].Far + Vector2.Distance(at, Last);
        _points.Add((at, far));
        int old = 0;
        while (old < _points.Count - 2 && _points[old + 1].Far < far - Length - 60) old++;
        if (old > 40) _points.RemoveRange(0, old);
    }

    /// <summary>Đẩy đoạn gần đầu theo by; càng xa đầu càng ít, để thân không gãy khúc.</summary>
    public void Nudge(Vector2 by, float within)
    {
        for (int i = _points.Count - 1; i >= 0; i--)
        {
            float part = 1 - (_points[^1].Far - _points[i].Far) / within;
            if (part <= 0) break;
            _points[i] = _points[i] with { At = _points[i].At + by * part };
        }
    }

    /// <summary>Bỏ phần vệt nằm quá chỗ end, chỉ xét chừng within đơn vị gần đầu.</summary>
    public void Cut(Vector2 end, float within)
    {
        int best = _points.Count - 1;
        for (int i = best; i > 0 && _points[^1].Far - _points[i].Far <= within; i--)
            if (Vector2.DistanceSquared(_points[i].At, end) < Vector2.DistanceSquared(_points[best].At, end)) best = i;
        best = Math.Max(best, 1); // chừa lại ít nhất một điểm
        if (best < _points.Count) _points.RemoveRange(best, _points.Count - best);
    }

    /// <summary>Bỏ mấy điểm mới nhất.</summary>
    public void Pop(int count) => _points.RemoveRange(_points.Count - count, count);

    public void CopyTo(Track other)
    {
        other._points.Clear();
        other._points.AddRange(_points);
    }

    /// <summary>
    /// Rải các đốt đều nhau dọc theo vệt, tính từ head trở về. Vệt còn ngắn thì các đốt nằm sát lại: rắn như chui dần từ dưới đất lên.
    /// over là phần vệt đã đi quá head, không vẽ tới.
    /// </summary>
    public float Lay(Vector2 head, Span<Vector2> nodes, float spacing, float over = 0)
    {
        if (Empty) { nodes.Fill(head); return 0; }
        int next = _points.Count - 1; // điểm kế tiếp trên đường đi về phía đuôi
        while (next > 0 && _points[^1].Far - _points[next].Far < over) next--;
        float all = Vector2.Distance(head, _points[next].At) + _points[next].Far - _points[0].Far, step = Math.Min(spacing, all / (nodes.Length - 1));
        nodes[0] = head;
        var at = head;
        for (int i = 1; i < nodes.Length; i++)
        {
            float left = step;
            while (next >= 0)
            {
                float gap = Vector2.Distance(at, _points[next].At);
                if (gap >= left) { at += (_points[next].At - at) * (left / Math.Max(gap, 1e-4f)); break; }
                left -= gap;
                at = _points[next--].At;
            }
            nodes[i] = at;
        }
        return all;
    }
}

/// <summary>Một con rắn trong sân, theo những gì máy chủ kể.</summary>
sealed class Fighter
{
    public required int Id;
    public string Name = "";
    public float Size = 1;
    public int? Color;
    public Pattern Pattern;
    public int Score;
    public bool Alive;
    public float Gone;          // chết hay rời sân được bao lâu rồi, để mờ dần
    public bool Killed;         // chết vì đâm, chứ không phải rời sân
    public bool Shield, Dashing;
    public Vector2 Head;
    public float Angle, Grown;  // Grown: vệt đã dài tới đâu so với cả thân, 0..1
    public float Born;          // vừa ra sân được mấy giây
    public readonly Track Trail = new();
    public readonly Queue<Shot> Ahead = new(); // những ảnh chụp chưa tới lúc diễn
    public Shot? Now;
    public double EndsAt = double.PositiveInfinity; // nhịp mà nó chết; diễn trễ nên phải đợi tới đúng nhịp
    public Vector2 End;         // chỗ nằm lại khi chết
    public Vector2 Was;         // khung hình trước đầu ở đâu
    public float WasAngle;
    public Vector2 Low, High;   // khung chữ nhật quanh thân đang vẽ
    public readonly Snake Body;
    public float Thick = 1, Spacing = Snake.PlainSpacing; // dày bằng mấy con cỡ 1, và khoảng cách giữa hai đốt
    readonly float[] _shape;

    public Fighter(float size, ArenaClient.Rules rules) { (_shape, Body) = (rules.Body, Snake.Seen(0)); Resize(size, true); }

    /// <summary>Cỡ dùng cho vòng quẹo và tầm nhìn: tới lúc thân thôi dày thêm thì thôi.</summary>
    public float Bulk => Math.Min(Size, _shape[3]);
    public float Radius => Snake.PlainRadius * Thick;
    float WantBulk => Math.Min(WantSize, _shape[3]);
    /// <summary>Khớp fit() trong arena.js.</summary>
    float ThickAt(float size) => _shape[0] * MathF.Pow(Math.Min(size, _shape[3]), _shape[2]);

    /// <summary>Cỡ mà máy chủ nói; Size đuổi theo dần để không phình ra đột ngột.</summary>
    public float WantSize { get; private set; } = 1;

    public void Resize(float size, bool now = false)
    {
        WantSize = size;
        if (now) Fit(size);
    }

    public void Swell(float dt)
    {
        if (Size != WantSize) Fit(Math.Abs(WantSize - Size) < 0.002f ? WantSize : Size + (WantSize - Size) * (1 - MathF.Exp(-dt * 5)));
    }

    void Fit(float size)
    {
        Size = size;
        Thick = ThickAt(size);
        Trail.Length = Snake.PlainSpacing * (Snake.Least - 1) * _shape[1] * size;
        int links = Math.Clamp((int)MathF.Round(Trail.Length / (Snake.PlainSpacing * Thick)), 24, 600);
        Body.Links(links);
        Spacing = Trail.Length / links;
        Body.Ripen((float)Growth.Maturity(Growth.HoursTo(size)));
    }

    /// <summary>Want là hướng nó đang muốn quẹo tới, Power là sức còn lại: đủ để tính trước đường đi.</summary>
    public readonly record struct Shot(double Tick, Vector2 At, float Angle, bool Dash, bool Shield, float Want, float Power);

    readonly List<(double Tick, Vector2 At)> _tip = []; // khúc đường đoán trước, từ ảnh chụp mới nhất tới đầu
    Vector2 _miss;           // đang vẽ lệch chỗ đoán chừng này, vì lần đoán trước sai; nhỏ dần về không
    float _missAngle;
    bool _guessing;          // khung hình vừa rồi có phải đoán không
    double _stopped = double.NaN; // đoán là sẽ đâm vào con khác ở nhịp này nên đứng lại đợi máy chủ
    /// <summary>Lần cuối đoán là sẽ đâm mà không phải: từ đó cho đi qua tới khi hết chạm.</summary>
    public bool Through;
    public bool Stopped => !double.IsNaN(_stopped);

    public void Appear(Vector2 at, float angle)
    {
        Trail.Clear();
        Trail.Add(at);
        Ahead.Clear();
        _tip.Clear();
        (_miss, _missAngle, _guessing, _stopped, Through, _before) = (default, 0, false, double.NaN, false, null);
        _line.Clear();
        (Alive, Killed, Gone, Born, Now, EndsAt, Head, Angle) = (true, false, 0, 0, null, double.PositiveInfinity, at, angle);
    }

    /// <summary>
    /// Diễn tới nhịp tick. Máy chủ kể những khúc thẳng gấp ở mỗi nhịp, nên vẽ một đường cong trơn lượn sát các chỗ đó chứ không đi đúng qua từng chỗ;
    /// muốn vậy phải biết trước hai ảnh chụp, thiếu ảnh nào thì đoán ảnh đó. Đoán sai thì kéo dần về chỗ đúng chứ không nhảy.
    /// </summary>
    public void Play(double tick, float dt, ArenaClient.Rules rules, float radius)
    {
        double known = Ahead.Count > 0 ? Ahead.Last().Tick : Now?.Tick ?? 0;
        bool fix = _guessing && known != _known && _line.Count > 0;
        if (fix) Reach(tick, rules, radius);
        var (oldAt, oldAngle) = fix ? Curve(tick) : default;
        _known = known;
        while (Ahead.TryPeek(out var next) && next.Tick <= tick)
        {
            if (Now is { } was)
            {
                Line(next.Tick, rules, radius);
                for (int i = 1; i <= 4; i++)
                    if (Curve(was.Tick + (next.Tick - was.Tick) * i / 4).At is var at && (Trail.Empty || Vector2.DistanceSquared(Trail.Last, at) > 1)) Trail.Add(at);
            }
            Ahead.Dequeue();
            (_before, Now) = (Now, next);
            if (Trail.Empty) Trail.Add(next.At);
        }
        if (Now is not { } now) return;
        (Shield, Dashing) = (now.Shield, now.Dash);
        if (Stopped && now.Tick <= _stopped + 1) { _tip.RemoveAll(p => p.Tick <= now.Tick); return; } // máy chủ chưa tới chỗ đó
        tick = Math.Min(tick, known + 0.4 * rules.Rate);
        Line(tick, rules, radius);
        _guessing = _line[^1].Tick > known;
        var (head, way) = Curve(tick);
        _tip.Clear();
        for (int i = 2; i < _line.Count - 1 && _line[i].Tick <= tick; i++) _tip.Add((_line[i].Tick, Curve(_line[i].Tick).At));
        if (Stopped)
        {
            (_stopped, Through) = (double.NaN, true);
            (_miss, _missAngle) = (Head - head, Turn(Angle - way));
            return;
        }
        if (fix) (_miss, _missAngle) = (_miss + oldAt - head, Turn(_missAngle + oldAngle - way));
        if (_miss.LengthSquared() > 160 * 160) (_miss, _missAngle) = (default, 0);
        float keep = MathF.Exp(-dt * 10);
        (_miss, _missAngle) = (_miss * keep, _missAngle * keep);
        (Head, Angle) = (head + _miss, way + _missAngle);
    }

    /// <summary>
    /// Vị trí gửi về bị làm tròn tới một phần tư đơn vị, đủ để hướng bò rung lên khi các nhịp sát nhau. Hướng thì gửi rất chính xác, nên tính lại
    /// chỗ đứng từ nhịp trước, miễn là không ra ngoài phần đã làm tròn.
    /// </summary>
    public Vector2 Exact(double tick, Vector2 at, float angle, bool dash, ArenaClient.Rules rules)
    {
        if ((Ahead.Count > 0 ? Ahead.Last() : Now) is not { } last || last.Tick + 1 != tick) return at;
        var half = new Vector2(0.126f);
        return Vector2.Clamp(last.At + Way(angle) * (rules.Speed * (dash ? rules.Dash : 1) / rules.Rate), at - half, at + half);
    }

    readonly List<Shot> _line = []; // ảnh trước, ảnh đang diễn, những ảnh sắp tới, rồi những ảnh đoán thêm cho đủ
    Shot? _before;                  // ảnh ngay trước Now
    double _known;                  // khung hình vừa rồi máy chủ đã kể tới nhịp nào

    void Line(double tick, ArenaClient.Rules rules, float radius)
    {
        var now = Now!.Value;
        _line.Clear();
        _line.Add(_before is { } b && now.Tick - b.Tick < 3 ? b : now with { Tick = now.Tick - 1, At = now.At - Way(now.Angle) * (rules.Speed * (now.Dash ? rules.Dash : 1) / rules.Rate) });
        _line.Add(now);
        foreach (var shot in Ahead) _line.Add(shot);
        Reach(tick, rules, radius);
    }

    /// <summary>Đoán thêm cho tới khi có hai ảnh sau nhịp tick, y như move() trong arena.js, coi như người kia không đổi ý.</summary>
    void Reach(double tick, ArenaClient.Rules rules, float radius)
    {
        float h = 1f / rules.Rate, most = rules.Speed / (rules.Turn[0] + rules.Turn[1] * WantBulk) * h, edge = radius - Snake.PlainRadius * ThickAt(WantSize);
        while (_line[^2].Tick <= tick && _line.Count < 40)
        {
            var last = _line[^1];
            float angle = last.Angle + Math.Clamp(Turn(last.Want - last.Angle), -most, most);
            bool dash = last.Dash && last.Power > 0;
            var at = last.At + Way(angle) * (rules.Speed * (dash ? rules.Dash : 1) * h);
            if (at.Length() is var out_ && out_ > edge)
            {
                at *= edge / out_;
                float side = MathF.Atan2(at.Y, at.X), lean = Turn(angle - side);
                if (Math.Abs(lean) < MathF.PI / 2) angle = side + (lean < 0 ? -MathF.PI / 2 : MathF.PI / 2);
            }
            _line.Add(last with { Tick = last.Tick + 1, At = at, Angle = angle, Dash = dash, Power = last.Power - h / rules.DashFor });
        }
    }

    /// <summary>Đường cong (B-spline bậc ba) lấy các ảnh chụp làm điểm nắn: vị trí, hướng và tốc độ quay đều liền mạch từ nhịp này sang nhịp khác.</summary>
    (Vector2 At, float Angle) Curve(double tick)
    {
        int i = 1;
        while (i < _line.Count - 3 && _line[i + 1].Tick <= tick) i++;
        Shot b = _line[i], c = _line[i + 1];
        Vector2 p = _line[i - 1].At, q = b.At, r = c.At, s = _line[i + 2].At;
        float t = (float)Math.Clamp((tick - b.Tick) / (c.Tick - b.Tick), 0, 1), u = 1 - t;
        var at = (p * (u * u * u) + q * (3 * t * t * t - 6 * t * t + 4) + r * (-3 * t * t * t + 3 * t * t + 3 * t + 1) + s * (t * t * t)) / 6;
        var go = (q - p) * (u * u) + (r - q) * (1 + 2 * t * u) + (s - r) * (t * t);
        return (at, go.LengthSquared() > 0.01f ? MathF.Atan2(go.Y, go.X) : b.Angle + Turn(c.Angle - b.Angle) * t);
    }

    /// <summary>Đoán là đầu nó sắp chui vào thân con khác: đứng lại ở chỗ vừa vẽ, máy chủ nói chết hay không rồi hãy đi tiếp.</summary>
    public void Stop(double tick, Vector2 at, float angle)
    {
        (_stopped, Head, Angle) = (tick, at, angle);
        _tip.RemoveAll(p => Vector2.Dot(p.At - at, Way(angle)) > 0);
    }

    /// <summary>Tới nhịp chết rồi: nằm lại chỗ máy chủ nói.</summary>
    public void Fall(ArenaClient.Rules rules)
    {
        (Alive, Gone) = (false, 0);
        End = Now is { } last ? last.At + Way(last.Angle) * (rules.Speed / rules.Rate / 2) : Head;
        _tip.Clear();
        (_miss, _missAngle) = (default, 0);
    }

    /// <summary>Đặt cả thân theo vệt và khúc đường đoán trước.</summary>
    public void Lay()
    {
        var lie = Body.Lie;
        float spacing = Spacing;
        foreach (var (_, at) in _tip) Trail.Add(at);
        Grown = Trail.Lay(Head - _miss, lie, spacing) / Trail.Length;
        Trail.Pop(_tip.Count);
        for (int i = 0; i < lie.Length && i * spacing < 140 && _miss != default; i++) lie[i] += _miss * (1 - i * spacing / 140); // phần gần đầu lệch theo đầu
        Frame();
    }

    public void Frame()
    {
        (Low, High) = (new(float.MaxValue), new(float.MinValue));
        foreach (var p in Body.Lie) (Low, High) = (Vector2.Min(Low, p), Vector2.Max(High, p));
    }

    public static Vector2 Way(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));
    public static float Turn(float angle) => MathF.IEEERemainder(angle, MathF.Tau);
}

/// <summary>Một hạt do rắn chết để lại.</summary>
sealed class Crumb
{
    public required int Id;
    public Vector2 At;
    public float Worth, Left, Age;  // đáng mấy giờ nuôi, còn mấy giây thì tan, đã thấy được mấy giây
    public int? Color;
    public Fighter? By;             // con đang ăn nó
    public bool Sure;               // máy chủ đã nói vậy, chứ không phải mình đoán
    public float Pull;              // bị hút vào miệng được mấy giây
    public float Spared;            // đoán hụt thì mấy giây nữa mới đoán lại
}

/// <summary>
/// Đầu dây bên phía người chơi. Máy chủ quyết định ai ở đâu và ai chết; ở đây chỉ gửi hướng đi, và diễn lại những gì nhận được cho mượt.
/// Rắn của mình đi ngay theo tay rồi chỉnh dần theo máy chủ, để không thấy trễ; rắn khác diễn trễ một chút cho khỏi giật.
/// </summary>
sealed class ArenaClient(string key, int? color, Pattern pattern, Task first) : IDisposable
{
    public enum Stage { Joining, Playing, Lost, Over }

    public sealed record Rules(int Rate, int Every, float Speed, float Dash, float DashFor, float Rest, float Again, float[] Turn, float Wait, float[] Body);

    public Stage State { get; private set; } = Stage.Joining;
    public string? Why { get; private set; }        // vì sao phải rời sân
    public Dictionary<int, Fighter> Fighters { get; } = [];
    public Fighter? Me => Fighters.GetValueOrDefault(_id);
    public float Radius { get; private set; } = 1300; // bán kính sân đang vẽ, đuổi theo số của máy chủ
    public float Wait { get; private set; }          // còn mấy giây nữa thì hồi sinh
    public string? KilledBy { get; private set; }
    public Fighter? Killer { get; private set; }
    public float Power { get; private set; } = 1;
    public bool Dashing { get; private set; }
    public float Lag => _lag;
    /// <summary>
    /// Rắn của mình vừa bị chỉnh theo máy chủ bao xa mà máy quay chưa đi theo. Cộng vào chỗ đầu rắn là ra chỗ đặt máy quay:
    /// rắn nhích vài điểm ảnh thì khó thấy, chứ cả sân giật theo thì thấy ngay.
    /// </summary>
    public Vector2 Slip { get; private set; }
    /// <summary>Tăng lên mỗi khi điểm số hay danh sách người chơi đổi.</summary>
    public int Version { get; private set; }
    /// <summary>Tin vắn: ai hạ ai. Mine là tin có mình trong đó.</summary>
    public event Action<string, bool>? News;
    public event Action? Died;
    /// <summary>Tổng số giờ nuôi mà đấu trường đã cho (hay lấy, số âm) con rắn này.</summary>
    public event Action<double>? Raised;
    public Dictionary<int, Crumb> Food { get; } = [];
    /// <summary>Lớn bằng nuôi mấy giờ, tính cả đấu trường; và trước lần chết vừa rồi là bao nhiêu.</summary>
    public double Grown { get; private set; }
    public bool Known { get; private set; } // máy chủ đã nói Grown chưa
    public double GrownBefore { get; private set; }

    Rules _rules = new(20, 2, 190, 1.9f, 2, 6, 0.25f, [14, 11], 30, [0.9f, 1.1f, 0.75f, 5]);
    int _id = -1;
    float _wantRadius = 1300;
    Vector2 _pull; // đang được kéo về chỗ máy chủ nói nhanh cỡ nào
    float _spin; // đầu đang quay nhanh cỡ nào, radian mỗi giây

    // ------------------------------------------------------------------ đường truyền

    readonly ConcurrentQueue<(ClientWebSocket From, long At, byte[] Data, bool Text)> _in = new();
    readonly CancellationTokenSource _stop = new();
    ClientWebSocket? _socket;
    volatile ClientWebSocket? _broken; // đường truyền vừa đứt
    volatile string? _brokenWhy;
    Task _sending = Task.CompletedTask;
    int _tries;
    float _retry;

    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public void Start() => Connect();

    void Connect()
    {
        _socket?.Dispose();
        _socket = new ClientWebSocket();
        _socket.Options.KeepAliveInterval = Timeout.InfiniteTimeSpan; // hướng đi được gửi đều nên không cần thêm
        _socket.Options.CollectHttpResponseDetails = true;
        _broken = null;
        var socket = _socket;
        _ = Task.Run(() => Listen(socket));
    }

    async Task Listen(ClientWebSocket socket)
    {
        string? why = null;
        try
        {
            using var hurry = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            hurry.CancelAfter(12_000);
            await Task.WhenAny(first, Task.Delay(5_000, hurry.Token)); // điểm mới nhất phải tới trước mình
            await socket.ConnectAsync(Cloud.Arena!, hurry.Token);
            byte[] hello = JsonSerializer.SerializeToUtf8Bytes(new { t = "hello", v = 4, key, color, pattern = (int)pattern });
            await socket.SendAsync(hello, WebSocketMessageType.Text, true, hurry.Token);
            var buffer = new byte[16 * 1024];
            int got = 0;
            while (true)
            {
                if (got == buffer.Length) Array.Resize(ref buffer, got * 2);
                if (got > 1_000_000) break; // máy chủ không bao giờ gửi tin to thế này
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                patience.CancelAfter(8_000); // đang chơi thì lúc nào cũng có tin về
                var part = await socket.ReceiveAsync(buffer.AsMemory(got), patience.Token);
                if (part.MessageType == WebSocketMessageType.Close) break;
                got += part.Count;
                if (!part.EndOfMessage) continue;
                _in.Enqueue((socket, Stopwatch.GetTimestamp(), buffer.AsSpan(0, got).ToArray(), part.MessageType == WebSocketMessageType.Text));
                got = 0;
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or IOException)
        {
            why = (int)socket.HttpStatusCode switch { 404 => "not_found", 429 => "too_many", _ => null };
        }
        _brokenWhy = why;
        _broken = socket;
    }

    public void Dispose()
    {
        _stop.Cancel();
        var socket = _socket;
        _socket = null;
        if (socket == null) return;
        // Chào một tiếng để máy chủ biết ngay là đã đi, nhưng không bắt ai chờ.
        _ = Task.Run(async () =>
        {
            try
            {
                using var brief = new CancellationTokenSource(1000);
                if (socket.State == WebSocketState.Open) await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, brief.Token);
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
            socket.Dispose();
        });
    }

    // ------------------------------------------------------------------ tin về

    void Read()
    {
        while (_in.TryDequeue(out var m))
        {
            if (m.From != _socket) continue; // của lần nối trước
            if (m.Text)
            {
                using var json = JsonDocument.Parse(m.Data);
                Hear(json.RootElement);
            }
            else See(m.Data, m.At / (double)Stopwatch.Frequency);
        }
    }

    void Hear(JsonElement m)
    {
        int Id() => m.GetProperty("id").GetInt32();
        switch (m.GetProperty("t").GetString())
        {
            case "hi":
                _id = Id();
                _rules = m.GetProperty("rules").Deserialize<Rules>(JsonSerializerOptions.Web) ?? _rules;
                _wantRadius = m.GetProperty("radius").GetSingle();
                if (State == Stage.Joining) Radius = _wantRadius;
                Fighters.Clear();
                Food.Clear();
                (State, _tries, _base, _played, _shotTick) = (Stage.Playing, 0, double.NaN, double.NegativeInfinity, 0);
                Wait = 0;
                _alive = false;
                _sentAt = 0;
                break;
            case "in":
            {
                int id = Id();
                float size = m.GetProperty("size").GetSingle();
                if (!Fighters.TryGetValue(id, out var f)) Fighters[id] = f = new Fighter(size, _rules) { Id = id };
                else f.Resize(size, true);
                f.Name = m.GetProperty("name").GetString() ?? "";
                f.Color = m.GetProperty("color") is { ValueKind: JsonValueKind.Number } c ? c.GetInt32() : null;
                f.Pattern = (Pattern)Math.Clamp(m.GetProperty("pattern").GetInt32(), 0, (int)Pattern.Plain);
                f.Score = m.GetProperty("score").GetInt32();
                f.Alive = m.GetProperty("alive").GetBoolean();
                var trail = m.GetProperty("trail");
                if (f.Alive && trail.GetArrayLength() >= 2)
                {
                    f.Trail.Clear();
                    for (int i = trail.GetArrayLength() - 2; i >= 0; i -= 2) f.Trail.Add(new Vector2(trail[i].GetSingle(), trail[i + 1].GetSingle()));
                    (f.Head, f.Born) = (f.Trail.Last, 10);
                    if (id == _id) Resume(f.Trail);
                }
                Version++;
                break;
            }
            case "born" when Fighters.TryGetValue(Id(), out var f):
                f.Appear(new Vector2(m.GetProperty("x").GetSingle(), m.GetProperty("y").GetSingle()), m.GetProperty("angle").GetSingle());
                if (f.Id == _id) Begin(f.Head, f.Angle);
                break;
            case "size" when Fighters.TryGetValue(Id(), out var f):
                f.Resize(m.GetProperty("size").GetSingle(), !f.Alive);
                break;
            case "me":
                (GrownBefore, Grown, Known) = (Known ? Grown : 0, m.GetProperty("grown").GetDouble(), true);
                Raised?.Invoke(m.GetProperty("arena").GetDouble());
                break;
            case "food":
            {
                var bits = m.GetProperty("bits");
                for (int i = 0; i + 5 < bits.GetArrayLength(); i += 6)
                {
                    int id = bits[i].GetInt32(), of = bits[i + 5].GetInt32();
                    Food[id] = new Crumb
                    {
                        Id = id, At = new Vector2(bits[i + 1].GetSingle(), bits[i + 2].GetSingle()), Left = bits[i + 3].GetSingle(), Worth = bits[i + 4].GetSingle() / 1000,
                        Color = Fighters.GetValueOrDefault(of)?.Color, Age = -0.35f * (id % 7) / 7, // không hiện ra cùng một lúc
                    };
                }
                break;
            }
            case "eat":
            {
                var bits = m.GetProperty("bits");
                for (int i = 0; i + 1 < bits.GetArrayLength(); i += 2)
                    if (Food.TryGetValue(bits[i + 1].GetInt32(), out var c)) (c.By, c.Sure, c.Left) = (Fighters.GetValueOrDefault(bits[i].GetInt32()), true, Math.Max(c.Left, 1));
                break;
            }
            case "wait":
                Wait = m.GetProperty("for").GetSingle();
                break;
            case "die" when Fighters.TryGetValue(Id(), out var f):
            {
                Fighter? by = m.GetProperty("by") is { ValueKind: JsonValueKind.Number } b ? Fighters.GetValueOrDefault(b.GetInt32()) : null;
                if (by != null) by.Score = m.GetProperty("score").GetInt32();
                f.Killed = true;
                f.EndsAt = _shotTick;
                Version++;
                if (f.Id == _id)
                {
                    (Wait, KilledBy, Killer, _alive) = (_rules.Wait, by?.Name, by, false);
                    (f.Alive, f.Gone, Dashing) = (false, 0, false);
                    // Chết ở đâu là do máy chủ: nằm lại đúng chỗ đó, chứ không phải chỗ mình đã đoán trước.
                    var last = f.Ahead.Count > 0 ? f.Ahead.Last() : f.Now;
                    _end = last is { } l ? l.At + Fighter.Way(l.Angle) * (_rules.Speed / _rules.Rate / 2) : f.Head;
                    if (!_mine.Empty) _mine.Cut(_end, 300);
                    Died?.Invoke();
                }
                News?.Invoke(by == null ? Tr($"{f.Name} đâm đầu nhau", $"{f.Name} hit head-on") : by.Id == _id ? Tr($"Bạn hạ được {f.Name}", $"You beat {f.Name}") : f.Id == _id ? Tr($"Bạn đâm vào {by.Name}", $"You ran into {by.Name}") : Tr($"{by.Name} hạ {f.Name}", $"{by.Name} beat {f.Name}"), by?.Id == _id || f.Id == _id);
                break;
            }
            case "away" when Fighters.TryGetValue(Id(), out var f):
                f.EndsAt = _shotTick;
                Version++;
                break;
            case "out":
                Fighters.Remove(Id());
                Version++;
                break;
            case "bye":
                string why = m.GetProperty("why").GetString() ?? "";
                if (why is "silent" or "spam") break; // đường truyền trục trặc: nối lại như khi rớt mạng
                (State, Why, _alive) = (Stage.Over, why, false);
                break;
        }
    }

    double _base = double.NaN; // giờ trên máy này ứng với nhịp 0 của máy chủ, tính theo tin tới sớm nhất
    double _played = double.NegativeInfinity, _shotTick;
    float _jitter = 0.03f, _delay = 0.15f;
    int _late;

    void See(byte[] d, double at)
    {
        if (d.Length < 7 || d.Length != 7 + d[6] * 12) return;
        double tick = BinaryPrimitives.ReadUInt32LittleEndian(d), sample = at - tick / _rules.Rate;
        if (tick <= _shotTick) return;
        _shotTick = tick;
        _wantRadius = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(4));
        float share = 10f * _rules.Every / _rules.Rate; // tin về dày hơn thì mỗi tin nặng ký ít đi
        _late = sample > _base + 0.35 ? _late + 1 : 0;
        if (double.IsNaN(_base) || _late >= 5 / share || sample < _base - 0.5) (_base, _late) = (sample, 0); // máy chủ vừa khựng lại, hoặc mới vào
        else _base += (sample - _base) * (sample < _base ? 0.4 : 0.003 * share);
        // Tin tới sớm muộn thất thường, nhưng máy chủ tính đều: coi như tin nào cũng tới đúng hẹn, không thì rắn bị kéo tới kéo lui.
        at = Math.Min(at, _base + tick / _rules.Rate);
        _jitter = Math.Max(_jitter * MathF.Pow(0.985f, share), Math.Min(0.3f, (float)(sample - _base)));

        for (int i = 0; i < d[6]; i++)
        {
            var s = d.AsSpan(7 + i * 12, 12);
            if (!Fighters.TryGetValue(s[0], out var f) || f.Killed && f.Id == _id) continue;
            var where = new Vector2(BinaryPrimitives.ReadInt16LittleEndian(s[1..]), BinaryPrimitives.ReadInt16LittleEndian(s[3..])) / 4;
            float angle = BinaryPrimitives.ReadUInt16LittleEndian(s[5..]) / 65536f * MathF.Tau;
            f.Ahead.Enqueue(new(tick, f.Exact(tick, where, angle, (s[7] & 1) != 0, _rules), angle, (s[7] & 1) != 0, (s[7] & 2) != 0, BinaryPrimitives.ReadUInt16LittleEndian(s[10..]) / 65536f * MathF.Tau, s[8] / 255f));
            if (f.Id == _id) Agree(where, angle, s[8] / 255f, s[9], at);
        }
    }

    // ------------------------------------------------------------------ rắn của mình

    readonly record struct Moment(double Time, Vector2 At, float Angle, float Power);
    readonly List<Moment> _past = [];   // mình đã ở đâu trong hai giây qua, để so với lời máy chủ
    readonly Track _mine = new();
    readonly double[] _sent = new double[256];
    readonly float[] _trips = [0.12f, 0.12f, 0.12f, 0.12f, 0.12f, 0.12f, 0.12f, 0.12f, 0.12f, 0.12f, 0.12f, 0.12f];
    int _trip;
    float _lag = 0.12f; // từ lúc gửi đi tới lúc thấy kết quả
    byte _seq, _heard;
    bool _alive, _tired;
    Vector2 _at, _fix;
    float _angle, _fixAngle, _fixPower;
    double _sentAt;
    int _sentTurn;
    bool _sentDash;
    float _tokens = 30;  // còn được gửi mấy tin; máy chủ ngắt ai gửi quá 14 tin mỗi giây
    float _held;         // đầu đang vẽ chậm hơn chỗ đoán trước mấy giây, vì vừa chạm vào thân con khác
    float _over;         // vệt đã đi quá chỗ đang vẽ đầu bao xa
    bool _through;       // chạm mà máy chủ không nói là chết: cho đi qua, tới khi hết chạm
    Vector2 _end;        // chỗ nằm lại khi chết

    void Begin(Vector2 at, float angle)
    {
        _mine.Clear();
        _mine.Add(at);
        Set(at, angle);
        (Power, _tired) = (1, false);
    }

    /// <summary>Vào lại lúc rắn vẫn còn trong sân.</summary>
    void Resume(Track trail)
    {
        trail.CopyTo(_mine);
        Set(trail.Last, MathF.Atan2(trail.Last.Y, trail.Last.X) + MathF.PI);
    }

    void Set(Vector2 at, float angle)
    {
        if (Me is { } me) _mine.Length = me.Trail.Length;
        (_alive, _at, _angle, _fix, _fixAngle, _fixPower, Wait, KilledBy, Killer) = (true, at, angle, default, 0, 0, 0, null, null);
        _past.Clear();
        (_held, _through, _spin, _pull, Slip) = (0, false, 0, default, default);
        double now = Now;
        _past.Add(new(now - _lag, at, angle, Power));
        // Tin về tới đây thì đã cũ, mà hướng gửi đi cũng còn lâu mới tới: rắn trên màn hình phải đi trước máy chủ đúng bấy nhiêu.
        for (float t = 0; t < _lag; t += 0.02f) Creep(0.02f, now - _lag + t, angle, false);
    }

    /// <summary>Máy chủ cho biết mình ở đâu, vào lúc đã nhận lần gửi thứ seq.</summary>
    void Agree(Vector2 at, float angle, float power, byte seq, double now)
    {
        if (seq != _heard && _sent[seq] > 0)
        {
            _trips[_trip++ % _trips.Length] = (float)Math.Clamp(now - _sent[seq], 0.01, 1);
            _lag += (Math.Clamp(_trips.Min() - 0.4f / _rules.Rate, 0, 0.6f) - _lag) * (_trip < 4 ? 1 : 0.15f); // máy chủ quẹo cả nhịp một lúc, nên sớm hơn mình chừng nửa nhịp
        }
        _heard = seq;
        if (!_alive) return;
        double then = now - _lag;
        int k = _past.FindIndex(p => p.Time >= then);
        if (k < 1) return;
        Moment a = _past[k - 1], b = _past[k];
        float t = (float)((then - a.Time) / Math.Max(1e-6, b.Time - a.Time));
        _fix = at - Vector2.Lerp(a.At, b.At, t);
        _fixAngle = Astray(angle, then);
        _fixPower = power - (a.Power + (b.Power - a.Power) * t);
        if (_fix.Length() < 160) return;
        // Lệch quá xa, thường là vừa kẹt mạng: theo hẳn máy chủ.
        Me!.Trail.CopyTo(_mine);
        Set(at, angle);
    }

    /// <summary>
    /// Máy chủ nói hướng khác với mọi hướng mình đã có quanh lúc ấy thì mới là lệch. Đang ngoặt mà chỉ sớm muộn vài phần trăm giây
    /// thì thôi: hai bên rồi cũng quay tới cùng một hướng, sửa giữa chừng thì đầu khựng lại rồi mới quay tiếp.
    /// </summary>
    float Astray(float angle, double then)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int i = _past.Count - 1; i >= 0 && _past[i].Time >= then - 0.1; i--)
        {
            if (_past[i].Time > then + 0.1) continue;
            float off = Fighter.Turn(angle - _past[i].Angle);
            (low, high) = (Math.Min(low, off), Math.Max(high, off));
        }
        return low > high || low <= 0 && high >= 0 ? 0 : low > 0 ? low : high;
    }

    /// <summary>
    /// Còn phải quay bao nhiêu nữa. Đang quay dở mà chuột sang quá phía sau lưng thì quay tiếp phía cũ, chứ không đổi chiều qua lại.
    /// </summary>
    float Left(float want)
    {
        float left = Fighter.Turn(want - _angle);
        return Math.Abs(left) > 2.6f && Math.Abs(_spin) > 1 && left * _spin < 0 ? left + MathF.CopySign(MathF.Tau, _spin) : left;
    }

    void Creep(float dt, double time, float want, bool boost)
    {
        if (Power <= 0) _tired = true;
        else if (Power >= _rules.Again) _tired = false;
        Dashing = boost && !_tired;
        Power = Math.Clamp(Power + (Dashing ? -dt / _rules.DashFor : dt / _rules.Rest), 0, 1);
        // Quay có đà: vào cua thì tăng dần, gần tới hướng chuột thì hãm dần. Quay hết cỡ rồi dừng phắt thì cả sân khựng theo.
        float most = _rules.Speed / (_rules.Turn[0] + _rules.Turn[1] * (Me?.Bulk ?? 1));
        float brief = Math.Max(dt, 1e-4f), spin = Math.Clamp(Left(want) * (1 - MathF.Exp(-brief * Ease)) / brief, -most, most), gain = most * dt / Windup;
        _spin = spin * _spin >= 0 && Math.Abs(spin) <= Math.Abs(_spin) ? spin : _spin + Math.Clamp(spin - _spin, -gain, gain);
        _angle += _spin * dt;
        _at += Fighter.Way(_angle) * (_rules.Speed * (Dashing ? _rules.Dash : 1) * dt);
        float edge = Radius - (Me?.Radius ?? Snake.PlainRadius), out_ = _at.Length();
        if (out_ > edge)
        {
            _at *= edge / out_;
            float side = MathF.Atan2(_at.Y, _at.X), lean = Fighter.Turn(_angle - side);
            if (Math.Abs(lean) < MathF.PI / 2) _angle = side + (lean < 0 ? -MathF.PI / 2 : MathF.PI / 2);
        }
        if (Vector2.DistanceSquared(_mine.Last, _at) > 16) _mine.Add(_at);
        _past.Add(new(time + dt, _at, _angle, Power));
        if (_past.Count > 400) _past.RemoveRange(0, 200);
    }

    /// <summary>Được lệch với máy chủ tới đâu. Bò một mình thì lệch nửa thân cũng không ai hay; gần con khác thì phải sát, không thì chết oan.</summary>
    float Slack()
    {
        float near = 600;
        foreach (var f in Fighters.Values)
            if (f.Id != _id && f.Alive && !f.Trail.Empty) near = Math.Min(near, Vector2.Distance(_at, Vector2.Clamp(_at, f.Low, f.High)));
        return 2 + 33 * Math.Clamp((near - 150) / 450, 0, 1);
    }

    const float Ease = 20, Windup = 0.06f; // hãm: mỗi giây bớt chừng này lần góc còn lại; lấy đà: mấy giây thì quay hết cỡ

    /// <summary>Kéo êm về chỗ máy chủ nói, như có lò xo: giật một cái thì cả sân trượt ngang; quá khứ cũng được sửa theo, để lần so sau không sửa hai lần.</summary>
    void Mend(float dt)
    {
        float part = 1 - MathF.Exp(-dt * 4), firm = 7 + _fix.Length() / 15, soft = 1 + firm * dt; // lệch ít thì sửa thong thả, sửa gắt nhìn như bò lúc nhanh lúc chậm
        float slack = Slack(), far = _fix.Length(); // lệch trong mức cho phép thì coi như mình đi đúng, để yên; quá mức thì chỉ kéo phần quá
        _pull = (_pull + (far > slack ? _fix * (1 - slack / far) : default) * (firm * firm * dt)) / (soft * soft);
        Vector2 move = _pull * dt;
        Slip = (Slip - move) * MathF.Exp(-dt * 0.6f); // rồi máy quay thong thả đưa rắn về giữa
        float turn = _fixAngle * part, power = _fixPower * part;
        (_fix, _fixAngle, _fixPower) = (_fix - move, _fixAngle - turn, _fixPower - power);
        _at += move;
        _angle += turn;
        Power = Math.Clamp(Power + power, 0, 1);
        _mine.Nudge(move, 140);
        for (int i = 0; i < _past.Count; i++) _past[i] = _past[i] with { At = _past[i].At + move, Angle = _past[i].Angle + turn, Power = _past[i].Power + power };
    }

    const float Gulp = 0.16f; // hạt bay vào miệng trong chừng này giây

    /// <summary>Hạt chạm miệng mình thì cho bay vào ngay, không đợi máy chủ; đoán hụt thì trả hạt lại chỗ cũ.</summary>
    void Graze(float dt)
    {
        var mouth = _at + Fighter.Way(_angle) * (Me?.Radius ?? Snake.PlainRadius);
        float reach = (Me?.Radius ?? Snake.PlainRadius) * 1.4f + 10;
        foreach (var c in Food.Values)
        {
            c.Age += dt;
            c.Left -= dt;
            c.Spared -= dt;
            if (c.By != null) c.Pull += dt;
            else if (_alive && c.Spared <= 0 && Vector2.DistanceSquared(c.At, mouth) < reach * reach) c.By = Me;
            if (!c.Sure && c.Pull > 0.7f) (c.By, c.Pull, c.Spared) = (null, 0, 1);
            if (c.Left <= 0 || c.Sure && (c.By == null || c.Pull > Gulp)) Food.Remove(c.Id);
        }
    }

    /// <summary>Hạt đang ở đâu và còn to mấy phần.</summary>
    public (Vector2 At, float Part) Where(Crumb c)
    {
        float t = Math.Clamp(c.Pull / Gulp, 0, 1), up = Math.Clamp(c.Age / 0.3f, 0, 1) * Math.Clamp(c.Left / 3, 0, 1);
        return c.By is { } f ? (Vector2.Lerp(c.At, f.Head + Fighter.Way(f.Angle) * f.Radius, t * t), up * (1 - t)) : (c.At, up);
    }

    /// <summary>
    /// Đầu con me đang vẽ có chạm thân con nào không, theo đúng cách máy chủ xét: theo chỗ của con kia mà người lái me thấy trên màn hình của họ.
    /// Rắn của mình thì hình đang vẽ chính là chỗ đó. Còn con khác (other) thì người lái nó thấy ai cũng trễ một chút: con kia mà vừa lao vọt ra
    /// trước mặt nó thì con kia mới là con chết, nên bỏ qua khúc cổ mới bò tới.
    /// </summary>
    bool Touches(Fighter me, Vector2 at, float angle, bool other)
    {
        if (me.Shield) return false;
        float r = me.Radius;
        var nose = at + Fighter.Way(angle) * (r * 1.5f);
        foreach (var f in Fighters.Values)
        {
            if (f == me || !f.Alive || f.Shield || f.Trail.Empty) continue;
            float thick = f.Radius, whole = f.Trail.Length * Math.Min(1, f.Grown);
            float room = r + thick;
            if (whole < 1 || nose.X < f.Low.X - room || nose.Y < f.Low.Y - room || nose.X > f.High.X + room || nose.Y > f.High.Y + room) continue;
            var lie = f.Body.Lie;
            float pace = _rules.Speed * (f.Dashing ? _rules.Dash : 1), gone = pace / _rules.Rate, step = whole / (lie.Length - 1);
            float neck = !other ? 0 : ((f.Dashing && !me.Dashing ? 0.15f : 0) + (f.Id == _id ? Behind : 0)) * pace; // rắn của mình còn được vẽ sớm hơn các con khác
            for (int i = 1; i < lie.Length && i * step < whole - gone; i++)
            {
                if (i * step < neck) continue;
                Vector2 a = lie[i - 1], along = lie[i] - a;
                float k = Math.Clamp(Vector2.Dot(nose - a, along) / Math.Max(1e-4f, along.LengthSquared()), 0, 1);
                float reach = r * 0.62f + thick * Snake.Slim((i - 1 + k) / (lie.Length - 1)) - 2; // sượt qua chút xíu thì chưa chắc
                if (reach > 0 && Vector2.DistanceSquared(nose, a + along * k) < reach * reach) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Đầu mình đi trước máy chủ một chút, nên lúc máy chủ báo chết thì đầu đã chui qua thân con kia. Vì vậy thấy chạm là vẽ đầu đứng lại ngay,
    /// đợi máy chủ nói; không chết thì đuổi theo cho kịp.
    /// </summary>
    void Show(Fighter me, float dt, double now)
    {
        var (at, angle) = Before(now - _held);
        bool hit = Touches(me, at, angle, false);
        if (!hit) _through = false;
        else if (_held > _lag + 0.12f) _through = true;
        _held = hit && !_through ? _held + dt : Math.Max(0, _held - dt);
        double shown = now - _held;
        (me.Head, me.Angle) = Before(shown);
        _over = 0;
        var to = _at;
        for (int i = _past.Count - 1; _held > 0 && i >= 0; i--)
        {
            var from = _past[i].Time > shown ? _past[i].At : me.Head;
            _over += Vector2.Distance(from, to);
            to = from;
            if (_past[i].Time <= shown) break;
        }
        _over = Math.Max(0, _over - Vector2.Distance(_mine.Last, _at));
    }

    /// <summary>Con khác đang được vẽ trễ mấy giây so với rắn của mình. Máy chủ cần biết để xét mình có đâm không theo đúng hình mình thấy.</summary>
    float Behind => (_delay + _lag) * (1 - Config.ArenaGuess);

    /// <summary>Lúc ấy đầu mình ở đâu.</summary>
    (Vector2 At, float Angle) Before(double time)
    {
        int k = _past.Count - 1;
        while (k > 0 && _past[k - 1].Time >= time) k--;
        if (k < 1 || time >= _past[^1].Time) return (_at, _angle);
        Moment a = _past[k - 1], b = _past[k];
        float t = (float)Math.Clamp((time - a.Time) / Math.Max(1e-6, b.Time - a.Time), 0, 1);
        return (Vector2.Lerp(a.At, b.At, t), a.Angle + Fighter.Turn(b.Angle - a.Angle) * t);
    }

    /// <summary>
    /// Chỉ gửi khi có gì mới, đổi hướng thì chừng 13 lần mỗi giây, ngoặt gắt, lao hay thôi lao thì gửi ngay; lâu không đổi thì vẫn báo là còn đây.
    /// Hướng gửi đi không bao giờ quá sát phía sau lưng: máy chủ mà chọn quay phía kia thì hai bên lệch nhau cả vòng cua.
    /// </summary>
    void Send(float want, bool boost)
    {
        if (_socket is not { State: WebSocketState.Open } socket || !_sending.IsCompleted) return;
        double now = Now, since = now - _sentAt;
        if (_alive) want = _angle + Math.Clamp(Left(want), -2, 2);
        int turn = (int)MathF.Round((want / MathF.Tau % 1 + 1) % 1 * 65536) & 65535, off = Math.Abs(turn - _sentTurn);
        off = Math.Min(off, 65536 - off);
        bool turned = off > 220, dashed = boost != _sentDash; // chừng hơn một độ
        if (since < (dashed || off > 1800 && _tokens > 10 ? 0.03 : 0.075) || !turned && !dashed && since < 2 || _tokens < 1) return; // ngoặt gắt, quá mười độ, thì tiêu bớt phần dành dụm
        _tokens--;
        _seq++;
        (_sentAt, _sentTurn, _sentDash, _sent[_seq]) = (now, turn, boost, now);
        byte[] data = [(byte)turn, (byte)(turn >> 8), (byte)((boost ? 1 : 0) | (int)Math.Clamp(Behind / 0.005f, 1, 127) << 1), _seq];
        _sending = Task.Run(async () =>
        {
            try { await socket.SendAsync(data, WebSocketMessageType.Binary, true, _stop.Token); }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { } // Listen sẽ biết là đứt
        });
    }

    // ------------------------------------------------------------------ mỗi khung hình

    /// <summary>want là hướng muốn đi, tính bằng radian.</summary>
    public void Live(float dt, double now, float want, bool boost)
    {
        Read();
        if (State == Stage.Over) return;
        if (_broken != null && _broken == _socket)
        {
            _broken = null;
            (State, _alive) = (Stage.Lost, false);
            _retry = _tries == 0 ? 0.5f : 1 << Math.Min(_tries, 3);
            if (_brokenWhy != null || ++_tries > 6) (State, Why) = (Stage.Over, _brokenWhy ?? "offline");
        }
        if (State == Stage.Lost && _retry > 0 && (_retry -= dt) <= 0) Connect();
        if (State != Stage.Playing) return;

        _tokens = Math.Min(30, _tokens + dt * 13);
        Send(want, boost && _alive);
        Radius += Math.Clamp(_wantRadius - Radius, -150 * dt, 150 * dt);
        Wait = Math.Max(0, Wait - dt);
        float gap = _rules.Every / (float)_rules.Rate; // phải luôn có sẵn ảnh chụp kế tiếp thì mới nội suy được
        _delay += (Math.Clamp(gap + 0.01f + _jitter, gap + 0.03f, 0.4f) - _delay) * Math.Min(1, dt * 1.5f);
        // Diễn lại những gì đã nhận thì phải chậm một chút để lúc nào cũng có sẵn ảnh kế tiếp; đoán trước thì vẽ được đúng lúc với rắn của mình.
        if (!double.IsNaN(_base)) _played = Math.Max(_played, (now - _base - _delay * (1 - Config.ArenaGuess) + _lag * Config.ArenaGuess) * _rules.Rate);

        foreach (var f in Fighters.Values)
        {
            f.Born += dt;
            f.Swell(dt);
            if (!f.Alive)
            {
                f.Gone += dt;
                if (f.Id == _id || !f.Killed || f.Trail.Empty) continue;
                f.Head += (f.End - f.Head) * (1 - MathF.Exp(-dt * 18));
                f.Lay();
                continue;
            }
            (f.Was, f.WasAngle) = (f.Head, f.Angle);
            f.Play(_played, dt, _rules, Radius);
            if (f.Id == _id) continue;
            if (_played >= f.EndsAt) f.Fall(_rules);
            f.Lay();
        }
        if (Me is not { } me) { Graze(dt); return; }
        if (_alive)
        {
            Creep(Math.Min(dt, 0.1f), now - dt, want, _sentDash);
            Mend(dt);
            Show(me, dt, now);
        }
        else if (me.Killed) me.Head += (_end - me.Head) * (1 - MathF.Exp(-dt * 18));
        _mine.Length = me.Trail.Length;
        if (!_mine.Empty)
        {
            me.Grown = _mine.Lay(me.Head, me.Body.Lie, me.Spacing, _alive ? _over : 0) / _mine.Length;
            me.Frame();
        }
        foreach (var f in Fighters.Values)
        {
            if (_played <= _shotTick || f == me || !f.Alive || f.Stopped || f.Born < 0.1f || f.Trail.Empty) continue; // máy chủ đã kể tới đây rồi thì nó chết hay không đã rõ, khỏi đoán
            bool hit = Touches(f, f.Head, f.Angle, true);
            if (!hit) f.Through = false;
            else if (!f.Through) { f.Stop(_played, f.Was, f.WasAngle); f.Lay(); }
        }
        Graze(dt);
    }
}
