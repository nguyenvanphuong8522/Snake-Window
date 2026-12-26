using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>
/// Tiếng "xì" khi rắn thè lưỡi, tự tạo trong bộ nhớ nên không cần kèm file âm thanh nào.
/// Rắn thật xì bằng cách đẩy một hơi dài qua khe thanh quản: gần như tiếng gió trắng, không có nốt, không rung đều,
/// hơi mạnh lên thì tiếng cũng sáng lên, và luồng hơi lúc nào cũng chập chờn một chút.
/// </summary>
static unsafe class Hiss
{
    const int Rate = 44100, Header = 44, Variants = 4; // vài tiếng hơi khác nhau, nghe đỡ lặp
    static readonly byte[]?[] _made = new byte[Variants][];
    static (int Kind, float Loud) _for = (-1, -1);
    static int _turn;
    static long _until; // tiếng trước kêu tới lúc nào

    /// <summary>Một kiểu xì. Thời gian tính bằng giây, tần số bằng Hz.</summary>
    readonly record struct Voice(float Lasts, float Rise, float Fall, float Floor, float Throat, float Mouth, float Edge, float Inhale);
    static readonly Voice[] Voices =
    [
        new(1.05f, 0.16f, 0.55f, 1500, 3000, 6800, 0.9f, 0),  // hơi dài, êm
        new(0.8f, 0.05f, 0.22f, 2400, 4600, 8200, 1.5f, 0),   // gắt, kiểu hổ mang doạ
        new(0.85f, 0.12f, 0.4f, 900, 2100, 5200, 0.55f, 0.5f), // trầm, kiểu trăn: thở ra rồi hít vào khẽ
    ];

    public static void Play()
    {
        var want = (Config.HissKind, Config.HissVolume);
        if (_for != want)
        {
            Stop(); // Windows có thể đang đọc dở mảng cũ
            _for = want;
            Array.Clear(_made);
        }
        if (_for.Loud <= 0 || Environment.TickCount64 < _until) return; // cắt ngang tiếng trước sẽ nghe "bịp"
        _turn = (_turn + 1) % Variants;
        const uint Async = 0x1, NoDefault = 0x2, Memory = 0x4;
        var sound = _made[_turn] ??= Make(_for.Kind, _turn, _for.Loud);
        _until = Environment.TickCount64 + (sound.Length - Header) * 1000L / (Rate * 2);
        PlaySound(Marshal.UnsafeAddrOfPinnedArrayElement(sound, 0), 0, Async | NoDefault | Memory);
    }

    public static void Stop()
    {
        _until = 0;
        PlaySound(0, 0, 0);
    }

    // ------------------------------------------------------------------ giữ loa mở

    static readonly object _door = new();
    static bool _want;
    static nint _open;
    static WAVEHDR* _hush;

    /// <summary>
    /// Giữ sẵn đường tiếng ra loa. Nếu để Windows đóng mở nó sau từng tiếng xì, nhiều loa laptop kêu "bịp" một cái lúc bị ngắt.
    /// Đường tiếng đang mở thì máy không tự ngủ được, nên chỉ giữ khi có người dùng máy.
    /// </summary>
    public static void Hold(bool on)
    {
        if (_want == on) return;
        _want = on;
        ThreadPool.QueueUserWorkItem(_ => Settle()); // mở loa có thể mất vài chục mili giây, đừng bắt con rắn khựng lại chờ
    }

    static void Settle()
    {
        lock (_door)
        {
            if (_want == (_open != 0)) return;
            if (!_want)
            {
                waveOutReset(_open);
                waveOutUnprepareHeader(_open, _hush, sizeof(WAVEHDR));
                waveOutClose(_open);
                _open = 0;
                return;
            }
            var format = new WAVEFORMATEX { Tag = 1, Channels = 1, Rate = Rate, BytesPerSecond = Rate * 2, Align = 2, Bits = 16 };
            if (waveOutOpen(out nint device, uint.MaxValue, &format, 0, 0, 0) != 0) { _want = false; return; } // máy không có loa: lát nữa thử lại
            if (_hush == null)
            {
                // Một giây gần như im lặng, phát lặp mãi. Không để im hẳn vì có loa thấy toàn số 0 thì tự ngắt; mức này tai không nghe được.
                var hush = GC.AllocateArray<short>(Rate, pinned: true);
                var dice = new Random(5);
                for (int i = 0; i < Rate; i++) hush[i] = (short)dice.Next(-1, 2);
                _hush = (WAVEHDR*)NativeMemory.AllocZeroed((nuint)sizeof(WAVEHDR));
                _hushed = hush;
            }
            *_hush = new WAVEHDR { Data = Marshal.UnsafeAddrOfPinnedArrayElement(_hushed!, 0), Length = Rate * 2, Flags = 0x4 | 0x8, Loops = uint.MaxValue };
            waveOutPrepareHeader(device, _hush, sizeof(WAVEHDR));
            waveOutWrite(device, _hush, sizeof(WAVEHDR));
            _open = device;
        }
    }
    static short[]? _hushed;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WAVEFORMATEX { public ushort Tag, Channels; public int Rate, BytesPerSecond; public ushort Align, Bits, Extra; }
#pragma warning disable CS0649 // các ô này do Windows tự điền
    struct WAVEHDR { public nint Data; public int Length, Recorded; public nint User; public uint Flags, Loops; public nint Next, Reserved; }
#pragma warning restore CS0649

    [DllImport("winmm")] static extern int waveOutOpen(out nint device, uint id, WAVEFORMATEX* format, nint callback, nint instance, uint flags);
    [DllImport("winmm")] static extern int waveOutPrepareHeader(nint device, WAVEHDR* header, int size);
    [DllImport("winmm")] static extern int waveOutUnprepareHeader(nint device, WAVEHDR* header, int size);
    [DllImport("winmm")] static extern int waveOutWrite(nint device, WAVEHDR* header, int size);
    [DllImport("winmm")] static extern int waveOutReset(nint device);
    [DllImport("winmm")] static extern int waveOutClose(nint device);

    // ------------------------------------------------------------------ tạo tiếng

    /// <summary>Bộ lọc hai cực thông thường: 0 là bỏ phần trầm, 1 là bỏ phần cao, 2 là chỉ giữ quanh tần số đó.</summary>
    struct Filter
    {
        float _b0, _b1, _b2, _a1, _a2, _x1, _x2, _y1, _y2;

        public Filter(int kind, float hz, float q)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * hz / Rate);
            float alpha = sin / (2 * q), a0 = 1 + alpha;
            (_b0, _b1, _b2) = kind switch { 0 => ((1 + cos) / 2, -1 - cos, (1 + cos) / 2), 1 => ((1 - cos) / 2, 1 - cos, (1 - cos) / 2), _ => (alpha, 0, -alpha) };
            (_b0, _b1, _b2, _a1, _a2) = (_b0 / a0, _b1 / a0, _b2 / a0, -2 * cos / a0, (1 - alpha) / a0);
        }

        public float Next(float x)
        {
            float y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
            (_x2, _x1, _y2, _y1) = (_x1, x, _y1, y);
            return y;
        }
    }

    static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Một tiếng xì dạng WAV.</summary>
    internal static byte[] Make(int kind, int variant, float loud)
    {
        var voice = Voices[Math.Clamp(kind, 0, Voices.Length - 1)];
        var dice = new Random(17 + variant * 101 + kind * 7);
        float differs = 0.92f + 0.055f * variant, lasts = voice.Lasts * (0.9f + 0.07f * variant), pause = voice.Inhale > 0 ? 0.1f : 0;
        int count = (int)(Rate * (lasts + pause + voice.Inhale));
        var wave = new float[count];
        Filter floor = new(0, voice.Floor, 0.7f), throat = new(2, voice.Throat * differs, 0.9f), mouth = new(2, voice.Mouth * differs, 0.8f),
            top = new(1, 13500, 0.6f), slow = new(1, 9, 0.6f), quick = new(1, 45, 0.6f);
        double power = 0;
        int strong = 0;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate, noise = dice.NextSingle() * 2 - 1, back = t - lasts - pause;
            float breath = t < lasts ? Ease(t / voice.Rise) * Ease((lasts - t) / voice.Fall) : back > 0 ? 0.3f * Ease(back / 0.18f) * Ease((voice.Inhale - back) / 0.25f) : 0;
            // Luồng hơi chập chờn ngẫu nhiên, không theo nhịp nào.
            float gust = 1 + 9 * slow.Next(dice.NextSingle() - 0.5f) + 3 * quick.Next(dice.NextSingle() - 0.5f);
            float air = floor.Next(noise);
            float s = 0.35f * air + throat.Next(air) + voice.Edge * breath * mouth.Next(air); // hơi càng mạnh thì phần sáng càng rõ
            wave[i] = top.Next(s) * breath * Math.Clamp(gust, 0.5f, 1.5f);
            if (breath > 0.7f) { power += wave[i] * wave[i]; strong++; }
        }

        var file = GC.AllocateUninitializedArray<byte>(Header + count * 2, pinned: true); // Windows đọc thẳng từ đây trong lúc phát
        using var w = new BinaryWriter(new MemoryStream(file));
        w.Write("RIFF"u8); w.Write(file.Length - 8); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(count * 2);
        float gain = Math.Clamp(loud, 0, 1) * 0.25f * short.MaxValue / (float)Math.Sqrt(power / Math.Max(1, strong));
        foreach (float s in wave) w.Write((short)Math.Clamp(s * gain, -short.MaxValue, short.MaxValue));
        return file;
    }

    [DllImport("winmm", EntryPoint = "PlaySoundW")] static extern int PlaySound(nint sound, nint module, uint flags);
}
