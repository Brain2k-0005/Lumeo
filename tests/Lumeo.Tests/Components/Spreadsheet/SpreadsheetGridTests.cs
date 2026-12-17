using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>What the grid renders: structure, ARIA, formatting from the model, and the window of rows.</summary>
public class SpreadsheetGridTests : SpreadsheetTestBase
{
    [Fact]
    public void Renders_An_Aria_Grid_With_Headings_And_Counts()
    {
        var cut = Render(Book(Sheet()));
        var grid = Grid(cut);
        Assert.Equal("0", grid.GetAttribute("tabindex"));
        Assert.Equal("Spreadsheet", grid.GetAttribute("aria-label"));
        Assert.Equal("true", grid.GetAttribute("aria-multiselectable"));
        Assert.Equal("101", grid.GetAttribute("aria-rowcount"));
        Assert.Equal("27", grid.GetAttribute("aria-colcount"));
        Assert.Equal("A", cut.Find("[role=columnheader][data-c='0']").TextContent);
        Assert.Equal("Z", cut.Find("[role=columnheader][data-c='25']").TextContent);
        Assert.Equal("1", cut.Find("[role=row][data-r='0'] [role=rowheader]").TextContent);
    }

    [Fact]
    public void The_Aria_Label_Is_Settable_And_Localised()
    {
        var cut = Render(configure: p => p.Add(s => s.AriaLabel, "Budget 2026"));
        Assert.Equal("Budget 2026", Grid(cut).GetAttribute("aria-label"));
    }

    [Fact]
    public void Headings_Are_Sticky_And_The_Grid_Scrolls_In_A_Fixed_Height()
    {
        var cut = Render(configure: p => p.Add(s => s.Height, "30rem"));
        Assert.Contains("height:30rem", cut.Find(".ss-scroll").GetAttribute("style"));
        Assert.Contains("ss-hrow", cut.Find("[role=row][aria-rowindex='1']").ClassName);
        Assert.Equal(1, cut.FindAll(".ss-corner").Count);
    }

    [Theory]
    [InlineData("calc(100vh - 4rem)", "calc(100vh - 4rem)")]
    [InlineData("24rem", "24rem")]
    [InlineData("1px; background:url(x)", "24rem")]
    [InlineData("", "24rem")]
    public void Height_Cannot_Inject_Css(string height, string expected)
    {
        var cut = Render(configure: p => p.Add(s => s.Height, height));
        Assert.Contains("height:" + expected, cut.Find(".ss-scroll").GetAttribute("style"));
    }

    [Fact]
    public void Cells_Show_The_Formatted_Result_Of_Formulas()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "2"), ("A2", "3"), ("A3", "=A1*A2"), ("B1", "hello"), ("B2", "=B1&\" world\""))));
        Assert.Equal("6", Text(cut, "A3"));
        Assert.Equal("hello world", Text(cut, "B2"));
    }

    [Fact]
    public void Errors_Are_Shown_As_Their_Code()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "=1/0"), ("A2", "=A2"), ("A3", "=NOPE()"))));
        Assert.Equal("#DIV/0!", Text(cut, "A1"));
        Assert.Equal("#CIRC!", Text(cut, "A2"));
        Assert.Equal("#NAME?", Text(cut, "A3"));
    }

    [Fact]
    public void Number_Formats_And_Culture_Apply()
    {
        var sheet = Sheet("Sheet1", ("A1", "1234.5"), ("A2", "0.25"));
        sheet.Cells["A1"].Format = SheetNumberFormat.Number;
        sheet.Cells["A2"].Format = SheetNumberFormat.Percent;
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var cut = Render(Book(sheet));
            Assert.Equal("1.234,50", Text(cut, "A1"));
            Assert.Contains("25", Text(cut, "A2"));
            Assert.Contains(",", Text(cut, "A2"));
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Fact]
    public void Numbers_Right_Align_Under_General_And_Text_Does_Not()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "12"), ("A2", "word"), ("A3", "TRUE"), ("A4", "=1/0"))));
        Assert.Contains("text-align:end", CellEl(cut, "A1")!.GetAttribute("style"));
        Assert.DoesNotContain("text-align", CellEl(cut, "A2")!.GetAttribute("style"));
        Assert.Contains("text-align:center", CellEl(cut, "A3")!.GetAttribute("style"));   // booleans and errors centre, as in Excel
        Assert.Contains("text-align:center", CellEl(cut, "A4")!.GetAttribute("style"));
    }

    [Fact]
    public void Explicit_Alignment_Wins_Over_General()
    {
        var sheet = Sheet("Sheet1", ("A1", "12"));
        sheet.Cells["A1"].Alignment = SheetCellAlignment.Left;
        var cut = Render(Book(sheet));
        Assert.Contains("text-align:left", CellEl(cut, "A1")!.GetAttribute("style"));
    }

    [Fact]
    public void Cell_Formatting_From_The_Model_Is_Applied()
    {
        var sheet = Sheet("Sheet1", ("A1", "x"));
        var c = sheet.Cells["A1"];
        c.Bold = true; c.Italic = true; c.Underline = true; c.FontFamily = "Georgia"; c.FontSize = 16; c.Color = "#B91C1C";
        var style = CellEl(Render(Book(sheet)), "A1")!.GetAttribute("style")!;
        Assert.Contains("font-weight:700", style);
        Assert.Contains("font-style:italic", style);
        Assert.Contains("text-decoration:underline", style);
        Assert.Contains("font-family:'Georgia'", style);
        Assert.Contains("font-size:16pt", style);
        Assert.Contains("color:#B91C1C", style);
    }

    [Theory]
    [InlineData("#1e3a8a", "color:#ffffff")]
    [InlineData("#FEF3C7", "color:#000000")]
    public void A_Filled_Cell_Without_Its_Own_Text_Colour_Gets_Black_Or_White(string fill, string expectedText)
    {
        var sheet = Sheet("Sheet1", ("A1", "x"));
        sheet.Cells["A1"].Background = fill;
        var style = CellEl(Render(Book(sheet)), "A1")!.GetAttribute("style")!;
        Assert.Contains("background-color:" + fill, style);
        Assert.Contains(expectedText, style);
    }

    [Fact]
    public void Colours_That_Are_Not_Hex_Never_Reach_The_Style_Attribute()
    {
        var sheet = Sheet("Sheet1", ("A1", "x"));
        sheet.Cells["A1"].Background = "red;position:fixed;inset:0";
        sheet.Cells["A1"].Color = "url(javascript:alert(1))";
        sheet.Cells["A1"].FontFamily = "Arial;} body{display:none";
        var style = CellEl(Render(Book(sheet)), "A1")!.GetAttribute("style")!;
        Assert.DoesNotContain("position:fixed", style);
        Assert.DoesNotContain("javascript", style);
        Assert.DoesNotContain("display:none", style);
    }

    [Fact]
    public void Column_Widths_And_Row_Heights_From_The_Sheet_Are_Honoured()
    {
        var sheet = Sheet();
        sheet.ColumnWidths["B"] = 200;
        sheet.RowHeights[2] = 60;
        var cut = Render(Book(sheet), p => p.Add(s => s.ColumnWidth, 90));
        Assert.Contains("width:90px", CellEl(cut, "A1")!.GetAttribute("style"));
        Assert.Contains("width:200px", CellEl(cut, "B1")!.GetAttribute("style"));
        Assert.Contains("height:60px", cut.Find("[role=row][data-r='1']").GetAttribute("style"));
        Assert.Contains("height:24px", cut.Find("[role=row][data-r='0']").GetAttribute("style"));
    }

    [Fact]
    public void Rows_And_Columns_Set_The_Size()
    {
        var cut = Render(configure: p => { p.Add(s => s.Rows, 5); p.Add(s => s.Columns, 3); });
        Assert.Equal(5, cut.FindAll("[role=row][data-r]").Count);
        Assert.Equal(3, cut.FindAll("[role=columnheader][data-c]").Count);
        Assert.Equal("6", Grid(cut).GetAttribute("aria-rowcount"));
        Assert.Equal("4", Grid(cut).GetAttribute("aria-colcount"));
    }

    [Fact]
    public void Only_The_Rows_In_View_Plus_An_Overscan_Are_Rendered()
    {
        var cut = Render(configure: p => { p.Add(s => s.Rows, 1000); });
        var rendered = cut.FindAll("[role=row][data-r]").Count;
        Assert.InRange(rendered, 15, 80);
        Assert.Equal("1001", Grid(cut).GetAttribute("aria-rowcount"));
        // the rows that are not rendered are one spacer of the right height, so the scrollbar matches 1000 rows
        var gap = cut.Find(".ss-gap-row").GetAttribute("style");
        Assert.Contains("height:", gap);
    }

    [Fact]
    public async Task Selecting_A_Far_Cell_Brings_Its_Row_Into_The_Rendered_Window()
    {
        var cut = Render(configure: p => p.Add(s => s.Rows, 1000));
        Assert.Empty(cut.FindAll("[role=row][data-r='899']"));
        Assert.True(await Select(cut, "C900"));
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='899']"));
        Assert.Equal("C900", cut.Instance.ActiveCell);
        Assert.Equal("true", CellEl(cut, "C900")!.GetAttribute("aria-selected"));
        Assert.True(cut.FindAll("[role=row][data-r]").Count < 80);
    }

    [Fact]
    public async Task The_Window_Follows_The_Scroll_Position_Js_Reports()
    {
        var cut = Render(configure: p => p.Add(s => s.Rows, 1000));
        await cut.InvokeAsync(() => cut.Instance.Viewport(12_000, 0, 1000, 480, false));
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='500']"));
        Assert.Empty(cut.FindAll("[role=row][data-r='0']"));
    }

    [Fact]
    public void Frozen_Rows_And_Columns_Are_Rendered_First_And_Stick()
    {
        var sheet = Sheet();
        sheet.FrozenRows = 2;
        sheet.FrozenColumns = 1;
        var cut = Render(Book(sheet));
        var row0 = cut.Find("[role=row][data-r='0']").GetAttribute("style")!;
        Assert.Contains("position:sticky", row0);
        Assert.Contains("top:24px", row0);
        Assert.Contains("top:48px", cut.Find("[role=row][data-r='1']").GetAttribute("style"));
        Assert.DoesNotContain("sticky", cut.Find("[role=row][data-r='2']").GetAttribute("style"));
        var a1 = CellEl(cut, "A1")!.GetAttribute("style")!;
        Assert.Contains("position:sticky", a1);
        Assert.Contains("inset-inline-start:48px", a1);
    }

    [Fact]
    public async Task Frozen_Rows_Stay_Rendered_When_The_Window_Scrolls_Away()
    {
        var sheet = Sheet();
        sheet.FrozenRows = 1;
        var cut = Render(Book(sheet), p => p.Add(s => s.Rows, 1000));
        await cut.InvokeAsync(() => cut.Instance.Viewport(12_000, 0, 1000, 480, false));
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='0']"));
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='500']"));
        Assert.Empty(cut.FindAll("[role=row][data-r='5']"));
    }

    [Fact]
    public void The_Active_Cell_Is_Named_By_Aria_Activedescendant()
    {
        var cut = Render();
        var active = cut.Find("[role=gridcell].ss-active");
        Assert.False(string.IsNullOrEmpty(active.Id));
        Assert.Equal(active.Id, Grid(cut).GetAttribute("aria-activedescendant"));
        Assert.Equal("true", active.GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task Aria_Selected_Marks_Exactly_The_Selected_Cells()
    {
        var cut = Render();
        await Select(cut, "B2:C3");
        var selected = cut.FindAll("[role=gridcell][aria-selected=true]");
        Assert.Equal(4, selected.Count);
        Assert.Equal("false", CellEl(cut, "A1")!.GetAttribute("aria-selected"));
        // headings of the selected cells are highlighted
        Assert.Contains("ss-hsel", cut.Find("[role=columnheader][data-c='1']").ClassName);
        Assert.Contains("ss-hsel", cut.Find("[role=columnheader][data-c='2']").ClassName);
        Assert.DoesNotContain("ss-hsel", cut.Find("[role=columnheader][data-c='0']").ClassName);
        Assert.Contains("ss-hsel", cut.Find("[role=row][data-r='1'] [role=rowheader]").ClassName);
    }

    [Fact]
    public void The_Grid_Is_Described_By_The_Edit_Hint()
    {
        var cut = Render();
        var describedBy = Grid(cut).GetAttribute("aria-describedby")!;
        var hint = cut.Find("#" + describedBy);
        Assert.Contains("Enter", hint.TextContent);
        Assert.Contains("F2", hint.TextContent);
    }

    [Fact]
    public void There_Is_A_Polite_Live_Region()
    {
        var cut = Render();
        var live = cut.Find("[role=status]");
        Assert.Equal("polite", live.GetAttribute("aria-live"));
    }

    [Fact]
    public void The_Grid_Is_The_Only_Tab_Stop_Of_The_Cells()
    {
        var cut = Render();
        Assert.Single(cut.FindAll("[role=grid][tabindex='0']"));
        Assert.Empty(cut.FindAll("[role=gridcell][tabindex]"));
    }

    [Fact]
    public void Root_Takes_Class_And_Additional_Attributes()
    {
        var cut = Render(configure: p =>
        {
            p.Add(s => s.Class, "my-sheet");
            p.AddUnmatched("data-testid", "sheet");
        });
        var root = cut.Find("[data-slot=spreadsheet]");
        Assert.Contains("my-sheet", root.ClassName);
        Assert.Equal("sheet", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void An_Empty_Sheet_List_Gets_One_Empty_Sheet()
    {
        var sheets = new List<Worksheet>();
        var cut = Render(sheets);
        Assert.Single(sheets);
        Assert.Equal("Sheet1", sheets[0].Name);
        Assert.Equal("A1", cut.Instance.ActiveCell);
    }

    [Fact]
    public void ShowFormulaBar_And_ShowSheetTabs_Hide_Their_Parts()
    {
        var cut = Render(configure: p => { p.Add(s => s.ShowFormulaBar, false); p.Add(s => s.ShowSheetTabs, false); });
        Assert.Empty(cut.FindAll(".ss-fbar"));
        Assert.Empty(cut.FindAll("[role=tablist]"));
        Assert.NotEmpty(cut.FindAll("[role=grid]"));
    }

    [Fact]
    public void GetDisplayText_Reads_What_A_Cell_Shows()
    {
        var sheet = Sheet("Sheet1", ("A1", "1234.5"), ("A2", "=A1*2"));
        sheet.Cells["A1"].Format = SheetNumberFormat.Currency;
        var cut = Render(Book(sheet, Sheet("Other", ("B2", "x"))));
        Assert.Equal(1234.5.ToString("C2", CultureInfo.CurrentCulture), cut.Instance.GetDisplayText("A1"));
        Assert.Equal("2469", cut.Instance.GetDisplayText("a2"));
        Assert.Equal("x", cut.Instance.GetDisplayText("B2", 1));
        Assert.Equal("", cut.Instance.GetDisplayText("ZZZ", 0));
        Assert.Equal("", cut.Instance.GetDisplayText("A1", 9));
        Assert.Equal("", cut.Instance.GetDisplayText("not an address"));
    }

    [Fact]
    public void Refresh_Recalculates_After_The_Model_Is_Changed_From_Code()
    {
        var sheets = Book(Sheet("Sheet1", ("A1", "1"), ("A2", "=A1+1")));
        var cut = Render(sheets);
        Assert.Equal("2", Text(cut, "A2"));
        sheets[0].Cells["A1"].Value = "10";
        cut.InvokeAsync(() => cut.Instance.Refresh()).GetAwaiter().GetResult();
        Assert.Equal("11", Text(cut, "A2"));
    }
}
