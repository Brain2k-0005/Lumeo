using Xunit;
using Lumeo;
using Lumeo.Internal;

namespace Lumeo.Tests.Components.TrimRangeTests;

public class TrimRangeMathTests
{
    // --- Clamp ---------------------------------------------------------------------------------

    [Theory]
    [InlineData(2, 10, 30, 1, 2, 10)]
    [InlineData(-4, 10, 30, 1, 0, 10)]
    [InlineData(2, 99, 30, 1, 2, 30)]
    [InlineData(20, 10, 30, 1, 10, 20)]         // reversed
    [InlineData(5, 5, 30, 2, 5, 7)]             // too short, grows at the end
    [InlineData(29.5, 30, 30, 2, 28, 30)]       // too short at the clip end, grows backwards
    [InlineData(0, 0, 30, 0, 0, 0)]             // zero minimum allows an empty selection
    [InlineData(1, 2, 4, 10, 0, 4)]             // MinLength longer than the clip
    public void Clamp_Keeps_The_Pair_Inside_The_Clip_And_Above_MinLength(
        double s, double e, double dur, double min, double expS, double expE)
    {
        var (start, end) = TrimRangeMath.Clamp(s, e, dur, min);
        Assert.Equal(expS, start, 6);
        Assert.Equal(expE, end, 6);
    }

    [Fact]
    public void Clamp_Survives_Garbage()
    {
        var (s, e) = TrimRangeMath.Clamp(double.NaN, double.NaN, 10, 1);
        Assert.InRange(s, 0, 10);
        Assert.InRange(e, 0, 10);
        Assert.Equal((0.0, 0.0), TrimRangeMath.Clamp(3, 4, double.NaN, 1));
        Assert.Equal((0.0, 0.0), TrimRangeMath.Clamp(3, 4, -5, 1));
    }

    [Fact]
    public void Default_Selection_Is_Twenty_To_Seventy_Five_Percent()
    {
        Assert.Equal((6.0, 22.5), TrimRangeMath.DefaultSelection(30, 1));
        Assert.Equal((0.0, 0.0), TrimRangeMath.DefaultSelection(0, 1));
    }

    [Theory]
    [InlineData(0.34, 0.1, 0.3)]
    [InlineData(0.36, 0.1, 0.4)]
    [InlineData(7.26, 0.5, 7.5)]
    [InlineData(7.26, 0, 7.26)]
    public void Quantize_Rounds_To_The_Step(double v, double step, double expected)
        => Assert.Equal(expected, TrimRangeMath.Quantize(v, step), 6);

    // --- Resolve (JS reports) ------------------------------------------------------------------

    [Fact]
    public void Resolve_Start_Cannot_Cross_End_Minus_MinLength_And_Ignores_The_Other_Side()
    {
        var r = TrimRangeMath.Resolve("start", 19.5, 999, (5, 20), 30, 2);
        Assert.Equal((18.0, 20.0), r);
    }

    [Fact]
    public void Resolve_End_Cannot_Cross_Start_Plus_MinLength()
    {
        var r = TrimRangeMath.Resolve("end", -999, 3, (5, 20), 30, 2);
        Assert.Equal((5.0, 7.0), r);
    }

    [Fact]
    public void Resolve_Move_Keeps_The_Length_And_Stops_At_The_Edges()
    {
        Assert.Equal((10.0, 25.0), TrimRangeMath.Resolve("move", 10, 0, (5, 20), 30, 1));
        Assert.Equal((15.0, 30.0), TrimRangeMath.Resolve("move", 28, 0, (5, 20), 30, 1));
        Assert.Equal((0.0, 15.0), TrimRangeMath.Resolve("move", -4, 0, (5, 20), 30, 1));
    }

    // --- Key -----------------------------------------------------------------------------------

    private static (double, double)? K(string key, TrimRangeMath.Grip grip, double s, double e, bool shift = false,
        double dur = 30, double step = 0.1, double min = 1, bool move = true)
        => TrimRangeMath.Key(key, shift, grip, s, e, dur, step, min, move);

    [Fact]
    public void Key_Arrows_Move_One_Grip_By_Step()
    {
        Assert.Equal((5.1, 20.0), K("ArrowRight", TrimRangeMath.Grip.Start, 5, 20));
        Assert.Equal((5.0, 19.9), K("ArrowLeft", TrimRangeMath.Grip.End, 5, 20));
    }

    [Fact]
    public void Key_Returns_Null_For_Unhandled_Keys()
    {
        Assert.Null(K("a", TrimRangeMath.Grip.Start, 5, 20));
        Assert.Null(K("Tab", TrimRangeMath.Grip.End, 5, 20));
    }

    [Fact]
    public void Key_Shift_Moves_Both_And_Keeps_The_Length()
    {
        Assert.Equal((5.1, 20.1), K("ArrowRight", TrimRangeMath.Grip.Start, 5, 20, shift: true));
        Assert.Equal((15.0, 30.0), K("PageUp", TrimRangeMath.Grip.End, 14.5, 29.5, shift: true, step: 1));
    }

    [Fact]
    public void Key_Shift_Is_Plain_When_MoveSelection_Is_Off()
    {
        Assert.Equal((5.1, 20.0), K("ArrowRight", TrimRangeMath.Grip.Start, 5, 20, shift: true, move: false));
    }

    [Fact]
    public void Key_Page_Keys_Use_Ten_Steps_And_A_Bad_Step_Falls_Back()
    {
        Assert.Equal((6.0, 20.0), K("PageUp", TrimRangeMath.Grip.Start, 5, 20));
        Assert.Equal((5.0, 10.0), K("PageDown", TrimRangeMath.Grip.End, 5, 20, step: 1));
        Assert.Equal((5.1, 20.0), K("ArrowRight", TrimRangeMath.Grip.Start, 5, 20, step: 0));
        Assert.Equal((5.1, 20.0), K("ArrowRight", TrimRangeMath.Grip.Start, 5, 20, step: double.NaN));
    }

    [Fact]
    public void Key_Home_End_Go_To_The_Limit_Of_Each_Grip()
    {
        Assert.Equal((0.0, 20.0), K("Home", TrimRangeMath.Grip.Start, 5, 20));
        Assert.Equal((19.0, 20.0), K("End", TrimRangeMath.Grip.Start, 5, 20));
        Assert.Equal((5.0, 6.0), K("Home", TrimRangeMath.Grip.End, 5, 20));
        Assert.Equal((5.0, 30.0), K("End", TrimRangeMath.Grip.End, 5, 20));
    }

    // --- Downsample ----------------------------------------------------------------------------

    [Fact]
    public void Downsample_Takes_The_Peak_Of_Each_Group_And_Scales_To_One()
    {
        var peaks = TrimRangeMath.Downsample(new double[] { 0.1, -0.2, 0.5, 0.3, -1.0, 0.9, 0.05, 0.1 }, 4);
        Assert.Equal(new[] { 0.2, 0.5, 1.0, 0.1 }, peaks);
    }

    [Fact]
    public void Downsample_Uses_Absolute_Values()
    {
        var peaks = TrimRangeMath.Downsample(new double[] { -0.5, 0.25 }, 2);
        Assert.Equal(new[] { 1.0, 0.5 }, peaks);
    }

    [Fact]
    public void Downsample_With_Fewer_Samples_Than_Bars_Repeats_Samples()
    {
        var peaks = TrimRangeMath.Downsample(new double[] { 1, 0.5 }, 4);
        Assert.Equal(4, peaks.Length);
        Assert.Equal(new[] { 1.0, 1.0, 0.5, 0.5 }, peaks);
    }

    [Fact]
    public void Downsample_Of_Nothing_Or_Silence_Is_All_Zero()
    {
        Assert.Equal(new double[4], TrimRangeMath.Downsample((IReadOnlyList<double>?)null, 4));
        Assert.Equal(new double[4], TrimRangeMath.Downsample(Array.Empty<double>(), 4));
        Assert.Equal(new double[3], TrimRangeMath.Downsample(new double[] { 0, 0, 0, 0 }, 3));
    }

    [Fact]
    public void Downsample_Skips_Non_Finite_Values()
    {
        var peaks = TrimRangeMath.Downsample(new double[] { double.NaN, double.PositiveInfinity, 0.5, double.NegativeInfinity }, 2);
        Assert.Equal(new[] { 0.0, 1.0 }, peaks);
    }

    [Fact]
    public void Downsample_Clamps_The_Bar_Count()
    {
        Assert.Single(TrimRangeMath.Downsample(new double[] { 1, 2, 3 }, -5));
        Assert.Equal(TrimRangeMath.MaxBars, TrimRangeMath.Downsample(new double[] { 1, 2, 3 }, 1_000_000).Length);
    }

    [Fact]
    public void Downsample_Reads_Huge_Input_With_A_Stride_And_Keeps_The_Shape()
    {
        // 6 million floats: read with a stride of 3, so at most two million values are visited.
        var count = 6_000_000;
        var visited = 0L;
        var data = new CountingList(count, i => (float)Math.Sin(i / (double)count * Math.PI), () => visited++);
        var peaks = TrimRangeMath.Downsample(data, 100);

        Assert.Equal(100, peaks.Length);
        Assert.True(visited <= TrimRangeMath.MaxInputSamples + 100, $"visited {visited} samples");
        // The half-sine peaks in the middle and fades towards both ends.
        Assert.True(peaks[50] > 0.99);
        Assert.True(peaks[2] < peaks[25]);
        Assert.True(peaks[97] < peaks[75]);
    }

    private sealed class CountingList : IReadOnlyList<float>
    {
        private readonly Func<int, float> _at;
        private readonly Action _hit;
        public CountingList(int count, Func<int, float> at, Action hit) { Count = count; _at = at; _hit = hit; }
        public int Count { get; }
        public float this[int index] { get { _hit(); return _at(index); } }
        public IEnumerator<float> GetEnumerator() => throw new NotSupportedException();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => throw new NotSupportedException();
    }

    // --- Ruler ---------------------------------------------------------------------------------

    [Theory]
    [InlineData(30, 5)]
    [InlineData(12, 2)]
    [InlineData(3, 0.5)]
    [InlineData(100, 10)]
    [InlineData(3725, 600)]
    public void TickInterval_Gives_At_Most_Ten_Divisions(double duration, double expected)
    {
        var interval = TrimRangeMath.TickInterval(duration);
        Assert.Equal(expected, interval);
        Assert.True(duration / interval <= 10.0001);
    }
}

public class MediaTimeTests
{
    [Theory]
    [InlineData(0, 0, "0:00")]
    [InlineData(5, 0, "0:05")]
    [InlineData(59.9, 0, "0:59")]
    [InlineData(60, 0, "1:00")]
    [InlineData(83, 0, "1:23")]
    [InlineData(3599, 0, "59:59")]
    [InlineData(3600, 0, "1:00:00")]
    [InlineData(3725, 0, "1:02:05")]
    [InlineData(36000, 0, "10:00:00")]
    [InlineData(6.5, 1, "0:06.5")]
    [InlineData(0.3, 1, "0:00.3")]
    [InlineData(65.25, 2, "1:05.25")]
    [InlineData(1.005, 3, "0:01.005")]
    public void Format_Shows_Clock_Time(double seconds, int decimals, string expected)
        => Assert.Equal(expected, MediaTime.Format(seconds, decimals));

    [Theory]
    [InlineData(-5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Format_Reads_Invalid_Input_As_Zero(double seconds)
        => Assert.Equal("0:00", MediaTime.Format(seconds));

    [Fact]
    public void Format_Clamps_Decimals()
    {
        Assert.Equal("0:01", MediaTime.Format(1.5, -2));
        Assert.Equal("0:01.500", MediaTime.Format(1.5, 9));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(5, 0)]
    [InlineData(0.5, 1)]
    [InlineData(0.1, 1)]
    [InlineData(0.05, 2)]
    [InlineData(0.001, 3)]
    [InlineData(0.0001, 3)]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    public void DecimalsForStep(double step, int expected)
        => Assert.Equal(expected, MediaTime.DecimalsForStep(step));
}
