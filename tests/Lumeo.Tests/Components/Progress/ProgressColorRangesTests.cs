using Bunit;
using Xunit;
using Lumeo;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.Progress;

public class ProgressColorRangesTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public ProgressColorRangesTests()
    {
        _ctx.AddLumeoServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static readonly IReadOnlyList<Lumeo.Progress.ProgressColorRange> Ranges = new[]
    {
        new Lumeo.Progress.ProgressColorRange(0, "var(--color-success)"),
        new Lumeo.Progress.ProgressColorRange(50, "var(--color-warning)"),
        new Lumeo.Progress.ProgressColorRange(80, "var(--color-destructive)"),
    };

    private IRenderedComponent<Lumeo.Progress> Render(int value, IReadOnlyList<Lumeo.Progress.ProgressColorRange>? ranges,
        Action<ComponentParameterCollectionBuilder<Lumeo.Progress>>? more = null) =>
        _ctx.Render<Lumeo.Progress>(p =>
        {
            p.Add(b => b.Value, value).Add(b => b.ColorRanges, ranges);
            more?.Invoke(p);
        });

    private static string? Fill(IRenderedComponent<Lumeo.Progress> cut)
    {
        var style = cut.Find("[role='progressbar']").GetAttribute("style");
        if (style is null) return null;
        const string key = "--lumeo-progress-fill:";
        var i = style.IndexOf(key, StringComparison.Ordinal);
        if (i < 0) return null;
        var rest = style[(i + key.Length)..];
        var end = rest.IndexOf(';');
        return (end < 0 ? rest : rest[..end]).Trim();
    }

    [Theory]
    [InlineData(0, "var(--color-success)")]
    [InlineData(49, "var(--color-success)")]
    [InlineData(50, "var(--color-warning)")]
    [InlineData(79, "var(--color-warning)")]
    [InlineData(80, "var(--color-destructive)")]
    [InlineData(100, "var(--color-destructive)")]
    public void Picks_Range_With_Largest_From_At_Or_Below_Percentage(int value, string expected)
    {
        Assert.Equal(expected, Fill(Render(value, Ranges)));
    }

    [Fact]
    public void Unsorted_Ranges_Give_The_Same_Result()
    {
        var shuffled = new[] { Ranges[2], Ranges[0], Ranges[1] };
        Assert.Equal("var(--color-warning)", Fill(Render(65, shuffled)));
        Assert.Equal("var(--color-success)", Fill(Render(10, shuffled)));
    }

    [Fact]
    public void Equal_From_Last_Wins()
    {
        var ranges = new[]
        {
            new Lumeo.Progress.ProgressColorRange(50, "red"),
            new Lumeo.Progress.ProgressColorRange(50, "blue"),
        };
        Assert.Equal("blue", Fill(Render(70, ranges)));
    }

    [Fact]
    public void Below_Every_From_Uses_Variant_Colour()
    {
        var ranges = new[] { new Lumeo.Progress.ProgressColorRange(30, "red") };
        var cut = Render(10, ranges, p => p.Add(b => b.Variant, Lumeo.Progress.ProgressVariant.Success));
        Assert.Null(Fill(cut));
        Assert.Null(cut.Find("[role='progressbar']").GetAttribute("style"));
        Assert.Equal("success", cut.Find("[role='progressbar']").GetAttribute("data-variant"));
    }

    [Fact]
    public void Value_Above_Max_Clamps_To_Last_Range()
    {
        Assert.Equal("var(--color-destructive)", Fill(Render(250, Ranges)));
    }

    [Fact]
    public void Percentage_Is_Relative_To_Max()
    {
        // 30 of 40 = 75% -> the 50% range.
        Assert.Equal("var(--color-warning)", Fill(Render(30, Ranges, p => p.Add(b => b.Max, 40))));
    }

    [Fact]
    public void Circular_Gets_The_Same_Fill_And_Stroke_Class()
    {
        var cut = Render(90, Ranges, p => p.Add(b => b.Shape, Lumeo.Progress.ProgressShape.Circular));
        Assert.Equal("var(--color-destructive)", Fill(cut));
        var circles = cut.FindAll("circle");
        Assert.Contains("lumeo-progress-stroke", circles[1].GetAttribute("class"));
    }

    [Fact]
    public void Circular_With_Label_Puts_Fill_On_The_Progressbar()
    {
        var cut = Render(60, Ranges, p => p
            .Add(b => b.Shape, Lumeo.Progress.ProgressShape.Circular)
            .Add(b => b.ShowLabel, true));
        Assert.Equal("var(--color-warning)", Fill(cut));
    }

    [Fact]
    public void Linear_Indicator_Paints_From_The_Fill_Variable()
    {
        var cut = Render(60, Ranges);
        var indicator = cut.Find("[role='progressbar'] > div");
        Assert.Contains("lumeo-progress-fill", indicator.GetAttribute("class"));
        // The variant class stays so the markup is unchanged for existing users.
        Assert.Contains("bg-primary", indicator.GetAttribute("class"));
    }

    [Fact]
    public void Without_Ranges_Markup_Is_Unchanged_And_Has_No_Inline_Style()
    {
        var cut = Render(40, null);
        var bar = cut.Find("[role='progressbar']");
        Assert.Null(bar.GetAttribute("style"));
        var indicator = cut.Find("[role='progressbar'] > div");
        Assert.Contains("bg-primary", indicator.GetAttribute("class"));
        Assert.Equal("width: 40%", indicator.GetAttribute("style"));
    }

    [Fact]
    public void Empty_Ranges_Behave_Like_None()
    {
        Assert.Null(Fill(Render(40, Array.Empty<Lumeo.Progress.ProgressColorRange>())));
    }

    [Fact]
    public void Caller_Style_Is_Kept_And_Wins_Over_Range_Fill()
    {
        var cut = _ctx.Render<Lumeo.Progress>(p => p
            .Add(b => b.Value, 60)
            .Add(b => b.ColorRanges, Ranges)
            .AddUnmatched("style", "--lumeo-progress-fill: hotpink; margin: 4px"));
        var style = cut.Find("[role='progressbar']").GetAttribute("style")!;
        Assert.Contains("margin: 4px", style);
        Assert.True(style.LastIndexOf("hotpink", StringComparison.Ordinal) > style.IndexOf("var(--color-warning)", StringComparison.Ordinal));
    }

    [Fact]
    public void Caller_Fill_Override_Without_Ranges_Passes_Through()
    {
        var cut = _ctx.Render<Lumeo.Progress>(p => p
            .Add(b => b.Value, 60)
            .AddUnmatched("style", "--lumeo-progress-fill: hotpink"));
        Assert.Equal("--lumeo-progress-fill: hotpink", cut.Find("[role='progressbar']").GetAttribute("style"));
    }

    [Fact]
    public void Matching_Range_Takes_Precedence_Over_Gradient()
    {
        var cut = Render(60, Ranges, p => p
            .Add(b => b.GradientFrom, "red")
            .Add(b => b.GradientTo, "blue"));
        var indicator = cut.Find("[role='progressbar'] > div");
        Assert.DoesNotContain("gradient", indicator.GetAttribute("style"));
    }

    [Fact]
    public void Gradient_Still_Applies_When_No_Range_Matches()
    {
        var ranges = new[] { new Lumeo.Progress.ProgressColorRange(90, "red") };
        var cut = Render(60, ranges, p => p
            .Add(b => b.GradientFrom, "red")
            .Add(b => b.GradientTo, "blue"));
        Assert.Contains("linear-gradient", cut.Find("[role='progressbar'] > div").GetAttribute("style"));
    }

    [Fact]
    public void Indeterminate_Ignores_Ranges()
    {
        var cut = Render(60, Ranges, p => p.Add(b => b.IsIndeterminate, true));
        Assert.Null(Fill(cut));
    }

    [Fact]
    public void Indeterminate_Animation_Ignores_Ranges()
    {
        var cut = Render(60, Ranges, p => p.Add(b => b.Animation, Lumeo.Progress.ProgressAnimation.Indeterminate));
        Assert.Null(Fill(cut));
    }
}
