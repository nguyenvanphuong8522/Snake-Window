using System.Numerics;

namespace SnakePet;

/// <summary>Các chặng của một lần lột da: chưa có gì, đang tìm chỗ nằm, đang cọ mõm, đang trườn ra khỏi da cũ.</summary>
public enum Molt { None, Seek, Rub, Out }

/// <summary>
/// Lột da như rắn thật: xuống sàn, cọ mõm cho da rách ra ở môi, rồi trườn thẳng ra trước. Thân luôn đi đúng theo vệt bò,
/// nên chỉ cần để lại một bản sao dáng nằm lúc đó làm lớp da cũ là con rắn tự chui ra khỏi nó.
/// </summary>
public sealed partial class Snake
{
    float _rub, _seek;  // đã cọ bao lâu; đã tìm chỗ nằm bao lâu
    double _outFrom;    // đầu ở quãng đường nào lúc bắt đầu trườn ra
    Snake? _husk;
    Vector2[]? _lay, _up; // chỉ lớp da cũ mới có: dáng lúc còn căng, và hướng rời khỏi mặt nằm của từng đốt

    public Molt Molt { get; private set; }
    /// <summary>Da đục tới đâu trước khi lột, 0..1.</summary>
    public float Cloud { get; set; }
    /// <summary>Da mới thay còn tươi tới đâu, 0..1.</summary>
    public float Fresh { get; set; }
    /// <summary>Mõm đã chọc thủng lớp da cũ.</summary>
    public bool Torn => Molt == Molt.Out && _head - _outFrom > 0.4 * HeadRadius;

    /// <summary>Tới lúc lột rồi: tìm chỗ nằm duỗi trên sàn rồi bắt đầu.</summary>
    public void Shed()
    {
        if (Molt != Molt.None) return;
        Molt = Molt.Seek;
        _seek = 0;
    }

    /// <summary>Lớp da vừa tách ra, chỉ trả về một lần.</summary>
    public Snake? TakeHusk() => Interlocked.Exchange(ref _husk, null);

    void Molting(float dt, World world)
    {
        if (Molt == Molt.None) return;
        if (Mode != Mode.Crawling)
        {
            // Bị nhấc lên giữa chừng: đã bắt đầu chui ra thì tuột luôn khỏi da cũ, chưa thì lát nữa làm lại.
            Molt = Molt == Molt.Out ? Molt.None : Molt.Seek;
            return;
        }
        switch (Molt)
        {
            case Molt.Seek:
                _seek += dt;
                if (!CanShed(world)) break;
                Molt = Molt.Rub;
                _rub = _pause = _crouch = 0;
                break;
            case Molt.Rub:
                if (!CanShed(world)) { Molt = Molt.Seek; break; }
                _rub += dt;
                if (_rub < Config.ShedRub) break;
                _husk = Cast(world);
                _outFrom = _head;
                Molt = Molt.Out;
                break;
            case Molt.Out:
                Cloud = 0;
                Fresh = Math.Min(1, Fresh + dt / 1.5f);
                if (_coiling || _head - _outFrom > (Count - 1) * _spacing + 3 * HeadRadius) (Molt, _seek) = (Molt.None, 0);
                break;
        }
    }

    /// <summary>Cả thân nằm duỗi trên sàn. Tìm mãi không được, vì con vật dài gần bằng màn hình, thì vắt lên tường cũng được; con dài nữa thì đè lên thân mình cũng được.</summary>
    bool CanShed(World world)
    {
        if (_anchored < Count || _bridging || _tight || _coiling || _home || Digesting || Dizzy || Begging || Dodging) return false;
        int to = Math.Clamp((int)Math.Ceiling((_head - _trailBase) / TrailStep), 0, _trail.Count - 1), from = Math.Max(0, (int)((_head - (Count - 1) * _spacing - _trailBase) / TrailStep));
        for (int k = from; k <= to; k++)
        {
            var a = _trail[k];
            if (a.Owner >= 0 || Over(k) != 0 && _seek < 90 || a.Normal == default || a.Normal.Y > 0.5f && _seek < 90 || a.Normal.Y > -0.99f && _seek < 45) return false;
        }
        return true;
    }

    /// <summary>Đang cọ: đầu ngóc lên hạ xuống và co ra đằng trước, cổ đi theo; gần xong thì nằm yên để dáng khớp với lớp da để lại.</summary>
    void Nuzzle()
    {
        float strength = Smooth(_rub / 0.4f) * Smooth((Config.ShedRub - 0.35f - _rub) / 0.4f);
        float nod = strength * (0.5f - 0.5f * MathF.Cos(_rub * 7)) * 1.5f * _radius, draw = strength * (0.5f - 0.5f * MathF.Cos(_rub * 14)) * 0.9f * _radius;
        for (int i = 0; i < 9; i++)
        {
            float front = 1 - i / 9f;
            _along[i] += draw * front;
            _rise[i] += nod * front * front;
        }
    }

    Snake Cast(World world)
    {
        var husk = new Snake(_scale, default, Skin, _length, 0) { Age = Age, Mode = Mode.Crawling, _lay = new Vector2[Count], _up = new Vector2[Count] };
        for (int i = 0; i < Count; i++)
        {
            husk._pos[i] = husk._lay[i] = _pos[i];
            husk._up[i] = AnchorAt(_head - _along[i]).Normal;
            husk._roll[i] = _roll[i];
        }
        return husk;
    }

    /// <summary>Lớp da rỗng xẹp xuống sát mặt nằm; t từ 0 tới 1.</summary>
    public void Slump(float t)
    {
        if (_lay == null || _up == null) return;
        float full = 6.5f * BodyScale;
        _radius = full;
        for (int i = 0; i < Count; i++) _pos[i] = _lay[i] - _up[i] * (RadiusAt(i) * 0.34f * t);
        _radius = full * (1 - 0.34f * t);
    }

    /// <summary>Sàn đổi chỗ, chẳng hạn vì thanh taskbar ẩn hiện, thì lớp da nằm trên đó đi theo.</summary>
    public void Shift(Vector2 by)
    {
        for (int i = 0; i < Count; i++)
        {
            _pos[i] += by;
            if (_lay != null) _lay[i] += by;
        }
    }
}
