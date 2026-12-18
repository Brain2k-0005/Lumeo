using Xunit;
using Lumeo;

namespace Lumeo.Tests.Components.ChapterRailTests;

public class ChapterRailMathTests
{
    private static readonly IReadOnlyList<Lumeo.ChapterRail.Chapter> Chapters = new[]
    {
        new Lumeo.ChapterRail.Chapter("A", 0),
        new Lumeo.ChapterRail.Chapter("B", 60),
        new Lumeo.ChapterRail.Chapter("C", 180),
    };

    // --- Resolve: snapping ---------------------------------------------------------------------

    [Theory]
    [InlineData(59.0, 60.0)]    // 1 s of 240 over 1000 px = 4.17 px
    [InlineData(61.0, 60.0)]
    [InlineData(60.0, 60.0)]
    [InlineData(178.9, 180.0)]  // 1.1 s = 4.6 px
    public void Resolve_Snaps_To_A_Chapter_Start_Within_Five_Pixels(double raw, double expected)
        => Assert.Equal(expected, ChapterRailMath.Resolve(raw, 240, 1, 1000, Chapters, snap: true));

    [Theory]
    [InlineData(58.4, 58.0)]    // 1.6 s = 6.7 px: outside, rounded to the 1 s step
    [InlineData(62.0, 62.0)]
    [InlineData(30.4, 30.0)]
    public void Resolve_Does_Not_Snap_Beyond_Five_Pixels(double raw, double expected)
        => Assert.Equal(expected, ChapterRailMath.Resolve(raw, 240, 1, 1000, Chapters, snap: true), 6);

    [Fact]
    public void Resolve_Pixel_Distance_Depends_On_The_Rail_Width()
    {
        // 2 s is 8.3 px on a 1000 px rail (no snap) but 1.7 px on a 200 px rail (snap).
        Assert.Equal(58.0, ChapterRailMath.Resolve(58, 240, 1, 1000, Chapters, snap: true));
        Assert.Equal(60.0, ChapterRailMath.Resolve(58, 240, 1, 200, Chapters, snap: true));
    }

    [Fact]
    public void Resolve_Exactly_Five_Pixels_Snaps()
    {
        // 240 s over 1200 px = 5 px per second.
        Assert.Equal(60.0, ChapterRailMath.Resolve(59, 240, 0.5, 1200, Chapters, snap: true));
        Assert.Equal(58.5, ChapterRailMath.Resolve(58.5, 240, 0.5, 1200, Chapters, snap: true));
    }

    [Fact]
    public void Resolve_Picks_The_Nearest_Of_Two_Chapter_Starts()
    {
        var close = new[] { new Lumeo.ChapterRail.Chapter("A", 100), new Lumeo.ChapterRail.Chapter("B", 101) };
        Assert.Equal(101.0, ChapterRailMath.Resolve(100.8, 240, 0.1, 1000, close, snap: true));
        Assert.Equal(100.0, ChapterRailMath.Resolve(100.2, 240, 0.1, 1000, close, snap: true));
    }

    [Fact]
    public void Resolve_Without_Snap_Only_Rounds()
    {
        Assert.Equal(59.0, ChapterRailMath.Resolve(59.2, 240, 1, 1000, Chapters, snap: false));
        Assert.Equal(55.0, ChapterRailMath.Resolve(57.4, 240, 5, 1000, Chapters, snap: false));
    }

    [Fact]
    public void Resolve_Clamps_And_Survives_Bad_Input()
    {
        Assert.Equal(240.0, ChapterRailMath.Resolve(999, 240, 1, 1000, Chapters, true));
        Assert.Equal(0.0, ChapterRailMath.Resolve(-20, 240, 1, 1000, Chapters, true));
        Assert.Equal(0.0, ChapterRailMath.Resolve(double.NaN, 240, 1, 1000, Chapters, true));
        Assert.Equal(0.0, ChapterRailMath.Resolve(50, 0, 1, 1000, Chapters, true));
        // Zero width: no pixel maths, falls back to rounding.
        Assert.Equal(59.0, ChapterRailMath.Resolve(59, 240, 1, 0, Chapters, true));
        Assert.Equal(59.2, ChapterRailMath.Resolve(59.2, 240, 0, 1000, Chapters, false), 6);
    }

    // --- Key -----------------------------------------------------------------------------------

    [Fact]
    public void Key_Arrows_Step_And_Clamp()
    {
        Assert.Equal(11.0, ChapterRailMath.Key("ArrowRight", 10, 240, 1, Chapters));
        Assert.Equal(9.0, ChapterRailMath.Key("ArrowLeft", 10, 240, 1, Chapters));
        Assert.Equal(15.0, ChapterRailMath.Key("ArrowUp", 10, 240, 5, Chapters));
        Assert.Equal(0.0, ChapterRailMath.Key("ArrowDown", 2, 240, 5, Chapters));
        Assert.Equal(240.0, ChapterRailMath.Key("ArrowRight", 239.5, 240, 5, Chapters));
        Assert.Equal(1.0, ChapterRailMath.Key("ArrowRight", 0, 240, 0, Chapters)); // bad step falls back to 1
    }

    [Fact]
    public void Key_Home_End()
    {
        Assert.Equal(0.0, ChapterRailMath.Key("Home", 100, 240, 1, Chapters));
        Assert.Equal(240.0, ChapterRailMath.Key("End", 100, 240, 1, Chapters));
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(59.9, 60)]
    [InlineData(60, 180)]
    [InlineData(100, 180)]
    [InlineData(180, 240)]
    [InlineData(239, 240)]
    public void Key_PageDown_Goes_To_The_Next_Chapter_Start_Or_The_End(double from, double expected)
        => Assert.Equal(expected, ChapterRailMath.Key("PageDown", from, 240, 1, Chapters));

    [Theory]
    [InlineData(240, 180)]
    [InlineData(180, 60)]
    [InlineData(100, 60)]
    [InlineData(60, 0)]
    [InlineData(30, 0)]
    [InlineData(0, 0)]
    public void Key_PageUp_Goes_To_The_Previous_Chapter_Start_Or_The_Beginning(double from, double expected)
        => Assert.Equal(expected, ChapterRailMath.Key("PageUp", from, 240, 1, Chapters));

    [Fact]
    public void Key_Page_Keys_Without_Chapters_Go_To_The_Ends()
    {
        var none = Array.Empty<Lumeo.ChapterRail.Chapter>();
        Assert.Equal(240.0, ChapterRailMath.Key("PageDown", 10, 240, 1, none));
        Assert.Equal(0.0, ChapterRailMath.Key("PageUp", 10, 240, 1, none));
    }

    [Fact]
    public void Key_Ignores_Other_Keys()
    {
        Assert.Null(ChapterRailMath.Key("a", 10, 240, 1, Chapters));
        Assert.Null(ChapterRailMath.Key("Enter", 10, 240, 1, Chapters));
    }

    // --- Layout --------------------------------------------------------------------------------

    [Fact]
    public void Segments_Cover_The_Timeline_Without_Gaps()
    {
        var segs = ChapterRailMath.Segments(ChapterRailMath.Normalize(Chapters, 240), 240);
        Assert.Equal(new[] { (0.0, 60.0), (60.0, 180.0), (180.0, 240.0) }, segs.Select(s => (s.Start, s.End)).ToArray());
        Assert.Equal(new[] { "A", "B", "C" }, segs.Select(s => s.Chapter!.Title).ToArray());
    }

    [Fact]
    public void Segments_Add_An_Unnamed_Lead_When_The_First_Chapter_Starts_Late()
    {
        var segs = ChapterRailMath.Segments(ChapterRailMath.Normalize(new[] { new Lumeo.ChapterRail.Chapter("X", 50) }, 100), 100);
        Assert.Equal(2, segs.Count);
        Assert.Null(segs[0].Chapter);
        Assert.Equal((0.0, 50.0), (segs[0].Start, segs[0].End));
    }

    [Fact]
    public void Segments_Without_Chapters_Are_One_Piece_And_Without_Duration_None()
    {
        var one = ChapterRailMath.Segments(Array.Empty<Lumeo.ChapterRail.Chapter>(), 90);
        Assert.Single(one);
        Assert.Equal((0.0, 90.0), (one[0].Start, one[0].End));
        Assert.Empty(ChapterRailMath.Segments(Array.Empty<Lumeo.ChapterRail.Chapter>(), 0));
    }

    [Fact]
    public void Normalize_Sorts_Dedupes_And_Drops_Out_Of_Range()
    {
        var input = new Lumeo.ChapterRail.Chapter[]
        {
            new("late", 200), new("first", 0), new("dup", 200), new("neg", -1), new("end", 240), new("inf", double.PositiveInfinity),
        };
        var n = ChapterRailMath.Normalize(input, 240);
        Assert.Equal(new[] { "first", "late" }, n.Select(c => c.Title).ToArray());
        Assert.Empty(ChapterRailMath.Normalize(null, 240));
        Assert.Empty(ChapterRailMath.Normalize(input, 0));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(59.99, "A")]
    [InlineData(60, "B")]
    [InlineData(239, "C")]
    public void ChapterAt_Is_The_Last_Chapter_That_Started(double t, string expected)
        => Assert.Equal(expected, ChapterRailMath.ChapterAt(Chapters, t)!.Title);

    [Fact]
    public void ChapterAt_Before_The_First_Start_Is_Null()
        => Assert.Null(ChapterRailMath.ChapterAt(new[] { new Lumeo.ChapterRail.Chapter("X", 50) }, 10));
}
