using AngleSharp.Dom;
using Bunit;
using Lumeo.SpreadsheetEngine;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>The context menu, inserting and deleting rows and columns, sorting, freezing panes, and resizing.</summary>
public class SpreadsheetStructureTests : SpreadsheetTestBase
{
    protected readonly BunitJSModuleInterop Structure;

    public SpreadsheetStructureTests()
    {
        Structure = Ctx.JSInterop.SetupModule("./_content/Lumeo.Spreadsheet/js/spreadsheet-structure.js");
        Structure.Mode = JSRuntimeMode.Loose;
    }

    private static List<Worksheet> Sales() => Book(
        Sheet("Sales",
            ("A1", "Item"), ("B1", "Qty"),
            ("A2", "pear"), ("B2", "3"),
            ("A3", "apple"), ("B3", "10"),
            ("A4", "fig"), ("B4", "1"),
            ("B6", "=SUM(B2:B4)")),
        Sheet("Totals", ("A1", "=Sales!B6"), ("A2", "=Sales!B3*2")));

    // ── driving the menu ─────────────────────────────────────────────────────────────────

    private static IReadOnlyList<IElement> MenuItems(IRenderedComponent<Lumeo.Spreadsheet> cut) =>
        cut.FindAll("[data-slot=context-menu-item]").ToList();

    private static async Task OpenMenu(IRenderedComponent<Lumeo.Spreadsheet> cut)
    {
        await Key(cut, "F10", shift: true);
        cut.WaitForAssertion(() => Assert.NotEmpty(MenuItems(cut)));
    }

    private static async Task Choose(IRenderedComponent<Lumeo.Spreadsheet> cut, string label)
    {
        await OpenMenu(cut);
        var item = MenuItems(cut).First(i => i.TextContent.Contains(label, StringComparison.Ordinal));
        await cut.InvokeAsync(() => item.Click());
    }

    private static string Sheet0(IRenderedComponent<Lumeo.Spreadsheet> cut, string address) => Raw(cut, address);

    // ── context menu ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Shift_F10_Opens_The_Menu_With_Every_Entry()
    {
        var cut = Render(Sales());
        await OpenMenu(cut);
        var labels = MenuItems(cut).Select(i => i.TextContent).ToList();
        foreach (var expected in new[]
        {
            "Cut", "Copy", "Paste", "Insert rows above", "Insert rows below", "Insert columns before", "Insert columns after",
            "Delete rows", "Delete columns", "Sort A to Z", "Sort Z to A", "Clear contents",
            "Widen column", "Narrow column", "Increase row height", "Decrease row height", "Fit column to contents", "Fit row to contents",
        })
            Assert.Contains(labels, l => l.Contains(expected, StringComparison.Ordinal));
        var menu = cut.Find("[data-slot=context-menu-content]");
        Assert.Equal("menu", menu.GetAttribute("role"));
        Assert.False(string.IsNullOrWhiteSpace(menu.GetAttribute("aria-label")));
        Assert.Contains("Ctrl+X", labels.First(l => l.StartsWith("Cut", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_Menu_Key_Opens_The_Menu_Too()
    {
        var cut = Render(Sales());
        await Key(cut, "ContextMenu");
        cut.WaitForAssertion(() => Assert.NotEmpty(MenuItems(cut)));
    }

    [Fact]
    public async Task A_Right_Click_Opens_The_Menu_Where_JS_Says()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.OpenContextMenuAtAsync(120, 80));
        cut.WaitForAssertion(() => Assert.NotEmpty(MenuItems(cut)));
        var style = cut.Find("[data-slot=context-menu-content]").GetAttribute("style")!;
        Assert.Contains("left: 120px", style);
        Assert.Contains("top: 80px", style);
    }

    [Fact]
    public async Task Pointer_Context_Selects_The_Cell_Under_The_Pointer_Before_The_Menu_Opens()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.PointerContextAsync(2, 1));
        await cut.InvokeAsync(() => cut.Instance.OpenContextMenuAtAsync(10, 10));
        Assert.Equal("B3", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task The_Menu_Is_Not_Offered_While_A_Cell_Is_Being_Edited()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await Key(cut, "F10", shift: true, editText: "x");
        Assert.Empty(MenuItems(cut));
    }

    [Fact]
    public async Task Other_Features_Entries_Are_In_The_Menu()
    {
        var cut = Render(Sales());
        var ran = false;
        cut.Instance.MenuItemSources.Add(() => new[] { new SpreadsheetMenuItem("Other feature entry", () => { ran = true; return Task.CompletedTask; }, null, false, "other", 700) });
        await Choose(cut, "Other feature entry");
        Assert.True(ran);
    }

    [Fact]
    public async Task Choosing_An_Entry_Closes_The_Menu()
    {
        var cut = Render(Sales());
        await Choose(cut, "Copy");
        cut.WaitForAssertion(() => Assert.Equal("closed", cut.Find("[data-slot=context-menu-content]").GetAttribute("data-state")));
    }

    [Fact]
    public async Task Under_ReadOnly_The_Menu_Offers_Copy_Only()
    {
        var cut = Render(Sales(), p => p.Add(s => s.ReadOnly, true));
        await OpenMenu(cut);
        var items = MenuItems(cut);
        Assert.Single(items);
        Assert.Contains("Copy", items[0].TextContent);
    }

    [Fact]
    public async Task Under_ReadOnly_No_Feature_Contributes_A_Menu_Entry_Or_An_Enabled_Toolbar_Control()
    {
        var cut = Render(Sales(), p => p.Add(s => s.ReadOnly, true));
        Assert.All(cut.Instance.MenuItemSources, src => Assert.All(src(), i => Assert.Contains(i.Label, new[] { "Copy" })));
        await cut.InvokeAsync(() => cut.Instance.RefreshAsync());
        foreach (var b in cut.FindAll("[role=toolbar] [data-group=panes] button, [role=toolbar] [data-group=insert] button"))
            Assert.True(b.HasAttribute("disabled"), b.OuterHtml);
    }

    [Fact]
    public async Task Copy_And_Cut_From_The_Menu_Use_The_Clipboard_Methods()
    {
        var cut = Render(Sales());
        await Select(cut, "A2:B2");
        await Choose(cut, "Copy");
        Assert.Equal("pear\t3", cut.Instance.ClipboardText);
        await Select(cut, "A3");
        await Choose(cut, "Cut");
        Assert.Equal("apple", cut.Instance.ClipboardText);
        Assert.Equal(2, Module.Invocations["writeClipboard"].Count);
    }

    [Fact]
    public async Task Paste_From_The_Menu_Reads_The_Clipboard_When_The_Browser_Allows_It()
    {
        var cut = Render(Sales());
        Structure.Setup<string?>("readClipboard").SetResult("kiwi");
        await Select(cut, "D1");
        await Choose(cut, "Paste");
        cut.WaitForAssertion(() => Assert.Equal("kiwi", Raw(cut, "D1")));
    }

    [Fact]
    public async Task Paste_From_The_Menu_Announces_A_Hint_When_The_Browser_Refuses()
    {
        var cut = Render(Sales());
        Structure.Setup<string?>("readClipboard").SetResult(null);
        await Select(cut, "D1");
        await Choose(cut, "Paste");
        cut.WaitForAssertion(() => Assert.Contains("Ctrl+V", cut.Find("[role=status]").TextContent));
        Assert.Equal("", Raw(cut, "D1"));
    }

    [Fact]
    public async Task Clear_Contents_From_The_Menu_Empties_The_Selection_And_Can_Be_Undone()
    {
        var cut = Render(Sales());
        await Select(cut, "A2:B2");
        await Choose(cut, "Clear contents");
        Assert.Equal("", Raw(cut, "A2"));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("pear", Raw(cut, "A2"));
    }

    [Fact]
    public async Task Menu_Entries_Insert_And_Delete_Rows_And_Columns_Around_The_Selection()
    {
        var cut = Render(Sales());
        await Select(cut, "A2:B3");
        await Choose(cut, "Insert rows above");
        Assert.Equal("pear", Raw(cut, "A4"));                // two rows inserted at row 2
        Assert.Equal("A2:B3", cut.Instance.SelectedRange);   // the new rows are selected

        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("pear", Raw(cut, "A2"));

        await Select(cut, "B2");
        await Choose(cut, "Insert columns before");
        Assert.Equal("3", Raw(cut, "C2"));
        await Choose(cut, "Delete columns");                 // deletes the selected (new) column B
        Assert.Equal("3", Raw(cut, "B2"));
    }

    [Fact]
    public async Task Whole_Column_Selection_Cannot_Insert_Rows()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.PointerDownAsync(-1, 0, false));
        await OpenMenu(cut);
        var rowItem = MenuItems(cut).First(i => i.TextContent.Contains("Insert rows above"));
        Assert.True(rowItem.HasAttribute("disabled"));
        var colItem = MenuItems(cut).First(i => i.TextContent.Contains("Insert columns before"));
        Assert.False(colItem.HasAttribute("disabled"));
    }

    // ── insert and delete ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Inserting_Rows_Moves_Cells_And_Formulas_On_Every_Sheet()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.InsertRowsAsync(1, 2));
        Assert.Equal("Item", Raw(cut, "A1"));
        Assert.Equal("", Raw(cut, "A2"));
        Assert.Equal("pear", Raw(cut, "A4"));
        Assert.Equal("=SUM(B4:B6)", Raw(cut, "B8"));
        Assert.Equal("=Sales!B8", Raw(cut, "A1", sheet: 1));
        Assert.Equal("=Sales!B5*2", Raw(cut, "A2", sheet: 1));
        Assert.Equal("14", cut.Instance.GetDisplayText("A1", 1));
        Assert.Contains("2 rows inserted", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task Inserting_And_Undoing_Rows_Is_Exact()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.InsertRowsAsync(1, 3));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("pear", Raw(cut, "A2"));
        Assert.Equal("=SUM(B2:B4)", Raw(cut, "B6"));
        Assert.Equal("=Sales!B6", Raw(cut, "A1", sheet: 1));
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        Assert.Equal("pear", Raw(cut, "A5"));
        Assert.Equal("=Sales!B9", Raw(cut, "A1", sheet: 1));
    }

    [Fact]
    public async Task Deleting_Rows_Turns_Lost_References_Into_REF_And_Undo_Brings_Them_Back()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.DeleteRowsAsync(2, 1));       // row 3: apple, 10
        Assert.Equal("fig", Raw(cut, "A3"));
        Assert.Equal("=SUM(B2:B3)", Raw(cut, "B5"));
        Assert.Equal("=#REF!*2", Raw(cut, "A2", sheet: 1));
        Assert.Equal("#REF!", cut.Instance.GetDisplayText("A2", 1));
        Assert.Contains("Row deleted", cut.Find("[role=status]").TextContent);

        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("apple", Raw(cut, "A3"));
        Assert.Equal("=Sales!B3*2", Raw(cut, "A2", sheet: 1));
        Assert.Equal("20", cut.Instance.GetDisplayText("A2", 1));
    }

    [Fact]
    public async Task Inserting_And_Deleting_Columns_Follow_The_Same_Rules()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.InsertColumnsAsync(1, 1));
        Assert.Equal("Qty", Raw(cut, "C1"));
        Assert.Equal("=SUM(C2:C4)", Raw(cut, "C6"));
        Assert.Equal("=Sales!C6", Raw(cut, "A1", sheet: 1));
        await cut.InvokeAsync(() => cut.Instance.DeleteColumnsAsync(2, 1));   // the Qty column
        Assert.Equal("#REF!", cut.Instance.GetDisplayText("A1", 1));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("Qty", Raw(cut, "C1"));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("Qty", Raw(cut, "B1"));
        Assert.Equal("=Sales!B6", Raw(cut, "A1", sheet: 1));
    }

    [Fact]
    public async Task The_Selection_Follows_An_Insert_Or_A_Delete_And_Comes_Back_On_Undo()
    {
        var cut = Render(Sales());
        await Select(cut, "B3");
        await cut.InvokeAsync(() => cut.Instance.InsertRowsAsync(2, 1));
        Assert.Equal("B3", cut.Instance.SelectedRange);          // the new row, in the same column
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("B3", cut.Instance.SelectedRange);

        await cut.InvokeAsync(() => cut.Instance.DeleteRowsAsync(2, 2));
        Assert.Equal("B3", cut.Instance.SelectedRange);          // the row that took the place of the first deleted one
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal("B3:B4", cut.Instance.SelectedRange);       // the rows that came back
    }

    [Fact]
    public async Task Frozen_Rows_Follow_An_Insert_Above_Them()
    {
        var s = Sales();
        s[0].FrozenRows = 2;
        var cut = Render(s);
        await cut.InvokeAsync(() => cut.Instance.InsertRowsAsync(0, 1));
        Assert.Equal(3, s[0].FrozenRows);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(2, s[0].FrozenRows);
    }

    [Fact]
    public async Task Insert_And_Delete_Report_The_Moved_Cells_Through_OnCellsChange()
    {
        var events = new List<SheetChangeEventArgs>();
        var cut = Render(Sales(), p => p.Add(s => s.OnCellsChanged, EventCallback.Factory.Create<SheetChangeEventArgs>(this, events.Add)));
        await cut.InvokeAsync(() => cut.Instance.InsertRowsAsync(2, 1));
        var change = Assert.Single(events);
        Assert.Equal(0, change.SheetIndex);
        Assert.Contains("A4", change.Addresses);
        Assert.Contains("A3", change.Addresses);        // where it was
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 0)]
    [InlineData(500, 1)]
    public async Task Out_Of_Range_Edits_Do_Nothing(int at, int count)
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.DeleteRowsAsync(at, count));
        await cut.InvokeAsync(() => cut.Instance.InsertColumnsAsync(at, count));
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    [Fact]
    public async Task A_Huge_Insert_Is_Refused_And_Announced()
    {
        var cut = Render(Sales(), p => { p.Add(s => s.Rows, 100_000); p.Add(s => s.Columns, 26); });
        await cut.InvokeAsync(() => cut.Instance.InsertRowsAsync(0, 50_000));
        Assert.Equal(0, cut.Instance.UndoDepth);
        Assert.Contains("too large", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task Insert_And_Delete_Do_Nothing_Under_ReadOnly()
    {
        var cut = Render(Sales(), p => p.Add(s => s.ReadOnly, true));
        await cut.InvokeAsync(() => cut.Instance.InsertRowsAsync(0, 1));
        await cut.InvokeAsync(() => cut.Instance.DeleteColumnsAsync(0, 1));
        await cut.InvokeAsync(() => cut.Instance.SortAsync());
        Assert.Equal("Item", Raw(cut, "A1"));
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    // ── sort ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task One_Selected_Cell_Sorts_The_Block_From_A1_And_Keeps_The_Heading_Row()
    {
        var cut = Render(Sales());
        await Select(cut, "A3");
        await cut.InvokeAsync(() => cut.Instance.SortAsync());
        Assert.Equal(new[] { "Item", "apple", "fig", "pear" }, new[] { "A1", "A2", "A3", "A4" }.Select(a => Raw(cut, a)));
        Assert.Equal(new[] { "Qty", "10", "1", "3" }, new[] { "B1", "B2", "B3", "B4" }.Select(a => Raw(cut, a)));
        Assert.Contains("A2:B4", cut.Find("[role=status]").TextContent);   // the heading row is not in what was sorted
    }

    [Fact]
    public async Task Sorting_By_A_Number_Column_Descending_Uses_The_Active_Column()
    {
        var cut = Render(Sales());
        await Select(cut, "B2");
        await cut.InvokeAsync(() => cut.Instance.SortAsync(descending: true));
        Assert.Equal(new[] { "apple", "pear", "fig" }, new[] { "A2", "A3", "A4" }.Select(a => Raw(cut, a)));
        Assert.Equal("Item", Raw(cut, "A1"));
    }

    [Fact]
    public async Task Without_A_Heading_Row_The_Whole_Block_Sorts()
    {
        var cut = Render(Book(Sheet("S", ("A1", "pear"), ("A2", "apple"), ("A3", "fig"))));
        await cut.InvokeAsync(() => cut.Instance.SortAsync());
        Assert.Equal(new[] { "apple", "fig", "pear" }, new[] { "A1", "A2", "A3" }.Select(a => Raw(cut, a)));
    }

    [Fact]
    public async Task A_Bold_Heading_Over_Text_Is_Kept_In_Place()
    {
        var s = Book(Sheet("S", ("A1", "Name"), ("A2", "zed"), ("A3", "amy")));
        s[0].Cells["A1"].Bold = true;
        var cut = Render(s);
        await cut.InvokeAsync(() => cut.Instance.SortAsync());
        Assert.Equal(new[] { "Name", "amy", "zed" }, new[] { "A1", "A2", "A3" }.Select(a => Raw(cut, a)));
    }

    [Fact]
    public async Task A_Selected_Range_Sorts_Only_Its_Rows_And_Columns_By_The_Active_Column()
    {
        var sheet = Sheet("S", ("A1", "x"), ("B1", "3"), ("C1", "c1"), ("A2", "y"), ("B2", "1"), ("C2", "c2"), ("A3", "z"), ("B3", "2"), ("C3", "c3"));
        var cut = Render(Book(sheet));
        await Select(cut, "A1:B3");
        await Select(cut, "B1:A3");                       // the active cell is B1
        await cut.InvokeAsync(() => cut.Instance.SortAsync());
        Assert.Equal(new[] { "y", "z", "x" }, new[] { "A1", "A2", "A3" }.Select(a => Raw(cut, a)));
        Assert.Equal(new[] { "c1", "c2", "c3" }, new[] { "C1", "C2", "C3" }.Select(a => Raw(cut, a)));   // outside the selection
    }

    [Fact]
    public async Task Empty_Cells_Sort_Last_Both_Ways_And_Numbers_Before_Text()
    {
        var cut = Render(Book(Sheet("S", ("A1", "b"), ("A2", "3"), ("A4", "a"), ("A5", "1"))));
        await Select(cut, "A1:A5");
        await cut.InvokeAsync(() => cut.Instance.SortAsync());
        Assert.Equal(new[] { "1", "3", "a", "b", "" }, new[] { "A1", "A2", "A3", "A4", "A5" }.Select(a => Raw(cut, a)));
        await cut.InvokeAsync(() => cut.Instance.SortAsync(descending: true));
        Assert.Equal(new[] { "b", "a", "3", "1", "" }, new[] { "A1", "A2", "A3", "A4", "A5" }.Select(a => Raw(cut, a)));
    }

    [Fact]
    public async Task Formulas_Move_With_Their_Rows_When_Sorting_And_Undo_Restores_Them()
    {
        var sheet = Sheet("S", ("A1", "3"), ("B1", "=A1*10"), ("A2", "1"), ("B2", "=A2*10"), ("A3", "2"), ("B3", "=A3*10"));
        var cut = Render(Book(sheet));
        await Select(cut, "A1:B3");
        await cut.InvokeAsync(() => cut.Instance.SortAsync());
        Assert.Equal(new[] { "1", "2", "3" }, new[] { "A1", "A2", "A3" }.Select(a => Raw(cut, a)));
        Assert.Equal(new[] { "=A1*10", "=A2*10", "=A3*10" }, new[] { "B1", "B2", "B3" }.Select(a => Raw(cut, a)));
        Assert.Equal("10", cut.Instance.GetDisplayText("B1"));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(new[] { "3", "1", "2" }, new[] { "A1", "A2", "A3" }.Select(a => Raw(cut, a)));
        Assert.Equal("=A1*10", Raw(cut, "B1"));
        Assert.Equal("30", cut.Instance.GetDisplayText("B1"));
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        Assert.Equal("1", Raw(cut, "A1"));
    }

    [Fact]
    public async Task Sort_Entries_Of_The_Menu_Sort()
    {
        var cut = Render(Sales());
        await Select(cut, "A2");
        await Choose(cut, "Sort Z to A");
        Assert.Equal(new[] { "pear", "fig", "apple" }, new[] { "A2", "A3", "A4" }.Select(a => Raw(cut, a)));
        await Choose(cut, "Sort A to Z");
        Assert.Equal(new[] { "apple", "fig", "pear" }, new[] { "A2", "A3", "A4" }.Select(a => Raw(cut, a)));
    }

    [Fact]
    public async Task Sorting_Nothing_Is_Announced()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.SortAsync());
        Assert.Contains("nothing to sort", cut.Find("[role=status]").TextContent);
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    // ── freeze panes ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task FreezePanes_Sets_The_Sheet_And_Undo_Puts_It_Back()
    {
        var s = Sales();
        var cut = Render(s);
        await cut.InvokeAsync(() => { cut.Instance.FreezePanes(2, 1); return Task.CompletedTask; });
        Assert.Equal(2, s[0].FrozenRows);
        Assert.Equal(1, s[0].FrozenColumns);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[role=gridcell].ss-fz")));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(0, s[0].FrozenRows);
        Assert.Equal(0, s[0].FrozenColumns);
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        Assert.Equal(2, s[0].FrozenRows);
    }

    [Fact]
    public async Task Frozen_Rows_And_Columns_Render_Sticky()
    {
        var s = Sales();
        var cut = Render(s);
        await cut.InvokeAsync(() => cut.Instance.FreezePanesAsync(1, 1));
        var header = cut.Find("[role=row][data-r='0']");
        Assert.Contains("position:sticky", header.GetAttribute("style"));
        Assert.Contains("z-index:5", header.GetAttribute("style"));       // above the row numbers (4) of the rows that scroll under it
        Assert.Contains("position:sticky", CellEl(cut, "A2")!.GetAttribute("style"));
    }

    [Fact]
    public async Task FreezePanes_Is_Clamped_And_Skips_A_Change_Of_Nothing()
    {
        var s = Sales();
        var cut = Render(s);
        await cut.InvokeAsync(() => cut.Instance.FreezePanesAsync(-4, 9999));
        Assert.Equal(0, s[0].FrozenRows);
        Assert.Equal(cut.Instance.ColCount - 1, s[0].FrozenColumns);
        var depth = cut.Instance.UndoDepth;
        await cut.InvokeAsync(() => cut.Instance.FreezePanesAsync(0, cut.Instance.ColCount - 1));
        Assert.Equal(depth, cut.Instance.UndoDepth);
    }

    [Fact]
    public async Task FreezePanes_Does_Nothing_Under_ReadOnly()
    {
        var s = Sales();
        var cut = Render(s, p => p.Add(s2 => s2.ReadOnly, true));
        await cut.InvokeAsync(() => cut.Instance.FreezePanesAsync(1, 1));
        Assert.Equal(0, s[0].FrozenRows);
    }

    [Fact]
    public async Task The_Freeze_Menu_Is_In_The_Toolbar_Items_And_Its_Entries_Freeze()
    {
        var s = Sales();
        var cut = Render(s);
        var item = Assert.Single(cut.Instance.ToolbarItems, i => i.Group == "panes");     // the table button is contributed too
        Assert.Equal("panes", item.Group);
        var host = Ctx.Render<SpreadsheetFreezeMenu>(p => p.Add(m => m.Owner, cut.Instance));
        var trigger = host.Find("button[aria-haspopup=menu]");
        Assert.Equal("menu", trigger.GetAttribute("aria-haspopup"));
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.False(string.IsNullOrWhiteSpace(host.Find("button").GetAttribute("aria-label")));

        await host.InvokeAsync(() => trigger.Click());
        host.WaitForAssertion(() => Assert.Equal("true", host.Find("button[aria-haspopup=menu]").GetAttribute("aria-expanded")));
        var labels = host.FindAll("[data-slot=dropdown-menu-item]").Select(i => i.TextContent.Trim()).ToList();
        Assert.Equal(new[] { "Freeze up to the active cell", "Freeze top row", "Freeze first column", "Unfreeze panes" }, labels);
        Assert.True(host.FindAll("[data-slot=dropdown-menu-item]")[3].HasAttribute("disabled"));     // nothing is frozen yet

        await host.InvokeAsync(() => host.FindAll("[data-slot=dropdown-menu-item]")[1].Click());
        Assert.Equal(1, s[0].FrozenRows);
        Assert.Equal(0, s[0].FrozenColumns);
    }

    [Fact]
    public async Task Freeze_Up_To_The_Active_Cell_Uses_The_Rows_Above_And_Columns_Before()
    {
        var s = Sales();
        var cut = Render(s);
        await Select(cut, "C4");
        var host = Ctx.Render<SpreadsheetFreezeMenu>(p => p.Add(m => m.Owner, cut.Instance));
        await host.InvokeAsync(() => host.Find("button[aria-haspopup=menu]").Click());
        await host.InvokeAsync(() => host.FindAll("[data-slot=dropdown-menu-item]")[0].Click());
        Assert.Equal(3, s[0].FrozenRows);
        Assert.Equal(2, s[0].FrozenColumns);
    }

    [Fact]
    public async Task Scrolling_A_Cell_Into_View_Makes_Room_For_The_Frozen_Area()
    {
        var s = Sales();
        s[0].FrozenRows = 3;                                   // 72 px that stay in view
        var cut = Render(s, p => p.Add(x => x.Rows, 200));
        await cut.InvokeAsync(() => cut.Instance.Viewport(0, 0, 600, 240, false));
        await Select(cut, "A60");
        await Select(cut, "A5");                               // row 5 starts at 96 px: flush with the top it would sit under the frozen rows
        var top = Convert.ToInt32(Module.Invocations["scrollTo"].Last().Arguments[1]);
        Assert.Equal(96 - 72, top);
    }

    // ── resize ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SetColumnWidth_Is_Clamped_To_24_And_1000_And_Is_One_Undo_Step()
    {
        var s = Sales();
        var cut = Render(s);
        Assert.True(await cut.InvokeAsync(() => cut.Instance.SetColumnWidth("B", 5)));
        cut.WaitForState(() => s[0].ColumnWidths.ContainsKey("B"));
        Assert.Equal(24, s[0].ColumnWidths["B"]);
        await cut.InvokeAsync(() => cut.Instance.SetColumnWidth("b", 5000));
        Assert.Equal(1000, s[0].ColumnWidths["B"]);
        Assert.Equal(1000, cut.Instance.ColAxis.Size(1));
        Assert.Contains("width:1000px", CellEl(cut, "B2")!.GetAttribute("style"));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(24, s[0].ColumnWidths["B"]);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.False(s[0].ColumnWidths.ContainsKey("B"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("A1")]
    [InlineData("ZZZZ")]
    public async Task SetColumnWidth_Refuses_A_Bad_Column(string column)
    {
        var cut = Render(Sales());
        Assert.False(await cut.InvokeAsync(() => cut.Instance.SetColumnWidth(column, 100)));
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    [Fact]
    public async Task SetRowHeight_Is_Clamped_To_16_And_400_And_Takes_A_One_Based_Row()
    {
        var s = Sales();
        var cut = Render(s);
        Assert.True(await cut.InvokeAsync(() => cut.Instance.SetRowHeight(3, 2)));
        Assert.Equal(16, s[0].RowHeights[3]);
        await cut.InvokeAsync(() => cut.Instance.SetRowHeight(3, 9999));
        Assert.Equal(400, s[0].RowHeights[3]);
        Assert.Contains("height:400px", cut.Find("[role=row][data-r='2']").GetAttribute("style"));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.SetRowHeight(0, 30)));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.SetRowHeight(cut.Instance.RowCount + 1, 30)));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(16, s[0].RowHeights[3]);
    }

    [Fact]
    public async Task Resizing_Does_Nothing_Under_ReadOnly()
    {
        var s = Sales();
        var cut = Render(s, p => p.Add(x => x.ReadOnly, true));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.SetColumnWidth("B", 200)));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.SetRowHeight(2, 60)));
        await cut.InvokeAsync(() => { cut.Instance.ResizeColumn(1, 200); cut.Instance.ResizeRow(1, 60); return Task.CompletedTask; });
        Assert.Empty(s[0].ColumnWidths);
        Assert.Empty(s[0].RowHeights);
        Assert.Empty(cut.FindAll(".ss-rsz"));
    }

    [Fact]
    public async Task A_Drag_Reported_By_JS_Is_One_Undo_Step()
    {
        var s = Sales();
        var cut = Render(s);
        await cut.InvokeAsync(() => { cut.Instance.ResizeColumn(0, 180); return Task.CompletedTask; });
        cut.WaitForState(() => s[0].ColumnWidths.ContainsKey("A"));
        Assert.Equal(180, s[0].ColumnWidths["A"]);
        await cut.InvokeAsync(() => { cut.Instance.ResizeRow(2, 50); return Task.CompletedTask; });
        cut.WaitForState(() => s[0].RowHeights.ContainsKey(3));
        Assert.Equal(50, s[0].RowHeights[3]);
        Assert.Equal(2, cut.Instance.UndoDepth);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Empty(s[0].RowHeights);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Empty(s[0].ColumnWidths);
    }

    [Fact]
    public async Task Dragging_One_Of_Several_Selected_Columns_Resizes_Them_All_As_One_Step()
    {
        var s = Sales();
        var cut = Render(s);
        await cut.InvokeAsync(() => cut.Instance.PointerDownAsync(-1, 0, false));
        await cut.InvokeAsync(() => cut.Instance.PointerExtendAsync(-1, 2));
        await cut.InvokeAsync(() => { cut.Instance.ResizeColumn(1, 150); return Task.CompletedTask; });
        cut.WaitForState(() => s[0].ColumnWidths.Count == 3);
        Assert.Equal(new[] { 150, 150, 150 }, new[] { "A", "B", "C" }.Select(c => s[0].ColumnWidths[c]));
        Assert.Equal(1, cut.Instance.UndoDepth);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Empty(s[0].ColumnWidths);
    }

    [Fact]
    public void Handles_Are_Rendered_On_The_Column_Headings_And_Row_Numbers()
    {
        var cut = Render(Sales());
        var colHandle = cut.Find("[role=columnheader][data-c='1'] .ss-rsz-c");
        Assert.Equal("true", colHandle.GetAttribute("aria-hidden"));
        Assert.NotNull(cut.Find("[role=row][data-r='0'] [role=rowheader] .ss-rsz-r"));
    }

    [Fact]
    public async Task Widen_And_Narrow_Step_The_Selected_Columns_And_Rows()
    {
        var s = Sales();
        var cut = Render(s);
        await Select(cut, "B2:C2");
        await Choose(cut, "Widen column");
        Assert.Equal(new[] { 124, 124 }, new[] { "B", "C" }.Select(c => s[0].ColumnWidths[c]));
        await Choose(cut, "Narrow column");
        await Choose(cut, "Narrow column");
        Assert.Equal(84, s[0].ColumnWidths["B"]);

        await Choose(cut, "Increase row height");
        Assert.Equal(32, s[0].RowHeights[2]);
        await Choose(cut, "Decrease row height");
        await Choose(cut, "Decrease row height");
        Assert.Equal(16, s[0].RowHeights[2]);
    }

    [Fact]
    public async Task Fit_Column_Uses_The_Width_JS_Measured()
    {
        var s = Sales();
        var cut = Render(s);
        Structure.Setup<double[]?>("measure", _ => true).SetResult(new[] { 61.2 });
        await Select(cut, "A2");
        await Choose(cut, "Fit column to contents");
        Assert.Equal(78, s[0].ColumnWidths["A"]);                 // 62 + 16 of padding
        var call = Structure.Invocations["measure"].Single();
        Assert.Single((System.Collections.IEnumerable)call.Arguments[1]!);
    }

    [Fact]
    public async Task Fit_Column_Falls_Back_To_An_Estimate_When_The_Browser_Cannot_Measure()
    {
        var s = Sales();
        var cut = Render(s);
        await Select(cut, "A2");
        await cut.InvokeAsync(() => cut.Instance.FitColumnsAsync(new List<int> { 0 }));
        // "Item", "pear", "apple", "fig": the longest has 5 characters, 7 px each, plus the padding
        Assert.Equal(35 + 16, s[0].ColumnWidths["A"]);
    }

    [Fact]
    public async Task Fitting_An_Empty_Column_Goes_Back_To_The_Default_Width()
    {
        var s = Sales();
        s[0].ColumnWidths["F"] = 300;
        var cut = Render(s);
        await cut.InvokeAsync(() => cut.Instance.FitColumnsAsync(new List<int> { 5 }));
        Assert.False(s[0].ColumnWidths.ContainsKey("F"));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(300, s[0].ColumnWidths["F"]);
    }

    [Fact]
    public async Task Fit_Row_Follows_The_Largest_Font_And_Resets_Otherwise()
    {
        var s = Sales();
        s[0].Cells["A2"].FontSize = 24;               // 32 px
        var cut = Render(s);
        await cut.InvokeAsync(() => cut.Instance.FitRowsAsync(new List<int> { 1, 2 }));
        Assert.Equal((int)Math.Ceiling(32 * 1.35) + 6, s[0].RowHeights[2]);
        Assert.False(s[0].RowHeights.ContainsKey(3));
        Assert.Contains("fitted", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task The_Double_Click_On_A_Handle_Reaches_The_Fit()
    {
        var s = Sales();
        var cut = Render(s);
        var bridge = new SpreadsheetStructureBridge(cut.Instance);
        await cut.InvokeAsync(() => bridge.FitColumn(0));
        Assert.True(s[0].ColumnWidths.ContainsKey("A"));
        await cut.InvokeAsync(() => bridge.FitRow(0));
        await cut.InvokeAsync(() => bridge.ContextMenuAt(30, 30));
        cut.WaitForAssertion(() => Assert.NotEmpty(MenuItems(cut)));
    }

    [Fact]
    public async Task The_Structure_Module_Is_Attached_To_The_Grid()
    {
        var cut = Render(Sales());
        await cut.InvokeAsync(() => cut.Instance.RefreshAsync());
        cut.WaitForAssertion(() => Assert.Single(Structure.Invocations["attach"]));
    }

    [Fact]
    public async Task A_Module_That_Cannot_Load_Only_Switches_The_Features_Off()
    {
        var cut = Render(Sales());
        // simulate a missing module: the calls swallow the failure and report nothing
        var broken = new SpreadsheetStructureInterop(new ThrowingJs());
        Assert.Null(await broken.ReadClipboardAsync());
        Assert.Null(await broken.ActiveCellAnchorAsync(default));
        Assert.Null(await broken.MeasureAsync(default, new object()));
        await Select(cut, "A1");
        Assert.Equal("A1", cut.Instance.ActiveCell);
    }

    private sealed class ThrowingJs : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new InvalidOperationException("no js");
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException("no js");
    }
}
