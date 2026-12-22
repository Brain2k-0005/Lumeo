using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.FolderFloatTests;

public class FolderFloatTests : IAsyncLifetime
{
    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"./_content/Lumeo.Motion/js/folder-float.js?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public FolderFloatTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static readonly string[] Notes = { "Alpha", "Beta", "Gamma", "Delta" };

    private IRenderedComponent<Lumeo.FolderFloat> Render(Action<ComponentParameterCollectionBuilder<Lumeo.FolderFloat>>? configure = null, IEnumerable<object>? items = null)
        => _ctx.Render<Lumeo.FolderFloat>(p =>
        {
            p.Add(c => c.Items, items ?? Notes).Add(c => c.Label, "Notes");
            configure?.Invoke(p);
        });

    private static bool IsOpen(IRenderedComponent<Lumeo.FolderFloat> cut) => cut.Find(".lumeo-folder-float").GetAttribute("data-open") == "true";

    private static Dictionary<string, object?> InitOptions(BunitJSModuleInterop m)
        => (Dictionary<string, object?>)m.Invocations.First(i => i.Identifier == "init").Arguments[2]!;

    // ---------------------------------------------------------------- rendering

    [Fact]
    public void Renders_Trigger_Button_And_One_Pill_Per_Item()
    {
        var cut = Render();
        var trigger = cut.Find("button.lumeo-ff-front");
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal(cut.Find(".lumeo-ff-cloud").Id, trigger.GetAttribute("aria-controls"));
        var pills = cut.FindAll("button.lumeo-ff-pill");
        Assert.Equal(4, pills.Count);
        Assert.Equal("Alpha", pills[0].TextContent.Trim());
        Assert.Equal("group", cut.Find(".lumeo-ff-cloud").GetAttribute("role"));
        Assert.Equal("Notes", cut.Find(".lumeo-ff-cloud").GetAttribute("aria-label"));
    }

    [Fact]
    public void No_Items_Renders_An_Empty_Folder_Without_Demo_Content()
    {
        var cut = _ctx.Render<Lumeo.FolderFloat>();
        Assert.Empty(cut.FindAll(".lumeo-ff-pill"));
        Assert.Equal("", cut.Find(".lumeo-ff-label").TextContent.Trim());
        Assert.Equal("0 notes", cut.Find(".lumeo-ff-sub").TextContent.Trim());
        Assert.Equal("Notes", cut.Find(".lumeo-ff-cloud").GetAttribute("aria-label"));
    }

    [Fact]
    public void Empty_Sublabel_Counts_The_Notes_With_A_Localised_Plural()
    {
        Assert.Equal("4 notes", Render().Find(".lumeo-ff-sub").TextContent.Trim());
        var one = Render(items: new[] { "Only" });
        Assert.Equal("1 note", one.Find(".lumeo-ff-sub").TextContent.Trim());
    }

    [Fact]
    public void Sublabel_Parameter_Replaces_The_Count()
    {
        var cut = Render(p => p.Add(c => c.Sublabel, "Tap to browse"));
        Assert.Equal("Tap to browse", cut.Find(".lumeo-ff-sub").TextContent.Trim());
    }

    [Fact]
    public void Items_Are_Capped_At_Forty()
    {
        var many = Enumerable.Range(0, 100).Select(i => "n" + i).ToArray();
        var cut = Render(items: many);
        Assert.Equal(Lumeo.FolderFloat.MaxItems, cut.FindAll(".lumeo-ff-pill").Count);
    }

    [Fact]
    public void Items_Accept_Strings_And_Records_And_Other_Objects()
    {
        var items = Lumeo.FolderFloat.Normalise(new object[] { "a", new Lumeo.FolderFloat.FolderFloatItem("Label", "val"), 42 });
        Assert.Equal(new[] { ("a", "a"), ("Label", "val"), ("42", "42") }, items.Select(i => (i.Label, i.Value)).ToArray());
    }

    [Fact]
    public void Style_Is_Merged_With_The_Component_Variables()
    {
        var cut = Render(p => p.AddUnmatched("style", "--lumeo-folder-float-item: red;").Add(c => c.Width, 240));
        var style = cut.Find(".lumeo-folder-float").GetAttribute("style")!;
        Assert.Contains("--lumeo-ff-width: 240px", style);
        Assert.Contains("--lumeo-folder-float-item: red", style);
    }

    [Fact]
    public void Class_And_Additional_Attributes_Reach_The_Root()
    {
        var cut = Render(p => p.Add(c => c.Class, "my-folder").AddUnmatched("data-testid", "ff"));
        var root = cut.Find(".lumeo-folder-float");
        Assert.Contains("my-folder", root.ClassName);
        Assert.Equal("ff", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void Numeric_Parameters_Are_Clamped_Into_The_Style()
    {
        var cut = Render(p => p.Add(c => c.Width, 99999).Add(c => c.Height, 1).Add(c => c.Radius, -5).Add(c => c.OpenDuration, 999999).Add(c => c.Bounce, 40));
        var style = cut.Find(".lumeo-folder-float").GetAttribute("style")!;
        Assert.Contains("--lumeo-ff-width: 600px", style);
        Assert.Contains("--lumeo-ff-height: 60px", style);
        Assert.Contains("--lumeo-ff-radius: 0px", style);
        Assert.Contains("--lumeo-ff-open-ms: 5000ms", style);
        Assert.Contains("--lumeo-ff-close-ms: 3000ms", style);
        Assert.Contains("cubic-bezier(0.34, 2.65, 0.64, 1)", style);
    }

    [Fact]
    public void No_Raw_Colours_Are_Rendered()
    {
        var html = Render().Markup;
        Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b|rgb\(|hsl\(", html);
    }

    // ---------------------------------------------------------------- layout math

    [Fact]
    public void Layout_Is_Deterministic_And_Packs_Rows_Within_The_Spread()
    {
        var labels = Enumerable.Range(0, 12).Select(i => "Note number " + i).ToList();
        var a = Lumeo.FolderFloat.ComputeLayout(labels, 120, 20, 8);
        var b = Lumeo.FolderFloat.ComputeLayout(labels, 120, 20, 8);
        Assert.Equal(a.Slots, b.Slots);
        Assert.True(a.Rows > 1);
        foreach (var s in a.Slots)
        {
            Assert.InRange(s.X - s.Width / 2, -120.01, 120.01);
            Assert.InRange(s.X + s.Width / 2, -120.01, 120.01);
            Assert.InRange(s.Rotation, -8.001, 8.001);
        }
    }

    [Fact]
    public void Layout_Puts_The_Lowest_Row_At_Lift_And_Stacks_Rows_Upward()
    {
        var labels = Enumerable.Range(0, 9).Select(i => "Wide pill label " + i).ToList();
        var l = Lumeo.FolderFloat.ComputeLayout(labels, 100, 26, 0);
        var ys = l.Slots.Select(s => s.Y).Distinct().OrderBy(y => y).ToList();
        Assert.Equal(l.Rows, ys.Count);
        Assert.Equal(26 + Lumeo.FolderFloat.PillHeight / 2, ys[0], 3);
        for (var i = 1; i < ys.Count; i++) Assert.Equal(Lumeo.FolderFloat.PillHeight + Lumeo.FolderFloat.PillGap, ys[i] - ys[i - 1], 3);
        Assert.True(l.Height >= ys[^1]);
        // first item is in the top row
        Assert.Equal(ys[^1], l.Slots[0].Y);
    }

    [Fact]
    public void Layout_Of_Nothing_Is_Empty_And_Zero_Tilt_Means_No_Rotation()
    {
        var empty = Lumeo.FolderFloat.ComputeLayout(Array.Empty<string>(), 180, 26, 8);
        Assert.Empty(empty.Slots);
        Assert.Equal(0, empty.Rows);
        Assert.Equal(0, empty.Height);
        var flat = Lumeo.FolderFloat.ComputeLayout(new[] { "a", "b", "c" }, 180, 26, 0);
        Assert.All(flat.Slots, s => Assert.Equal(0, s.Rotation));
    }

    [Fact]
    public void Layout_Pill_Width_Never_Exceeds_The_Cloud()
    {
        var l = Lumeo.FolderFloat.ComputeLayout(new[] { new string('x', 400) }, 90, 10, 0);
        Assert.True(l.Slots[0].Width <= 180);
        Assert.Equal(0, l.Slots[0].X);
    }

    // ---------------------------------------------------------------- open / close

    [Fact]
    public async Task Click_Trigger_Toggles_And_Raises_Both_Callbacks()
    {
        var seen = new List<bool>();
        var changed = new List<bool>();
        var cut = Render(p => p
            .Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click)
            .Add(c => c.OpenChanged, EventCallback.Factory.Create<bool>(this, v => changed.Add(v)))
            .Add(c => c.OnOpenChanged, EventCallback.Factory.Create<bool>(this, v => seen.Add(v))));
        await cut.Find("button.lumeo-ff-front").ClickAsync();
        Assert.True(IsOpen(cut));
        Assert.Equal("true", cut.Find("button.lumeo-ff-front").GetAttribute("aria-expanded"));
        await cut.Find("button.lumeo-ff-front").ClickAsync();
        Assert.False(IsOpen(cut));
        Assert.Equal(new[] { true, false }, seen);
        Assert.Equal(new[] { true, false }, changed);
    }

    [Fact]
    public async Task Hover_Opens_On_Mouse_Enter_And_Closes_On_Leave()
    {
        var cut = Render();
        var stage = cut.Find(".lumeo-ff-stage");
        await stage.PointerEnterAsync(new PointerEventArgs { PointerType = "mouse" });
        Assert.True(IsOpen(cut));
        await stage.PointerLeaveAsync(new PointerEventArgs { PointerType = "mouse" });
        Assert.False(IsOpen(cut));
    }

    [Fact]
    public async Task Touch_Hover_Events_Are_Ignored_And_A_Touch_Press_Toggles()
    {
        var cut = Render();
        await cut.Find(".lumeo-ff-stage").PointerEnterAsync(new PointerEventArgs { PointerType = "touch" });
        Assert.False(IsOpen(cut));
        await cut.Find("button.lumeo-ff-front").PointerDownAsync(new PointerEventArgs { PointerType = "touch" });
        await cut.Find("button.lumeo-ff-front").ClickAsync(new MouseEventArgs { Detail = 1 });
        Assert.True(IsOpen(cut));
    }

    [Fact]
    public async Task Hover_Mode_Mouse_Click_Does_Not_Undo_The_Hover_But_The_Keyboard_Toggles()
    {
        var cut = Render();
        await cut.Find(".lumeo-ff-stage").PointerEnterAsync(new PointerEventArgs { PointerType = "mouse" });
        await cut.Find("button.lumeo-ff-front").PointerDownAsync(new PointerEventArgs { PointerType = "mouse" });
        await cut.Find("button.lumeo-ff-front").ClickAsync(new MouseEventArgs { Detail = 1 });
        Assert.True(IsOpen(cut));
        await cut.Find("button.lumeo-ff-front").ClickAsync(new MouseEventArgs { Detail = 0 });
        Assert.False(IsOpen(cut));
    }

    [Fact]
    public void DefaultOpen_Starts_Open()
    {
        Assert.True(IsOpen(Render(p => p.Add(c => c.DefaultOpen, true))));
        Assert.False(IsOpen(Render()));
    }

    [Fact]
    public async Task Controlled_Open_Follows_The_Parameter_Only_When_It_Changes()
    {
        var cut = Render(p => p.Add(c => c.Open, false).Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click));
        Assert.False(IsOpen(cut));
        cut.Render(p => p.Add(c => c.Items, Notes).Add(c => c.Label, "Notes").Add(c => c.Open, true).Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click));
        Assert.True(IsOpen(cut));
        await cut.Find("button.lumeo-ff-front").ClickAsync();
        Assert.False(IsOpen(cut));
    }

    [Fact]
    public async Task Uncontrolled_Folder_Does_Not_Snap_Back_On_A_Parent_Rerender()
    {
        var cut = Render(p => p.Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click).Add(c => c.DefaultOpen, false));
        await cut.Find("button.lumeo-ff-front").ClickAsync();
        Assert.True(IsOpen(cut));
        cut.Render(p => p.Add(c => c.Items, Notes).Add(c => c.Label, "Renamed").Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click).Add(c => c.DefaultOpen, false));
        Assert.True(IsOpen(cut));
        Assert.Equal("Renamed", cut.Find(".lumeo-ff-label").TextContent.Trim());
    }

    [Fact]
    public async Task Escape_Closes_The_Open_Folder()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, true));
        await cut.Find(".lumeo-ff-stage").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        Assert.False(IsOpen(cut));
    }

    [Fact]
    public async Task Outside_Press_From_The_Module_Closes_The_Folder()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, true).Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click));
        await cut.InvokeAsync(() => cut.Instance.OnOutsidePress());
        Assert.False(IsOpen(cut));
    }

    [Fact]
    public async Task Forged_Outside_Press_Is_Ignored_When_Closed_Or_In_Hover_Mode()
    {
        var closed = Render(p => p.Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click));
        await closed.InvokeAsync(() => closed.Instance.OnOutsidePress());
        Assert.False(IsOpen(closed));
        var hover = Render(p => p.Add(c => c.DefaultOpen, true));
        await hover.InvokeAsync(() => hover.Instance.OnOutsidePress());
        Assert.True(IsOpen(hover));
    }

    // ---------------------------------------------------------------- selection

    [Fact]
    public async Task Selecting_A_Pill_Reports_Value_And_Index_And_Closes()
    {
        Lumeo.FolderFloat.FolderFloatSelection? picked = null;
        var cut = Render(p => p
            .Add(c => c.DefaultOpen, true)
            .Add(c => c.OnSelect, EventCallback.Factory.Create<Lumeo.FolderFloat.FolderFloatSelection>(this, s => picked = s)),
            new object[] { "plain", new Lumeo.FolderFloat.FolderFloatItem("Shown", "hidden-value") });
        await cut.FindAll("button.lumeo-ff-pill")[1].ClickAsync();
        Assert.Equal(new Lumeo.FolderFloat.FolderFloatSelection("hidden-value", 1), picked);
        Assert.False(IsOpen(cut));
    }

    [Fact]
    public async Task CloseOnSelect_False_Keeps_The_Folder_Open()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, true).Add(c => c.CloseOnSelect, false));
        await cut.FindAll("button.lumeo-ff-pill")[0].ClickAsync();
        Assert.True(IsOpen(cut));
    }

    // ---------------------------------------------------------------- keyboard

    [Fact]
    public async Task Arrow_Keys_Rove_Between_Pills_And_Home_End_Jump()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, true));
        var stage = cut.Find(".lumeo-ff-stage");
        string Tab() => string.Join(",", cut.FindAll("button.lumeo-ff-pill").Select(b => b.GetAttribute("tabindex")));
        Assert.Equal("0,-1,-1,-1", Tab());
        await stage.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal("0,-1,-1,-1", Tab()); // from the trigger: enters at the first pill
        await stage.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal("-1,0,-1,-1", Tab());
        await stage.KeyDownAsync(new KeyboardEventArgs { Key = "End" });
        Assert.Equal("-1,-1,-1,0", Tab());
        await stage.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.Equal("-1,-1,0,-1", Tab());
        await stage.KeyDownAsync(new KeyboardEventArgs { Key = "Home" });
        Assert.Equal("0,-1,-1,-1", Tab());
        await stage.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
        Assert.Equal("0,-1,-1,-1", Tab()); // clamped at the first pill
    }

    [Fact]
    public async Task Arrow_Keys_Do_Nothing_While_Closed()
    {
        var cut = Render();
        await cut.Find(".lumeo-ff-stage").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" });
        Assert.False(IsOpen(cut));
        Assert.All(cut.FindAll("button.lumeo-ff-pill"), b => Assert.Equal("-1", b.GetAttribute("tabindex")));
    }

    // ---------------------------------------------------------------- module

    [Fact]
    public void Mounting_Imports_The_Module_And_Inits_With_Clamped_Options()
    {
        Render(p => p.Add(c => c.Drift, 99).Add(c => c.Spread, 5).Add(c => c.Physics, false).Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click));
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "import"
            && i.Arguments.Any(a => a is string s && s.StartsWith("./_content/Lumeo.Motion/js/folder-float.js")));
        var o = InitOptions(_module);
        Assert.Equal(5.0, (double)o["drift"]!);
        Assert.Equal(40.0, (double)o["spread"]!);
        Assert.Equal(false, o["physics"]);
        Assert.Equal("click", o["trigger"]);
    }

    [Fact]
    public async Task Opening_Tells_The_Module_And_Closing_Tells_It_Again()
    {
        var cut = Render(p => p.Add(c => c.Trigger, Lumeo.FolderFloat.FolderTrigger.Click));
        await cut.Find("button.lumeo-ff-front").ClickAsync();
        await cut.Find("button.lumeo-ff-front").ClickAsync();
        var calls = _module.Invocations.Where(i => i.Identifier == "setOpen").Select(i => (bool)i.Arguments[1]!).ToList();
        Assert.Equal(new[] { true, false }, calls);
    }

    [Fact]
    public void Changing_Physics_Or_Items_Pushes_An_Update()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Items, new[] { "x", "y" }).Add(c => c.Label, "Notes").Add(c => c.Physics, false));
        var update = _module.Invocations.Last(i => i.Identifier == "update");
        Assert.Equal(false, ((Dictionary<string, object?>)update.Arguments[1]!)["physics"]);
    }

    [Fact]
    public async Task Disposal_Disposes_The_Module_And_Survives_A_Disconnected_Circuit()
    {
        var cut = Render();
        await cut.Instance.DisposeAsync();
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
        // a second dispose and a callback after disposal are harmless
        await cut.InvokeAsync(() => cut.Instance.OnOutsidePress());
        Assert.False(IsOpen(cut));
    }
}
