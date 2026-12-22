using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>Typing, editing in the cell, the formula bar, clearing and keyboard formatting.</summary>
public class SpreadsheetEditingTests : SpreadsheetTestBase
{
    [Fact]
    public async Task Typing_A_Character_Starts_An_Edit_With_An_Input_In_The_Active_Cell()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        var editor = CellEl(cut, "A1")!.QuerySelector("input.ss-editor");
        Assert.NotNull(editor);
        Assert.Equal("1", editor!.GetAttribute("data-typing"));
        Assert.Equal("", editor.GetAttribute("value") ?? "");
        Module.VerifyInvoke("focusEditor");
    }

    [Fact]
    public async Task Enter_Keeps_The_Value_And_Moves_Down()
    {
        var cut = Render();
        await Type(cut, "42");
        Assert.Equal("42", Raw(cut, "A1"));
        Assert.Equal("A2", cut.Instance.ActiveCell);
        Assert.Equal("42", Text(cut, "A1"));
        Assert.Empty(cut.FindAll(".ss-editor"));
        Module.VerifyInvoke("focusGrid");
    }

    [Fact]
    public async Task Shift_Enter_Moves_Up_Tab_Moves_Right_And_Shift_Tab_Left()
    {
        var cut = Render();
        await Select(cut, "C3");
        await Type(cut, "a", end: "Tab");
        Assert.Equal("D3", cut.Instance.ActiveCell);
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await Key(cut, "Tab", shift: true, editText: "b");
        Assert.Equal("C3", cut.Instance.ActiveCell);
        Assert.Equal("b", Raw(cut, "D3"));
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await Key(cut, "Enter", shift: true, editText: "c");
        Assert.Equal("C2", cut.Instance.ActiveCell);
        Assert.Equal("c", Raw(cut, "C3"));
    }

    [Fact]
    public async Task Escape_Throws_The_Change_Away()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "keep"))));
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await Key(cut, "Escape", editText: "lost");
        Assert.Equal("keep", Raw(cut, "A1"));
        Assert.Equal("A1", cut.Instance.ActiveCell);
        Assert.Empty(cut.FindAll(".ss-editor"));
    }

    [Fact]
    public async Task Enter_And_F2_Edit_The_Cell_With_Its_Raw_Value_In_The_Field()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "=1+2"))));
        await Key(cut, "F2");
        var editor = cut.Find("input.ss-editor");
        Assert.Equal("=1+2", editor.GetAttribute("value"));
        Assert.Equal("0", editor.GetAttribute("data-typing"));
        await Key(cut, "Escape");
        await Key(cut, "Enter");
        Assert.Equal("=1+2", cut.Find("input.ss-editor").GetAttribute("value"));
    }

    [Fact]
    public async Task Arrows_Keep_The_Change_And_Move_Only_When_The_Edit_Started_By_Typing()
    {
        var cut = Render();
        await Select(cut, "B2");
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await Key(cut, "ArrowRight", editText: "typed");
        Assert.Equal("typed", Raw(cut, "B2"));
        Assert.Equal("C2", cut.Instance.ActiveCell);

        await Key(cut, "F2");                                   // after F2 the arrows move the caret instead
        await Key(cut, "ArrowDown", editText: "ignored");
        Assert.Equal("C2", cut.Instance.ActiveCell);
        Assert.NotEmpty(cut.FindAll(".ss-editor"));
    }

    [Fact]
    public async Task A_Typed_Number_Is_Stored_Invariant_Whatever_The_Culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var cut = Render();
            await Type(cut, "1,5");
            Assert.Equal("1.5", Raw(cut, "A1"));
            Assert.Equal("1,5", Text(cut, "A1"));              // shown in the culture
            await Type(cut, "1.234,5");
            Assert.Equal("1234.5", Raw(cut, "A2"));
            await Type(cut, "1.5");                            // not a German number (Excel reads a date): kept as text, marked so the engine does not read 1.5
            Assert.Equal("'1.5", Raw(cut, "A3"));
            Assert.Equal("1.5", Text(cut, "A3"));
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Fact]
    public async Task A_Typed_Percent_Is_Stored_As_A_Fraction_With_The_Percent_Format()
    {
        var cut = Render();
        await Type(cut, "25%");
        Assert.Equal("0.25", Raw(cut, "A1"));
        Assert.Equal(SheetNumberFormat.Percent, cut.Instance.Sheets[0].Cells["A1"].Format);
    }

    [Fact]
    public async Task A_Formula_Is_Calculated_And_Follows_Its_Precedents()
    {
        var cut = Render();
        await Type(cut, "2");
        await Type(cut, "3");
        await Type(cut, "=A1*A2+1");
        Assert.Equal("7", Text(cut, "A3"));
        await Select(cut, "A1");
        await Type(cut, "10");
        Assert.Equal("31", Text(cut, "A3"));
    }

    [Fact]
    public async Task Editing_To_The_Same_Value_Changes_Nothing()
    {
        var events = 0;
        var cut = Render(Book(Sheet("Sheet1", ("A1", "same"))), p => p.Add(s => s.OnCellsChanged, EventCallback.Factory.Create<SheetChangeEventArgs>(this, _ => events++)));
        await Key(cut, "F2");
        await Key(cut, "Enter", editText: "same");
        Assert.Equal(0, events);
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    [Fact]
    public async Task Clearing_The_Text_Empties_The_Cell_But_Keeps_Its_Formatting()
    {
        var sheet = Sheet("Sheet1", ("A1", "x"));
        sheet.Cells["A1"].Bold = true;
        var cut = Render(Book(sheet));
        await Key(cut, "F2");
        await Key(cut, "Enter", editText: "");
        Assert.True(sheet.Cells.ContainsKey("A1"));
        Assert.True(sheet.Cells["A1"].Bold);
        Assert.True(string.IsNullOrEmpty(sheet.Cells["A1"].Value));
    }

    [Fact]
    public async Task Delete_And_Backspace_Clear_The_Values_And_Keep_The_Formatting()
    {
        var sheet = Sheet("Sheet1", ("A1", "1"), ("B1", "2"), ("C1", "3"));
        sheet.Cells["B1"].Bold = true;
        var cut = Render(Book(sheet));
        await Select(cut, "A1:B1");
        await Key(cut, "Delete");
        Assert.False(sheet.Cells.ContainsKey("A1"));          // nothing left in it: the cell is gone
        Assert.True(sheet.Cells["B1"].Bold);
        Assert.True(string.IsNullOrEmpty(sheet.Cells["B1"].Value));
        Assert.Equal("3", sheet.Cells["C1"].Value);
        Assert.Contains("A1:B1", cut.Find("[role=status]").TextContent);
        await Select(cut, "C1");
        await Key(cut, "Backspace");
        Assert.False(sheet.Cells.ContainsKey("C1"));
    }

    [Fact]
    public async Task Ctrl_B_I_U_Toggle_Formatting_On_The_Selection()
    {
        var sheet = Sheet("Sheet1", ("A1", "x"), ("A2", "y"));
        var cut = Render(Book(sheet));
        await Select(cut, "A1:A2");
        await Key(cut, "b", ctrl: true);
        Assert.True(sheet.Cells["A1"].Bold && sheet.Cells["A2"].Bold);
        Assert.Contains("font-weight:700", CellEl(cut, "A2")!.GetAttribute("style"));
        await Key(cut, "i", ctrl: true);
        await Key(cut, "u", ctrl: true);
        Assert.True(sheet.Cells["A1"].Italic && sheet.Cells["A1"].Underline);
        await Key(cut, "b", ctrl: true);
        Assert.False(sheet.Cells["A1"].Bold || sheet.Cells["A2"].Bold);
    }

    [Fact]
    public async Task Formatting_An_Empty_Cell_Creates_It_And_Removing_The_Formatting_Removes_It_Again()
    {
        var sheet = Sheet();
        var cut = Render(Book(sheet));
        await Select(cut, "D4");
        await Key(cut, "b", ctrl: true);
        Assert.True(sheet.Cells["D4"].Bold);
        await Key(cut, "b", ctrl: true);
        Assert.False(sheet.Cells.ContainsKey("D4"));
    }

    [Fact]
    public async Task Pointing_At_Cells_While_Typing_A_Formula_Inserts_Their_References()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "5"), ("A2", "6"))));
        await Select(cut, "C1");
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await cut.InvokeAsync(() => cut.Instance.SyncEdit("=SUM(", 5));
        await Press(cut, 0, 0);                                   // click A1
        Module.VerifyInvoke("setEditor");
        Assert.Equal("=SUM(A1", cut.Instance.EditText);
        await Drag(cut, 1, 0);                                    // drag down to A2: the reference becomes a range
        Assert.Equal("=SUM(A1:A2", cut.Instance.EditText);
        await cut.InvokeAsync(() => cut.Instance.PointerUpAsync());
        await cut.InvokeAsync(() => cut.Instance.SyncEdit("=SUM(A1:A2)", 11));
        await Key(cut, "Enter", editText: "=SUM(A1:A2)");
        Assert.Equal("=SUM(A1:A2)", Raw(cut, "C1"));
        Assert.Equal("11", Text(cut, "C1"));
        Assert.Equal("C2", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task A_Press_Is_Not_A_Reference_When_The_Caret_Is_After_A_Value()
    {
        var cut = Render();
        await Select(cut, "C1");
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await cut.InvokeAsync(() => cut.Instance.SyncEdit("=A1", 3));
        await Press(cut, 4, 4);                                   // not a place for a reference: the edit is kept and the press selects
        Assert.Equal("=A1", Raw(cut, "C1"));
        Assert.Equal("E5", cut.Instance.ActiveCell);
        Assert.Empty(cut.FindAll(".ss-editor"));
    }

    [Fact]
    public async Task A_Press_On_Another_Cell_While_Typing_Plain_Text_Keeps_The_Text()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await cut.InvokeAsync(() => cut.Instance.SyncEdit("hello", 5));
        await Press(cut, 2, 2);
        Assert.Equal("hello", Raw(cut, "A1"));
        Assert.Equal("C3", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Double_Click_Edits_The_Cell()
    {
        var cut = Render(Book(Sheet("Sheet1", ("B2", "text"))));
        await cut.InvokeAsync(() => cut.Instance.PointerDoubleClickAsync(1, 1));
        Assert.Equal("B2", cut.Instance.ActiveCell);
        Assert.Equal("text", cut.Find("input.ss-editor").GetAttribute("value"));
    }

    [Fact]
    public async Task SetCellAsync_Types_Into_Any_Sheet_And_Can_Be_Undone()
    {
        var cut = Render(Book(Sheet("A"), Sheet("B")));
        Assert.True(await cut.InvokeAsync(() => cut.Instance.SetCellAsync("C3", "9.5", 1)));
        Assert.Equal("9.5", Raw(cut, "C3", sheet: 1));
        Assert.True(await cut.InvokeAsync(() => cut.Instance.SetCellAsync("C3", null, 1)));
        Assert.False(cut.Instance.Sheets[1].Cells.ContainsKey("C3"));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("9.5", Raw(cut, "C3", sheet: 1));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.SetCellAsync("nope", "x")));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.SetCellAsync("A1", "x", 5)));
    }

    [Fact]
    public async Task OnCellsChange_Reports_The_Sheet_And_The_Changed_Addresses()
    {
        var events = new List<SheetChangeEventArgs>();
        var cut = Render(Book(Sheet("One"), Sheet("Two")), p => p.Add(s => s.OnCellsChanged, EventCallback.Factory.Create<SheetChangeEventArgs>(this, events.Add)));
        await cut.InvokeAsync(() => cut.Instance.SetCellAsync("B2", "x", 1));
        var e = Assert.Single(events);
        Assert.Equal(1, e.SheetIndex);
        Assert.Same(cut.Instance.Sheets[1], e.Sheet);
        Assert.Equal(new[] { "B2" }, e.Addresses);
    }

    [Fact]
    public async Task OnCellsChange_Also_Fires_For_Undo_Redo_Paste_Clear_And_Formatting()
    {
        var events = new List<SheetChangeEventArgs>();
        var cut = Render(Book(Sheet("Sheet1", ("A1", "1"))), p => p.Add(s => s.OnCellsChanged, EventCallback.Factory.Create<SheetChangeEventArgs>(this, events.Add)));
        await Key(cut, "b", ctrl: true);                                           // formatting
        await Key(cut, "Delete");                                                  // clear
        await Paste(cut, "7\t8");                                                  // paste
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());                     // undo
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());                     // redo
        Assert.Equal(5, events.Count);
        Assert.All(events, e => Assert.NotEmpty(e.Addresses));
    }
}
