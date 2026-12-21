namespace Lumeo;

/// <summary>Pure helpers behind <see cref="TrimRange"/>: clamping, key handling and peak downsampling.</summary>
internal static class TrimRangeMath
{
    /// <summary>Longest sample list read when building the waveform; longer input is read with a stride.</summary>
    internal const int MaxInputSamples = 2_000_000;

    internal const int MinBars = 1;
    internal const int MaxBars = 1024;

    internal static double Round(double v) => Math.Round(v, 6);

    internal static double SafeDuration(double duration)
        => double.IsNaN(duration) || double.IsInfinity(duration) || duration < 0 ? 0 : duration;

    /// <summary>The shortest selection that can exist: <paramref name="minLength"/> but never longer than the clip.</summary>
    internal static double EffectiveMin(double minLength, double duration)
    {
        if (double.IsNaN(minLength) || minLength < 0) minLength = 0;
        return Math.Min(minLength, duration);
    }

    /// <summary>
    /// Brings a start/end pair into range: both inside <c>[0, duration]</c>, <c>end - start >= minLength</c>.
    /// A selection that is too short grows at its end first, then at its start.
    /// </summary>
    internal static (double Start, double End) Clamp(double start, double end, double duration, double minLength)
    {
        duration = SafeDuration(duration);
        var min = EffectiveMin(minLength, duration);
        if (double.IsNaN(start)) start = 0;
        if (double.IsNaN(end)) end = duration;
        if (end < start) (start, end) = (end, start);
        start = Math.Clamp(start, 0, duration);
        end = Math.Clamp(end, 0, duration);
        if (end - start < min)
        {
            end = start + min;
            if (end > duration)
            {
                end = duration;
                start = duration - min;
            }
        }
        return (Round(start), Round(end));
    }

    /// <summary>The default selection, 20% to 75% of the clip.</summary>
    internal static (double Start, double End) DefaultSelection(double duration, double minLength)
        => Clamp(duration * 0.2, duration * 0.75, duration, minLength);

    internal static double Quantize(double value, double step)
        => step > 0 ? Round(Math.Round(value / step) * step) : value;

    /// <summary>
    /// Applies the editing a grip reported from JS. <paramref name="mode"/> is <c>start</c>, <c>end</c>
    /// or <c>move</c>; the untouched side keeps its previous value so a stray report cannot move it.
    /// </summary>
    internal static (double Start, double End) Resolve(
        string? mode, double start, double end, (double Start, double End) current, double duration, double minLength)
    {
        duration = SafeDuration(duration);
        var min = EffectiveMin(minLength, duration);
        switch (mode)
        {
            case "start":
                return Clamp(Math.Min(start, current.End - min), current.End, duration, minLength);
            case "end":
                return Clamp(current.Start, Math.Max(end, current.Start + min), duration, minLength);
            case "move":
            {
                var len = current.End - current.Start;
                var s = Math.Clamp(start, 0, Math.Max(0, duration - len));
                return Clamp(s, s + len, duration, minLength);
            }
            default:
                return Clamp(start, end, duration, minLength);
        }
    }

    internal enum Grip { Start, End }

    /// <summary>
    /// Result of a key press on a grip, or <c>null</c> when the key is not handled.
    /// Arrows move by <paramref name="step"/>; with Shift and <paramref name="moveSelection"/> both ends move together.
    /// Page Up/Down use ten steps; Home/End jump the grip to its limit.
    /// </summary>
    internal static (double Start, double End)? Key(
        string key, bool shift, Grip grip, double start, double end, double duration, double step, double minLength, bool moveSelection)
    {
        duration = SafeDuration(duration);
        var min = EffectiveMin(minLength, duration);
        if (step <= 0 || double.IsNaN(step)) step = 0.1;
        var big = step * 10;
        double delta;
        switch (key)
        {
            case "ArrowLeft":
            case "ArrowDown": delta = -step; break;
            case "ArrowRight":
            case "ArrowUp": delta = step; break;
            case "PageDown": delta = -big; break;
            case "PageUp": delta = big; break;
            case "Home":
                return grip == Grip.Start
                    ? Clamp(0, end, duration, minLength)
                    : Clamp(start, start + min, duration, minLength);
            case "End":
                return grip == Grip.Start
                    ? Clamp(end - min, end, duration, minLength)
                    : Clamp(start, duration, duration, minLength);
            default: return null;
        }

        if (shift && moveSelection)
        {
            var len = end - start;
            var s = Math.Clamp(Quantize(start + delta, step), 0, Math.Max(0, duration - len));
            return Clamp(s, s + len, duration, minLength);
        }

        if (grip == Grip.Start)
        {
            var s = Math.Clamp(Quantize(start + delta, step), 0, Math.Max(0, end - min));
            return Clamp(s, end, duration, minLength);
        }
        var e = Math.Clamp(Quantize(end + delta, step), Math.Min(duration, start + min), duration);
        return Clamp(start, e, duration, minLength);
    }

    /// <summary>
    /// Reduces amplitudes to <paramref name="bars"/> peaks in <c>[0, 1]</c>. Each bar shows the largest
    /// absolute value of its group of samples, scaled so the tallest bar fills the height. Input longer than
    /// <see cref="MaxInputSamples"/> is read with a stride. Empty or all-zero input gives all zeros.
    /// </summary>
    internal static double[] Downsample(IReadOnlyList<double>? samples, int bars)
        => Downsample(samples?.Count ?? 0, i => samples![i], bars);

    internal static double[] Downsample(IReadOnlyList<float>? samples, int bars)
        => Downsample(samples?.Count ?? 0, i => samples![i], bars);

    private static double[] Downsample(int count, Func<int, double> at, int bars)
    {
        bars = Math.Clamp(bars, MinBars, MaxBars);
        var peaks = new double[bars];
        if (count <= 0) return peaks;

        var stride = (int)Math.Ceiling((double)count / MaxInputSamples);
        var max = 0.0;
        for (var b = 0; b < bars; b++)
        {
            var from = (int)((long)b * count / bars);
            var to = Math.Max(from + 1, (int)((long)(b + 1) * count / bars));
            to = Math.Min(to, count);
            var peak = 0.0;
            for (var i = from; i < to; i += stride)
            {
                var v = Math.Abs(at(i));
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                if (v > peak) peak = v;
            }
            peaks[b] = peak;
            if (peak > max) max = peak;
        }
        if (max <= 0) return peaks;
        for (var b = 0; b < bars; b++) peaks[b] /= max;
        return peaks;
    }

    /// <summary>Ruler tick spacing in seconds: the smallest nice interval that gives at most ten divisions.</summary>
    internal static double TickInterval(double duration)
    {
        double[] nice = { 0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400 };
        foreach (var n in nice)
            if (duration / n <= 10.0001) return n;
        return 14400;
    }
}
