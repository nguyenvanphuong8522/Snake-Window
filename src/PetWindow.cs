using System.Numerics;

namespace SnakePet;

/// <summary>
/// Cửa sổ trong suốt vừa khít một con rắn. Chỗ trong suốt để chuột bấm xuyên qua, và cửa sổ không bao giờ lấy focus.
/// </summary>
sealed unsafe partial class PetWindow : Form
{
    readonly Keeper _keeper;
    readonly SnakePainter _painter = new() { Snores = true };
    readonly Canvas _canvas = new();
    readonly nint _hwnd;
    float _due;     // đã bao lâu chưa tới lượt vẽ
    bool _leaving, _tongue;

    public PetState State { get; }
    public Snake Snake { get; }
    /// <summary>Đang đứng yên, chỉ cần vẽ thưa.</summary>
    public bool Idle { get; set; }
    public int? Paintjob => _painter.Paintjob; // có thể đang xem thử, chưa lưu
    public string Status => Snake.Mode == Mode.Eating ? Tr("Đang ăn", "Eating") : Snake.Dizzy ? Tr("Chóng mặt", "Dizzy") : Snake.Molt is Molt.Rub or Molt.Out ? Tr("Đang lột da", "Shedding") : _keeper.Resting ? Tr("Đang ngủ", "Sleeping") : Snake.Full ? Tr("Đang no", "Full") : Snake.Cloud > 0.3f ? Tr("Sắp lột da", "Shedding soon")
        : Snake.Holding > 0 ? Tr($"Đang thức, bụng {Snake.Holding}/{Snake.Capacity}", $"Awake, belly {Snake.Holding}/{Snake.Capacity}") : Tr("Đang thức", "Awake");

    public PetWindow(Keeper keeper, PetState state)
    {
        _keeper = keeper;
        State = state;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "Snake"; // bộ cài tìm đúng tên này để đóng con vật trước khi cập nhật, đừng đổi
        AllowDrop = true;
        TryColor(state.SnakeColor);
        Snake = new Snake(DeviceDpi / 96f, default, Skin.Snake, state.Size);
        foreach (var e in state.Belly)
        {
            Snake.Refill(e.Age, e.At, e.Size);
            _meals.Add(new DesktopIcon(e.Id, e.Name));
        }
        _swallowed = true; // bữa nào còn trong bụng thì đã được tính từ lần trước
        _hwnd = Handle;
    }

    /// <summary>Rơi vào màn hình. Đàn đang ngủ thì rơi gần chỗ ngủ của mình cho đỡ phải bò xa.</summary>
    public void Arrive()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        if (_keeper.Resting) Snake.Drop(new Vector2(Math.Max(area.Left + 60, area.Right - 260 * Snake.Scale - Snake.HomeShift), area.Top + 30 * Snake.Scale));
        else if (_keeper.Pets.Count == 1) Snake.Drop(new Vector2(area.Left + area.Width * 0.5f, area.Top + 30 * Snake.Scale));
        else DropFromTop();
        Snake.Rest(_keeper.Resting);
        Bounds = SnakePainter.Bounds(Snake);
        Show();
    }

    public void Depart()
    {
        _leaving = true;
        DropHusk();
        Close();
        Dispose();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    // ------------------------------------------------------------------ sống

    /// <summary>Lớn lên và tiêu hoá theo thời gian thật, kể cả lúc đang ẩn vì có ứng dụng toàn màn hình.</summary>
    public void Live(float dt)
    {
        State.Hours += Math.Min(dt, 2) / 3600; // máy vừa thức dậy sau khi ngủ thì không tính quãng đã ngủ
        Snake.Grow(State.Size, (float)Growth.Maturity(State.Grown));
        Digest(dt);
        Ripen(dt);
    }

    /// <summary>Một khung hình. Chưa tới lượt thì chỉ cộng dồn thời gian.</summary>
    public void Frame(float dt, World world, bool turn)
    {
        _due += dt;
        if (Snake.Mode != Mode.Held && !turn || Idle && _due < (Snake.Asleep ? 0.075f : 0.055f)) return;
        dt = _due;
        _due = 0;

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
        bool tongue = !Snake.Asleep && !Snake.Dizzy && Snake.JawAngle < 0.002f && SnakePainter.Licking(Snake.Time);
        if (tongue && !_tongue && _keeper.Audible) Hiss.Play();
        _tongue = tongue;
    }

    bool _behind;

    /// <summary>Nằm trên mọi cửa sổ, hoặc dưới mọi cửa sổ và ngay trên desktop.</summary>
    public void Layer(bool behind)
    {
        if (_behind == behind) return;
        _behind = behind;
        StayInLayer();
    }

    public static void Layer(nint window, bool behind)
    {
        const int Topmost = -1, Bottom = 1;
        const uint NoMoveNoSizeNoActivate = 0x1 | 0x2 | 0x10;
        Native.SetWindowPos(window, behind ? Bottom : Topmost, 0, 0, 0, 0, NoMoveNoSizeNoActivate);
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

    /// <summary>Các icon nó đang giữ, cũng là các icon đang bị giấu; cái ăn trước nằm trước.</summary>
    public IReadOnlyList<DesktopIcon> Meals => _meals;
    readonly List<DesktopIcon> _meals = [];
    bool _offered, _swallowed;
    float _icon; // cỡ của icon đang ăn

    protected override void OnDragEnter(DragEventArgs e)
    {
        bool full = Snake.Full;
        _offered = !full && DesktopIcons.FromDrag(e.Data) != null;
        Snake.Begging = _offered;
        _keeper.Wake();
        if (_offered || full)
        {
            e.DropImageType = _offered ? DropImageType.Label : DropImageType.None;
            e.Message = _offered ? Tr("Cho ăn", "Feed") : Snake.Mode == Mode.Eating ? Tr("Đang ăn dở, đợi chút", "Still eating, just a moment") : Tr("No rồi, lát nữa nhé", "Full now, maybe later");
        }
        Answer(e);
    }

    protected override void OnDragOver(DragEventArgs e) => Answer(e);

    /// <summary>Không bao giờ nhận kiểu Move: với kiểu đó, Windows sẽ xoá file gốc sau khi thả.</summary>
    void Answer(DragEventArgs e) => e.Effect = !_offered ? DragDropEffects.None
        : e.AllowedEffect.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : e.AllowedEffect & DragDropEffects.Link;

    protected override void OnDragLeave(EventArgs e) => _offered = Snake.Begging = false;

    protected override void OnDragDrop(DragEventArgs e)
    {
        Answer(e);
        var icon = _offered ? DesktopIcons.FromDrag(e.Data) : null;
        _offered = Snake.Begging = false;
        var at = new Vector2(e.X, e.Y);
        if (icon != null) BeginInvoke(() => Feed(icon, at)); // đợi desktop kết thúc việc kéo thả đã
    }

    void Feed(DesktopIcon icon, Vector2 at)
    {
        float size = DesktopIcons.Size();
        if (_keeper.IsEaten(icon) || !Snake.Feed(at, size)) return;
        _icon = size;
        _painter.Food?.Dispose();
        _painter.Food = DesktopIcons.Picture(icon, 128);
        _meals.Add(icon);
        _swallowed = false;
        _keeper.HideIcons();
        _keeper.Wake();
    }

    /// <summary>Ghi những gì trong bụng vào chỗ sẽ được lưu. Bữa đang ăn dở chưa được tính thì cũng không ghi.</summary>
    public void Remember()
    {
        var belly = Snake.Stomach.ToList();
        int counted = Math.Min(belly.Count, _swallowed ? _meals.Count : _meals.Count - 1);
        State.Belly = [.. belly.Take(counted).Select((m, i) => new Eaten(_meals[i].Id, _meals[i].Name, m.Age, m.At, m.Size))];
    }

    /// <summary>Tiêu xong icon nào thì icon đó hiện lại.</summary>
    void Digest(float dt)
    {
        Snake.Digest(dt);
        if (_meals.Count == 0) return;
        if (_meals.Count > Snake.Holding)
        {
            _meals.RemoveRange(0, _meals.Count - Snake.Holding);
            _keeper.HideIcons();
        }
        if (_swallowed || Snake.Mode == Mode.Eating) return;
        _swallowed = true;
        State.Ate(_icon);
        _keeper.Save();
    }

    // ------------------------------------------------------------------ vẽ

    void Render()
    {
        var box = SnakePainter.Bounds(Snake, _painter.Snores);
        _painter.Paint(_canvas, Snake, box);

        var dst = new Native.POINT { X = box.X, Y = box.Y };
        var src = default(Native.POINT);
        var size = new Native.SIZE { W = box.Width, H = box.Height };
        var blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
        Native.UpdateLayeredWindow(_hwnd, 0, &dst, &size, _canvas.Dc, &src, 0, &blend, 2);
    }

    // ------------------------------------------------------------------ chuột

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE) m.Result = Native.MA_NOACTIVATE;
        else base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var c = Cursor.Position;
        Snake.Grab(new Vector2(c.X, c.Y));
        Capture = true;
        _keeper.Choose(this);
        _keeper.Wake();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Snake.Release();
        else if (e.Button == MouseButtons.Right) _keeper.ShowMenu();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) Snake.Release();
    }

    /// <summary>Bộ cài hoặc Windows đóng một con nghĩa là đóng cả chương trình.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_leaving) _keeper.Quit();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _painter.Food?.Dispose();
            _painter.Dispose();
            _canvas.Dispose();
        }
        base.Dispose(disposing);
    }
}
