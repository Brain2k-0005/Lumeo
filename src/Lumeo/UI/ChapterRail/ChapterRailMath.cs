namespace Lumeo;

/// <summary>Pure helpers behind <see cref="ChapterRail"/>: chapter layout, snapping and key handling.</summary>
internal static class ChapterRailMath
{
    /// <summary>Most chapters that are laid out; the rest are ignored.</summary>
    internal const int MaxChapters = 500;

    /// <summary>Distance in pixels within which a scrub snaps to a chapter start.</summary>
    internal const double SnapPixels = 5;

    internal static double SafeDuration(double duration)
        => double.IsNaN(duration) || double.IsInfinity(duration) || duration < 0 ? 0 : duration;

    internal static double Round(double v) => Math.Round(v, 6);

    internal static double Clamp(double value, double duration)
    {
        if (double.IsNaN(value)) return 0;
        return Round(Math.Clamp(value, 0, SafeDuration(duration)));
    }

    /// <summary>Chapters that fit the timeline, in order, one per start time. Entries outside <c>[0, duration)</c> are dropped.</summary>
    internal static List<ChapterRail.Chapter> Normalize(IReadOnlyList<ChapterRail.Chapter>? chapters, double duration)
    {
        var result = new List<ChapterRail.Chapter>();
        if (chapters is null) return result;
        duration = SafeDuration(duration);
        foreach (var ch in chapters.Where(c => c is not null
                     && !double.IsNaN(c.Start) && !double.IsInfinity(c.Start)
                     && c.Start >= 0 && c.Start < duration).OrderBy(c => c.Start))
        {
            if (result.Count > 0 && Math.Abs(result[^1].Start - ch.Start) < 1e-9) continue;
            result.Add(ch);
            if (result.Count >= MaxChapters) break;
        }
        return result;
    }

    /// <summary>One drawn segment: the chapter it belongs to (null for the stretch before the first chapter or when there are none) and its time range.</summary>
    internal readonly record struct Segment(ChapterRail.Chapter? Chapter, double Start, double End);

    /// <summary>Splits the timeline into segments. Without chapters there is a single segment.</summary>
    internal static List<Segment> Segments(IReadOnlyList<ChapterRail.Chapter> chapters, double duration)
    {
        duration = SafeDuration(duration);
        var segs = new List<Segment>();
        if (duration <= 0) return segs;
        if (chapters.Count == 0 || chapters[0].Start > 0)
            segs.Add(new Segment(null, 0, chapters.Count == 0 ? duration : chapters[0].Start));
        for (var i = 0; i < chapters.Count; i++)
        {
            var end = i + 1 < chapters.Count ? chapters[i + 1].Start : duration;
            segs.Add(new Segment(chapters[i], chapters[i].Start, end));
        }
        return segs;
    }

    /// <summary>The chapter that contains <paramref name="value"/> (the last one that started), or null.</summary>
    internal static ChapterRail.Chapter? ChapterAt(IReadOnlyList<ChapterRail.Chapter> chapters, double value)
    {
        ChapterRail.Chapter? found = null;
        foreach (var ch in chapters)
        {
            if (ch.Start <= value + 1e-9) found = ch;
            else break;
        }
        return found;
    }

    /// <summary>
    /// Turns a raw pointer position into the value that is kept. A chapter start within
    /// <paramref name="thresholdPx"/> pixels wins; otherwise the position is rounded to <paramref name="step"/>.
    /// </summary>
    internal static double Resolve(
        double raw, double duration, double step, double widthPx, IReadOnlyList<ChapterRail.Chapter> chapters, bool snap,
        double thresholdPx = SnapPixels)
    {
        duration = SafeDuration(duration);
        if (double.IsNaN(raw)) raw = 0;
        raw = Math.Clamp(raw, 0, duration);
        if (snap && widthPx > 0 && duration > 0)
        {
            ChapterRail.Chapter? best = null;
            var bestPx = thresholdPx;
            foreach (var ch in chapters)
            {
                var px = Math.Abs(ch.Start - raw) / duration * widthPx;
                if (px <= bestPx)
                {
                    best = ch;
                    bestPx = px;
                }
            }
            if (best is not null) return Round(best.Start);
        }
        if (step > 0) raw = Math.Round(raw / step) * step;
        return Round(Math.Clamp(raw, 0, duration));
    }

    /// <summary>
    /// The position a key leads to, or null when the key is not handled. Arrows move by <paramref name="step"/>,
    /// Page Up and Page Down jump to the previous and next chapter start, Home and End go to the ends.
    /// </summary>
    internal static double? Key(string key, double value, double duration, double step, IReadOnlyList<ChapterRail.Chapter> chapters)
    {
        duration = SafeDuration(duration);
        if (step <= 0 || double.IsNaN(step)) step = 1;
        switch (key)
        {
            case "ArrowLeft":
            case "ArrowDown": return Clamp(value - step, duration);
            case "ArrowRight":
            case "ArrowUp": return Clamp(value + step, duration);
            case "Home": return 0;
            case "End": return duration;
            case "PageUp":
            {
                // Previous chapter: the latest start strictly before the position (the timeline start if none).
                var target = 0.0;
                foreach (var ch in chapters)
                {
                    if (ch.Start < value - 1e-9) target = ch.Start;
                    else break;
                }
                return Clamp(target, duration);
            }
            case "PageDown":
            {
                // Next chapter: the first start strictly after the position (the end if none).
                foreach (var ch in chapters)
                    if (ch.Start > value + 1e-9) return Clamp(ch.Start, duration);
                return duration;
            }
            default: return null;
        }
    }
}
