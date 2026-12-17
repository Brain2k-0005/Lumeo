using System.Globalization;
using Bunit;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>Copy, cut and paste, and undo and redo of what they did.</summary>
public class SpreadsheetClipboardTests : SpreadsheetTestBase
{
    private static List<Worksheet> Budget()
    {
        var s = Sheet("Sheet1", ("A1", "10"), ("A2", "20"), ("A3", "=A1+A2"), ("B1", "5"), ("B2", "=A1*2"));
        s.Cells["A1"].Bold = true;
        s.Cells["A1"].Background = "#FEF3C7";
        s.Cells["A3"].Format = SheetNumberFormat.Currency;
        return Book(s);
    }

    [Fact]
    public async Task Copy_Puts_What_The_Cells_Show_On_The_Clipboard_As_Tab_Separated_Text()
    {
        var cut = Render(Budget());
        await Select(cut, "A1:B2");
        await Key(cut, "c", ctrl: true);
        Assert.Equal("10\t5\n20\t20", cut.Instance.ClipboardText);
        var call = Assert.Single(Module.Invocations["writeClipboard"]);
        Assert.Equal("10\t5\n20\t20", call.Arguments[0]);
        Assert.Contains("A1:B2", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task Copied_Text_Is_The_Displayed_Text_Not_The_Formula()
    {
        var cut = Render(Budget());
        await Select(cut, "A3");
        await Key(cut, "c", ctrl: true);
        Assert.Equal(30.ToString("C2", CultureInfo.CurrentCulture), cut.Instance.ClipboardText);
    }

    [Fact]
    public async Task A_Paste_From_This_Spreadsheet_Moves_Formulas_And_Keeps_Formatting()
    {
        var cut = Render(Budget());
        await Select(cut, "A1:A3");
        await Key(cut, "c", ctrl: true);
        await Select(cut, "D1");
        await Paste(cut, cut.Instance.ClipboardText!);
        var sheet = cut.Instance.Sheets[0];
        Assert.Equal("10", Raw(cut, "D1"));
        Assert.Equal("=D1+D2", Raw(cut, "D3"));                // relative references shifted by three columns
        Assert.True(sheet.Cells["D1"].Bold);
        Assert.Equal("#FEF3C7", sheet.Cells["D1"].Background);
        Assert.Equal(SheetNumberFormat.Currency, sheet.Cells["D3"].Format);
        Assert.Equal(30.ToString("C2", CultureInfo.CurrentCulture), Text(cut, "D3"));
        Assert.Equal("D1:D3", cut.Instance.SelectedRange);
        Assert.Equal("D1", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Absolute_References_Stay_And_Relative_Ones_Shift_Down_Too()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "1"), ("B1", "=A1+$A$1"))));
        await Select(cut, "B1");
        await Key(cut, "c", ctrl: true);
        await Select(cut, "B4");
        await Paste(cut, cut.Instance.ClipboardText!);
        Assert.Equal("=A4+$A$1", Raw(cut, "B4"));
    }

    [Fact]
    public async Task A_Reference_Pushed_Off_The_Sheet_Becomes_Ref_Error()
    {
        var cut = Render(Book(Sheet("Sheet1", ("B2", "=A1"))));
        await Select(cut, "B2");
        await Key(cut, "c", ctrl: true);
        await Select(cut, "A2");                                 // one column to the left: A1 would become column -1
        await Paste(cut, cut.Instance.ClipboardText!);
        Assert.Equal("=#REF!", Raw(cut, "A2"));
        Assert.Equal("#REF!", Text(cut, "A2"));
    }

    [Fact]
    public async Task A_Paste_Whose_Text_Is_Not_The_Copy_Is_Plain_Values_Split_At_Tabs_And_Lines()
    {
        var cut = Render(Budget());
        await Select(cut, "A1:A3");
        await Key(cut, "c", ctrl: true);                         // an internal copy exists, but the pasted text differs
        await Select(cut, "F2");
        await Paste(cut, "x\t1.5\ty\r\n=SUM(1,2)\t\t7\r\n");
        Assert.Equal("x", Raw(cut, "F2"));
        Assert.Equal("1.5", Raw(cut, "G2"));
        Assert.Equal("y", Raw(cut, "H2"));
        Assert.Equal("=SUM(1,2)", Raw(cut, "F3"));
        Assert.Equal("7", Raw(cut, "H3"));
        Assert.False(cut.Instance.Sheets[0].Cells.ContainsKey("F2") && cut.Instance.Sheets[0].Cells["F2"].Bold);
        Assert.Equal("F2:H3", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task External_Paste_Reads_Numbers_In_The_Current_Culture_And_Keeps_Formatting()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var cut = Render(Budget());
            await Select(cut, "A1");
            await Paste(cut, "2,5\t1.234,5");
            Assert.Equal("2.5", Raw(cut, "A1"));
            Assert.Equal("1234.5", Raw(cut, "B1"));
            Assert.True(cut.Instance.Sheets[0].Cells["A1"].Bold);          // the cell's own formatting stays
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Fact]
    public async Task A_Single_Value_Fills_The_Whole_Selection()
    {
        var cut = Render();
        await Select(cut, "B2:C4");
        await Paste(cut, "7");
        foreach (var a in new[] { "B2", "C2", "B3", "C3", "B4", "C4" }) Assert.Equal("7", Raw(cut, a));
        Assert.Equal("", Raw(cut, "A1"));
        Assert.Equal("B2:C4", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task A_Single_Copied_Formula_Fills_The_Selection_With_Relocated_Copies()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "1"), ("A2", "2"), ("A3", "3"), ("B1", "=A1*10"))));
        await Select(cut, "B1");
        await Key(cut, "c", ctrl: true);
        await Select(cut, "B2:B3");
        await Paste(cut, cut.Instance.ClipboardText!);
        Assert.Equal("=A2*10", Raw(cut, "B2"));
        Assert.Equal("=A3*10", Raw(cut, "B3"));
        Assert.Equal("30", Text(cut, "B3"));
    }

    [Fact]
    public async Task A_Bigger_Selection_Tiles_The_Copy_When_It_Is_A_Multiple()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "a"), ("A2", "b"))));
        await Select(cut, "A1:A2");
        await Key(cut, "c", ctrl: true);
        await Select(cut, "C1:C6");
        await Paste(cut, cut.Instance.ClipboardText!);
        Assert.Equal(new[] { "a", "b", "a", "b", "a", "b" }, new[] { "C1", "C2", "C3", "C4", "C5", "C6" }.Select(a => Raw(cut, a)));
    }

    [Fact]
    public async Task Cut_And_Paste_Moves_The_Cells_Without_Shifting_Their_References()
    {
        var cut = Render(Budget());
        await Select(cut, "A3");
        await Key(cut, "x", ctrl: true);
        Assert.Equal("=A1+A2", Raw(cut, "A3"));                  // nothing changes until the paste
        await Select(cut, "D3");
        await Paste(cut, cut.Instance.ClipboardText!);
        Assert.Equal("=A1+A2", Raw(cut, "D3"));
        Assert.False(cut.Instance.Sheets[0].Cells.ContainsKey("A3"));
        Assert.Equal(SheetNumberFormat.Currency, cut.Instance.Sheets[0].Cells["D3"].Format);
        Assert.Null(cut.Instance.ClipboardText);                 // a cut pastes once
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());   // one undo puts both back
        Assert.Equal("=A1+A2", Raw(cut, "A3"));
        Assert.False(cut.Instance.Sheets[0].Cells.ContainsKey("D3"));
    }

    [Fact]
    public async Task Paste_Is_One_Undo_Step_And_Redo_Repeats_It()
    {
        var cut = Render();
        await Select(cut, "A1");
        await Paste(cut, "1\t2\n3\t4");
        Assert.Equal("4", Raw(cut, "B2"));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Empty(cut.Instance.Sheets[0].Cells);
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        Assert.Equal("4", Raw(cut, "B2"));
    }

    [Fact]
    public async Task Pasting_Beyond_The_Grid_Is_Cut_Off()
    {
        var cut = Render(configure: p => { p.Add(s => s.Rows, 3); p.Add(s => s.Columns, 3); });
        await Select(cut, "C3");
        await Paste(cut, "1\t2\n3\t4");
        Assert.Equal("1", Raw(cut, "C3"));
        Assert.Single(cut.Instance.Sheets[0].Cells);
    }

    [Fact]
    public async Task Paste_Announces_Itself()
    {
        var cut = Render();
        await Paste(cut, "1\t2");
        Assert.Contains("A1:B1", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task Copying_A_Whole_Column_Copies_Only_As_Far_As_There_Is_Data()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "x"), ("A3", "y"))), p => p.Add(s => s.Rows, 1000));
        await Select(cut, "A1");
        await Key(cut, " ", ctrl: true);
        await Key(cut, "c", ctrl: true);
        Assert.Equal("x\n\ny", cut.Instance.ClipboardText);
    }

    [Fact]
    public async Task Typing_Over_A_Copy_Does_Not_Break_The_Next_Paste()
    {
        var cut = Render(Budget());
        await Select(cut, "B1");
        await Key(cut, "c", ctrl: true);
        await Select(cut, "C1");
        await Type(cut, "99");
        await Select(cut, "E1");
        await Paste(cut, cut.Instance.ClipboardText!);
        Assert.Equal("5", Raw(cut, "E1"));
    }
}

public class SpreadsheetHistoryTests : SpreadsheetTestBase
{
    [Fact]
    public async Task Ctrl_Z_And_Ctrl_Y_Undo_And_Redo_Typing()
    {
        var cut = Render();
        await Type(cut, "1");
        await Type(cut, "2");
        Assert.Equal(2, cut.Instance.UndoDepth);
        await Key(cut, "z", ctrl: true);
        Assert.Equal("", Raw(cut, "A2"));
        Assert.Equal("1", Raw(cut, "A1"));
        await Key(cut, "y", ctrl: true);
        Assert.Equal("2", Raw(cut, "A2"));
        await Key(cut, "z", ctrl: true);
        await Key(cut, "z", ctrl: true, shift: true);              // Ctrl+Shift+Z also redoes
        Assert.Equal("2", Raw(cut, "A2"));
    }

    [Fact]
    public async Task A_New_Change_Drops_The_Redo_Stack()
    {
        var cut = Render();
        await Type(cut, "1");
        await Key(cut, "z", ctrl: true);
        Assert.Equal(1, cut.Instance.RedoDepth);
        await Type(cut, "5");
        Assert.Equal(0, cut.Instance.RedoDepth);
    }

    [Fact]
    public async Task Undo_Recalculates_Dependents()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "1"), ("A2", "=A1*2"))));
        await Select(cut, "A1");
        await Type(cut, "50");
        Assert.Equal("100", Text(cut, "A2"));
        await Key(cut, "z", ctrl: true);
        Assert.Equal("2", Text(cut, "A2"));
    }

    [Fact]
    public async Task Undo_Reverts_Formatting_And_Clearing()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "x"))));
        await Key(cut, "b", ctrl: true);
        await Key(cut, "Delete");
        await Key(cut, "z", ctrl: true);
        Assert.Equal("x", Raw(cut, "A1"));
        await Key(cut, "z", ctrl: true);
        Assert.False(cut.Instance.Sheets[0].Cells["A1"].Bold);
    }

    [Fact]
    public async Task Undo_Selects_What_It_Changed()
    {
        var cut = Render();
        await Select(cut, "A1");
        await Paste(cut, "1\t2\t3");
        await Select(cut, "E5");
        await Key(cut, "z", ctrl: true);
        Assert.Equal("A1:C1", cut.Instance.SelectedRange);
    }

    [Fact]
    public async Task Undo_With_Nothing_To_Undo_Does_Nothing()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        Assert.Equal("A1", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task The_History_Is_Capped()
    {
        var cut = Render();
        for (var i = 0; i < 230; i++) await cut.InvokeAsync(() => cut.Instance.SetCellAsync("A1", i.ToString()));
        Assert.Equal(200, cut.Instance.UndoDepth);
    }

    [Fact]
    public async Task A_New_Workbook_Starts_A_New_History()
    {
        var cut = Render();
        await Type(cut, "1");
        cut.Render(p => p.Add(s => s.Sheets, Book(Sheet("Other"))));
        Assert.Equal(0, cut.Instance.UndoDepth);
    }
}
