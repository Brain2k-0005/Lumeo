using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.FocusLensTests;

public class FocusLensTests : IAsyncLifetime
{
    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"./_content/Lumeo.Motion/js/focus-lens.js?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public FocusLensTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.FocusLens> Render(Action<ComponentParameterCollectionBuilder<Lumeo.FocusLens>>? configure = null)
        => _ctx.Render<Lumeo.FocusLens>(p =>
        {
            p.Add(c => c.Src, "pic.png").Add(c => c.Alt, "A street map");
            configure?.Invoke(p);
        });

    private static Dictionary<string, object?> InitOptions(BunitJSModuleInterop m)
        => (Dictionary<string, object?>)m.Invocations.First(i => i.Identifier == "init").Arguments[4]!;

    [Fact]
    public void Renders_Image_And_A_Labelled_Focusable_Group()
    {
        var cut = Render();
        var root = cut.Find(".lumeo-focus-lens");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("A street map", root.GetAttribute("aria-label"));
        Assert.Equal("0", root.GetAttribute("tabindex"));
        var img = cut.Find("img.lumeo-focus-lens-img");
        Assert.Equal("pic.png", img.GetAttribute("src"));
        Assert.Equal("true", cut.Find(".lumeo-focus-lens-glass").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Keyboard_Hint_Is_Localised_And_Described_By_The_Root()
    {
        var cut = Render();
        var hintId = cut.Find(".lumeo-focus-lens").GetAttribute("aria-describedby");
        var hint = cut.Find("#" + hintId);
        Assert.Contains("Arrow keys", hint.TextContent);
    }

    [Fact]
    public void Description_Replaces_The_Hint()
    {
        var cut = Render(p => p.Add(c => c.Description, "Use the arrows."));
        var hintId = cut.Find(".lumeo-focus-lens").GetAttribute("aria-describedby");
        Assert.Equal("Use the arrows.", cut.Find("#" + hintId).TextContent);
    }

    [Fact]
    public void Disabled_Leaves_The_Tab_Order()
    {
        var cut = Render(p => p.Add(c => c.Disabled, true));
        var root = cut.Find(".lumeo-focus-lens");
        Assert.False(root.HasAttribute("tabindex"));
        Assert.Equal("true", root.GetAttribute("aria-disabled"));
        Assert.Equal("true", root.GetAttribute("data-disabled"));
    }

    [Fact]
    public void Mounting_Imports_The_Module_And_Inits_With_Options()
    {
        Render(p => p.Add(c => c.Zoom, 3).Add(c => c.LensSize, 180).Add(c => c.ShowOnHover, false));
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "import"
            && i.Arguments.Any(a => a is string s && s.StartsWith("./_content/Lumeo.Motion/js/focus-lens.js")));
        var o = InitOptions(_module);
        Assert.Equal(3.0, (double)o["zoom"]!);
        Assert.Equal(180, (int)o["lensSize"]!);
        Assert.Equal(false, o["showOnHover"]);
    }

    [Theory]
    [InlineData(0.1, 1.2)]
    [InlineData(100.0, 8.0)]
    [InlineData(2.5, 2.5)]
    public void Zoom_Is_Clamped(double given, double expected)
    {
        Render(p => p.Add(c => c.Zoom, given));
        Assert.Equal(expected, (double)InitOptions(_module)["zoom"]!);
    }

    [Fact]
    public void Lens_Size_Rim_And_Softness_Are_Clamped()
    {
        Render(p => p.Add(c => c.LensSize, 9999).Add(c => c.RimBend, 5).Add(c => c.Softness, 5));
        var o = InitOptions(_module);
        Assert.Equal(400, (int)o["lensSize"]!);
        Assert.Equal(1.0, (double)o["rimBend"]!);
        Assert.Equal(0.9, (double)o["softness"]!);

        Render(p => p.Add(c => c.LensSize, 2).Add(c => c.RimBend, -1).Add(c => c.Softness, -1));
        var low = (Dictionary<string, object?>)_module.Invocations.Where(i => i.Identifier == "init").Last().Arguments[4]!;
        Assert.Equal(48, (int)low["lensSize"]!);
        Assert.Equal(0.0, (double)low["rimBend"]!);
        Assert.Equal(0.0, (double)low["softness"]!);
    }

    [Fact]
    public void Changing_Parameters_Pushes_An_Update_To_The_Module()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Src, "pic.png").Add(c => c.Alt, "A street map").Add(c => c.Zoom, 4));
        var update = _module.Invocations.Last(i => i.Identifier == "update");
        Assert.Equal(4.0, (double)((Dictionary<string, object?>)update.Arguments[1]!)["zoom"]!);
    }

    [Fact]
    public async Task Key_Zoom_From_JS_Raises_ZoomChanged_Clamped_And_Announces()
    {
        double? seen = null;
        var cut = Render(p => p.Add(c => c.ZoomChanged, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<double>(this, z => seen = z)));
        await cut.InvokeAsync(() => cut.Instance.OnLensZoom(3.25));
        Assert.Equal(3.25, seen);
        Assert.Contains("3.25", cut.Find("[aria-live=polite]").TextContent);

        await cut.InvokeAsync(() => cut.Instance.OnLensZoom(99));
        Assert.Equal(8.0, seen);
    }

    [Fact]
    public async Task A_Zoom_The_User_Keyed_In_Survives_An_Unrelated_Re_Render()
    {
        var cut = Render(p => p.Add(c => c.Zoom, 2));
        await cut.InvokeAsync(() => cut.Instance.OnLensZoom(5));
        cut.Render(p => p.Add(c => c.Src, "pic.png").Add(c => c.Alt, "A street map").Add(c => c.Zoom, 2).Add(c => c.Radius, 20));
        // Any update pushed after the key press carries the user's 5, never the unchanged parameter value.
        foreach (var update in _module.Invocations.Where(i => i.Identifier == "update"))
            Assert.Equal(5.0, (double)((Dictionary<string, object?>)update.Arguments[1]!)["zoom"]!);
    }

    [Fact]
    public async Task Position_Callback_Gets_Clamped_Fractions_And_Null_When_Hidden()
    {
        var points = new List<Lumeo.FocusLens.LensPoint?>();
        var cut = Render(p => p.Add(c => c.OnPositionChanged,
            Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.FocusLens.LensPoint?>(this, pt => points.Add(pt))));
        await cut.InvokeAsync(() => cut.Instance.OnLensPosition(0.25, 1.7));
        await cut.InvokeAsync(() => cut.Instance.OnLensHidden());
        Assert.Equal(new Lumeo.FocusLens.LensPoint(0.25, 1.0), points[0]);
        Assert.Null(points[1]);
    }

    [Fact]
    public void Shape_Radius_And_MaxWidth_Reach_The_Root()
    {
        var cut = Render(p => p
            .Add(c => c.Shape, Lumeo.FocusLens.LensShape.Rounded)
            .Add(c => c.Radius, 500)
            .Add(c => c.MaxWidth, 300));
        var root = cut.Find(".lumeo-focus-lens");
        Assert.Equal("rounded", root.GetAttribute("data-shape"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-focus-lens-radius: 64px", style);
        Assert.Contains("max-width: 300px", style);
    }

    [Fact]
    public void Class_Style_And_Attributes_Pass_Through()
    {
        var cut = Render(p => p.Add(c => c.Class, "extra").AddUnmatched("style", "--lumeo-focus-lens-rim: red").AddUnmatched("data-x", "1"));
        var root = cut.Find(".lumeo-focus-lens");
        Assert.Contains("extra", root.GetAttribute("class"));
        Assert.Equal("1", root.GetAttribute("data-x"));
        Assert.Contains("--lumeo-focus-lens-rim: red", root.GetAttribute("style"));
        Assert.Contains("--lumeo-focus-lens-radius", root.GetAttribute("style"));
    }

    [Fact]
    public async Task Disposing_Disposes_The_JS_Side_And_The_Module()
    {
        var cut = Render();
        await _ctx.DisposeComponentsAsync();
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task Disposing_After_The_Circuit_Is_Gone_Does_Not_Throw()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render();
        await _ctx.DisposeComponentsAsync();
        Assert.NotNull(cut);
    }

    [Fact]
    public async Task Callbacks_After_Disposal_Are_Ignored()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnPositionChanged,
            Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.FocusLens.LensPoint?>(this, _ => calls++)));
        var instance = cut.Instance;
        await _ctx.DisposeComponentsAsync();
        await instance.OnLensPosition(0.5, 0.5);
        Assert.Equal(0, calls);
    }
}
