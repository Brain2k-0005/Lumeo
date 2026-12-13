using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.InputMask;

/// <summary>
/// A caller-supplied <c>id</c> is splatted onto the &lt;input&gt; after the generated one, so it
/// wins in the DOM. The caret and value sync must look the element up by that same id, or they
/// silently target an element that does not exist.
/// </summary>
public class InputMaskCallerIdTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly TrackingInteropService _interop = new();

    public InputMaskCallerIdTests()
    {
        _ctx.AddLumeoServices();
        _ctx.Services.AddScoped<IComponentInteropService>(_ => _interop);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    [Fact]
    public void Caret_and_value_sync_target_the_caller_supplied_id()
    {
        _interop.InputCaret = 4; // browser caret after typing "1234"
        var cut = _ctx.Render<L.InputMask>(p => p
            .Add(c => c.Mask, "###-###")
            .AddUnmatched("id", "my-mask"));

        Assert.Equal("my-mask", cut.Find("input").GetAttribute("id"));

        cut.Find("input").Input("1234"); // display "123-4" differs from typed text: caret read, value written, caret restored

        Assert.True(_interop.GetInputCaretCallCount > 0);
        Assert.NotEmpty(_interop.SetInputCaretCalls);
        Assert.All(_interop.SetInputCaretCalls, c => Assert.Equal("my-mask", c.ElementId));
        Assert.NotEmpty(_interop.SetInputValueCalls);
        Assert.All(_interop.SetInputValueCalls, c => Assert.Equal("my-mask", c.ElementId));
    }

    [Fact]
    public void Without_a_caller_id_the_generated_id_is_used_everywhere()
    {
        _interop.InputCaret = 4;
        var cut = _ctx.Render<L.InputMask>(p => p.Add(c => c.Mask, "###-###"));
        var id = cut.Find("input").GetAttribute("id");
        Assert.False(string.IsNullOrEmpty(id));

        cut.Find("input").Input("1234");

        Assert.All(_interop.SetInputCaretCalls, c => Assert.Equal(id, c.ElementId));
    }
}
