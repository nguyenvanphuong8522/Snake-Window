namespace SnakePet;

/// <summary>
/// Hỏi lại khi bấm Thoát: ẩn con vật đi thì nó vẫn sống và lớn ngoài desktop, còn thoát hẳn thì nó ngừng lớn.
/// Đóng bảng này, hay bấm Esc, là thôi không làm gì.
/// </summary>
sealed class LeaveWindow : Form
{
    readonly Label _title, _stay, _gone;
    readonly Pill _hide, _quit;
    Font[] _fonts = [];

    public LeaveWindow(Icon icon, bool furry, Action hide, Action quit)
    {
        AutoScaleMode = AutoScaleMode.None;
        Text = MainWindow.AppName;
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = RankPage.Paper;
        ForeColor = RankPage.Ink;
        _title = Write(furry ? Tr("Ẩn sóc thay vì thoát?", "Hide your squirrel instead?") : Tr("Ẩn rắn thay vì thoát?", "Hide your snake instead?"));
        _stay = Write(furry ? Tr("Ẩn đi thì sóc vẫn lớn dần. Nó chỉ hiện ngoài desktop, không vướng lúc bạn làm việc.", "Hidden, your squirrel keeps growing. It only shows on the desktop, out of your way while you work.")
            : Tr("Ẩn đi thì rắn vẫn lớn dần. Nó chỉ hiện ngoài desktop, không vướng lúc bạn làm việc.", "Hidden, your snake keeps growing. It only shows on the desktop, out of your way while you work."));
        _gone = Write(furry ? Tr("Thoát hẳn thì sóc ngừng lớn cho tới khi bạn mở lại.", "If you exit, it stops growing until you come back.")
            : Tr("Thoát hẳn thì rắn ngừng lớn cho tới khi bạn mở lại.", "If you exit, it stops growing until you come back."));
        _hide = Add(furry ? Tr("Ẩn sóc", "Hide squirrel") : Tr("Ẩn rắn", "Hide snake"), RankPage.Leaf, Color.White, hide);
        _quit = Add(Tr("Thoát hẳn", "Exit"), RankPage.Track, RankPage.Ink, quit);
        AcceptButton = _hide;
        // Hiện ở giữa màn hình đang dùng.
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = area.Location;
        Arrange(DeviceDpi / 96f);
        Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
        ActiveControl = _hide;
    }

    Label Write(string text)
    {
        var label = new Label { Text = text, BackColor = Color.Transparent, UseMnemonic = false };
        Controls.Add(label);
        return label;
    }

    Pill Add(string text, Color fill, Color ink, Action then)
    {
        var pill = new Pill { Text = text, Fill = fill, ForeColor = ink };
        pill.Click += (_, _) => { Close(); then(); };
        Controls.Add(pill);
        return pill;
    }

    void Arrange(float k)
    {
        Rectangle Box(float x, float y, float w, float h) => new((int)MathF.Round(x * k), (int)MathF.Round(y * k), (int)MathF.Round(w * k), (int)MathF.Round(h * k));
        var old = _fonts;
        Font text = new("Segoe UI", 13.5f * k, GraphicsUnit.Pixel), strong = new("Segoe UI Semibold", 18 * k, GraphicsUnit.Pixel), button = new("Segoe UI Semibold", 14.5f * k, GraphicsUnit.Pixel);
        _fonts = [text, strong, button];
        SuspendLayout();
        ClientSize = Box(0, 0, 372, 192).Size;
        (_title.Font, _stay.Font, _gone.Font, _hide.Font, _quit.Font) = (strong, text, text, button, button);
        _title.Bounds = Box(20, 16, 332, 28);
        _stay.Bounds = Box(20, 52, 332, 42);
        _gone.Bounds = Box(20, 100, 332, 22);
        _hide.Bounds = Box(20, 136, 160, 40);
        _quit.Bounds = Box(192, 136, 160, 40);
        ResumeLayout();
        foreach (var font in old) font.Dispose();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Arrange(e.DeviceDpiNew / 96f);
        Location = e.SuggestedRectangle.Location;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key != Keys.Escape) return base.ProcessCmdKey(ref msg, key);
        Close();
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var font in _fonts) font.Dispose();
        base.Dispose(disposing);
    }
}
