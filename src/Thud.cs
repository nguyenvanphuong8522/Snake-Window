using System.Runtime.InteropServices;

namespace SnakePet;

/// <summary>
/// Tiếng "bịch" nhẹ khi thân rắn đập vào cửa sổ hay mép màn hình: hai tiếng thu thật trong thư mục sounds, mỗi cú chọn một và đổi độ trầm một chút.
/// Đập mạnh thì to hơn, con to thì trầm hơn.
/// Có đường tiếng riêng nên không cắt ngang tiếng xì.
/// </summary>
static unsafe class Thud
{
    const int Rate = 44100, Count = Rate * 3 / 10;
    static readonly object _door = new();
    static bool _want;
    static nint _open;
    static WAVEHDR* _head;
    static short[]? _wave;
    static int _turn;
    static readonly short[]?[] _clips = new short[2][];

    /// <summary>Mở sẵn đường tiếng, để lúc va là kêu ngay.</summary>
    public static void Hold(bool on)
    {
        on &= Config.ThudVolume > 0;
        if (_want == on) return;
        _want = on;
        ThreadPool.QueueUserWorkItem(_ => Settle());
    }

    /// <summary>Kêu một tiếng; force 0..1 là đập mạnh cỡ nào, size là cỡ con rắn. Tiếng trước chưa dứt thì thôi.</summary>
    public static void Play(float force, float size)
    {
        if (_want) ThreadPool.QueueUserWorkItem(_ => Write(force, size));
    }

    static void Write(float force, float size)
    {
        const uint Queued = 0x10;
        lock (_door)
        {
            if (_open == 0 || (_head->Flags & Queued) != 0) return;
            _head->Length = 2 * Make(_wave, force, size, Config.ThudVolume, _turn++);
            waveOutWrite(_open, _head, sizeof(WAVEHDR));
        }
    }

    static void Settle()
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
            _wave ??= GC.AllocateArray<short>(Count, pinned: true); // Windows đọc thẳng từ đây trong lúc phát
            if (_head == null) _head = (WAVEHDR*)NativeMemory.AllocZeroed((nuint)sizeof(WAVEHDR));
            *_head = new WAVEHDR { Data = Marshal.UnsafeAddrOfPinnedArrayElement(_wave, 0), Length = Count * 2 };
            waveOutPrepareHeader(device, _head, sizeof(WAVEHDR));
            _open = device;
        }
    }

    static short[] Clip(int which) => _clips[which] ??= Load(which == 0 ? "golpe-ardilla" : "pillow-hit");

    static short[] Load(string name)
    {
        using var file = typeof(Thud).Assembly.GetManifestResourceStream(name)!;
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return MemoryMarshal.Cast<byte, short>(bytes.AsSpan(44)).ToArray();
    }

    /// <summary>Chép một tiếng thu vào wave, trả về số mẫu; phần thừa để im.</summary>
    internal static int Make(Span<short> wave, float force, float size, float loud, int seed)
    {
        const float Recorded = 48000;
        var dice = new Random(seed * 7919);
        var clip = Clip(dice.Next(2));
        // Con to và mỗi cú một khác: phát chậm hay nhanh hơn chút xíu, nhiều quá thì mất chất thật.
        float step = Recorded / Rate * Math.Clamp(MathF.Pow(Math.Max(size, 0.5f), -0.12f), 0.8f, 1.08f) * (0.95f + 0.1f * dice.NextSingle());
        float gain = 0.5f * Math.Clamp(loud, 0, 1) * (0.35f + 0.65f * Math.Clamp(force, 0, 1));
        int count = Math.Min(wave.Length, (int)((clip.Length - 1) / step));
        for (int i = 0; i < count; i++)
        {
            float at = i * step;
            int from = (int)at;
            wave[i] = (short)((clip[from] + (clip[from + 1] - clip[from]) * (at - from)) * gain);
        }
        wave[count..].Clear();
        return count;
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
