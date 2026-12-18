using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.KeycapsTests;

/// <summary>The press sequencing lives in keycaps.js and is checked in a real browser; here: key building, markup, options, methods, callbacks, disposal.</summary>
public class KeycapsTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/keycaps.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public KeycapsTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.Keycaps> Render(Action<ComponentParameterCollectionBuilder<L.Keycaps>>? p = null)
        => _ctx.Render<L.Keycaps>(b => p?.Invoke(b));

    private IDictionary<string, object?> InitOptions()
    {
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        return Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1]);
    }

    // ---- key building ------------------------------------------------------------

    [Fact]
    public void Text_Becomes_One_Upper_Case_Key_Per_Character_And_A_Space_A_Wide_Bar()
    {
        var keys = L.Keycaps.BuildKeys("a b", null, null);
        Assert.Equal(new[] { "A", "", "B" }, keys.Select(k => k.Label));
        Assert.Equal(4, keys[1].Width);
        Assert.Equal(" ", keys[1].Match);
        Assert.Equal("a", keys[0].Match);
    }

    [Fact]
    public void Explicit_Keys_Win_Over_Text_And_Widths_Are_Clamped()
    {
        var keys = L.Keycaps.BuildKeys("ignored", new[] { new L.Keycaps.KeycapKey("⌘", 100), new L.Keycaps.KeycapKey("K", double.NaN, true) }, null);
        Assert.Equal(2, keys.Count);
        Assert.Equal(12, keys[0].Width);
        Assert.Equal(1, keys[1].Width);
        Assert.True(keys[1].Accent);
    }

    [Fact]
    public void The_Accent_Key_Is_Appended_And_Empty_Means_None()
    {
        Assert.True(L.Keycaps.BuildKeys("ab", null, "↵")[2].Accent);
        Assert.Equal(2, L.Keycaps.BuildKeys("ab", null, "").Count);
        Assert.Equal(2, L.Keycaps.BuildKeys("ab", null, null).Count);
    }

    [Fact]
    public void Line_Breaks_Are_Skipped_And_The_Number_Of_Keys_Is_Capped()
    {
        Assert.Equal(2, L.Keycaps.BuildKeys("a\nb", null, null).Count);
        Assert.Equal(L.Keycaps.MaxKeys, L.Keycaps.BuildKeys(new string('x', 500), null, "↵").Count);
    }

    // ---- markup ------------------------------------------------------------------

    [Fact]
    public void Without_Text_Or_Keys_Nothing_Is_Drawn_And_No_Script_Starts()
    {
        var cut = Render();
        Assert.Empty(cut.FindAll(".lumeo-kc-key"));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public void Renders_Aria_Hidden_Keys_In_A_Labelled_Group()
    {
        var cut = Render(p => p.Add(c => c.Text, "go").Add(c => c.AccentKey, "↵"));
        var root = cut.Find("[data-slot='keycaps']");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("GO ↵".Replace(" ", ""), root.GetAttribute("aria-label"));
        var keys = cut.FindAll(".lumeo-kc-key");
        Assert.Equal(3, keys.Count);
        Assert.All(keys, k => Assert.Equal("true", k.GetAttribute("aria-hidden")));
        Assert.NotNull(keys[2].GetAttribute("data-accent"));
        Assert.Null(keys[0].GetAttribute("data-accent"));
    }

    [Fact]
    public void AriaLabel_Overrides_And_Keyboard_Controls_The_Tab_Stop()
    {
        var cut = Render(p => p.Add(c => c.Text, "go").Add(c => c.AriaLabel, "Shortcut"));
        var root = cut.Find("[data-slot='keycaps']");
        Assert.Equal("Shortcut", root.GetAttribute("aria-label"));
        Assert.Equal("0", root.GetAttribute("tabindex"));
        var off = Render(p => p.Add(c => c.Text, "go").Add(c => c.Keyboard, false));
        Assert.Null(off.Find("[data-slot='keycaps']").GetAttribute("tabindex"));
    }

    [Fact]
    public void Profile_Legend_And_Plate_Are_Reflected_And_Output_Is_Optional()
    {
        var cut = Render(p => p.Add(c => c.Text, "go").Add(c => c.Profile, L.Keycaps.KeycapProfile.Flat)
            .Add(c => c.Legend, L.Keycaps.KeycapLegend.Corner).Add(c => c.Plate, false).Add(c => c.ShowOutput, true));
        var root = cut.Find("[data-slot='keycaps']");
        Assert.Equal("flat", root.GetAttribute("data-profile"));
        Assert.Equal("corner", root.GetAttribute("data-legend"));
        Assert.Equal("off", root.GetAttribute("data-plate"));
        Assert.Single(cut.FindAll(".lumeo-kc-output"));
        Assert.Empty(Render(p => p.Add(c => c.Text, "go")).FindAll(".lumeo-kc-output"));
    }

    [Fact]
    public void Key_Width_And_Index_Are_Exposed_As_Variables()
    {
        var cut = Render(p => p.Add(c => c.Text, "a b"));
        var style = cut.FindAll(".lumeo-kc-key")[1].GetAttribute("style")!;
        Assert.Contains("--lumeo-kc-w:4", style);
        Assert.Contains("--lumeo-kc-i:1", style);
    }

    [Fact]
    public void Sizes_Are_Clamped_And_A_Caller_Style_Is_Merged()
    {
        var cut = Render(p => p.Add(c => c.Text, "go").Add(c => c.Size, 9999).Add(c => c.Gap, -1).Add(c => c.Radius, 500).Add(c => c.Travel, 99)
            .AddUnmatched("style", "--lumeo-keycaps-key: red").Add(c => c.Class, "mine"));
        var root = cut.Find("[data-slot='keycaps']");
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-keycaps-size:160px", style);
        Assert.Contains("--lumeo-keycaps-gap:0px", style);
        Assert.Contains("--lumeo-keycaps-radius:64px", style);
        Assert.Contains("--lumeo-keycaps-travel:24px", style);
        Assert.Contains("--lumeo-keycaps-key: red", style);
        Assert.Contains("mine", root.GetAttribute("class"));
    }

    // ---- script contract ---------------------------------------------------------

    [Fact]
    public void Init_Gets_Clamped_Options_And_The_Labels()
    {
        Render(p => p.Add(c => c.Text, "a b").Add(c => c.Speed, 99).Add(c => c.LoopDelay, -5).Add(c => c.Mode, L.Keycaps.KeycapMode.Combo).Add(c => c.Sound, true));
        var o = InitOptions();
        Assert.Equal(5.0, o["speed"]);
        Assert.Equal(0, o["loopDelay"]);
        Assert.Equal("combo", o["mode"]);
        Assert.Equal(true, o["sound"]);
        Assert.Equal(new[] { "A", " ", "B" }, Assert.IsType<string[]>(o["labels"]));
        Assert.Equal(false, o["report"]);
    }

    [Fact]
    public void A_Changed_Option_Reconfigures_And_An_Unchanged_Render_Does_Not()
    {
        var cut = Render(p => p.Add(c => c.Text, "go"));
        cut.Render();
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.Mode, L.Keycaps.KeycapMode.Wave));
        Assert.Single(_module.Invocations, i => i.Identifier == "configure");
    }

    // ---- methods and callbacks ---------------------------------------------------

    [Fact]
    public async Task PressAsync_Forwards_In_Range_Indexes_Only()
    {
        var cut = Render(p => p.Add(c => c.Text, "go"));
        await cut.InvokeAsync(() => cut.Instance.PressAsync(1));
        await cut.InvokeAsync(() => cut.Instance.PressAsync(2));
        await cut.InvokeAsync(() => cut.Instance.PressAsync(-1));
        var presses = _module.Invocations.Where(i => i.Identifier == "press").ToList();
        Assert.Single(presses);
        Assert.Equal(1, presses[0].Arguments[1]);
    }

    [Fact]
    public async Task Play_And_Pause_Forward_To_The_Script_And_Are_No_Ops_Without_Keys()
    {
        var cut = Render(p => p.Add(c => c.Text, "go"));
        await cut.InvokeAsync(() => cut.Instance.PlayAsync());
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
        Assert.Contains(_module.Invocations, i => i.Identifier == "play");
        Assert.Contains(_module.Invocations, i => i.Identifier == "pause");

        var before = _ctx.JSInterop.Invocations.Count;
        var empty = Render();
        await empty.InvokeAsync(() => empty.Instance.PlayAsync());
        await empty.InvokeAsync(() => empty.Instance.PressAsync(0));
        Assert.Equal(before, _ctx.JSInterop.Invocations.Count);
    }

    [Fact]
    public async Task NotifyPress_Raises_OnPress_For_Valid_Indexes()
    {
        var seen = new List<int>();
        var cut = Render(p => p.Add(c => c.Text, "go").Add(c => c.OnPress, EventCallback.Factory.Create<int>(this, i => seen.Add(i))));
        Assert.Equal(true, InitOptions()["report"]);
        await cut.InvokeAsync(() => cut.Instance.NotifyPress(1));
        await cut.InvokeAsync(() => cut.Instance.NotifyPress(5));
        await cut.InvokeAsync(() => cut.Instance.NotifyPress(-1));
        Assert.Equal(new[] { 1 }, seen);
    }

    // ---- disposal ----------------------------------------------------------------

    [Fact]
    public async Task Dispose_Releases_The_Element_Once_And_Ignores_Later_Callbacks()
    {
        var hits = 0;
        var cut = Render(p => p.Add(c => c.Text, "go").Add(c => c.OnPress, EventCallback.Factory.Create<int>(this, _ => hits++)));
        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
        await cut.InvokeAsync(() => cut.Instance.NotifyPress(0));
        Assert.Equal(0, hits);
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render(p => p.Add(c => c.Text, "go"));
        Assert.Null(await Record.ExceptionAsync(() => cut.Instance.DisposeAsync().AsTask()));
    }
}
