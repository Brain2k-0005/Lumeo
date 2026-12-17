using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>Sheet tabs, the sheet operations and the deletion dialog.</summary>
public class SpreadsheetSheetsTests : SpreadsheetTestBase
{
    private static List<Worksheet> Two() => Book(
        Sheet("Budget", ("A1", "100"), ("A2", "=Costs!B1*2")),
        Sheet("Costs", ("B1", "21")));

    [Fact]
    public void The_Tabs_Are_A_Tablist_That_Controls_The_Grid()
    {
        var cut = Render(Two());
        var list = cut.Find("[role=tablist]");
        Assert.NotNull(list.GetAttribute("aria-label"));
        var tabs = cut.FindAll("[role=tab]");
        Assert.Equal(new[] { "Budget", "Costs" }, tabs.Select(t => t.TextContent.Trim()));
        Assert.All(tabs, t => Assert.Equal(Grid(cut).Id, t.GetAttribute("aria-controls")));
        Assert.Equal("true", tabs[0].GetAttribute("aria-selected"));
        Assert.Equal("false", tabs[1].GetAttribute("aria-selected"));
        // roving tabindex: only the shown sheet's tab is a tab stop
        Assert.Equal("0", tabs[0].GetAttribute("tabindex"));
        Assert.Equal("-1", tabs[1].GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Clicking_A_Tab_Shows_That_Sheet_And_Reports_The_Index()
    {
        var reported = new List<int>();
        var cut = Render(Two(), p => p.Add(s => s.ActiveSheetIndexChanged, EventCallback.Factory.Create<int>(this, reported.Add)));
        cut.FindAll("[role=tab]")[1].Click();
        Assert.Equal("true", cut.FindAll("[role=tab]")[1].GetAttribute("aria-selected"));
        Assert.Equal("Costs", cut.Instance.ActiveSheet.Name);
        Assert.Equal("21", Text(cut, "B1"));
        Assert.Equal(new[] { 1 }, reported);
    }

    [Fact]
    public async Task ActiveSheetIndex_Selects_The_Sheet_And_Follows_The_Parent()
    {
        var sheets = Two();
        var cut = Render(sheets, p => p.Add(s => s.ActiveSheetIndex, 1));
        Assert.Equal("Costs", cut.Instance.ActiveSheet.Name);
        cut.Render(p => { p.Add(s => s.Sheets, sheets); p.Add(s => s.ActiveSheetIndex, 0); });
        Assert.Equal("Budget", cut.Instance.ActiveSheet.Name);
        cut.Render(p => { p.Add(s => s.Sheets, sheets); p.Add(s => s.ActiveSheetIndex, 99); });
        Assert.Equal("Costs", cut.Instance.ActiveSheet.Name);   // out of range: the last sheet
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Each_Sheet_Remembers_Its_Selection()
    {
        var cut = Render(Two());
        await Select(cut, "C3:D4");
        cut.FindAll("[role=tab]")[1].Click();
        Assert.Equal("A1", cut.Instance.SelectedRange);
        await Select(cut, "E5");
        cut.FindAll("[role=tab]")[0].Click();
        Assert.Equal("C3:D4", cut.Instance.SelectedRange);
    }

    [Theory]
    [InlineData("ArrowRight", 1)]
    [InlineData("ArrowLeft", 0)]
    [InlineData("End", 2)]
    [InlineData("Home", 0)]
    public void Arrow_Home_And_End_Move_Between_Sheets(string key, int expected)
    {
        var cut = Render(Book(Sheet("A"), Sheet("B"), Sheet("C")), p => p.Add(s => s.ActiveSheetIndex, key == "ArrowLeft" ? 1 : 0));
        cut.FindAll("[role=tab]")[key == "ArrowLeft" ? 1 : 0].KeyDown(new KeyboardEventArgs { Key = key });
        Assert.Equal(expected, cut.FindAll("[role=tab]").ToList().FindIndex(t => t.GetAttribute("aria-selected") == "true"));
        Module.VerifyInvoke("focusId");
    }

    [Fact]
    public async Task The_Plus_Button_Adds_A_Sheet_With_The_Next_Free_Name()
    {
        var sheets = Book(Sheet("Sheet1"), Sheet("Sheet3"));
        var cut = Render(sheets);
        cut.Find("button[aria-label='Add sheet']").Click();
        Assert.Equal("Sheet3", sheets[1].Name);
        Assert.Equal(3, sheets.Count);
        Assert.Equal("Sheet4", sheets[2].Name);                 // Sheet3 is taken: the next free SheetN
        Assert.Equal("Sheet4", cut.Instance.ActiveSheet.Name);  // and it is shown
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AddSheetAsync_Uses_The_Name_Or_Numbers_A_Duplicate()
    {
        var cut = Render(Book(Sheet("Budget")));
        var a = await cut.InvokeAsync(() => cut.Instance.AddSheetAsync("Forecast"));
        var b = await cut.InvokeAsync(() => cut.Instance.AddSheetAsync("budget"));
        var c = await cut.InvokeAsync(() => cut.Instance.AddSheetAsync("  "));
        var d = await cut.InvokeAsync(() => cut.Instance.AddSheetAsync("Bad[name]:*?"));
        Assert.Equal(new[] { "Forecast", "budget2", "Sheet4", "Badname" }, new[] { a.Name, b.Name, c.Name, d.Name });
        Assert.Equal(5, cut.Instance.Sheets.Count);
    }

    [Fact]
    public async Task AllowAddSheet_False_Hides_The_Button_But_Not_The_Method()
    {
        var cut = Render(configure: p => p.Add(s => s.AllowAddSheet, false));
        Assert.Empty(cut.FindAll("button[aria-label='Add sheet']"));
        await cut.InvokeAsync(() => cut.Instance.AddSheetAsync());
        Assert.Equal(2, cut.Instance.Sheets.Count);
    }

    [Fact]
    public async Task Adding_A_Sheet_Is_Undoable()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.AddSheetAsync("Extra"));
        Assert.Equal(2, cut.Instance.Sheets.Count);
        await Key(cut, "z", ctrl: true);
        Assert.Single(cut.Instance.Sheets);
        Assert.Equal("Sheet1", cut.Instance.ActiveSheet.Name);
        await Key(cut, "y", ctrl: true);
        Assert.Equal("Extra", cut.Instance.ActiveSheet.Name);
    }

    [Fact]
    public async Task Renaming_A_Sheet_Rewrites_The_Formulas_That_Name_It()
    {
        var sheets = Two();
        var cut = Render(sheets);
        Assert.True(await cut.InvokeAsync(() => cut.Instance.RenameSheetAsync(1, "Expenses 2026")));
        Assert.Equal("Expenses 2026", sheets[1].Name);
        Assert.Equal("='Expenses 2026'!B1*2", sheets[0].Cells["A2"].Value);
        Assert.Equal("42", Text(cut, "A2"));
        await Key(cut, "z", ctrl: true);
        Assert.Equal("Costs", sheets[1].Name);
        Assert.Equal("=Costs!B1*2", sheets[0].Cells["A2"].Value);
        Assert.Equal("42", Text(cut, "A2"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("budget")]       // another sheet's name, whatever the case
    [InlineData("a/b")]
    [InlineData("a[1]")]
    [InlineData("a very long sheet name that goes past 31 characters")]
    public async Task Renaming_To_A_Blank_Duplicate_Or_Invalid_Name_Is_Refused(string name)
    {
        var sheets = Two();
        var cut = Render(sheets);
        Assert.False(await cut.InvokeAsync(() => cut.Instance.RenameSheetAsync(1, name)));
        Assert.Equal("Costs", sheets[1].Name);
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    [Fact]
    public async Task Renaming_To_The_Same_Name_Succeeds_Without_A_Change()
    {
        var cut = Render(Two());
        Assert.True(await cut.InvokeAsync(() => cut.Instance.RenameSheetAsync(1, "Costs")));
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    [Fact]
    public void Double_Click_Renames_Enter_Keeps_The_Name_And_Escape_Discards_It()
    {
        var sheets = Two();
        var cut = Render(sheets);
        cut.FindAll("[role=tab]")[1].DoubleClick();
        var input = cut.Find("input.ss-tab-rename");
        Assert.Equal("Costs", input.GetAttribute("value"));
        input.Input("Spend");
        input.KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("Spend", sheets[1].Name);
        Assert.Empty(cut.FindAll("input.ss-tab-rename"));
        Assert.Equal("=Spend!B1*2", sheets[0].Cells["A2"].Value);

        cut.FindAll("[role=tab]")[1].DoubleClick();
        cut.Find("input.ss-tab-rename").Input("Thrown away");
        cut.Find("input.ss-tab-rename").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("Spend", sheets[1].Name);
        Assert.Empty(cut.FindAll("input.ss-tab-rename"));
    }

    [Fact]
    public void F2_On_A_Tab_Renames_It()
    {
        var cut = Render(Two());
        cut.FindAll("[role=tab]")[0].KeyDown(new KeyboardEventArgs { Key = "F2" });
        Assert.NotEmpty(cut.FindAll("input.ss-tab-rename"));
        Module.VerifyInvoke("focusId");
    }

    [Fact]
    public void A_Refused_Name_Keeps_The_Field_And_Says_Why()
    {
        var cut = Render(Two());
        cut.FindAll("[role=tab]")[1].DoubleClick();
        var input = cut.Find("input.ss-tab-rename");
        input.Input("Budget");
        input.KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("true", cut.Find("input.ss-tab-rename").GetAttribute("aria-invalid"));
        Assert.Contains("name", cut.Find("[role=status]").TextContent);
        Assert.Equal("Costs", cut.Instance.Sheets[1].Name);
        cut.Find("input.ss-tab-rename").Input("Fine");
        cut.Find("input.ss-tab-rename").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("Fine", cut.Instance.Sheets[1].Name);
    }

    [Fact]
    public async Task Deleting_A_Sheet_Makes_Formulas_That_Pointed_At_It_Show_Ref_Until_Undo()
    {
        var sheets = Two();
        var cut = Render(sheets);
        Assert.Equal("42", Text(cut, "A2"));
        Assert.True(await cut.InvokeAsync(() => cut.Instance.RemoveSheetAsync(1)));
        Assert.Single(sheets);
        Assert.Equal("#REF!", Text(cut, "A2"));
        Assert.Contains("Costs", cut.Find("[role=status]").TextContent);
        await Key(cut, "z", ctrl: true);
        Assert.Equal(2, sheets.Count);
        Assert.Equal("Costs", sheets[1].Name);
        Assert.Equal("42", Text(cut, "A2"));
    }

    [Fact]
    public async Task The_Last_Sheet_Cannot_Be_Deleted()
    {
        var cut = Render();
        Assert.False(await cut.InvokeAsync(() => cut.Instance.RemoveSheetAsync(0)));
        await cut.InvokeAsync(() => cut.Instance.RequestDeleteSheetAsync(0));
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        Assert.Contains("last", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task Deleting_The_Shown_Sheet_Shows_The_Neighbour_And_Undo_Brings_It_Back()
    {
        var cut = Render(Book(Sheet("A"), Sheet("B"), Sheet("C")), p => p.Add(s => s.ActiveSheetIndex, 1));
        await cut.InvokeAsync(() => cut.Instance.RemoveSheetAsync(1));
        Assert.Equal("C", cut.Instance.ActiveSheet.Name);
        await Key(cut, "z", ctrl: true);
        Assert.Equal("B", cut.Instance.ActiveSheet.Name);
    }

    [Fact]
    public async Task Deleting_A_Sheet_Before_The_Shown_One_Keeps_The_Shown_Sheet()
    {
        var cut = Render(Book(Sheet("A"), Sheet("B"), Sheet("C")), p => p.Add(s => s.ActiveSheetIndex, 2));
        await cut.InvokeAsync(() => cut.Instance.RemoveSheetAsync(0));
        Assert.Equal("C", cut.Instance.ActiveSheet.Name);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("C", cut.Instance.ActiveSheet.Name);
    }

    [Fact]
    public async Task The_Delete_Dialog_Is_Modal_Starts_On_Cancel_And_Names_The_Sheet()
    {
        var cut = Render(Two());
        await cut.InvokeAsync(() => cut.Instance.RequestDeleteSheetAsync(1));
        var dialog = cut.Find("[role=alertdialog]");
        Assert.Equal("true", dialog.GetAttribute("aria-modal"));
        Assert.Contains("Costs", cut.Find("#" + dialog.GetAttribute("aria-describedby")).TextContent);
        Assert.False(string.IsNullOrWhiteSpace(cut.Find("#" + dialog.GetAttribute("aria-labelledby")).TextContent));
        var safe = dialog.QuerySelector("[data-autofocus]")!;
        Assert.Equal("Cancel", safe.TextContent.Trim());
        Module.VerifyInvoke("openDialog");
        Assert.Single(cut.Instance.Sheets.Skip(1));                  // nothing deleted yet
    }

    [Fact]
    public async Task Cancel_Escape_And_The_Backdrop_Close_The_Dialog_Without_Deleting()
    {
        var cut = Render(Two());
        await cut.InvokeAsync(() => cut.Instance.RequestDeleteSheetAsync(1));
        cut.Find("[data-autofocus]").Click();
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        await cut.InvokeAsync(() => cut.Instance.RequestDeleteSheetAsync(1));
        await cut.InvokeAsync(() => cut.Instance.CloseDialogAsync());                // what JS calls on Escape
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        await cut.InvokeAsync(() => cut.Instance.RequestDeleteSheetAsync(1));
        cut.Find(".ss-dialog-backdrop").Click();
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        Assert.Equal(2, cut.Instance.Sheets.Count);
        Assert.NotEmpty(Module.Invocations["closeDialog"]);
    }

    [Fact]
    public async Task Confirming_Deletes_The_Sheet_Announces_It_And_It_Can_Be_Undone()
    {
        var cut = Render(Two());
        await cut.InvokeAsync(() => cut.Instance.RequestDeleteSheetAsync(1));
        cut.Find(".ss-dialog-danger").Click();
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        Assert.Single(cut.Instance.Sheets);
        Assert.Contains("Costs", cut.Find("[role=status]").TextContent);
        await Key(cut, "z", ctrl: true);
        Assert.Equal(2, cut.Instance.Sheets.Count);
    }

    [Fact]
    public async Task Moving_A_Sheet_Changes_The_Tab_Order_And_Can_Be_Undone()
    {
        var sheets = Book(Sheet("A"), Sheet("B"), Sheet("C"));
        var cut = Render(sheets);
        Assert.True(await cut.InvokeAsync(() => cut.Instance.MoveSheetAsync(0, 1)));
        Assert.Equal(new[] { "B", "A", "C" }, sheets.Select(s => s.Name));
        Assert.Equal("A", cut.Instance.ActiveSheet.Name);
        Assert.Equal(new[] { "B", "A", "C" }, cut.FindAll("[role=tab]").Select(t => t.TextContent.Trim()));
        await Key(cut, "z", ctrl: true);
        Assert.Equal(new[] { "A", "B", "C" }, sheets.Select(s => s.Name));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.MoveSheetAsync(0, 0)));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.MoveSheetAsync(0, -1)));
    }

    [Fact]
    public void A_Cross_Sheet_Formula_Is_Calculated()
    {
        var cut = Render(Two());
        Assert.Equal("42", Text(cut, "A2"));
    }

    [Fact]
    public void A_Right_Click_On_A_Tab_Opens_The_Sheet_Menu()
    {
        var cut = Render(Two());
        cut.FindAll("[role=tab]")[1].ContextMenu();
        var menu = cut.FindAll("[role=menuitem]");
        Assert.Equal(4, menu.Count);
        Assert.Contains(menu, m => m.TextContent.Contains("Rename"));
        Assert.Contains(menu, m => m.TextContent.Contains("Delete"));
    }

    [Fact]
    public void The_Menu_Button_Names_Itself_And_Opens_The_Same_Menu()
    {
        var cut = Render(Two());
        var button = cut.Find("button[aria-label='Sheet options']");
        button.Click();
        Assert.NotEmpty(cut.FindAll("[role=menuitem]"));
    }

    [Fact]
    public void The_Menu_Offers_Move_Left_Only_When_There_Is_A_Sheet_To_Move_Past()
    {
        var cut = Render(Two());
        cut.FindAll("[role=tab]")[0].ContextMenu();
        var left = cut.FindAll("[role=menuitem]").First(m => m.TextContent.Contains("left"));
        Assert.True(left.HasAttribute("aria-disabled") || left.HasAttribute("disabled") || left.GetAttribute("data-disabled") is not null);
    }

    [Fact]
    public async Task A_Long_Press_Reported_By_Js_Opens_The_Menu_For_That_Tab()
    {
        var cut = Render(Two());
        await cut.InvokeAsync(() => cut.Instance.SheetMenu(1));
        Assert.NotEmpty(cut.FindAll("[role=menuitem]"));
        Module.VerifyInvoke("attachTabs");
    }
}
