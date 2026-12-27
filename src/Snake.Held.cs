using System.Numerics;

namespace SnakePet;

/// <summary>
/// Lúc bị nắm: thân nặng nên trễ theo tay, có xương và cơ nên chỉ uốn thành vòng cung,
/// và không buông xuôi: phần trước ngóc lên nhìn quanh, thân uốn sóng, đuôi quờ tìm chỗ bám.
/// </summary>
public sealed partial class Snake
{
    Vector2 _grip, _gripSpeed; // vận tốc của chỗ đang nắm: ngay lúc này, và đã làm mượt
    float _firm;               // thân đang gồng tới đâu, 0..1; vừa tóm thì gồng dần lên, thả ra thì mềm dần đi
    float _power;              // cơ đang có sức tới đâu, 0..1: choáng hoặc bị vung nhanh thì buông lỏng
    float _panic;              // đang quẫy mạnh cỡ nào, 0..1; giữ yên thì dịu dần, bị lắc thì quẫy lại
    float _writhe, _peer;      // nhịp uốn của thân, và nhịp ngó nghiêng của cái đầu
    int _facing;               // phần trước đang vươn về phía nào
    float _blocked;            // đầu đã tì vào mép màn hình bao lâu

    /// <summary>To thì ì: sức nặng mà tay cảm thấy, 1 là con cỡ 1.</summary>
    float Weight => Config.HeldWeight * MathF.Pow(_size, 0.35f) * (1 + 0.25f * _heavy);

    void Seize()
    {
        _grip = _gripSpeed = default;
        _firm = _power = 0;
        _panic = 1;
        _facing = 0;
        _blocked = 0;
    }

    /// <summary>Tay kéo chỗ đang nắm qua một cái lò xo: con càng nặng càng trễ và càng trĩu xuống dưới ngón tay.</summary>
    void Heave(float h, World world)
    {
        ref var at = ref _pos[_heldNode];
        var was = at;
        float pull = Math.Min(90, 28 / Math.Max(0.1f, Weight));
        var to = _hand + new Vector2(0, Math.Min(0.5f * _gravity / (pull * pull), 1.2f * _radius));
        _grip += ((to - at) * pull * pull - _grip * 1.6f * pull) * h;
        float max = 6000 * _scale;
        if (_grip.Length() > max) _grip *= max / _grip.Length();
        at += _grip * h;
        world.Confine(ref at, RadiusAt(_heldNode));
        _grip = (at - was) / h;
        _gripSpeed += (_grip - _gripSpeed) * (1 - MathF.Exp(-h / 0.04f));
    }

    /// <summary>Lực của cơ, tính vào vận tốc trước khi các đốt di chuyển.</summary>
    void Strain(float h, World world)
    {
        float rush = _gripSpeed.Length() / _scale;
        float able = Dizzy ? 0 : 1 - 0.85f * Smooth((rush - 350) / 900);
        _power += (able - _power) * (1 - MathF.Exp(-h / (able > _power ? 0.35f : 0.1f)));
        _firm = Math.Min(1, _firm + h / 0.35f);
        float calm = Asleep || _home ? 0.06f : 0.18f;
        _panic = rush > 500 ? Math.Min(1, _panic + h / 0.4f) : calm + (_panic - calm) * MathF.Exp(-h / Math.Max(0.1f, Config.HeldCalm));
        float slow = MathF.Pow(_size, -0.35f); // to thì cử động chậm rãi hơn
        _writhe += h * MathF.Tau * (0.14f + 0.6f * _panic) * slow;
        _peer += h * (0.35f + 0.9f * _panic) * slow;

        // Thịt và da hãm bớt: các đốt cạnh nhau không văng khác nhau nhiều, thân đung đưa vài nhịp rồi tắt.
        float share = Math.Min(0.45f, 60 * h * Config.HeldFirm);
        Vector2 before = _vel[0];
        for (int i = 0; i < Count; i++)
        {
            var own = _vel[i];
            var near = i == 0 ? _vel[1] : i == Count - 1 ? before : (before + _vel[i + 1]) * 0.5f;
            if (!Pinned(i)) _vel[i] += (near - own) * share;
            before = own;
        }

        Rear(h, world);
    }

    /// <summary>Phần trước ngóc lên, cong hình chữ S, đầu nhìn quanh. Sức có hạn nên vẫn lún và trễ theo sức nặng của chính nó.</summary>
    void Rear(float h, World world)
    {
        int root = Math.Min(_heldNode, (int)(15 - 3.5f * Math.Clamp(_size - 1, 0, 1.6f)));
        if (root < 5) return;
        var down = _pos[root + 2 < Count ? root + 2 : root] - _pos[root];
        float side = _pos[0].X - _pos[root].X;
        if (_facing == 0) _facing = side < 0 ? -1 : 1;
        else if (side * _facing < -2.5f * _spacing) _facing = -_facing; // thân bị hất hẳn sang bên kia thì vươn luôn về bên đó
        // Đụng mép màn hình thì quay sang phía kia.
        Vector2 ahead = _pos[0] + new Vector2(_facing * 1.5f * _radius, 0), free = ahead;
        world.Confine(ref ahead, RadiusAt(0));
        _blocked = ahead.X != free.X ? _blocked + h : 0;
        if (_blocked > 0.6f) (_facing, _blocked) = (-_facing, -1.5f);

        float power = _power * _firm * Math.Min(1, 1.6f * Config.HeldSquirm), wave = (0.3f + 0.7f * _panic) * Config.HeldSquirm; // quẫy ít thì vẫn đủ sức ngóc đầu
        // Góc tính theo phía đang vươn: 0 là nằm ngang, dương là ngóc lên.
        float from = MathF.Atan2(down.Y, -down.X * _facing);
        if (from < -MathF.PI / 2) from += MathF.Tau; // gốc đang chúc ngược thì vòng lên từ phía ngoài
        from = Math.Clamp(from, -1.4f, 1.2f);
        float gaze = 0.3f + Math.Min(1.2f, Config.HeldSquirm) * (0.4f * MathF.Sin(_peer) + 0.25f * MathF.Sin(_peer * 0.43f + 1));
        var at = _pos[root];
        float pull = 11, most = 1.7f * _gravity;
        var load = Vector2.Zero;
        for (int i = root - 1; i >= 0; i--)
        {
            float u = (root - i) / (float)root;
            float angle = from + (gaze - from) * Smooth(u * 1.25f) + 0.75f * wave * MathF.Sin(u * 5.2f - _writhe * 0.8f) * Smooth(u * 2) * (1 - 0.5f * u);
            var (sin, cos) = MathF.SinCos(angle);
            at += new Vector2(cos * _facing, -sin) * _spacing;
            var force = (at - _pos[i]) * pull * pull - (_vel[i] - _vel[root]) * 1.5f * pull;
            force.Y -= _gravity;
            float size = force.Length();
            if (size > most) force *= most / size;
            _vel[i] += force * power * h;
            load += force * power * h;
        }
        // Không có gì đỡ cái đầu ngoài chính thân nó: phần thân phía sau phải gánh, nên trĩu xuống.
        int bear = Math.Min(6, Count - root);
        for (int i = root; i < root + bear; i++) if (!Pinned(i)) _vel[i] -= load / bear;
    }

    /// <summary>
    /// Xương và cơ: mỗi khúc bị kéo về độ cong mà nó muốn. Khúc dài lo cho cả thân uốn thành vòng cung rộng, khúc ngắn lo cho khỏi gãy góc.
    /// </summary>
    void Flex(float h)
    {
        float firm = _firm * Config.HeldFirm;
        if (firm <= 0) return;
        float wave = _power * Config.HeldSquirm * (0.2f + 0.8f * _panic), curl = _power * Config.HeldSquirm * (0.6f + 0.5f * MathF.Sin(_writhe * 0.31f));
        for (int span = 5; span >= 2; span -= span == 5 ? 2 : 1)
        {
            float hold = Math.Min(0.4f, firm * (span == 5 ? 0.09f : 0.12f) / MathF.Max(1, _size) * (h * 240) * (h * 240)), reach = span * _spacing;
            for (int i = span; i < Count - span; i++)
            {
                Vector2 a = _pos[i - span], b = _pos[i + span], line = b - a;
                float len = line.Length();
                if (len < 0.2f * reach) continue; // đang gập đôi thì chưa rõ phía nào
                float bend = 0.2f * wave * MathF.Sin(_writhe - i * 0.4f) * Math.Min(1, Math.Abs(i - _heldNode) / 5f)
                    + 0.3f * curl * Smooth((i - 28) / 10f) * MathF.Sin(_writhe * 0.4f + 1); // chót đuôi cuộn lại rồi lại duỗi ra
                var want = (a + b) * 0.5f + new Vector2(-line.Y, line.X) * (bend / _spacing * reach * reach * 0.5f / len);
                var fix = (want - _pos[i]) * hold;
                float most = 0.25f * _spacing, size = fix.Length();
                if (size > most) fix *= most / size;
                if (!Pinned(i)) _pos[i] += fix * 0.5f;
                if (!Pinned(i - span)) _pos[i - span] -= fix * 0.25f;
                if (!Pinned(i + span)) _pos[i + span] -= fix * 0.25f;
            }
        }
    }
}
