#if TUNE // chỉ có khi chạy "dotnet run -c Tune"; bản phát hành không chứa gì trong file này
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace SnakePet;

/// <summary>
/// Bảng kéo thử các số trong Config ngay lúc con vật đang chạy, rồi ghi số vừa ý vào mã nguồn. Có hai bảng: một cho số của app,
/// một cho luật đấu trường do máy chủ giữ; bảng nào chỉ ghi và gửi số của bảng đó.
/// </summary>
sealed partial class TuneWindow : Form
{
    sealed class Row(FieldInfo field, TuneAttribute info)
    {
        public readonly FieldInfo Field = field;
        public readonly TuneAttribute Info = info;
        public double Written = Convert.ToDouble(field.GetValue(null)); // số đang nằm trong mã nguồn
        public Label Name = null!;
        public TrackBar Bar = null!;
        public NumericUpDown Box = null!;
        public double Value
        {
            get => Convert.ToDouble(Field.GetValue(null));
            set => Field.SetValue(null, Convert.ChangeType(Math.Round(value, 4), Field.FieldType));
        }
        public bool Changed => Math.Abs(Value - Written) > 1e-4;
    }

    // Số sau không được nhỏ hơn số trước cộng thêm chừng này, không thì động tác bị đứt đoạn.
    static readonly (string Before, string After, double Gap)[] Order =
    [
        (nameof(Config.NewbornSize), nameof(Config.AdultSize), 0), (nameof(Config.SecondAt), nameof(Config.ThirdAt), 0),
        (nameof(Config.ContactAt), nameof(Config.RiseAt), 0), (nameof(Config.ContactAt), nameof(Config.SwallowAt), 0.5), (nameof(Config.SwallowAt), nameof(Config.BiteTime), 0.4),
    ];

    readonly Keeper _keeper;
    readonly List<Row> _rows = [];
    readonly Label _say;
    readonly Button _write, _send;
    readonly TrackBar? _age; // chỉ bảng của app mới có rắn thử
    readonly Panel _list;
    readonly Label? _ageName;
    readonly bool _server;
    readonly float _k;
    bool _filling;

    int Px(float x) => (int)MathF.Round(x * _k);

    public TuneWindow(Keeper keeper, Icon icon, bool server)
    {
        (_keeper, _server) = (keeper, server);
        _k = DeviceDpi / 96f;
        AutoScaleMode = AutoScaleMode.None;
        Icon = icon;
        Text = server ? "Bảng chỉnh số · Máy chủ" : "Bảng chỉnh số · App";
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen!.WorkingArea;
        ClientSize = new Size(Px(470), Math.Min(Px(server ? 560 : 860), area.Height - Px(60)));
        Location = new Point(area.Left + Px(server ? 500 : 12), area.Top + Px(12));

        var foot = new Panel { Dock = DockStyle.Bottom, Height = Px(server ? 106 : 170), BackColor = Color.FromArgb(244, 246, 242) };
        var list = _list = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        Controls.Add(list);
        Controls.Add(foot);

        int y = Px(8);
        string group = "";
        var bold = new Font(Font, FontStyle.Bold);
        foreach (var field in typeof(Config).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetCustomAttribute<TuneAttribute>() is not { } info || Numbers.OnServer(field.Name) != server) continue;
            if (info.Group != group)
            {
                group = info.Group;
                list.Controls.Add(new Label { Text = group, Font = bold, ForeColor = Color.FromArgb(60, 140, 80), Bounds = new Rectangle(Px(12), y + Px(4), Px(420), Px(20)) });
                y += Px(28);
            }
            var row = new Row(field, info);
            row.Name = new Label { Text = info.Name, TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(Px(12), y, Px(190), Px(24)) };
            row.Bar = new TrackBar
            {
                AutoSize = false, TickStyle = TickStyle.None, Bounds = new Rectangle(Px(202), y, Px(166), Px(24)), AccessibleName = info.Name,
                Minimum = 0, Maximum = (int)Math.Round((info.Max - info.Min) / info.Step),
            };
            row.Box = new NumericUpDown
            {
                Bounds = new Rectangle(Px(372), y, Px(70), Px(24)), TextAlign = HorizontalAlignment.Right, AccessibleName = info.Name + " (số)",
                DecimalPlaces = info.Step >= 1 ? 0 : 2, Increment = (decimal)info.Step, Minimum = (decimal)info.Min, Maximum = (decimal)info.Max,
            };
            row.Bar.ValueChanged += (_, _) => Take(row, info.Min + row.Bar.Value * info.Step);
            row.Box.ValueChanged += (_, _) => Take(row, (double)row.Box.Value);
            row.Bar.MouseWheel += Roll;
            row.Box.MouseWheel += Roll;
            list.Controls.AddRange([row.Name, row.Bar, row.Box]);
            _rows.Add(row);
            y += Px(27);
        }
        list.Controls.Add(new Label { Bounds = new Rectangle(0, y, 1, Px(8)) });

        if (!server)
        {
            _ageName = new Label { TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(Px(12), Px(8), Px(190), Px(24)) };
            _age = new TrackBar { AutoSize = false, TickStyle = TickStyle.None, Minimum = 10, Maximum = 160, Bounds = new Rectangle(Px(202), Px(8), Px(240), Px(24)), AccessibleName = "Rắn thử dài mấy mét" };
            _age.ValueChanged += (_, _) => { if (!_filling) { if (_keeper.Nibbler is { } pet) pet.Trial = (_age.Value - 10) / 150.0 * Config.SquirrelOldAt; else _keeper.Chosen.Mature(_age.Value / 10.0); ShowAge(); } };
            _age.MouseWheel += Roll;
            foot.Controls.AddRange([_ageName, _age]);
        }

        int x = Px(12);
        Button Add(string text, int width, int top, Action act)
        {
            var b = new Button { Text = text, Bounds = new Rectangle(x, Px(top), Px(width), Px(28)), FlatStyle = FlatStyle.System };
            b.Click += (_, _) => act();
            foot.Controls.Add(b);
            x += Px(width + 6);
            return b;
        }
        int top = server ? 8 : 72;
        if (!server)
        {
            foreach (var (name, size) in new[] { ("Ăn icon nhỏ", 32), ("Ăn icon vừa", 48), ("Ăn icon to", 96) }) Add(name, 100, 38, () => Taste(size));
            Add("Tiêu hết ngay", 106, 38, () => { _keeper.Chosen.Snake.Digest(100000); _keeper.Nibbler?.Squirrel.Digest(100000); Say("Bụng đã rỗng."); });
            x = Px(12);
        }
        Add("Về số trong mã nguồn", 160, top, Undo);
        _write = Add("Ghi vào mã nguồn", 160, top, () => Write());
        if (!server) Add("Lột da ngay", 106, top, () => { _keeper.Chosen.ShedNow(); Say("Da đục dần trong 4 giây, rồi nó xuống sàn lột."); });
        x = Px(12);
        _send = Add(server ? "Đưa lên máy chủ" : "Gửi cho người chơi", 326, top + 34, Send);
        if (!server) Add("Khoá sóc lại", 106, top + 34, () => { _keeper.LockSquirrel(); Fill(); Say($"Đã khoá sóc. Kéo thanh \"Rắn thử dài\" tới {Growth.Written(_keeper.SquirrelGoal)} là nó mở ra."); });
        _say = new Label
        {
            Bounds = new Rectangle(Px(12), Px(top + 68), Px(446), Px(24)), ForeColor = Color.FromArgb(112, 122, 110),
            Text = server ? "Kéo là sân thử đổi ngay. Sân thật chỉ đổi khi bấm nút ở trên." : "Kéo là đổi ngay. Rắn ở đây là rắn thử, không đụng tới rắn bạn đang nuôi.",
        };
        foot.Controls.Add(_say);
        Fill();
        if (!server) return;
        _tell.Tick += (_, _) => TellArena();
        _tell.Start();
        FormClosed += (_, _) => _tell.Dispose();
    }

    readonly System.Windows.Forms.Timer _tell = new() { Interval = 300 };
    Dictionary<string, double> _told = [];
    long _toldAt;
    bool _telling;

    /// <summary>Báo luật đấu trường đang kéo cho máy chủ thử. Đang ở trong sân thì lâu lâu báo lại, phòng khi máy chủ vừa mở lại.</summary>
    async void TellArena()
    {
        var now = _rows.ToDictionary(r => r.Field.Name, r => r.Value);
        bool moved = _told.Count > 0 && now.Any(n => _told[n.Key] != n.Value), stale = Environment.TickCount64 - _toldAt > 3000;
        if (_telling || !moved && !(stale && (_told.Count == 0 || _keeper.InArena))) return;
        _telling = true;
        var (_, error) = await Cloud.Ask<object>(HttpMethod.Post, "/arena/rules", now);
        _telling = false;
        if (IsDisposed) return;
        (_told, _toldAt) = (now, Environment.TickCount64);
        if (moved) Say(error == null ? "Sân thử đã đổi theo." : "Máy chủ thử chưa mở, nên luật đấu trường chưa đổi được.");
    }

    void Say(string text) => _say.Text = text;

    /// <summary>Lăn chuột ở đâu cũng là cuộn bảng, không bao giờ đổi số.</summary>
    void Roll(object? sender, MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs { Handled: false } mine) mine.Handled = true;
        else return;
        _list.AutoScrollPosition = new Point(0, -_list.AutoScrollPosition.Y - Px(e.Delta));
    }

    protected override void OnMouseWheel(MouseEventArgs e) // lăn ở phần nút bấm bên dưới
    {
        base.OnMouseWheel(e);
        Roll(this, e);
    }

    void Taste(int size) => Say((_keeper.Nibbler?.Taste(size) ?? _keeper.Chosen.Taste(size)) ? "Đang ăn icon giả, icon ngoài desktop không bị đụng tới." : "Đang ăn dở hoặc no rồi. Bấm \"Tiêu hết ngay\" rồi thử lại.");

    void Take(Row row, double value)
    {
        if (_filling) return;
        row.Value = Math.Clamp(value, row.Info.Min, row.Info.Max);
        if (!_server) KeepOrder(row.Field.Name);
        if (Numbers.Fixed.Contains(row.Field.Name)) _keeper.Chosen.Refit();
        _keeper.Wake();
        Fill();
    }

    /// <summary>Số vừa kéo được giữ nguyên, các số liên quan nhích theo cho đúng thứ tự.</summary>
    void KeepOrder(string moved)
    {
        Row Of(string name) => _rows.First(r => r.Field.Name == name);
        for (int i = Order.Length - 1; i >= 0; i--) // lùi: số sau bị kéo xuống thì đẩy số trước xuống theo
        {
            var (a, b) = (Of(Order[i].Before), Of(Order[i].After));
            if (b.Value >= a.Value + Order[i].Gap - 1e-6 || a.Field.Name == moved) continue;
            a.Value = Math.Max(a.Info.Min, b.Value - Order[i].Gap);
        }
        foreach (var (before, after, gap) in Order) // tiến: còn thiếu thì đẩy số sau lên
        {
            var (a, b) = (Of(before), Of(after));
            if (b.Value < a.Value + gap - 1e-6) b.Value = Math.Min(b.Info.Max, a.Value + gap);
        }
    }

    /// <summary>Đưa số đang dùng lên các thanh kéo; số khác với mã nguồn thì tô cam.</summary>
    void Fill()
    {
        _filling = true;
        foreach (var r in _rows)
        {
            r.Bar.Value = Math.Clamp((int)Math.Round((r.Value - r.Info.Min) / r.Info.Step), 0, r.Bar.Maximum);
            r.Box.Value = Math.Clamp((decimal)r.Value, r.Box.Minimum, r.Box.Maximum);
            r.Name.ForeColor = r.Changed ? Color.FromArgb(214, 110, 20) : Color.FromArgb(38, 48, 38);
        }
        int changed = _rows.Count(r => r.Changed);
        _write.Enabled = changed > 0;
        _write.Text = changed > 0 ? $"Ghi {changed} số vào mã" : "Ghi vào mã nguồn";
        _filling = false;
        ShowAge();
    }

    void ShowAge()
    {
        if (_age == null || _ageName == null) return;
        _filling = true;
        if (_keeper.Nibbler is { } pet)
        {
            double hours = pet.Trial ?? pet.State.Grown;
            _age.Value = 10 + (int)Math.Round(150 * SquirrelState.AgeAt(hours));
            _ageName.Text = $"Xem thử sóc nuôi {hours:0} giờ";
            _filling = false;
            return;
        }
        double metres = Growth.LengthAt(_keeper.Chosen.State.Grown);
        _age.Value = Math.Clamp((int)Math.Round(metres * 10), _age.Minimum, _age.Maximum);
        _ageName.Text = $"Rắn thử dài {Growth.Written(metres)}";
        _filling = false;
    }

    void Undo()
    {
        foreach (var r in _rows) r.Value = r.Written;
        if (!_server) _keeper.Chosen.Refit();
        if (!_server && _keeper.Nibbler is { } pet) pet.Trial = null;
        Fill();
        Say("Đã về các số trong mã nguồn.");
    }

    static string Source => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Config").Value!;

    bool Write()
    {
        try
        {
            string text = File.ReadAllText(Source);
            var changed = _rows.Where(r => r.Changed).ToList();
            foreach (var r in changed)
            {
                var line = new Regex($@"(\b{r.Field.Name}\s*=\s*)[-\d.]+f?(\s*;)");
                if (line.Count(text) != 1) { Say($"Không thấy dòng {r.Field.Name} trong Config.cs, chưa ghi gì."); return false; }
                string number = r.Value.ToString("0.####", CultureInfo.InvariantCulture) + (r.Field.FieldType == typeof(float) ? "f" : "");
                text = line.Replace(text, m => m.Groups[1].Value + number + m.Groups[2].Value);
            }
            File.WriteAllText(Source, text);
            foreach (var r in changed) r.Written = r.Value;
            Fill();
            Say($"Đã ghi {changed.Count} số vào src\\Config.cs. Bấm \"{_send.Text}\" để ai cũng có.");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say("Không ghi được: " + e.Message); return false; }
    }

    /// <summary>Sắp thoát mà còn số chưa ghi thì hỏi trước khi bỏ.</summary>
    public void AskToKeep()
    {
        if (_rows.Any(r => r.Changed) && MessageBox.Show((_server ? "Bảng máy chủ có" : "Bảng app có") + " số đã đổi mà chưa ghi vào mã nguồn. Ghi lại luôn không?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Write();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } // mở lại ở menu của icon khay
        base.OnFormClosing(e);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        ShowAge();
    }
}

sealed partial class Keeper
{
    TuneWindow? _tuner, _judge; // số của app, và luật đấu trường ở máy chủ
    /// <summary>Con sóc, nếu nó đang ở ngoài màn hình.</summary>
    public SquirrelWindow? Nibbler => _nest.Shown == Kind.Squirrel ? _squirrel : null;

    /// <summary>Khoá con sóc lại để thử lúc mở khoá; sóc đang nuôi thì còn nguyên.</summary>
    public void LockSquirrel()
    {
        if (_nest.Shown == Kind.Squirrel) Swap(1);
        (_nest.SquirrelOpen, _nest.SquirrelFrom) = (false, null);
        if (SnakeLength >= Config.SquirrelUnlock) _nest.StartFrom(_nest.Get(0)); // rắn thử đã quá mốc thì coi như người chơi cũ
        Save();
        _panel?.Reload();
    }

    void ShowTuner(bool server)
    {
        ref var window = ref server ? ref _judge : ref _tuner;
        if (window == null) _front.Watch(window = new TuneWindow(this, _icon, server));
        BringUp(window);
    }

    void CloseTuners()
    {
        foreach (var window in new[] { _tuner, _judge })
        {
            window?.AskToKeep();
            window?.Dispose();
        }
    }
}

sealed unsafe partial class SquirrelWindow
{
    /// <summary>Như của con rắn: một icon vẽ tạm, không tính là một bữa.</summary>
    public bool Taste(float size)
    {
        if (!Squirrel.Feed(Squirrel.Out(new(70, 60)), size)) return false;
        (_icon, _bitten, _swallowed) = (size, 0, true);
        _painter.Food?.Dispose();
        _painter.Food = PetWindow.Sample();
        _keeper.Wake();
        return true;
    }
}

sealed partial class PetWindow
{
    /// <summary>Cho ăn một icon vẽ tạm. Không giấu icon nào ngoài desktop, cũng không tính là một bữa.</summary>
    public bool Taste(float size)
    {
        if (!Snake.Feed(Snake.Nodes[6], size)) return false;
        _painter.Food?.Dispose();
        _painter.Food = Sample();
        _swallowed = true;
        _keeper.Wake();
        return true;
    }

    public static Bitmap Sample()
    {
        var picture = new Bitmap(128, 128);
        using var g = Graphics.FromImage(picture);
        g.FillRectangle(Brushes.White, 20, 6, 88, 116);
        g.DrawRectangle(Pens.Gray, 20, 6, 88, 116);
        for (int i = 0; i < 6; i++) g.FillRectangle(Brushes.SteelBlue, 34, 24 + i * 15, 60, 6);
        return picture;
    }

    /// <summary>Cho con vật dài chừng này mét.</summary>
    public void Mature(double metres)
    {
        (State.Meals, State.Bonus, State.Arena) = (0, 0, 0);
        State.Hours = Growth.HoursTo(metres);
        Refit();
    }

    /// <summary>Đổi cỡ ngay cho dễ so; bình thường thì nó lớn từ từ và không bao giờ bé lại.</summary>
    public void Refit()
    {
        Snake.Grow(State.Size, (float)Growth.Maturity(State.Grown));
        if (Math.Abs(State.Size / Snake.Size - 1) > 0.01f) Snake.Resize(State.Size);
        _keeper.Wake();
    }
}

public sealed partial class Snake
{
    public float Size => _length;

    public void Resize(float size)
    {
        var at = _pos[0];
        SetSize(size);
        Drop(at - new Vector2(0, 40 * _scale));
    }
}
#endif
