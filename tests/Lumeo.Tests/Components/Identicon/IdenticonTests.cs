using Bunit;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.IdenticonTests;

public class IdenticonTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    public IdenticonTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.Identicon> Render(Action<ComponentParameterCollectionBuilder<L.Identicon>> p) => _ctx.Render<L.Identicon>(p);

    [Fact]
    public void Same_Value_Renders_Identical_Markup()
    {
        var a = Render(p => p.Add(x => x.Value, "ada@example.com")).Find("svg").InnerHtml;
        var b = Render(p => p.Add(x => x.Value, "ada@example.com")).Find("svg").InnerHtml;
        Assert.Equal(a, b);
    }

    [Fact]
    public void Different_Values_Render_Different_Patterns()
    {
        var paths = new[] { "ada", "grace", "linus", "margaret", "dennis" }
            .Select(v => Render(p => p.Add(x => x.Value, v)).Find("path").GetAttribute("d"))
            .Distinct().Count();
        Assert.True(paths >= 4, $"expected distinct patterns, got {paths}");
    }

    [Fact]
    public void Pattern_Is_Pinned_For_A_Known_Value()
    {
        // SHA-256 over UTF-8 is stable across processes and platforms. This guards against an accidental algorithm
        // change, and against string.GetHashCode creeping in (it is randomised per process).
        var cells = IdenticonPattern.Cells("lumeo", 5);
        var grid = string.Join("/", Enumerable.Range(0, 5).Select(r => string.Concat(Enumerable.Range(0, 5).Select(c => cells[r, c] ? '#' : '.'))));
        Assert.Equal("#####/#.#.#/.###./#####/.###.", grid);
        Assert.Equal(System.Security.Cryptography.SHA256.HashData("lumeo"u8.ToArray())[0], IdenticonPattern.ColorByte("lumeo"));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(8)]
    public void Pattern_Is_Mirrored_Horizontally(int size)
    {
        var cells = IdenticonPattern.Cells("mirror-me", size);
        for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++)
                Assert.Equal(cells[r, c], cells[r, size - 1 - c]);
    }

    [Theory]
    [InlineData(0, "0 0 3 3")]
    [InlineData(-4, "0 0 3 3")]
    [InlineData(3, "0 0 3 3")]
    [InlineData(5, "0 0 5 5")]
    [InlineData(8, "0 0 8 8")]
    [InlineData(99, "0 0 8 8")]
    public void IdenticonSize_Is_Clamped_To_3_8(int requested, string viewBox)
    {
        var svg = Render(p => p.Add(x => x.Value, "x").Add(x => x.IdenticonSize, requested)).Find("svg");
        Assert.Equal(viewBox, svg.GetAttribute("viewBox"));
    }

    [Fact]
    public void Empty_Value_Draws_Nothing()
    {
        var cut = Render(p => p.Add(x => x.Value, ""));
        Assert.Empty(cut.FindAll("path"));
        Assert.Equal("true", cut.Find("svg").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Null_Value_Draws_Nothing()
    {
        Assert.Empty(Render(p => { }).FindAll("path"));
    }

    [Fact]
    public void Decorative_By_Default_And_Labelled_On_Request()
    {
        var plain = Render(p => p.Add(x => x.Value, "x")).Find("svg");
        Assert.Equal("true", plain.GetAttribute("aria-hidden"));
        Assert.Null(plain.GetAttribute("role"));

        var named = Render(p => p.Add(x => x.Value, "x").Add(x => x.AriaLabel, "Ada Lovelace")).Find("svg");
        Assert.Equal("img", named.GetAttribute("role"));
        Assert.Equal("Ada Lovelace", named.GetAttribute("aria-label"));
        Assert.Null(named.GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Built_In_Palette_Picks_A_Hue_Slot_Without_Inline_Colour()
    {
        var svg = Render(p => p.Add(x => x.Value, "x")).Find("svg");
        var hue = int.Parse(svg.GetAttribute("data-hue")!);
        Assert.InRange(hue, 0, 11);
        Assert.Null(svg.GetAttribute("style"));
    }

    [Fact]
    public void Custom_Palette_Entry_Becomes_The_Foreground_Variable()
    {
        var svg = Render(p => p.Add(x => x.Value, "x").Add(x => x.Palette, new[] { "#ff0000" })).Find("svg");
        Assert.Contains("--lumeo-identicon-fg: #ff0000", svg.GetAttribute("style"));
        Assert.Null(svg.GetAttribute("data-hue"));
    }

    [Theory]
    [InlineData("red; background: url(x)")]
    [InlineData("red}body{display:none")]
    [InlineData("url(https://evil.test/a.png)")]
    [InlineData("expression(alert(1))")]
    [InlineData("")]
    public void Unsafe_Palette_Entry_Falls_Back_To_The_Built_In_Palette(string entry)
    {
        var svg = Render(p => p.Add(x => x.Value, "x").Add(x => x.Palette, new[] { entry })).Find("svg");
        Assert.Null(svg.GetAttribute("style"));
        Assert.NotNull(svg.GetAttribute("data-hue"));
    }

    [Fact]
    public void CurrentColor_Ignores_Palette()
    {
        var svg = Render(p => p.Add(x => x.Value, "x").Add(x => x.CurrentColor, true).Add(x => x.Palette, new[] { "#ff0000" })).Find("svg");
        Assert.Equal("true", svg.GetAttribute("data-current-color"));
        Assert.Null(svg.GetAttribute("style"));
        Assert.Null(svg.GetAttribute("data-hue"));
    }

    [Fact]
    public void Background_Sets_Variable_Only_When_Safe()
    {
        Assert.Contains("--lumeo-identicon-bg: var(--color-muted)",
            Render(p => p.Add(x => x.Value, "x").Add(x => x.Background, "var(--color-muted)")).Find("svg").GetAttribute("style"));
        Assert.Null(Render(p => p.Add(x => x.Value, "x").Add(x => x.Background, "red;position:fixed")).Find("svg").GetAttribute("style"));
    }

    [Theory]
    [InlineData(Lumeo.Size.Xs, "xs")]
    [InlineData(Lumeo.Size.Sm, "sm")]
    [InlineData(Lumeo.Size.Md, "md")]
    [InlineData(Lumeo.Size.Lg, "lg")]
    [InlineData(Lumeo.Size.Xl, "md")]
    public void Size_Maps_To_Scale_Rung(Lumeo.Size size, string expected)
    {
        Assert.Equal(expected, Render(p => p.Add(x => x.Value, "x").Add(x => x.Size, size)).Find("svg").GetAttribute("data-size"));
    }

    [Fact]
    public void SizeValue_Sets_Size_Variable_And_Rejects_Unsafe()
    {
        Assert.Contains("--lumeo-identicon-size: 3rem", Render(p => p.Add(x => x.Value, "x").Add(x => x.SizeValue, "3rem")).Find("svg").GetAttribute("style"));
        Assert.Null(Render(p => p.Add(x => x.Value, "x").Add(x => x.SizeValue, "3rem;color:red")).Find("svg").GetAttribute("style"));
    }

    [Fact]
    public void Caller_Style_Is_Appended_After_Own_Variables_And_Class_Is_Merged()
    {
        var svg = Render(p => p
            .Add(x => x.Value, "x")
            .Add(x => x.SizeValue, "2rem")
            .Add(x => x.Class, "rounded-full")
            .AddUnmatched("style", "--lumeo-identicon-fg: hotpink")).Find("svg");
        var style = svg.GetAttribute("style")!;
        Assert.StartsWith("--lumeo-identicon-size: 2rem", style);
        Assert.EndsWith("--lumeo-identicon-fg: hotpink", style);
        Assert.Contains("rounded-full", svg.ClassName);
        Assert.Contains("lumeo-identicon", svg.ClassName);
    }
}

public class SafeCssTests
{
    [Theory]
    [InlineData("#fff")]
    [InlineData("#ffaa00")]
    [InlineData("#ffaa0080")]
    [InlineData("rgb(0 0 0 / 50%)")]
    [InlineData("hsl(210, 40%, 50%)")]
    [InlineData("oklch(0.6 0.2 258)")]
    [InlineData("var(--color-primary)")]
    [InlineData("rebeccapurple")]
    [InlineData("currentColor")]
    public void Colours_Accepted(string v) => Assert.True(Lumeo.Internal.SafeCss.IsColor(v));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("red;")]
    [InlineData("red; color: blue")]
    [InlineData("{}")]
    [InlineData("url(x.png)")]
    [InlineData("#12")]
    [InlineData("#gggggg")]
    [InlineData("rgb(0,0,0);x")]
    [InlineData("var(--x, red)")]
    [InlineData("expression(1)")]
    [InlineData("red\\3b")]
    [InlineData("\"red\"")]
    public void Colours_Rejected(string v) => Assert.False(Lumeo.Internal.SafeCss.IsColor(v));

    [Theory]
    [InlineData("0")]
    [InlineData("20px")]
    [InlineData("1.5rem")]
    [InlineData(".5em")]
    [InlineData("100%")]
    [InlineData("calc(100% - 2rem)")]
    [InlineData("clamp(1rem, 4vw, 3rem)")]
    [InlineData("var(--size)")]
    public void Lengths_Accepted(string v) => Assert.True(Lumeo.Internal.SafeCss.IsLength(v));

    [Theory]
    [InlineData("")]
    [InlineData("20")]
    [InlineData("20px;")]
    [InlineData("calc(1px;")]
    [InlineData("calc(1px))")]
    [InlineData("url(x)")]
    [InlineData("auto")]
    public void Lengths_Rejected(string v) => Assert.False(Lumeo.Internal.SafeCss.IsLength(v));

    [Theory]
    [InlineData("16/9", true)]
    [InlineData("16 / 9", true)]
    [InlineData("4/3", true)]
    [InlineData("1.5", true)]
    [InlineData("1", true)]
    [InlineData("0/1", false)]
    [InlineData("16/0", false)]
    [InlineData("auto", false)]
    [InlineData("16/9; x", false)]
    [InlineData("16/9/2", false)]
    [InlineData("", false)]
    [InlineData("-1", false)]
    public void AspectRatio(string v, bool ok) => Assert.Equal(ok, Lumeo.Internal.SafeCss.IsAspectRatio(v));
}
