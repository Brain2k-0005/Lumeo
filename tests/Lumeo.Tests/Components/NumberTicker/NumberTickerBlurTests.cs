using Bunit;
using Xunit;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.NumberTicker;

/// <summary>NumberTicker speed blur (#687): the parameters reach the animated element as data attributes the
/// JS reads; the blur itself is verified in a real browser.</summary>
public class NumberTickerBlurTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public NumberTickerBlurTests()
    {
        _ctx.AddLumeoServices();
        _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js").Mode = Bunit.JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private AngleSharp.Dom.IElement Ticker(Action<ComponentParameterCollectionBuilder<Lumeo.NumberTicker>>? more = null) =>
        _ctx.Render<Lumeo.NumberTicker>(p => { p.Add(n => n.Value, 100); more?.Invoke(p); })
            .Find("span[data-blur-strength]");

    [Fact]
    public void Defaults_Are_Strength_1_And_MaxBlur_14()
    {
        var el = Ticker();
        Assert.Equal("1", el.GetAttribute("data-blur-strength"));
        Assert.Equal("14", el.GetAttribute("data-max-blur"));
    }

    [Fact]
    public void Custom_Values_Are_Forwarded_With_Invariant_Formatting()
    {
        var el = Ticker(p => p.Add(n => n.BlurStrength, 2.5).Add(n => n.MaxBlur, 6));
        Assert.Equal("2.5", el.GetAttribute("data-blur-strength"));
        Assert.Equal("6", el.GetAttribute("data-max-blur"));
    }

    [Fact]
    public void Zero_Strength_Disables_The_Effect()
    {
        Assert.Equal("0", Ticker(p => p.Add(n => n.BlurStrength, 0)).GetAttribute("data-blur-strength"));
    }

    [Fact]
    public void Negative_And_NonFinite_Values_Are_Clamped_To_Zero()
    {
        var el = Ticker(p => p.Add(n => n.BlurStrength, -3).Add(n => n.MaxBlur, double.NaN));
        Assert.Equal("0", el.GetAttribute("data-blur-strength"));
        Assert.Equal("0", el.GetAttribute("data-max-blur"));
    }

    [Fact]
    public void Blur_Settings_Sit_On_The_Same_Element_The_Ticker_Animates()
    {
        var cut = _ctx.Render<Lumeo.NumberTicker>(p => p.Add(n => n.Value, 100));
        var el = cut.Find("span[data-blur-strength]");
        Assert.StartsWith("lumeo-ticker-", el.GetAttribute("id"));
    }
}
