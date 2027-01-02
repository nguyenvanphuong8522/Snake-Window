using System.Numerics;

namespace SnakePet;

/// <summary>
/// Cửa sổ trong suốt vừa khít một con vật, và những việc loài nào cũng có: nằm đúng lớp, nhận icon kéo tới, giữ icon trong bụng.
/// Chỗ trong suốt để chuột bấm xuyên qua, và cửa sổ không bao giờ lấy focus.
/// </summary>
abstract unsafe class Creature : Form
{
    protected readonly Keeper _keeper;
    protected readonly Canvas _canvas = new();
    protected nint _hwnd;
    protected bool _leaving, _behind;

    protected Creature(Keeper keeper)
    {
        _keeper = keeper;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "Snake"; // bộ cài tìm đúng tên này để đóng con vật trước khi cập nhật, đừng đổi
        AllowDrop = true;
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

    // ------------------------------------------------------------------ mỗi loài tự lo

    /// <summary>Đang làm gì, cho người chơi đọc.</summary>
    public abstract string Status { get; }
    /// <summary>Đang đứng yên, chỉ cần vẽ thưa.</summary>
    public bool Idle { get; set; }
    public abstract bool Asleep { get; }
    public abstract bool Held { get; }
    /// <summary>Đang ở giữa một động tác, đừng đổi các con số lúc này.</summary>
    public abstract bool Busy { get; }
    /// <summary>Mấy điểm dọc thân, để xem nó có bị che không.</summary>
    public abstract ReadOnlySpan<Vector2> Body { get; }
    /// <summary>Hiện ra trên màn hình.</summary>
    public abstract void Arrive();
    /// <summary>Đang nuôi con khác: ẩn đi, nhưng bữa ăn dở và bụng thì vẫn tiêu tiếp.</summary>
    public abstract void PutAway();
    public abstract void Away(float dt, World world);
    /// <summary>Đóng hẳn.</summary>
    public virtual void Depart()
    {
        _leaving = true;
        Close();
        Dispose();
    }
    public abstract void Live(float dt);
    public abstract void Frame(float dt, World world, bool turn);
    public abstract void Rest(bool on);
    public abstract void Remember();

    // ------------------------------------------------------------------ lớp

    /// <summary>Nằm trên mọi cửa sổ, hoặc dưới mọi cửa sổ và ngay trên desktop.</summary>
    public void Layer(bool behind)
    {
        if (_behind == behind) return;
        _behind = behind;
        StayInLayer();
    }

    /// <summary>Cửa sổ khác cũng có thể tự chen lên trên hay xuống dưới, nên thỉnh thoảng phải đứng lại đúng lớp.</summary>
    public virtual void StayInLayer() => Layer(_hwnd, _behind);

    public static void Layer(nint window, bool behind)
    {
        const int Topmost = -1, Bottom = 1;
        const uint NoMoveNoSizeNoActivate = 0x1 | 0x2 | 0x10;
        Native.SetWindowPos(window, behind ? Bottom : Topmost, 0, 0, 0, 0, NoMoveNoSizeNoActivate);
    }

    /// <summary>Đưa hình trong _canvas lên màn hình.</summary>
    protected void Present(Rectangle box)
    {
        var dst = new Native.POINT { X = box.X, Y = box.Y };
        var src = default(Native.POINT);
        var size = new Native.SIZE { W = box.Width, H = box.Height };
        var blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
        Native.UpdateLayeredWindow(_hwnd, 0, &dst, &size, _canvas.Dc, &src, 0, &blend, 2);
    }

    // ------------------------------------------------------------------ cho ăn

    /// <summary>Các icon nó đang giữ, cũng là các icon đang bị giấu; cái ăn trước nằm trước.</summary>
    public IReadOnlyList<DesktopIcon> Meals => _meals;
    protected readonly List<DesktopIcon> _meals = [];
    protected bool _swallowed = true; // bữa gần nhất đã được tính chưa
    bool _offered;

    protected abstract bool Full { get; }
    protected abstract bool Eating { get; }
    protected abstract bool Begging { set; }
    /// <summary>Đưa icon cho nó; nó không nhận thì trả về false.</summary>
    protected abstract bool Take(DesktopIcon icon, Vector2 at);

    protected override void OnDragEnter(DragEventArgs e)
    {
        bool full = Full;
        _offered = !full && DesktopIcons.FromDrag(e.Data) != null;
        Begging = _offered;
        _keeper.Wake();
        if (_offered || full)
        {
            e.DropImageType = _offered ? DropImageType.Label : DropImageType.None;
            e.Message = _offered ? Tr("Cho ăn", "Feed") : Eating ? Tr("Đang ăn dở, đợi chút", "Still eating, just a moment") : Tr("No rồi, lát nữa nhé", "Full now, maybe later");
        }
        Answer(e);
    }

    protected override void OnDragOver(DragEventArgs e) => Answer(e);

    /// <summary>Không bao giờ nhận kiểu Move: với kiểu đó, Windows sẽ xoá file gốc sau khi thả.</summary>
    void Answer(DragEventArgs e) => e.Effect = !_offered ? DragDropEffects.None
        : e.AllowedEffect.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : e.AllowedEffect & DragDropEffects.Link;

    protected override void OnDragLeave(EventArgs e) => Begging = _offered = false;

    protected override void OnDragDrop(DragEventArgs e)
    {
        Answer(e);
        var icon = _offered ? DesktopIcons.FromDrag(e.Data) : null;
        Begging = _offered = false;
        var at = new Vector2(e.X, e.Y);
        if (icon != null) BeginInvoke(() => Feed(icon, at)); // đợi desktop kết thúc việc kéo thả đã
    }

    void Feed(DesktopIcon icon, Vector2 at)
    {
        if (_keeper.IsEaten(icon) || !Take(icon, at)) return;
        _meals.Add(icon);
        _swallowed = false;
        _keeper.HideIcons();
        _keeper.Wake();
    }

    /// <summary>Tiêu xong icon nào thì icon đó hiện lại.</summary>
    protected void GiveBack(int holding)
    {
        if (_meals.Count <= holding) return;
        _meals.RemoveRange(0, _meals.Count - holding);
        _keeper.HideIcons();
    }

    // ------------------------------------------------------------------ chuột

    protected Vector2 _pressed;  // chỗ vừa bấm trượt
    protected float _listening;  // còn nghe các cú bấm tiếp ở đó mấy giây

    protected void Missed(Vector2 at) => (_pressed, _listening) = (at, Config.DodgeMash > 0 ? 0.4f : 0);
    protected Rectangle Spot(int reach) => new((int)_pressed.X - reach, (int)_pressed.Y - reach, 2 * reach + 1, 2 * reach + 1);

    /// <summary>
    /// Nó né rồi thì chỗ vừa bấm thành chỗ trống, cú bấm tiếp sẽ lọt xuống cửa sổ bên dưới. Phủ lên đó một lớp mờ tới mức
    /// mắt không thấy, trong chốc lát, để ấn dồn vẫn trúng cửa sổ này.
    /// </summary>
    protected void Listen(Rectangle box, Rectangle spot, int reach)
    {
        for (int y = spot.Top; y < spot.Bottom; y++)
            for (int x = spot.Left; x < spot.Right; x++)
            {
                int dx = x - (int)_pressed.X, dy = y - (int)_pressed.Y;
                uint* p = _canvas.Pixels + (y - box.Y) * _canvas.Stride + (x - box.X);
                if (*p >> 24 == 0 && dx * dx + dy * dy <= reach * reach) *p = 0x01000000;
            }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE) m.Result = Native.MA_NOACTIVATE;
        else base.WndProc(ref m);
    }

    protected abstract void Grab(Vector2 at);
    protected abstract void Release();

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var c = Cursor.Position;
        Grab(new Vector2(c.X, c.Y));
        Capture = true;
        _keeper.Wake();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Release();
        else if (e.Button == MouseButtons.Right) _keeper.ShowMenu();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) Release();
    }

    /// <summary>Bộ cài hoặc Windows đóng một con nghĩa là đóng cả chương trình.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_leaving) _keeper.Quit();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _canvas.Dispose();
        base.Dispose(disposing);
    }
}
