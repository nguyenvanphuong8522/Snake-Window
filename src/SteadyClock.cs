namespace SnakePet;

/// <summary>
/// Đồng hồ của khung hình. Màn hình quét rất đều, còn lúc máy gọi vẽ thì sớm muộn vài phần nghìn giây;
/// tính theo lúc gọi thì vật đi xa gần thất thường, nên ở đây đếm theo số nhịp quét rồi kéo dần về giờ thật.
/// </summary>
sealed class SteadyClock(double now)
{
    double _was = now, _period = 1 / 60.0, _mean = 1 / 60.0;

    /// <summary>Giờ của khung hình đang vẽ, tính bằng giây.</summary>
    public double Shown { get; private set; } = now;

    /// <summary>Khung này cách khung trước bao lâu.</summary>
    public float Next(double now)
    {
        double real = now - _was;
        _was = now;
        if (real is <= 0 or > 0.25) // vừa thu nhỏ hay máy đứng một lúc
        {
            Shown = Math.Max(Shown, now);
            return real > 0 ? 0.25f : 0;
        }
        // Màn hình quét nhanh hơn mình tưởng thì nhận ra qua nhiều khung liền, không vội theo một khung lẻ.
        _mean += (real - _mean) * 0.08;
        if (_mean < _period * 0.75) _period = _mean;
        double each = real / Math.Max(1, Math.Round(real / _period));
        _period = Math.Clamp(_period + (each - _period) * 0.01, 1 / 500.0, 1 / 25.0);

        double due = now - Shown, step = Math.Max(1, Math.Round(due / _period)) * _period, off = due - step;
        step = Math.Max(0, step + (Math.Abs(off) > _period * 1.5 ? off : off * 0.05));
        Shown += step;
        return (float)step;
    }
}
