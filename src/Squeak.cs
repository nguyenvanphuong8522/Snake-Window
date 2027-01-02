using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>
/// Tiếng của con sóc, tự tạo trong bộ nhớ nên không cần kèm file âm thanh nào: huýt sáo lúc lượn, "hử?" lúc ngắm món lạ, "bốc" lúc nhét vào má, và tiếng gặm rồm rộp.
/// Tiếng gặm có đường ra loa riêng để không chen ngang tiếng huýt.
/// </summary>
static unsafe class Squeak
{
    const int Rate = 44100, Crunches = 5;
    static readonly Lane _voice = new(Rate * 4), _teeth = new(Rate / 5);
    static readonly Dictionary<int, float[]> _made = [];
    static int _last;

    /// <summary>Mở sẵn đường tiếng, để lúc cần là kêu ngay.</summary>
    public static void Hold(bool on)
    {
        on &= Config.SqueakVolume > 0;
        _voice.Hold(on);
        _teeth.Hold(on);
    }

    public static void Play(Noise noise) => _voice.Play(() => Clip((int)noise), 1);

    public static void Crunch()
    {
        int which = Random.Shared.Next(Crunches - 1);
        if (which >= _last) which++; // đừng lặp lại đúng tiếng vừa rồi
        _last = which;
        _teeth.Play(() => Clip(100 + which), 0.75f + 0.25f * Random.Shared.NextSingle());
    }

    static float[] Clip(int id)
    {
        lock (_made)
            return _made.TryGetValue(id, out var clip) ? clip : _made[id] = id >= 100 ? Gnaw(id - 100) : Make((Noise)id);
    }

    // ------------------------------------------------------------------ tạo tiếng

    /// <summary>Mỗi nốt: bắt đầu lúc nào, kéo dài bao lâu, từ tần số nào trượt sang tần số nào.</summary>
    internal static float[] Make(Noise noise) => noise switch
    {
        Noise.Whee => Whistle((0, 0.2f, 900, 1750), (0.18f, 0.34f, 1750, 1150)),
        Noise.Huh => Whistle((0, 0.09f, 620, 600), (0.13f, 0.2f, 640, 1180)),
        Noise.Pop => Whistle((0, 0.055f, 380, 1050)),
        // Một câu huýt sáo ngắn, giọng trưởng, nhún nhảy.
        Noise.Tune => Whistle((0, 0.3f, 700, 1568), (0.36f, 0.15f, 1047, 1047), (0.54f, 0.1f, 1319, 1319), (0.66f, 0.22f, 1568, 1568), (0.92f, 0.1f, 1319, 1319), (1.04f, 0.24f, 1568, 1568),
            (1.36f, 0.15f, 1760, 1760), (1.54f, 0.1f, 1568, 1568), (1.66f, 0.15f, 1319, 1319), (1.84f, 0.1f, 1175, 1175), (1.96f, 0.3f, 1319, 1319), (2.34f, 0.12f, 1568, 1568), (2.5f, 0.55f, 2093, 2093)),
        _ => [],
    };

    static float[] Whistle(params (float At, float Lasts, float From, float To)[] notes)
    {
        var wave = new float[(int)((notes[^1].At + notes[^1].Lasts + 0.03f) * Rate)];
        var dice = new Random(3);
        foreach (var (at, lasts, from, to) in notes)
        {
            int start = (int)(at * Rate), count = (int)(lasts * Rate);
            double phase = 0;
            float breath = 0;
            for (int i = 0; i < count && start + i < wave.Length; i++)
            {
                float t = i / (float)Rate, u = i / (float)count, slide = u * u * (3 - 2 * u);
                float hz = from * MathF.Pow(to / from, slide) * (1 + 0.012f * Math.Min(1, t * 6) * MathF.Sin(MathF.Tau * 6.5f * t));
                phase += hz / Rate;
                float turn = (float)((phase - Math.Floor(phase)) * Math.Tau);
                breath += (dice.NextSingle() * 2 - 1 - breath) * 0.35f; // chút hơi gió cho giống huýt sáo thật
                float loud = Math.Min(1, t / 0.012f) * Math.Min(1, (lasts - t) / Math.Min(0.06f, lasts / 2)) * (1 - 0.35f * u);
                wave[start + i] += loud * (0.8f * MathF.Sin(turn) + 0.13f * MathF.Sin(2 * turn) + 0.07f * breath);
            }
        }
        return wave;
    }

    /// <summary>Răng cắn vỡ vỏ: vài tiếng lách tách sít nhau, mỗi tiếng là một nhúm nhiễu tắt rất nhanh.</summary>
    internal static float[] Gnaw(int variant)
    {
        var dice = new Random(41 + variant * 13);
        var wave = new float[(int)(0.1f * Rate)];
        for (int crack = 0; crack < 5; crack++)
        {
            int start = (int)((crack == 0 ? 0.001f : 0.006f + 0.055f * dice.NextSingle()) * Rate);
            float power = crack == 0 ? 1 : 0.35f + 0.4f * dice.NextSingle(), hz = 1300 + 2100 * dice.NextSingle(), fade = 0.004f + 0.006f * dice.NextSingle();
            float low = 0, band = 0, tune = 2 * MathF.Sin(MathF.PI * hz / Rate);
            for (int i = start; i < wave.Length; i++)
            {
                float t = (i - start) / (float)Rate, hit = (dice.NextSingle() * 2 - 1) * MathF.Exp(-t / fade);
                low += tune * band;
                band += tune * (hit - low - 0.5f * band);
                wave[i] += band * power;
            }
        }
        float most = wave.Max(MathF.Abs);
        for (int i = 0; i < wave.Length; i++) wave[i] *= 0.9f / most * Math.Min(1, (wave.Length - i) / 400f);
        return wave;
    }

    // ------------------------------------------------------------------ ra loa

    /// <summary>Một đường tiếng; tiếng trước chưa dứt thì bỏ tiếng sau, cắt ngang nghe sẽ "bịp".</summary>
    sealed class Lane(int most)
    {
        readonly object _door = new();
        bool _want;
        nint _open;
        WAVEHDR* _head;
        short[]? _wave;

        public void Hold(bool on)
        {
            if (_want == on) return;
            _want = on;
            ThreadPool.QueueUserWorkItem(_ => Settle());
        }

        public void Play(Func<float[]> clip, float loud)
        {
            if (_want) ThreadPool.QueueUserWorkItem(_ => Write(clip, loud));
        }

        void Write(Func<float[]> make, float loud)
        {
            const uint Queued = 0x10;
            lock (_door)
            {
                if (_open == 0 || (_head->Flags & Queued) != 0) return;
                var clip = make();
                int count = Math.Min(clip.Length, _wave!.Length);
                if (count == 0) return;
                float gain = 0.5f * short.MaxValue * loud * Math.Clamp(Config.SqueakVolume, 0, 1);
                for (int i = 0; i < count; i++) _wave[i] = (short)(Math.Clamp(clip[i], -1, 1) * gain);
                _head->Length = 2 * count;
                waveOutWrite(_open, _head, sizeof(WAVEHDR));
            }
        }

        void Settle()
        {
            lock (_door)
            {
                if (_want == (_open != 0)) return;
                if (!_want)
                {
                    waveOutReset(_open);
                    waveOutUnprepareHeader(_open, _head, sizeof(WAVEHDR));
                    waveOutClose(_open);
                    _open = 0;
                    return;
                }
                var format = new WAVEFORMATEX { Tag = 1, Channels = 1, Rate = Rate, BytesPerSecond = Rate * 2, Align = 2, Bits = 16 };
                if (waveOutOpen(out nint device, uint.MaxValue, &format, 0, 0, 0) != 0) { _want = false; return; } // máy không có loa: lát nữa thử lại
                _wave ??= GC.AllocateArray<short>(most, pinned: true); // Windows đọc thẳng từ đây trong lúc phát
                if (_head == null) _head = (WAVEHDR*)NativeMemory.AllocZeroed((nuint)sizeof(WAVEHDR));
                *_head = new WAVEHDR { Data = Marshal.UnsafeAddrOfPinnedArrayElement(_wave, 0), Length = most * 2 };
                waveOutPrepareHeader(device, _head, sizeof(WAVEHDR));
                _open = device;
            }
        }
    }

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
}
