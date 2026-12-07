using System.Globalization;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.PhotoStraightenTests;

/// <summary>Records the PhotoStraighten interop calls (the default interface methods are no-ops).</summary>
public class StraightenInterop : TrackingInteropService, IComponentInteropService
{
    public List<string> Inits { get; } = new();
    public List<(string id, double angle, bool animate)> Sets { get; } = new();
    public List<string> Configures { get; } = new();
    public List<string> Disposes { get; } = new();
    public object? LastOptions { get; private set; }
    public object? LastRef { get; private set; }
    public bool ThrowDisconnectedOnDispose { get; set; }

    ValueTask IComponentInteropService.MotionStraightenInit<T>(string elementId, DotNetObjectReference<T> dotNetRef, object options)
    {
        Inits.Add(elementId); LastOptions = options; LastRef = dotNetRef; return ValueTask.CompletedTask;
    }
    ValueTask IComponentInteropService.MotionStraightenSet(string elementId, double angle, bool animate)
    {
        Sets.Add((elementId, angle, animate)); return ValueTask.CompletedTask;
    }
    ValueTask IComponentInteropService.MotionStraightenConfigure(string elementId, object options)
    {
        Configures.Add(elementId); LastOptions = options; return ValueTask.CompletedTask;
    }
    ValueTask IComponentInteropService.MotionDisposeStraighten(string elementId)
    {
        Disposes.Add(elementId);
        if (ThrowDisconnectedOnDispose) throw new JSDisconnectedException("gone");
        return ValueTask.CompletedTask;
    }
}

public class PhotoStraightenCoverScaleTests
{
    private static bool Covers(double angleDeg, double aspect, double s)
    {
        // Crop W x H (a = W/H, H = 1) centred at the origin; the photo is the same box scaled by s and
        // rotated by the angle. Every crop corner, mapped into the photo's own frame, must lie inside it.
        double w = aspect, h = 1;
        var t = -angleDeg * Math.PI / 180;
        foreach (var (cx, cy) in new[] { (w / 2, h / 2), (-w / 2, h / 2), (w / 2, -h / 2), (-w / 2, -h / 2) })
        {
            var px = cx * Math.Cos(t) - cy * Math.Sin(t);
            var py = cx * Math.Sin(t) + cy * Math.Cos(t);
            if (Math.Abs(px) > s * w / 2 + 1e-9 || Math.Abs(py) > s * h / 2 + 1e-9) return false;
        }
        return true;
    }

    [Fact]
    public void Zero_Degrees_Needs_No_Zoom() => Assert.Equal(1.0, Lumeo.PhotoStraighten.CoverScale(0, 4.0 / 3.0), 10);

    [Fact]
    public void Forty_Five_Degrees_Four_By_Three()
        => Assert.Equal(Math.Cos(Math.PI / 4) * (1 + 4.0 / 3.0), Lumeo.PhotoStraighten.CoverScale(45, 4.0 / 3.0), 10);

    [Fact]
    public void Forty_Five_Degrees_Square_Is_Root_Two()
        => Assert.Equal(Math.Sqrt(2), Lumeo.PhotoStraighten.CoverScale(45, 1), 10);

    [Fact]
    public void Positive_And_Negative_Angles_Are_Symmetric()
        => Assert.Equal(Lumeo.PhotoStraighten.CoverScale(12.5, 16.0 / 9.0), Lumeo.PhotoStraighten.CoverScale(-12.5, 16.0 / 9.0), 12);

    [Fact]
    public void Portrait_And_Landscape_Ratios_Give_The_Same_Scale()
        => Assert.Equal(Lumeo.PhotoStraighten.CoverScale(20, 4.0 / 3.0), Lumeo.PhotoStraighten.CoverScale(20, 3.0 / 4.0), 12);

    [Theory]
    [InlineData(0)]
    [InlineData(double.NaN)]
    [InlineData(-2)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_Aspect_Counts_As_Square(double aspect)
        => Assert.Equal(Lumeo.PhotoStraighten.CoverScale(30, 1), Lumeo.PhotoStraighten.CoverScale(30, aspect), 12);

    [Fact]
    public void Invalid_Angle_Is_One()
    {
        Assert.Equal(1.0, Lumeo.PhotoStraighten.CoverScale(double.NaN, 1.5));
        Assert.Equal(1.0, Lumeo.PhotoStraighten.CoverScale(double.PositiveInfinity, 1.5));
    }

    [Theory]
    [InlineData(4.2, 4.0 / 3.0)]
    [InlineData(-17.3, 16.0 / 9.0)]
    [InlineData(45, 4.0 / 3.0)]
    [InlineData(-45, 1)]
    [InlineData(30, 3.0 / 4.0)]
    [InlineData(10, 2.39)]
    public void Scale_Covers_The_Crop_And_Is_Minimal(double angle, double aspect)
    {
        var s = Lumeo.PhotoStraighten.CoverScale(angle, aspect);
        Assert.True(Covers(angle, aspect, s), "scale must hide every corner");
        Assert.False(Covers(angle, aspect, s * 0.999), "a smaller scale must expose a corner");
    }

    [Fact]
    public void Scale_Grows_Monotonically_With_The_Angle()
    {
        var prev = 0.0;
        for (var a = 0; a <= 45; a++)
        {
            var s = Lumeo.PhotoStraighten.CoverScale(a, 4.0 / 3.0);
            Assert.True(s >= prev);
            prev = s;
        }
    }

    [Fact]
    public void TransformCss_Is_Culture_Invariant_Rotate_Then_Scale()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var css = Lumeo.PhotoStraighten.TransformCss(-4.2, 4.0 / 3.0);
            Assert.StartsWith("rotate(-4.2deg) scale(1.0", css);
            Assert.DoesNotContain(",", css);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }
}

public class PhotoStraightenTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly StraightenInterop _interop = new();

    public PhotoStraightenTests()
    {
        _ctx.AddLumeoServices();
        _ctx.Services.AddSingleton<IComponentInteropService>(_interop);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.PhotoStraighten> Render(Action<ComponentParameterCollectionBuilder<Lumeo.PhotoStraighten>>? configure = null) =>
        _ctx.Render<Lumeo.PhotoStraighten>(p =>
        {
            p.Add(c => c.Src, "photo.jpg");
            configure?.Invoke(p);
        });

    private static void Key(IRenderedComponent<Lumeo.PhotoStraighten> cut, string key, bool shift = false) =>
        cut.Find("[role='slider']").KeyDown(new KeyboardEventArgs { Key = key, ShiftKey = shift });

    [Fact]
    public void Renders_Photo_And_Slider_Semantics()
    {
        var cut = Render(p => p.Add(c => c.Alt, "A lake"));
        var img = cut.Find("img");
        Assert.Equal("photo.jpg", img.GetAttribute("src"));
        Assert.Equal("A lake", img.GetAttribute("alt"));
        var slider = cut.Find("[role='slider']");
        Assert.Equal("0", slider.GetAttribute("tabindex"));
        Assert.Equal("-45", slider.GetAttribute("aria-valuemin"));
        Assert.Equal("45", slider.GetAttribute("aria-valuemax"));
        Assert.Equal("0", slider.GetAttribute("aria-valuenow"));
        Assert.Equal("0 degrees", slider.GetAttribute("aria-valuetext"));
        Assert.Equal("Straighten", slider.GetAttribute("aria-label"));
    }

    [Fact]
    public void Frame_Uses_The_Aspect_Ratio()
    {
        var def = Render();
        Assert.Contains("aspect-ratio:1.33333", def.Find("[data-ps-frame]").GetAttribute("style"));
        var wide = Render(p => p.Add(c => c.AspectRatio, 16.0 / 9.0));
        Assert.Contains("aspect-ratio:1.77778", wide.Find("[data-ps-frame]").GetAttribute("style"));
        var bad = Render(p => p.Add(c => c.AspectRatio, -1.0));
        Assert.Contains("aspect-ratio:1.33333", bad.Find("[data-ps-frame]").GetAttribute("style"));
    }

    [Fact]
    public void Initial_Angle_Is_Applied_To_The_Image_With_Cover_Scale()
    {
        var cut = Render(p => p.Add(c => c.Angle, -4.2));
        var style = cut.Find("img").GetAttribute("style")!;
        Assert.Contains("rotate(-4.2deg)", style);
        Assert.Contains("scale(" + Lumeo.PhotoStraighten.CoverScale(-4.2, 4.0 / 3.0).ToString("0.#####", CultureInfo.InvariantCulture), style);
        Assert.Equal("-4.2 degrees", cut.Find("[role='slider']").GetAttribute("aria-valuetext"));
    }

    [Fact]
    public void Singular_Degree_And_No_Negative_Zero_In_ValueText()
    {
        Assert.Equal("1 degree", Render(p => p.Add(c => c.Angle, 1.0)).Find("[role='slider']").GetAttribute("aria-valuetext"));
        Assert.Equal("2.5 degrees", Render(p => p.Add(c => c.Angle, 2.5)).Find("[role='slider']").GetAttribute("aria-valuetext"));
        Assert.Equal("0 degrees", Render(p => p.Add(c => c.Angle, -0.01)).Find("[role='slider']").GetAttribute("aria-valuetext"));
    }

    [Fact]
    public void Angle_Is_Clamped_To_Plus_Minus_45_And_Min_Max()
    {
        Assert.Equal("45", Render(p => p.Add(c => c.Angle, 90.0)).Find("[role='slider']").GetAttribute("aria-valuenow"));
        var cut = Render(p => p.Add(c => c.Min, -10.0).Add(c => c.Max, 10.0).Add(c => c.Angle, -30.0));
        var slider = cut.Find("[role='slider']");
        Assert.Equal("-10", slider.GetAttribute("aria-valuemin"));
        Assert.Equal("10", slider.GetAttribute("aria-valuemax"));
        Assert.Equal("-10", slider.GetAttribute("aria-valuenow"));
        // Limits can never exceed the hard +-45 range.
        var wide = Render(p => p.Add(c => c.Min, -90.0).Add(c => c.Max, 90.0));
        Assert.Equal("-45", wide.Find("[role='slider']").GetAttribute("aria-valuemin"));
    }

    [Fact]
    public void Out_Of_Range_Bound_Angle_Is_Reported_Back_Clamped()
    {
        var reported = new List<double>();
        Render(p => p.Add(c => c.Angle, 80.0).Add(c => c.AngleChanged, EventCallback.Factory.Create<double>(this, reported.Add)));
        Assert.Equal(new[] { 45.0 }, reported);
    }

    [Fact]
    public void Ruler_Has_A_Tick_Per_Degree_And_A_Label_Every_Fifteen()
    {
        var cut = Render();
        Assert.Equal(91, cut.FindAll(".lumeo-ps-tick").Count);
        var labels = cut.FindAll(".lumeo-ps-tick-label").Select(l => l.TextContent).ToArray();
        Assert.Equal(new[] { "-45°", "-30°", "-15°", "0°", "15°", "30°", "45°" }, labels);
    }

    [Fact]
    public void Auto_Is_Hidden_Without_Tilt_And_Shown_With_It()
    {
        Assert.Empty(Render().FindAll("[data-ps-auto]"));
        Assert.Single(Render(p => p.Add(c => c.Tilt, 4.2)).FindAll("[data-ps-auto]"));
        Assert.Single(Render().FindAll("[data-ps-reset]"));
    }

    [Fact]
    public void Auto_Rotates_To_Minus_Tilt_And_Commits()
    {
        double? changed = null, committed = null;
        var cut = Render(p => p
            .Add(c => c.Tilt, 4.2)
            .Add(c => c.AngleChanged, EventCallback.Factory.Create<double>(this, v => changed = v))
            .Add(c => c.OnAngleCommit, EventCallback.Factory.Create<double>(this, v => committed = v)));
        cut.Find("[data-ps-auto]").Click();
        Assert.Equal(-4.2, changed);
        Assert.Equal(-4.2, committed);
        Assert.Equal("-4.2 degrees", cut.Find("[role='slider']").GetAttribute("aria-valuetext"));
        Assert.Contains(_interop.Sets, s => Math.Abs(s.angle - -4.2) < 1e-9 && s.animate);
    }

    [Fact]
    public void Reset_Returns_To_Zero()
    {
        var cut = Render(p => p.Add(c => c.Angle, 12.0).Add(c => c.Tilt, 3.0));
        double? committed = null;
        cut.Render(p => p.Add(c => c.OnAngleCommit, EventCallback.Factory.Create<double>(this, v => committed = v)));
        cut.Find("[data-ps-reset]").Click();
        Assert.Equal(0.0, committed);
        Assert.Equal("0", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Reset_At_Zero_Does_Not_Commit()
    {
        var commits = 0;
        var cut = Render(p => p.Add(c => c.OnAngleCommit, EventCallback.Factory.Create<double>(this, _ => commits++)));
        cut.Find("[data-ps-reset]").Click();
        Assert.Equal(0, commits);
    }

    [Fact]
    public void Arrow_Keys_Step_One_Tenth_And_Shift_One_Degree()
    {
        var cut = Render();
        Key(cut, "ArrowRight");
        Assert.Equal("0.1", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
        Key(cut, "ArrowRight");
        Assert.Equal("0.2", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
        Key(cut, "ArrowLeft", shift: true);
        Assert.Equal("-0.8", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
        Key(cut, "PageUp");
        Assert.Equal("4.2", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
        Key(cut, "PageDown");
        Assert.Equal("-0.8", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Float_Drift_Does_Not_Accumulate_Over_Many_Steps()
    {
        var cut = Render();
        for (var i = 0; i < 30; i++) Key(cut, "ArrowRight");
        Assert.Equal("3", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Home_End_Jump_To_The_Limits_And_Zero_Resets()
    {
        var cut = Render(p => p.Add(c => c.Min, -20.0).Add(c => c.Max, 30.0));
        Key(cut, "End");
        Assert.Equal("30", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
        Key(cut, "Home");
        Assert.Equal("-20", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
        Key(cut, "0");
        Assert.Equal("0", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Escape_Is_Not_Handled()
    {
        var changes = 0;
        var cut = Render(p => p.Add(c => c.Angle, 5.0).Add(c => c.AngleChanged, EventCallback.Factory.Create<double>(this, _ => changes++)));
        Key(cut, "Escape");
        Assert.Equal(0, changes);
        Assert.Equal("5", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Keys_Stop_At_The_Limits_And_Do_Not_Re_Commit()
    {
        var commits = 0;
        var cut = Render(p => p.Add(c => c.Angle, 45.0).Add(c => c.OnAngleCommit, EventCallback.Factory.Create<double>(this, _ => commits++)));
        Key(cut, "ArrowRight");
        Assert.Equal("45", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
        Assert.Equal(0, commits);
    }

    [Fact]
    public void Keyboard_Registers_Prevent_Default_For_Navigation_Keys()
    {
        var cut = Render();
        var rules = _interop.RegisterPreventDefaultKeysRules.Single().Value.Select(r => r.Key).ToArray();
        Assert.Contains("ArrowLeft", rules);
        Assert.Contains("Home", rules);
        Assert.DoesNotContain("Escape", rules);
    }

    [Fact]
    public async Task Js_Callback_Streams_Changes_And_Commits_On_Settle()
    {
        var changes = new List<double>();
        var commits = new List<double>();
        var cut = Render(p => p
            .Add(c => c.AngleChanged, EventCallback.Factory.Create<double>(this, changes.Add))
            .Add(c => c.OnAngleCommit, EventCallback.Factory.Create<double>(this, commits.Add)));
        await cut.InvokeAsync(() => cut.Instance.OnStraightenAngle(2.5, false));
        await cut.InvokeAsync(() => cut.Instance.OnStraightenAngle(3.5, false));
        Assert.Equal(new[] { 2.5, 3.5 }, changes);
        Assert.Empty(commits);
        await cut.InvokeAsync(() => cut.Instance.OnStraightenAngle(3.5, true));
        Assert.Equal(new[] { 3.5 }, commits);
        Assert.Equal("3.5 degrees", cut.Find("[role='slider']").GetAttribute("aria-valuetext"));
        // The JS-owned frame value is not pushed back to JS.
        Assert.Empty(_interop.Sets);
    }

    [Fact]
    public async Task Js_Callback_Is_Clamped_To_The_Range()
    {
        var cut = Render(p => p.Add(c => c.Max, 10.0));
        await cut.InvokeAsync(() => cut.Instance.OnStraightenAngle(30, true));
        Assert.Equal("10", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Js_Is_Initialised_Once_With_Options()
    {
        var cut = Render(p => p.Add(c => c.Angle, 3.0).Add(c => c.Min, -20.0));
        Assert.Single(_interop.Inits);
        var o = (Dictionary<string, object?>)_interop.LastOptions!;
        Assert.Equal(3.0, o["angle"]);
        Assert.Equal(-20.0, o["min"]);
        Assert.Equal(45.0, o["max"]);
        Assert.NotNull(_interop.LastRef);
        cut.Render(p => p.Add(c => c.Alt, "changed"));
        Assert.Single(_interop.Inits);
    }

    [Fact]
    public void Parent_Changing_The_Angle_Pushes_It_To_Js()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Angle, 7.0));
        Assert.Contains(_interop.Sets, s => s.angle == 7.0);
        Assert.Equal("7", cut.Find("[role='slider']").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Aspect_Or_Range_Change_Reconfigures_Js()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.AspectRatio, 1.0));
        Assert.Single(_interop.Configures);
        cut.Render(p => p.Add(c => c.Max, 20.0));
        Assert.Equal(2, _interop.Configures.Count);
    }

    [Fact]
    public async Task Dispose_Tears_Down_Js_And_Swallows_Disconnect()
    {
        var cut = Render();
        _interop.ThrowDisconnectedOnDispose = true;
        var ex = await Record.ExceptionAsync(async () => await _ctx.DisposeAsync());
        Assert.Null(ex);
        Assert.Single(_interop.Disposes);
        Assert.Single(_interop.RegisterPreventDefaultKeysElementIds);
    }

    [Fact]
    public void Class_And_Attributes_Reach_The_Root()
    {
        var cut = Render(p => p.Add(c => c.Class, "w-full").AddUnmatched("data-x", "1"));
        var root = cut.Find("[data-slot='photo-straighten']");
        Assert.Contains("w-full", root.GetAttribute("class"));
        Assert.Contains("lumeo-photo-straighten", root.GetAttribute("class"));
        Assert.Equal("1", root.GetAttribute("data-x"));
    }
}
