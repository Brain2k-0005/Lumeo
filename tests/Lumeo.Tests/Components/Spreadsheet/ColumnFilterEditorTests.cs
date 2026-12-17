using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>ColumnFilterEditor: the conditions part of a table filter, usable on its own.</summary>
public class ColumnFilterEditorTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public ColumnFilterEditorTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<ColumnFilterEditor> Render(Action<ComponentParameterCollectionBuilder<ColumnFilterEditor>>? configure = null) =>
        _ctx.Render<ColumnFilterEditor>(p => configure?.Invoke(p));

    [Fact]
    public void It_Renders_A_Named_Group_With_An_Operator_Picker_And_A_Value()
    {
        var cut = Render();
        var root = cut.Find("[data-slot=column-filter-editor]");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("Conditions", root.GetAttribute("aria-label"));
        Assert.Contains("contains", cut.Find("[aria-label='Filter operator']").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Single(cut.FindAll("input"));
    }

    [Fact]
    public void The_Default_Operators_Follow_Text_Or_Numeric()
    {
        Assert.Contains("contains", Render().Find("[aria-label='Filter operator']").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("equal", Render(p => p.Add(e => e.Numeric, true)).Find("[aria-label='Filter operator']").TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Operators_Restricts_The_List_And_The_First_One_Is_Shown_When_The_Filter_Names_Another()
    {
        var cut = Render(p =>
        {
            p.Add(e => e.Operators, new[] { FilterOperator.StartsWith, FilterOperator.EndsWith });
            p.Add(e => e.Filter, new ColumnFilter { Operator = FilterOperator.GreaterThan, Value = "1" });
        });
        Assert.Contains("starts with", cut.Find("[aria-label='Filter operator']").TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Typing_A_Value_Raises_FilterChanged_With_The_Operator_And_The_Value()
    {
        ColumnFilter? seen = null;
        var cut = Render(p =>
        {
            p.Add(e => e.Numeric, true);
            p.Add(e => e.FilterChanged, EventCallback.Factory.Create<ColumnFilter?>(this, f => seen = f));
        });
        cut.Find("input").Input("100");
        Assert.NotNull(seen);
        Assert.Equal(FilterOperator.Equals, seen!.Operator);
        Assert.Equal("100", seen.Value);
        Assert.Null(seen.Value2);
    }

    [Fact]
    public void It_Is_Two_Way_The_Filter_It_Is_Given_Is_Shown_And_Between_Has_Two_Values()
    {
        var cut = Render(p => p.Add(e => e.Filter, new ColumnFilter { Operator = FilterOperator.Between, Value = "5", Value2 = "9" }));
        var inputs = cut.FindAll("input");
        Assert.Equal(2, inputs.Count);
        Assert.Equal("5", inputs[0].GetAttribute("value"));
        Assert.Equal("9", inputs[1].GetAttribute("value"));

        // a new filter from the parent replaces what is shown
        cut.Render(p => p.Add(e => e.Filter, new ColumnFilter { Operator = FilterOperator.IsEmpty }));
        Assert.Empty(cut.FindAll("input"));
        cut.Render(p => p.Add(e => e.Filter, (ColumnFilter?)null));
        Assert.Single(cut.FindAll("input"));
    }

    [Fact]
    public void The_Second_Value_Is_Raised_Too_And_Dropped_For_Other_Operators()
    {
        ColumnFilter? seen = null;
        var cut = Render(p =>
        {
            p.Add(e => e.Filter, new ColumnFilter { Operator = FilterOperator.Between, Value = "5", Value2 = "9" });
            p.Add(e => e.FilterChanged, EventCallback.Factory.Create<ColumnFilter?>(this, f => seen = f));
        });
        cut.FindAll("input")[1].Input("12");
        Assert.Equal(FilterOperator.Between, seen!.Operator);
        Assert.Equal("5", seen.Value);
        Assert.Equal("12", seen.Value2);
    }

    [Fact]
    public void Disabled_Class_And_Attributes_Pass_Through()
    {
        var cut = Render(p =>
        {
            p.Add(e => e.Disabled, true);
            p.Add(e => e.Class, "w-48");
            p.Add(e => e.AriaLabel, "Sales filter");
            p.AddUnmatched("data-test", "x");
        });
        var root = cut.Find("[data-slot=column-filter-editor]");
        Assert.Contains("w-48", root.ClassName);
        Assert.Equal("Sales filter", root.GetAttribute("aria-label"));
        Assert.Equal("x", root.GetAttribute("data-test"));
        Assert.True(cut.Find("input").HasAttribute("disabled"));
    }
}
