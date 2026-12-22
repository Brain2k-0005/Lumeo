using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>The active cell, the selected range and the keyboard that moves them.</summary>
public class SpreadsheetSelectionTests : SpreadsheetTestBase
{
    [Fact]
    public async Task Select_Sets_The_Active_Cell_And_The_Range()
    {
        var cut = Render();
        Assert.Equal("A1", cut.Instance.ActiveCell);
        Assert.Equal("A1", cut.Instance.SelectedRange);
        Assert.True(await Select(cut, "B3:D8"));
        Assert.Equal("B3", cut.Instance.ActiveCell);
        Assert.Equal("B3:D8", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task The_First_Corner_Becomes_The_Active_Cell()
    {
        var cut = Render();
        await Select(cut, "D8:B3");
        Assert.Equal("D8", cut.Instance.ActiveCell);
        Assert.Equal("B3:D8", cut.Instance.SelectedRange);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("A0")]
    [InlineData("A1:B2:C3")]
    [InlineData("AA1")]          // beyond Columns = 26
    [InlineData("A101")]         // beyond Rows = 100
    public async Task Select_Refuses_What_Is_Not_On_The_Grid(string range)
    {
        var cut = Render();
        Assert.False(await Select(cut, range));
        Assert.Equal("A1", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Arrow_Keys_Move_The_Active_Cell_And_Stop_At_The_Edges()
    {
        var cut = Render();
        await Key(cut, "ArrowDown");
        await Key(cut, "ArrowRight");
        Assert.Equal("B2", cut.Instance.ActiveCell);
        await Key(cut, "ArrowUp"); await Key(cut, "ArrowUp"); await Key(cut, "ArrowLeft"); await Key(cut, "ArrowLeft");
        Assert.Equal("A1", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Arrows_Are_Reversed_Right_To_Left()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.Viewport(0, 0, 1000, 480, rtl: true));
        await Select(cut, "C3");
        await Key(cut, "ArrowRight");
        Assert.Equal("B3", cut.Instance.ActiveCell);
        await Key(cut, "ArrowLeft"); await Key(cut, "ArrowLeft");
        Assert.Equal("D3", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Shift_Arrow_Extends_The_Selection_From_The_Active_Cell()
    {
        var cut = Render();
        await Select(cut, "B2");
        await Key(cut, "ArrowRight", shift: true);
        await Key(cut, "ArrowDown", shift: true);
        await Key(cut, "ArrowDown", shift: true);
        Assert.Equal("B2", cut.Instance.ActiveCell);
        Assert.Equal("B2:C4", cut.Instance.SelectedRange);
        await Key(cut, "ArrowUp", shift: true); await Key(cut, "ArrowUp", shift: true); await Key(cut, "ArrowUp", shift: true);
        Assert.Equal("B1:C2", cut.Instance.SelectedRange);   // the far edge crossed the anchor row
        await Key(cut, "ArrowDown");
        Assert.Equal("B3", cut.Instance.ActiveCell);
        Assert.Equal("B3", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task Ctrl_Arrow_Jumps_To_The_Edge_Of_A_Block_Or_To_The_Next_Filled_Cell()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "1"), ("A2", "2"), ("A3", "3"), ("A6", "6"), ("A7", "7"))));
        await Key(cut, "ArrowDown", ctrl: true);
        Assert.Equal("A3", cut.Instance.ActiveCell);      // end of the block
        await Key(cut, "ArrowDown", ctrl: true);
        Assert.Equal("A6", cut.Instance.ActiveCell);      // the next filled cell
        await Key(cut, "ArrowDown", ctrl: true);
        Assert.Equal("A7", cut.Instance.ActiveCell);
        await Key(cut, "ArrowDown", ctrl: true);
        Assert.Equal("A100", cut.Instance.ActiveCell);    // nothing more: the edge of the sheet
        await Key(cut, "ArrowUp", ctrl: true);
        Assert.Equal("A7", cut.Instance.ActiveCell);
        await Key(cut, "ArrowRight", ctrl: true);
        Assert.Equal("Z7", cut.Instance.ActiveCell);
        await Key(cut, "ArrowLeft", ctrl: true);
        Assert.Equal("A7", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Ctrl_Shift_Arrow_Extends_To_The_Edge_Of_The_Block()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "1"), ("A2", "2"), ("A3", "3"))));
        await Key(cut, "ArrowDown", ctrl: true, shift: true);
        Assert.Equal("A1", cut.Instance.ActiveCell);
        Assert.Equal("A1:A3", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task Home_End_Ctrl_Home_Ctrl_End_PageUp_PageDown()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A5", "x"), ("D5", "y"), ("F9", "z"))));
        await Select(cut, "C5");
        await Key(cut, "End");
        Assert.Equal("D5", cut.Instance.ActiveCell);        // the last filled column of the row
        await Key(cut, "Home");
        Assert.Equal("A5", cut.Instance.ActiveCell);
        await Key(cut, "End", ctrl: true);
        Assert.Equal("F9", cut.Instance.ActiveCell);        // the last filled cell
        await Key(cut, "Home", ctrl: true);
        Assert.Equal("A1", cut.Instance.ActiveCell);
        await Key(cut, "PageDown");
        Assert.Equal("A11", cut.Instance.ActiveCell);       // ten rows
        await Key(cut, "PageUp");
        Assert.Equal("A1", cut.Instance.ActiveCell);
        await Key(cut, "PageUp");
        Assert.Equal("A1", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Ctrl_End_On_An_Empty_Sheet_Goes_To_A1()
    {
        var cut = Render();
        await Select(cut, "C3");
        await Key(cut, "End", ctrl: true);
        Assert.Equal("A1", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Shift_Space_Ctrl_Space_And_Ctrl_A_Select_A_Row_A_Column_Or_Everything()
    {
        var cut = Render(configure: p => { p.Add(s => s.Rows, 20); p.Add(s => s.Columns, 8); });
        await Select(cut, "C4");
        await Key(cut, " ", shift: true);
        Assert.Equal("A4:H4", cut.Instance.SelectedRange);
        Assert.Equal("C4", cut.Instance.ActiveCell);
        await Select(cut, "C4");
        await Key(cut, " ", ctrl: true);
        Assert.Equal("C1:C20", cut.Instance.SelectedRange);
        await Key(cut, "a", ctrl: true);
        Assert.Equal("A1:H20", cut.Instance.SelectedRange);
        Assert.Equal("C4", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Shift_Down_On_A_Selected_Row_Adds_The_Next_Whole_Row()
    {
        var cut = Render(configure: p => { p.Add(s => s.Rows, 20); p.Add(s => s.Columns, 8); });
        await Select(cut, "C4");
        await Key(cut, " ", shift: true);
        await Key(cut, "ArrowDown", shift: true);
        Assert.Equal("A4:H5", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task Pressing_A_Cell_Selects_It_And_Shift_Extends()
    {
        var cut = Render();
        await Press(cut, 2, 3);
        Assert.Equal("D3", cut.Instance.ActiveCell);
        await Press(cut, 5, 5, shift: true);
        Assert.Equal("D3", cut.Instance.ActiveCell);
        Assert.Equal("D3:F6", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task Dragging_Extends_The_Selection_From_The_Pressed_Cell()
    {
        var cut = Render();
        await Press(cut, 1, 1);
        await Drag(cut, 3, 4);
        Assert.Equal("B2", cut.Instance.ActiveCell);
        Assert.Equal("B2:E4", cut.Instance.SelectedRange);
        await Drag(cut, 0, 0);
        Assert.Equal("A1:B2", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task Pressing_A_Heading_Selects_A_Column_A_Row_Or_Everything()
    {
        var cut = Render(configure: p => { p.Add(s => s.Rows, 20); p.Add(s => s.Columns, 8); });
        await Press(cut, -1, 2);
        Assert.Equal("C1:C20", cut.Instance.SelectedRange);
        await Drag(cut, -1, 4);
        Assert.Equal("C1:E20", cut.Instance.SelectedRange);
        await Press(cut, 5, -1);
        Assert.Equal("A6:H6", cut.Instance.SelectedRange);
        await Drag(cut, 7, -1);
        Assert.Equal("A6:H8", cut.Instance.SelectedRange);
        await Press(cut, -1, -1);
        Assert.Equal("A1:H20", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task The_Context_Press_Selects_The_Cell_Unless_It_Is_Already_Selected()
    {
        var cut = Render();
        await Select(cut, "B2:D4");
        await cut.InvokeAsync(() => cut.Instance.PointerContextAsync(2, 2));
        Assert.Equal("B2:D4", cut.Instance.SelectedRange);
        await cut.InvokeAsync(() => cut.Instance.PointerContextAsync(8, 8));
        Assert.Equal("I9", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task The_Selected_Range_Is_Announced()
    {
        var cut = Render();
        await Select(cut, "B2:D4");
        Assert.Contains("B2:D4", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task OnSelectionChange_Reports_Each_Change_Once()
    {
        var events = new List<SheetSelectionEventArgs>();
        var cut = Render(configure: p => p.Add(s => s.OnSelectionChanged, EventCallback.Factory.Create<SheetSelectionEventArgs>(this, events.Add)));
        await Select(cut, "B2:C3");
        await Select(cut, "B2:C3");
        await Key(cut, "ArrowDown");
        Assert.Equal(2, events.Count);
        Assert.Equal("B2", events[0].ActiveCell);
        Assert.Equal("B2:C3", events[0].Range);
        Assert.Equal(0, events[0].SheetIndex);
        Assert.Equal("B3", events[1].ActiveCell);
        Assert.Equal("B3", events[1].Range);
    }

    [Fact]
    public async Task Moving_Past_The_Visible_Rows_Scrolls_And_Asks_Js_To_Scroll()
    {
        var cut = Render(configure: p => p.Add(s => s.Rows, 1000));
        await Select(cut, "A1");
        for (var i = 0; i < 60; i++) await Key(cut, "ArrowDown");
        Assert.Equal("A61", cut.Instance.ActiveCell);
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='60']"));
        Assert.NotEmpty(Module.Invocations["scrollTo"]);
    }
}
