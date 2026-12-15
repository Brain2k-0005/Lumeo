using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Lumeo;
using Lumeo.Services;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.SelectionBarTests;

public class SelectionBarTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly FitFake _interop = new();

    public SelectionBarTests()
    {
        _ctx.AddLumeoServices();
        _ctx.Services.AddScoped<IComponentInteropService>(_ => _interop);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    /// <summary>Records the row-fit registration and lets a test report what the browser measured.</summary>
    private sealed class FitFake : TrackingInteropService, IComponentInteropService
    {
        public string? ElementId;
        public Func<string[], Task>? Handler;
        public int Unregistered;

        ValueTask IComponentInteropService.RegisterFitObserver(string elementId, Func<string[], Task> handler)
        {
            ElementId = elementId; Handler = handler; return ValueTask.CompletedTask;
        }

        ValueTask IComponentInteropService.UnregisterFitObserver(string elementId)
        {
            Unregistered++; return ValueTask.CompletedTask;
        }
    }

    private RenderFragment Actions() => b =>
    {
        foreach (var label in new[] { "One", "Two", "Three" })
        {
            b.OpenComponent<SelectionBarAction>(0);
            b.AddAttribute(1, "Label", label);
            b.CloseComponent();
        }
    };

    [Fact]
    public void Count_Zero_Hides_The_Bar_So_Nothing_Is_Focusable()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 0).Add(c => c.ChildContent, Actions()));
        var bar = cut.Find("[data-slot=selection-bar]");
        Assert.True(bar.HasAttribute("hidden"));
        Assert.Equal("", cut.Find("[data-slot=selection-bar-status]").TextContent);
    }

    [Fact]
    public void Count_Above_Zero_Shows_A_Named_Toolbar()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 3).Add(c => c.Label, "files selected"));
        var bar = cut.Find("[data-slot=selection-bar]");
        Assert.False(bar.HasAttribute("hidden"));
        Assert.Equal("toolbar", bar.GetAttribute("role"));
        Assert.Equal("3 files selected", bar.GetAttribute("aria-label"));
        Assert.Equal("3", cut.Find("[data-slot=selection-bar-number]").TextContent);
    }

    [Fact]
    public void Default_Label_Is_Localised()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 2));
        Assert.Equal("2 selected", cut.Find("[data-slot=selection-bar]").GetAttribute("aria-label"));
    }

    [Fact]
    public void Live_Region_Announces_A_Changed_Count()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1).Add(c => c.Label, "items selected"));
        var live = cut.Find("[data-slot=selection-bar-status]");
        Assert.Equal("polite", live.GetAttribute("aria-live"));
        Assert.Equal("1 items selected", live.TextContent);
        cut.Render(p => p.Add(c => c.Count, 4).Add(c => c.Label, "items selected"));
        Assert.Equal("4 items selected", cut.Find("[data-slot=selection-bar-status]").TextContent);
    }

    [Fact]
    public async Task Clear_Button_Raises_OnClear_And_Can_Be_Hidden()
    {
        var cleared = 0;
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 2)
            .Add(c => c.OnClear, EventCallback.Factory.Create(this, () => cleared++)));
        var clear = cut.Find("[data-slot=selection-bar-clear]");
        Assert.Contains("Deselect", clear.TextContent);
        await clear.ClickAsync();
        Assert.Equal(1, cleared);

        cut.Render(p => p.Add(c => c.Count, 2).Add(c => c.ShowClear, false));
        Assert.Empty(cut.FindAll("[data-slot=selection-bar-clear]"));
    }

    [Fact]
    public void ClearLabel_Overrides_The_Text()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 2).Add(c => c.ClearLabel, "Reset"));
        Assert.Contains("Reset", cut.Find("[data-slot=selection-bar-clear]").TextContent);
    }

    [Fact]
    public void Fixed_Sets_The_Data_Attribute()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1).Add(c => c.Fixed, true));
        Assert.Equal("true", cut.Find("[data-slot=selection-bar]").GetAttribute("data-fixed"));
    }

    [Fact]
    public void Class_And_Attributes_Reach_The_Bar()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1).Add(c => c.Class, "mb-4")
            .AddUnmatched("data-testid", "bar"));
        var bar = cut.Find("[data-slot=selection-bar]");
        Assert.Contains("mb-4", bar.ClassName);
        Assert.Equal("bar", bar.GetAttribute("data-testid"));
    }

    [Fact]
    public async Task Action_Click_Raises_OnClick()
    {
        var clicked = 0;
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1).Add(c => c.ChildContent, b =>
        {
            b.OpenComponent<SelectionBarAction>(0);
            b.AddAttribute(1, "Label", "Go");
            b.AddAttribute(2, "OnClick", EventCallback.Factory.Create(this, () => clicked++));
            b.CloseComponent();
        }));
        await cut.Find("[data-slot=selection-bar-action]").ClickAsync();
        Assert.Equal(1, clicked);
    }

    [Fact]
    public void Wrap_Mode_Does_Not_Observe_And_Marks_Nothing_Hideable()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1).Add(c => c.ChildContent, Actions()));
        Assert.Null(_interop.ElementId);
        Assert.All(cut.FindAll("[data-slot=selection-bar-action]"), a => Assert.False(a.HasAttribute("data-fit-id")));
        Assert.Empty(cut.FindAll("[data-slot=selection-bar-more]"));
    }

    [Fact]
    public void Menu_Mode_Observes_The_Actions_Row_And_Marks_Actions_Hideable()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1)
            .Add(c => c.Overflow, SelectionBar.SelectionBarOverflow.Menu).Add(c => c.ChildContent, Actions()));
        Assert.Equal(cut.Find("[data-slot=selection-bar-actions]").Id, _interop.ElementId);
        Assert.All(cut.FindAll("[data-slot=selection-bar-action]"), a => Assert.True(a.HasAttribute("data-fit-id")));
        Assert.Empty(cut.FindAll("[data-slot=selection-bar-more]"));
    }

    [Fact]
    public async Task Menu_Mode_Moves_Reported_Actions_Into_A_More_Menu()
    {
        var picked = new List<string>();
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1)
            .Add(c => c.Overflow, SelectionBar.SelectionBarOverflow.Menu).Add(c => c.ChildContent, b =>
            {
                foreach (var label in new[] { "One", "Two", "Three" })
                {
                    b.OpenComponent<SelectionBarAction>(0);
                    b.AddAttribute(1, "Label", label);
                    b.AddAttribute(2, "OnClick", EventCallback.Factory.Create(this, () => picked.Add(label)));
                    b.CloseComponent();
                }
            }));

        var ids = cut.FindAll("[data-slot=selection-bar-action]").Select(a => a.GetAttribute("data-fit-id")!).ToArray();
        await cut.InvokeAsync(() => _interop.Handler!(new[] { ids[1], ids[2] }));

        var inline = cut.FindAll("[data-slot=selection-bar-action]");
        Assert.False(inline[0].HasAttribute("data-hidden"));
        Assert.Equal("true", inline[1].GetAttribute("data-hidden"));
        Assert.Equal("-1", inline[2].GetAttribute("tabindex"));

        var more = cut.Find("[data-slot=selection-bar-more-button]");
        Assert.Equal("2 more actions", more.GetAttribute("aria-label"));

        await more.ClickAsync();
        var items = cut.FindAll("[data-slot=dropdown-menu-item]");
        Assert.Equal(new[] { "Two", "Three" }, items.Select(i => i.TextContent.Trim()).ToArray());
        await items[1].ClickAsync();
        Assert.Equal(new[] { "Three" }, picked);
    }

    [Fact]
    public async Task MoreLabel_Customises_The_Button_Name()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1)
            .Add(c => c.Overflow, SelectionBar.SelectionBarOverflow.Menu)
            .Add(c => c.MoreLabel, n => $"{n} extra")
            .Add(c => c.ChildContent, Actions()));
        var ids = cut.FindAll("[data-slot=selection-bar-action]").Select(a => a.GetAttribute("data-fit-id")!).ToArray();
        await cut.InvokeAsync(() => _interop.Handler!(new[] { ids[2] }));
        Assert.Equal("1 extra", cut.Find("[data-slot=selection-bar-more-button]").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Everything_Fitting_Again_Removes_The_More_Menu()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1)
            .Add(c => c.Overflow, SelectionBar.SelectionBarOverflow.Menu).Add(c => c.ChildContent, Actions()));
        var ids = cut.FindAll("[data-slot=selection-bar-action]").Select(a => a.GetAttribute("data-fit-id")!).ToArray();
        await cut.InvokeAsync(() => _interop.Handler!(new[] { ids[2] }));
        Assert.NotEmpty(cut.FindAll("[data-slot=selection-bar-more]"));
        await cut.InvokeAsync(() => _interop.Handler!(Array.Empty<string>()));
        Assert.Empty(cut.FindAll("[data-slot=selection-bar-more]"));
        Assert.All(cut.FindAll("[data-slot=selection-bar-action]"), a => Assert.False(a.HasAttribute("data-hidden")));
    }

    [Fact]
    public async Task Dispose_Unregisters_The_Observer()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1)
            .Add(c => c.Overflow, SelectionBar.SelectionBarOverflow.Menu).Add(c => c.ChildContent, Actions()));
        await cut.InvokeAsync(() => ((IAsyncDisposable)cut.Instance).DisposeAsync().AsTask());
        Assert.Equal(1, _interop.Unregistered);
    }

    [Fact]
    public void Destructive_Variant_Is_Marked()
    {
        var cut = _ctx.Render<SelectionBar>(p => p.Add(c => c.Count, 1).Add(c => c.ChildContent, b =>
        {
            b.OpenComponent<SelectionBarAction>(0);
            b.AddAttribute(1, "Label", "Delete");
            b.AddAttribute(2, "Variant", SelectionBarAction.ActionVariant.Destructive);
            b.CloseComponent();
        }));
        Assert.Equal("destructive", cut.Find("[data-slot=selection-bar-action]").GetAttribute("data-variant"));
    }
}
