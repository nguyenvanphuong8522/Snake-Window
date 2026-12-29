using System.Numerics;

namespace SnakePet;

/// <summary>
/// Lớp da cũ nằm lại trên màn hình. Là một hình tĩnh, chỉ vẽ lại lúc rách và lúc xẹp nên nằm đó không tốn gì.
/// Bấm vào thì nó bay lên rồi vào bộ sưu tập; để quên thì ít phút sau tự cất.
/// </summary>
sealed unsafe class HuskWindow : Form
{
    readonly Snake _husk;
    readonly SnakePainter _painter = new() { Husk = true };
    readonly Canvas _canvas = new();
    readonly System.Windows.Forms.Timer _clock = new() { Interval = 30 };
    Rectangle _box;
    float _slump, _gone, _left = Config.HuskMinutes * 60;
    int _floor;
    bool _torn, _empty, _leaving, _done;

    public HuskWindow(Snake husk, SnakePainter skin)
    {
        _husk = husk;
        _painter.Take(skin);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = Tr("Da rắn", "Snake skin");
        Cursor = Cursors.Hand;
        _clock.Tick += (_, _) => Tick();
        _box = SnakePainter.Bounds(husk);
        Bounds = _box;
        _floor = Floor();
        Draw();
    }

    int Floor() => Screen.FromPoint(new Point((int)_husk.Nodes[20].X, (int)_husk.Nodes[20].Y)).WorkingArea.Bottom;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            if (!_empty) cp.ExStyle |= Native.WS_EX_TRANSPARENT; // con rắn còn ở trong thì chuột bấm trúng con rắn
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>Mõm chọc thủng lớp da.</summary>
    public void Tear()
    {
        if (_torn) return;
        _torn = true;
        _painter.Torn = 1;
        Draw();
    }

    /// <summary>Con rắn ra hết rồi: lớp da xẹp xuống, từ giờ bấm vào được.</summary>
    public void Empty()
    {
        if (_empty) return;
        _empty = true;
        Tear();
        UpdateStyles();
        _clock.Start();
    }

    void Tick()
    {
        float dt = _clock.Interval / 1000f;
        if (_leaving)
        {
            _gone = Math.Min(1, _gone + dt / 0.5f);
            Put();
            if (_gone >= 1) Close();
            return;
        }
        if (_slump < 1)
        {
            _slump = Math.Min(1, _slump + dt / 0.9f);
            _husk.Slump(_slump * _slump * (3 - 2 * _slump));
            _painter.Crumple = _slump;
            Draw();
            if (_slump < 1) return;
            _painter.Dispose(); // xong hình cuối cùng, trả lại bộ nhớ
            _done = true;
            _clock.Interval = 1000;
            return;
        }
        int floor = Floor(), moved = floor - _floor;
        if (moved != 0)
        {
            _floor = floor;
            _husk.Shift(new Vector2(0, moved));
            _box.Y += moved;
            Put();
        }
        _left -= dt;
        if (_left <= 0) Collect();
    }

    void Collect()
    {
        if (_leaving || !_empty) return;
        _leaving = true;
        _clock.Interval = 15;
        _clock.Start();
    }

    void Draw()
    {
        if (_done) return;
        _box = SnakePainter.Bounds(_husk);
        _painter.Paint(_canvas, _husk, _box);
        Put();
    }

    void Put()
    {
        float up = _gone * _gone * 46 * _husk.Scale;
        var dst = new Native.POINT { X = _box.X, Y = _box.Y - (int)up };
        var src = default(Native.POINT);
        var size = new Native.SIZE { W = _box.Width, H = _box.Height };
        var blend = new Native.BLENDFUNCTION { Alpha = (byte)(255 * (1 - _gone)), Format = 1 };
        Native.UpdateLayeredWindow(Handle, 0, &dst, &size, _canvas.Dc, &src, 0, &blend, 2);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE) m.Result = Native.MA_NOACTIVATE;
        else base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Collect();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
            if (!_done) _painter.Dispose();
            _canvas.Dispose();
        }
        base.Dispose(disposing);
    }
}
