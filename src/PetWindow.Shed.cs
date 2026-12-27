namespace SnakePet;

/// <summary>Khi nào thì lột da, và giữ lớp da cũ còn nằm trên màn hình.</summary>
sealed unsafe partial class PetWindow
{
    HuskWindow? _husk;
    bool _shedNow; // bấm thử trong bảng chỉnh số

    /// <summary>Da đục dần khi sắp tới mốc; đục hẳn rồi và có người đang nhìn thì mới lột.</summary>
    void Ripen(float dt)
    {
        Snake.Fresh = Math.Max(0, Snake.Fresh - (Snake.Molt == Molt.None ? dt / 900 : 0));
        if (Snake.Molt is Molt.Rub or Molt.Out) return;
        double grown = Growth.Maturity(State.Grown);
        State.ShedAt = Math.Min(State.ShedAt, grown);
        float ripe = (float)((grown - State.ShedAt) * 100 / Config.ShedEvery), want = _shedNow ? 1 : Math.Clamp((ripe - 0.9f) / 0.1f, 0, 1);
        Snake.Cloud += Math.Clamp(want - Snake.Cloud, -dt / 5, dt / (_shedNow ? 4 : Math.Max(1, Config.ShedCloudy)));
        if (Snake.Cloud >= 0.999f && Snake.Molt == Molt.None && _keeper.Watched) Snake.Shed();
    }

    /// <summary>Còn phải lớn thêm mấy phần trăm nữa mới lột da.</summary>
    public float ShedIn => (float)Math.Max(0, Config.ShedEvery - (Growth.Maturity(State.Grown) - Math.Min(State.ShedAt, Growth.Maturity(State.Grown))) * 100);

    /// <summary>Theo dõi con rắn đang chui ra; gọi sau mỗi bước mô phỏng.</summary>
    void Peel()
    {
        if (Snake.TakeHusk() is { } cast)
        {
            _shedNow = false;
            State.Shed();
            DropHusk();
            _husk = new HuskWindow(cast, _painter);
            _husk.FormClosed += (sender, _) => { if (sender == _husk) _husk = null; };
            Snake.Cloud = 0;
            _husk.Show();
            StayInLayer();
            _keeper.Shed(this);
        }
        if (_husk == null) return;
        if (Snake.Torn) _husk.Tear();
        if (Snake.Molt == Molt.Out || _under) return;
        _under = true;
        _husk.Empty();
        StayInLayer();
    }
    bool _under; // con rắn đã ra ngoài, lớp da nằm dưới nó

    void DropHusk()
    {
        _husk?.Close();
        (_husk, _under) = (null, false);
    }

    /// <summary>Cửa sổ khác cũng có thể tự chen lên trên hay xuống dưới, nên thỉnh thoảng phải đứng lại đúng lớp.</summary>
    public void StayInLayer()
    {
        if (_husk is not { IsDisposed: false } husk) { Layer(_hwnd, _behind); return; }
        // Còn chui ra thì lớp da phủ lên con rắn, ra rồi thì con rắn đi đè lên lớp da.
        var (over, below) = _under ? (_hwnd, husk.Handle) : (husk.Handle, _hwnd);
        Layer(over, _behind);
        Native.SetWindowPos(below, over, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (_husk is { IsDisposed: false } husk) husk.Visible = Visible;
    }

#if TUNE
    public void ShedNow()
    {
        _shedNow = true;
        _keeper.Wake();
    }
#endif
}
