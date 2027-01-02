using System.Numerics;

namespace SnakePet;

/// <summary>Con rắn trên màn hình.</summary>
sealed partial class PetWindow : Creature
{
    readonly SnakePainter _painter = new() { Snores = true };
    float _due;     // đã bao lâu chưa tới lượt vẽ
    bool _tongue;

    public PetState State { get; }
    public Snake Snake { get; }
    public int? Paintjob => _painter.Paintjob; // có thể đang xem thử, chưa lưu
    public override string Status => Snake.Mode == Mode.Eating ? Tr("Đang ăn", "Eating") : Snake.Dizzy ? Tr("Chóng mặt", "Dizzy") : Snake.Molt is Molt.Rub or Molt.Out ? Tr("Đang lột da", "Shedding") : _keeper.Resting ? Tr("Đang ngủ", "Sleeping") : Snake.Full ? Tr("Đang no", "Full") : Snake.Cloud > 0.3f ? Tr("Sắp lột da", "Shedding soon")
        : Snake.Holding > 0 ? Tr($"Đang thức, bụng {Snake.Holding}/{Snake.Capacity}", $"Awake, belly {Snake.Holding}/{Snake.Capacity}") : Tr("Đang thức", "Awake");

    public PetWindow(Keeper keeper, PetState state) : base(keeper)
    {
        State = state;
        TryColor(state.SnakeColor);
        Snake = new Snake(DeviceDpi / 96f, default, Skin.Snake, state.Size);
        foreach (var e in state.Belly)
        {
            Snake.Refill(e.Age, e.At, e.Size);
            _meals.Add(new DesktopIcon(e.Id, e.Name));
        }
        _hwnd = Handle;
    }

    /// <summary>Rơi vào màn hình. Đàn đang ngủ thì rơi gần chỗ ngủ của mình cho đỡ phải bò xa.</summary>
    public override void Arrive()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        if (Occupied) { } // lúc bị cất đi đang ăn hay lột da dở: để nó làm nốt tại chỗ
        else if (_keeper.Resting) Snake.Drop(new Vector2(Math.Max(area.Left + 60, area.Right - 260 * Snake.Scale - Snake.HomeShift), area.Top + 30 * Snake.Scale));
        else if (_keeper.Pets.Count == 1) Snake.Drop(new Vector2(area.Left + area.Width * 0.5f, area.Top + 30 * Snake.Scale));
        else DropFromTop();
        Snake.Rest(_keeper.Resting);
        Bounds = SnakePainter.Bounds(Snake);
        Show();
    }

    public override void Depart()
    {
        DropHusk();
        base.Depart();
    }

    bool Occupied => Snake.Mode == Mode.Eating || Snake.Molt is Molt.Rub or Molt.Out;

    public override void PutAway()
    {
        Snake.Release();
        Hide();
    }

    public override void Away(float dt, World world)
    {
        if (Occupied && world.Screens.Count > 0)
        {
            world.MakeRoom(Snake.Radius * 2.4f);
            for (float left = Math.Min(dt, 0.2f); left > 0; left -= 0.05f) Snake.Step(Math.Min(left, 0.05f), world);
            Snake.TakeKnock();
            Peel();
        }
        Digest(dt);
    }

    public override bool Asleep => Snake.Asleep;
    public override bool Held => Snake.Mode == Mode.Held;
    public override bool Busy => Snake.Biting || Snake.Mode is Mode.Eating or Mode.Held || Snake.Molt is Molt.Rub or Molt.Out;
    public override ReadOnlySpan<Vector2> Body => Snake.Nodes;
    public override void Rest(bool on) => Snake.Rest(on);

    // ------------------------------------------------------------------ sống

    /// <summary>Lớn lên và tiêu hoá theo thời gian thật, kể cả lúc đang ẩn vì có ứng dụng toàn màn hình.</summary>
    public override void Live(float dt)
    {
        State.Hours += Math.Min(dt, 2) / 3600; // máy vừa thức dậy sau khi ngủ thì không tính quãng đã ngủ
        Snake.Grow(State.Size, (float)Growth.Maturity(State.Grown));
        Digest(dt);
        Ripen(dt);
    }

    /// <summary>Một khung hình. Chưa tới lượt thì chỉ cộng dồn thời gian.</summary>
    public override void Frame(float dt, World world, bool turn)
    {
        _due += dt;
        if (Snake.Mode != Mode.Held && !turn || Idle && _due < (Snake.Asleep ? 0.075f : 0.055f)) return;
        dt = _due;
        _due = 0;
        _listening -= dt;

        world.MakeRoom(Snake.Radius * 2.4f);
        if (Snake.Mode == Mode.Held)
        {
            var c = Cursor.Position;
            Snake.MoveHeld(new Vector2(c.X, c.Y));
        }
        Vector2 head = Snake.Nodes[0], tail = Snake.Nodes[^1];
        // Lúc nghỉ mỗi khung dài khoảng 60 ms, dài hơn mức một bước mô phỏng nhận.
        for (float left = Math.Min(dt, 0.2f); left > 0; left -= 0.05f) Snake.Step(Math.Min(left, 0.05f), world);
        Idle = (Snake.Resting && !SnakePainter.Licking(Snake.Time) || Snake.Asleep) && Vector2.Distance(head, Snake.Nodes[0]) + Vector2.Distance(tail, Snake.Nodes[^1]) < 1; // cửa sổ bị kéo thì vẽ đủ nhịp
        Peel();
        Render();

        float knock = Snake.TakeKnock();
        if (knock > 0 && _keeper.Audible) Thud.Play(knock, Snake.BodyScale / Snake.Scale);
        bool tongue = !Snake.Asleep && !Snake.Dizzy && Snake.JawAngle < 0.002f && (Snake.Tease > 0.5f || SnakePainter.Licking(Snake.Time));
        if (tongue && !_tongue && _keeper.Audible) Hiss.Play();
        _tongue = tongue;
    }

    /// <summary>Khoác màu này và vân đang chọn lên người, chưa lưu.</summary>
    public void TryColor(int? color)
    {
        _painter.Paintjob = color;
        _painter.Pattern = State.Pattern;
        _keeper.Wake();
    }

    void DropFromTop()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        Snake.Drop(new Vector2(area.Left + area.Width * (0.2f + 0.6f * Random.Shared.NextSingle()), area.Top + 30 * Snake.Scale));
    }

    // ------------------------------------------------------------------ cho ăn

    float _icon; // cỡ của icon đang ăn

    protected override bool Full => Snake.Full;
    protected override bool Eating => Snake.Mode == Mode.Eating;
    protected override bool Begging { set => Snake.Begging = value; }

    protected override bool Take(DesktopIcon icon, Vector2 at)
    {
        float size = DesktopIcons.Size();
        if (!Snake.Feed(at, size)) return false;
        _icon = size;
        _painter.Food?.Dispose();
        _painter.Food = DesktopIcons.Picture(icon, 128);
        return true;
    }

    /// <summary>Ghi những gì trong bụng vào chỗ sẽ được lưu. Bữa đang ăn dở chưa được tính thì cũng không ghi.</summary>
    public override void Remember()
    {
        var belly = Snake.Stomach.ToList();
        int counted = Math.Min(belly.Count, _swallowed ? _meals.Count : _meals.Count - 1);
        State.Belly = [.. belly.Take(counted).Select((m, i) => new Eaten(_meals[i].Id, _meals[i].Name, m.Age, m.At, m.Size))];
    }

    void Digest(float dt)
    {
        Snake.Digest(dt);
        if (_meals.Count == 0) return;
        GiveBack(Snake.Holding);
        if (_swallowed || Snake.Mode == Mode.Eating) return;
        _swallowed = true;
        State.Ate(_icon);
        _keeper.Save();
    }

    // ------------------------------------------------------------------ vẽ

    void Render()
    {
        var box = SnakePainter.Bounds(Snake, _painter.Snores);
        int reach = (int)Math.Max(1.2f * Snake.Radius, 12 * Snake.Scale);
        var spot = Spot(reach);
        if (_listening > 0) box = Rectangle.Union(box, spot);
        _painter.Paint(_canvas, Snake, box);
        if (_listening > 0) Listen(box, spot, reach);
        Present(box);
    }

    // ------------------------------------------------------------------ chuột

    protected override void Grab(Vector2 at)
    {
        if (Snake.Dodge(at)) Missed(at);
        else
        {
            _listening = 0;
            Snake.Grab(at);
        }
        _keeper.Choose(this);
    }

    protected override void Release() => Snake.Release();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _painter.Food?.Dispose();
            _painter.Dispose();
        }
        base.Dispose(disposing);
    }
}
