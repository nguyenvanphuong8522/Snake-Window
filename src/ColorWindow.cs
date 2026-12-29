using System.Drawing.Drawing2D;

namespace SnakePet;

/// <summary>Cửa sổ nhỏ để chọn màu. Con vật đổi màu ngay trong lúc kéo; đóng mà không bấm Xong thì trả lại màu cũ.</summary>
sealed class ColorWindow : Form
{
    public static readonly int[] Swatches = [0x74A33A, 0x2FA39A, 0x3F78D0, 0x8A5CC8, 0xD65A8C, 0xCF4636, 0xE39A32, 0x5B5F66];

    readonly Action<int?> _preview;
    readonly int? _before;
    readonly Rectangle _square, _strip;
    readonly float _k;
    int? _value;
    float _hue, _sat, _val; // màu đang trỏ: hue 0..360, còn lại 0..1
    int _drag;              // 0 không kéo, 1 ô màu, 2 thanh sắc độ
    bool _accepted;

    /// <param name="now">Màu đang dùng, null là màu gốc.</param>
    /// <param name="natural">Màu để trỏ sẵn khi đang dùng màu gốc.</param>
    /// <param name="preview">Được gọi mỗi khi đổi màu, và khi huỷ thì gọi lại với màu cũ.</param>
    public ColorWindow(int? now, int natural, Action<int?> preview)
    {
        _preview = preview;
        _before = _value = now;
        _k = DeviceDpi / 96f;
        AutoScaleMode = AutoScaleMode.None;
        Text = Tr("Màu con rắn", "Snake color");
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.White;
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(Px(234), Px(224));
        _square = new Rectangle(Px(12), Px(12), Px(180), Px(132));
        _strip = new Rectangle(Px(202), Px(12), Px(20), Px(132));
        Point(now ?? natural);

        for (int i = 0; i < Swatches.Length; i++)
        {
            int rgb = Swatches[i];
            var b = new Button
            {
                Bounds = new Rectangle(Px(12) + i * Px(27), Px(154), Px(21), Px(21)), BackColor = Rgb(rgb),
                FlatStyle = FlatStyle.Flat, TabStop = false, AccessibleName = Tr($"Màu #{rgb:X6}", $"Color #{rgb:X6}"),
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(150, 150, 150);
            b.Click += (_, _) => { Point(rgb); Choose(rgb); };
            Controls.Add(b);
        }
        AddButton(Tr("Màu gốc", "Original"), 12, 72, () => { Point(natural); Choose(null); });
        CancelButton = AddButton(Tr("Huỷ", "Cancel"), 90, 62, Close);
        AcceptButton = AddButton(Tr("Xong", "Done"), 158, 64, () => { _accepted = true; Close(); });
    }

    /// <summary>Màu đã chọn sau khi đóng; false nếu người dùng huỷ.</summary>
    public bool Accepted(out int? color)
    {
        color = _value;
        return _accepted;
    }

    int Px(float x) => (int)MathF.Round(x * _k);
    static Color Rgb(int rgb) => Color.FromArgb(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);

    Button AddButton(string text, int x, int width, Action click)
    {
        var b = new Button { Text = text, Bounds = new Rectangle(Px(x), Px(186), Px(width), Px(28)), UseVisualStyleBackColor = true };
        b.Click += (_, _) => click();
        Controls.Add(b);
        return b;
    }

    void Point(int rgb)
    {
        var c = Rgb(rgb);
        float hi = Math.Max(c.R, Math.Max(c.G, c.B)), lo = Math.Min(c.R, Math.Min(c.G, c.B));
        if (hi > lo) _hue = c.GetHue();
        _sat = hi > 0 ? (hi - lo) / hi : 0;
        _val = hi / 255;
        Invalidate();
    }

    void Choose(int? rgb)
    {
        _value = rgb;
        _preview(rgb);
        Invalidate();
    }

    static Color FromHsv(float h, float s, float v)
    {
        float Channel(float n)
        {
            float k = (n + h / 60) % 6;
            return v * (1 - s * Math.Clamp(Math.Min(k, 4 - k), 0, 1)) * 255;
        }
        return Color.FromArgb((int)MathF.Round(Channel(5)), (int)MathF.Round(Channel(3)), (int)MathF.Round(Channel(1)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // Nới khung tô ra một điểm vì dải màu của GDI+ lặp lại ở đúng mép.
        var wide = Rectangle.Inflate(_square, 1, 1);
        using (var across = new LinearGradientBrush(wide, Color.White, FromHsv(_hue, 1, 1), LinearGradientMode.Horizontal)) g.FillRectangle(across, _square);
        using (var down = new LinearGradientBrush(wide, Color.Transparent, Color.Black, LinearGradientMode.Vertical)) g.FillRectangle(down, _square);
        for (int y = 0; y < _strip.Height; y++)
            using (var pen = new Pen(FromHsv(360f * y / _strip.Height, 1, 1))) g.DrawLine(pen, _strip.Left, _strip.Top + y, _strip.Right - 1, _strip.Top + y);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = _square.Left + _sat * _square.Width, cy = _square.Top + (1 - _val) * _square.Height, r = 6 * _k;
        using var fill = new SolidBrush(FromHsv(_hue, _sat, _val));
        using Pen white = new(Color.White, 2 * _k), dark = new(Color.FromArgb(60, 60, 60), _k);
        g.FillEllipse(fill, cx - r, cy - r, 2 * r, 2 * r);
        g.DrawEllipse(white, cx - r, cy - r, 2 * r, 2 * r);
        g.DrawEllipse(dark, cx - r - _k, cy - r - _k, 2 * r + 2 * _k, 2 * r + 2 * _k);
        float hy = _strip.Top + _hue / 360 * _strip.Height;
        g.DrawRectangle(dark, _strip.Left - 2 * _k, hy - 3 * _k, _strip.Width + 3 * _k, 6 * _k);
        g.DrawRectangle(white, _strip.Left - _k, hy - 2 * _k, _strip.Width + _k, 4 * _k);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _drag = Rectangle.Inflate(_square, 4, 4).Contains(e.Location) ? 1 : Rectangle.Inflate(_strip, 4, 4).Contains(e.Location) ? 2 : 0;
        Track(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Track(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = 0;
    }

    void Track(Point p)
    {
        if (_drag == 0) return;
        if (_drag == 1)
        {
            _sat = Math.Clamp((p.X - _square.Left) / (float)_square.Width, 0, 1);
            _val = 1 - Math.Clamp((p.Y - _square.Top) / (float)_square.Height, 0, 1);
        }
        else _hue = Math.Clamp((p.Y - _strip.Top) / (float)_strip.Height, 0, 0.9999f) * 360;
        Choose(FromHsv(_hue, _sat, _val).ToArgb() & 0xFFFFFF);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!_accepted) _preview(_before);
    }
}
