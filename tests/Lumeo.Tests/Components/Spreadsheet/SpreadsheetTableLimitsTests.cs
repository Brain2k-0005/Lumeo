using System.Diagnostics;
using Bunit;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>A table's range comes from the model and can declare far more than the grid has: everything is clamped and capped.</summary>
public class SpreadsheetTableLimitsTests : SpreadsheetTestBase
{
    private static Worksheet Huge(string range = "A1:XFD1048576")
    {
        var s = Sheet("S", ("A1", "Name"), ("B1", "Qty"), ("A2", "x"), ("B2", "1"), ("A3", "y"), ("B3", "2"), ("A4", "x"), ("B4", "3"));
        s.Tables.Add(new SheetTable { Range = range });
        return s;
    }

    [Fact]
    public async Task A_Table_Declared_Far_Beyond_The_Grid_Renders_And_Filters_Inside_The_Clamped_Area()
    {
        var sw = Stopwatch.StartNew();
        var sheet = Huge();
        var cut = Render(Book(sheet));   // 100 x 26 grid
        Assert.Contains("ss-thead", CellEl(cut, "A1")!.ClassName);
        Assert.Equal(26, cut.FindAll("[data-slot=spreadsheet-table-filter-button]").Count);   // one per column of the grid, no more

        await cut.InvokeAsync(() => cut.Instance.ApplyTableFilterAsync(sheet.Tables[0], 0, null, new[] { "x" }));
        Assert.Empty(cut.FindAll("[role=row][data-r='2']"));   // "y" is hidden
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='3']"));
        Assert.Equal("A1:XFD1048576", sheet.Tables[0].Range);   // the model is not rewritten
        Assert.True(cut.Instance.TryTableBounds(sheet.Tables[0], out var b));
        Assert.Equal(("A1:Z100"), b.Range);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), "took " + sw.Elapsed);
    }

    [Fact]
    public async Task A_Table_That_Starts_Outside_The_Grid_Is_Ignored()
    {
        var sheet = Huge("AA200:AB300");
        var cut = Render(Book(sheet));
        Assert.Empty(cut.FindAll("[data-slot=spreadsheet-table-filter-button]"));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.RemoveTable(new SheetTable { Range = "AA200:AB300" })));
    }

    [Fact]
    public async Task An_Over_The_Cap_Table_Refuses_Filter_And_Sort_And_Says_So()
    {
        var sheet = Huge("A1:Z5000");   // 130,000 cells on a 5000 x 26 grid
        var cut = Render(Book(sheet), p => p.Add(s => s.Rows, 5000));
        await cut.InvokeAsync(() => cut.Instance.ApplyTableFilterAsync(sheet.Tables[0], 0, null, new[] { "x" }));
        Assert.Empty(sheet.Tables[0].Filters);
        Assert.Contains("too large", cut.Instance.LastAnnouncement);
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='2']"));

        await cut.InvokeAsync(() => cut.Instance.SortTableAsync(sheet.Tables[0], 1, ascending: false));
        Assert.Contains("too large", cut.Instance.LastAnnouncement);
        Assert.Equal("1", Raw(cut, "B2"));   // not sorted
        Assert.Empty(cut.Instance.TableColumnValues(sheet.Tables[0], 0));
    }

    [Fact]
    public async Task A_Preset_Filter_On_An_Over_The_Cap_Table_Is_Not_Evaluated()
    {
        var sheet = Huge("A1:Z5000");
        sheet.Tables[0].Filters[0] = new HashSet<string> { "x" };
        var cut = Render(Book(sheet), p => p.Add(s => s.Rows, 5000));
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='2']"));
        await Task.CompletedTask;
    }

    [Fact]
    public void The_Value_List_Shows_At_Most_A_Thousand_Values_And_Counts_The_Rest()
    {
        var sheet = Sheet("S", ("A1", "N"));
        for (var i = 2; i <= 1500; i++) sheet.Cells["A" + i] = new SheetCell { Value = "v" + i };
        sheet.Tables.Add(new SheetTable { Range = "A1:A1500" });
        var cut = Render(Book(sheet), p => p.Add(s => s.Rows, 1500));
        cut.Find("[data-slot=spreadsheet-table-filter-button]").Click();
        var popup = cut.Find("[data-slot=spreadsheet-table-filter]");
        Assert.Equal(Lumeo.Spreadsheet.MaxFilterValues, popup.QuerySelectorAll(".ss-tf-values [role=checkbox]").Length);
        Assert.Contains("499 more values not shown", popup.QuerySelector(".ss-tf-more")!.TextContent);
        // applying with everything checked keeps the values past the list too
        popup.QuerySelectorAll(".ss-tf-actions button")[1].Click();
        Assert.Empty(sheet.Tables[0].Filters);
        Assert.False(cut.Instance.IsRowHidden(1499));
    }
}
