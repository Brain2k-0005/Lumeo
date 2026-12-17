using AngleSharp.Dom;
using Bunit;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>Tables and filters on the Spreadsheet: inserting, removing, drawing, filtering, sorting, and what happens to hidden rows.</summary>
public class SpreadsheetTableTests : SpreadsheetTestBase
{
    // heading in row 1; five data rows (rows 2..6)
    private static Worksheet Data(bool table = true)
    {
        var s = Sheet("Data",
            ("A1", "Name"), ("B1", "Qty"),
            ("A2", "Apple"), ("B2", "5"),
            ("A3", "banana"), ("B3", "120"),
            ("A4", "Cherry"), ("B4", "30"),
            ("A5", "Apple"), ("B5", "250"),
            ("A6", "Date"), ("B6", "70"));
        if (table) s.Tables.Add(new SheetTable { Range = "A1:B6" });
        return s;
    }

    private static bool RowShown(IRenderedComponent<Lumeo.Spreadsheet> cut, int row1Based) =>
        cut.FindAll($"[role=row][data-r='{row1Based - 1}']").Count > 0;

    private static IReadOnlyList<int> ShownRows(IRenderedComponent<Lumeo.Spreadsheet> cut) =>
        Enumerable.Range(1, 6).Where(r => RowShown(cut, r)).ToList();

    private static IElement FilterButton(IRenderedComponent<Lumeo.Spreadsheet> cut, string address) =>
        CellEl(cut, address)!.QuerySelector("[data-slot=spreadsheet-table-filter-button]")!;

    private static void OpenFilter(IRenderedComponent<Lumeo.Spreadsheet> cut, string heading) => FilterButton(cut, heading).Click();

    private static IElement Popup(IRenderedComponent<Lumeo.Spreadsheet> cut) => cut.Find("[data-slot=spreadsheet-table-filter]");

    private static Task Apply(IRenderedComponent<Lumeo.Spreadsheet> cut, int offset, ColumnFilter? condition, params string[]? keep) =>
        cut.InvokeAsync(() => cut.Instance.ApplyTableFilterAsync(cut.Instance.Sheets[0].Tables[0], offset, condition, keep is { Length: 0 } ? null : keep));

    // ── drawing ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_Table_Has_A_Styled_Heading_Banded_Rows_And_A_Filter_Button_On_Every_Heading()
    {
        var cut = Render(Book(Data()));
        Assert.Contains("ss-thead", CellEl(cut, "A1")!.ClassName);
        Assert.Contains("ss-thead", CellEl(cut, "B1")!.ClassName);
        Assert.DoesNotContain("ss-tband", CellEl(cut, "A2")!.ClassName);   // the first data row is plain
        Assert.Contains("ss-tband", CellEl(cut, "A3")!.ClassName);          // the second is banded
        Assert.DoesNotContain("ss-tband", CellEl(cut, "A4")!.ClassName);
        Assert.Contains("ss-tcell", CellEl(cut, "B5")!.ClassName);
        Assert.DoesNotContain("ss-t", (CellEl(cut, "C1")!.ClassName ?? "").Replace("ss-cell", ""), StringComparison.Ordinal);   // outside the table
        Assert.Equal(2, cut.FindAll("[data-slot=spreadsheet-table-filter-button]").Count);
        Assert.Equal("Filter Name", FilterButton(cut, "A1").GetAttribute("aria-label"));
        Assert.Equal("-1", FilterButton(cut, "A1").GetAttribute("tabindex"));   // the grid is the one Tab stop
    }

    [Fact]
    public async Task A_Filtered_Column_Shows_A_Filled_Funnel_And_Says_So_In_Its_Name()
    {
        var cut = Render(Book(Data()));
        Assert.Null(FilterButton(cut, "B1").GetAttribute("data-filtered"));
        Assert.Equal("none", FilterButton(cut, "B1").QuerySelector("svg")!.GetAttribute("fill"));
        await Apply(cut, 1, new ColumnFilter { Operator = FilterOperator.GreaterThan, Value = "50" });
        var b1 = FilterButton(cut, "B1");
        Assert.Equal("true", b1.GetAttribute("data-filtered"));
        Assert.Contains("filtered", b1.GetAttribute("aria-label"));
        Assert.Equal("currentColor", b1.QuerySelector("svg")!.GetAttribute("fill"));
        Assert.Contains("ss-tfbtn-on", b1.ClassName);
        Assert.DoesNotContain("filtered", FilterButton(cut, "A1").GetAttribute("aria-label") ?? "");   // the other column is not
    }

    [Fact]
    public async Task Banding_Follows_The_Visible_Rows()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple", "Date");   // rows 2, 5, 6 stay
        Assert.Equal(new[] { 1, 2, 5, 6 }, ShownRows(cut));
        Assert.DoesNotContain("ss-tband", CellEl(cut, "A2")!.ClassName);
        Assert.Contains("ss-tband", CellEl(cut, "A5")!.ClassName);
        Assert.DoesNotContain("ss-tband", CellEl(cut, "A6")!.ClassName);
    }

    // ── insert table ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AddTableAsync_Makes_A_Table_Of_The_Range_And_Selects_It()
    {
        var cut = Render(Book(Data(table: false)));
        var table = await cut.InvokeAsync(() => cut.Instance.AddTableAsync("A1:B6"));
        Assert.NotNull(table);
        Assert.Equal("A1:B6", table!.Range);
        Assert.Same(table, cut.Instance.Sheets[0].Tables.Single());
        Assert.Equal("A1:B6", cut.Instance.SelectedRange);
        Assert.Contains("ss-thead", CellEl(cut, "A1")!.ClassName);
        Assert.Contains("Table A1:B6", cut.Instance.LastAnnouncement);
    }

    [Fact]
    public async Task AddTableAsync_Fills_Blank_Headings_And_Is_One_Undo_Step()
    {
        var sheet = Sheet("S", ("A2", "x"), ("B2", "y"));
        var cut = Render(Book(sheet));
        var depth = cut.Instance.UndoDepth;
        await cut.InvokeAsync(() => cut.Instance.AddTableAsync("A1:B2"));
        Assert.Equal("Column1", Raw(cut, "A1"));
        Assert.Equal("Column2", Raw(cut, "B1"));
        Assert.Equal(depth + 1, cut.Instance.UndoDepth);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Empty(sheet.Tables);
        Assert.False(sheet.Cells.ContainsKey("A1"));
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        Assert.Single(sheet.Tables);
        Assert.Equal("Column1", Raw(cut, "A1"));
    }

    [Fact]
    public async Task AddTableAsync_Without_Headers_Inserts_A_Row_Above_And_Formulas_Follow()
    {
        var sheet = Sheet("S", ("A1", "1"), ("A2", "2"), ("B1", "3"), ("B2", "4"), ("D5", "=SUM(A1:B2)"));
        var cut = Render(Book(sheet));
        var table = await cut.InvokeAsync(() => cut.Instance.AddTableAsync("A1:B2", hasHeaders: false));
        Assert.Equal("A1:B3", table!.Range);
        Assert.Equal("Column1", Raw(cut, "A1"));
        Assert.Equal("Column2", Raw(cut, "B1"));
        Assert.Equal("1", Raw(cut, "A2"));          // the data moved down
        Assert.Equal("4", Raw(cut, "B3"));
        Assert.Equal("=SUM(A2:B3)", Raw(cut, "D6")); // and the formula followed it
        Assert.Equal("10", Text(cut, "D6"));
        Assert.Contains("ss-thead", CellEl(cut, "A1")!.ClassName);
    }

    [Fact]
    public async Task Undoing_A_Headerless_Table_Puts_Everything_Back_In_One_Step()
    {
        var sheet = Sheet("S", ("A1", "1"), ("A2", "2"), ("D5", "=SUM(A1:A2)"));
        var cut = Render(Book(sheet));
        var depth = cut.Instance.UndoDepth;
        await cut.InvokeAsync(() => cut.Instance.AddTableAsync("A1:A2", hasHeaders: false));
        Assert.Equal(depth + 1, cut.Instance.UndoDepth);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Empty(sheet.Tables);
        Assert.Equal("1", Raw(cut, "A1"));
        Assert.Equal("2", Raw(cut, "A2"));
        Assert.Equal("=SUM(A1:A2)", Raw(cut, "D5"));
        Assert.Equal("3", Text(cut, "D5"));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("")]
    [InlineData("A1:A999")]       // beyond the 100 rows shown
    [InlineData("A1:ZZ3")]        // beyond the 26 columns shown
    public async Task AddTableAsync_Returns_Null_For_An_Invalid_Range(string range)
    {
        var cut = Render(Book(Data(table: false)));
        Assert.Null(await cut.InvokeAsync(() => cut.Instance.AddTableAsync(range)));
        Assert.Empty(cut.Instance.Sheets[0].Tables);
    }

    [Fact]
    public async Task AddTableAsync_Returns_Null_When_The_Range_Overlaps_Another_Table()
    {
        var cut = Render(Book(Data()));
        Assert.Null(await cut.InvokeAsync(() => cut.Instance.AddTableAsync("B4:C8")));
        Assert.Null(await cut.InvokeAsync(() => cut.Instance.AddTableAsync("A1:B6")));
        Assert.NotNull(await cut.InvokeAsync(() => cut.Instance.AddTableAsync("D1:E4")));   // beside it is fine
        Assert.Equal(2, cut.Instance.Sheets[0].Tables.Count);
    }

    // ── the dialog ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_Insert_Table_Dialog_Shows_The_Range_And_Starts_On_The_Safe_Choice()
    {
        var cut = Render(Book(Data(table: false)));
        await Select(cut, "A1:B6");
        await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
        var dialog = cut.Find("[role=alertdialog]");
        Assert.Equal("true", dialog.GetAttribute("aria-modal"));
        Assert.Equal("Insert table", cut.Find("#" + dialog.GetAttribute("aria-labelledby")).TextContent);
        Assert.Contains("A1:B6", dialog.TextContent);
        Assert.Equal("Cancel", dialog.QuerySelector("[data-autofocus]")!.TextContent.Trim());
        var checkbox = dialog.QuerySelector("[role=checkbox]")!;
        Assert.Equal("true", checkbox.GetAttribute("aria-checked"));
        Assert.Contains("My table has headers", dialog.TextContent);
        Module.VerifyInvoke("openDialog");
    }

    [Fact]
    public async Task Cancel_And_Escape_Leave_The_Sheet_Alone_And_Insert_Makes_The_Table()
    {
        var cut = Render(Book(Data(table: false)));
        await Select(cut, "A1:B6");
        await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
        cut.Find("[data-autofocus]").Click();
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
        await cut.InvokeAsync(() => cut.Instance.CloseDialogAsync());   // Escape
        Assert.Empty(cut.Instance.Sheets[0].Tables);

        await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
        cut.Find(".ss-dialog-primary").Click();
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        Assert.Equal("A1:B6", cut.Instance.Sheets[0].Tables.Single().Range);
    }

    [Fact]
    public async Task Clearing_My_Table_Has_Headers_Inserts_A_Heading_Row_As_One_Undo_Step()
    {
        var cut = Render(Book(Data(table: false)));
        await Select(cut, "A1:B6");
        await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
        cut.Find("[role=alertdialog] [role=checkbox]").Click();
        var depth = cut.Instance.UndoDepth;
        cut.Find(".ss-dialog-primary").Click();
        var table = cut.Instance.Sheets[0].Tables.Single();
        Assert.Equal("A1:B7", table.Range);
        Assert.Equal("Column1", Raw(cut, "A1"));
        Assert.Equal("Name", Raw(cut, "A2"));
        Assert.Equal(depth + 1, cut.Instance.UndoDepth);
    }

    [Fact]
    public async Task A_Single_Selected_Cell_Takes_The_Block_Of_Data_Around_It()
    {
        var cut = Render(Book(Data(table: false)));
        await Select(cut, "B3");
        await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
        Assert.Contains("A1:B6", cut.Find("[role=alertdialog]").TextContent);
    }

    [Fact]
    public async Task Insert_Table_Refuses_An_Empty_Cell_And_An_Overlap_And_Says_So()
    {
        var cut = Render(Book(Data()));
        await Select(cut, "H20");
        await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        Assert.Contains("Select the cells", cut.Instance.LastAnnouncement);

        await Select(cut, "A3:C8");
        await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        Assert.Contains("overlaps", cut.Instance.LastAnnouncement);
    }

    [Fact]
    public void The_Table_Is_Offered_On_The_Toolbar_And_In_The_Menu()
    {
        var cut = Render(Book(Data(table: false)));
        Assert.Contains(cut.Instance.ToolbarItems, i => i.Group == "insert");
        var items = cut.Instance.CollectMenuItems();
        Assert.Contains(items, i => i.Label == "Insert table" && !i.Disabled);
        Assert.DoesNotContain(items, i => i.Label == "Remove table");
    }

    [Fact]
    public async Task The_Toolbar_Button_Opens_The_Dialog_And_Is_Disabled_When_ReadOnly()
    {
        var cut = Render(Book(Data(table: false)));
        await Select(cut, "A1:B6");
        var host = Ctx.Render(cut.Instance.ToolbarItems.First(i => i.Group == "insert").Content);
        var button = host.Find("button");
        Assert.Equal("Insert table", button.GetAttribute("aria-label"));
        button.Click();
        Assert.NotEmpty(cut.FindAll("[role=alertdialog]"));

        var ro = Render(Book(Data(table: false)), p => p.Add(s => s.ReadOnly, true));
        var roHost = Ctx.Render(ro.Instance.ToolbarItems.First(i => i.Group == "insert").Content);
        Assert.True(roHost.Find("button").HasAttribute("disabled"));
        Assert.DoesNotContain(ro.Instance.CollectMenuItems(), i => i.Label == "Insert table");     // read only: the menu offers Copy only
    }

    // ── removing ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task RemoveTable_Shows_Every_Hidden_Row_Again_And_Can_Be_Undone_With_Its_Filters()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple");
        Assert.Equal(new[] { 1, 2, 5 }, ShownRows(cut));
        var table = cut.Instance.Sheets[0].Tables[0];

        Assert.True(await cut.InvokeAsync(() => cut.Instance.RemoveTable(table)));
        Assert.Empty(cut.Instance.Sheets[0].Tables);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, ShownRows(cut));
        Assert.DoesNotContain("ss-thead", CellEl(cut, "A1")!.ClassName);
        Assert.Empty(cut.FindAll("[data-slot=spreadsheet-table-filter-button]"));
        Assert.Equal("Apple", Raw(cut, "A2"));   // the cells stay

        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Same(table, cut.Instance.Sheets[0].Tables.Single());
        Assert.Equal(new[] { 1, 2, 5 }, ShownRows(cut));
    }

    [Fact]
    public async Task RemoveTable_Refuses_A_Table_That_Is_Not_On_The_Sheet_Shown_And_Under_ReadOnly()
    {
        var cut = Render(Book(Data()));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.RemoveTable(new SheetTable { Range = "A1:B2" })));
        var ro = Render(Book(Data()), p => p.Add(s => s.ReadOnly, true));
        Assert.False(await ro.InvokeAsync(() => ro.Instance.RemoveTable(ro.Instance.Sheets[0].Tables[0])));
        Assert.Single(ro.Instance.Sheets[0].Tables);
    }

    [Fact]
    public async Task The_Menu_Offers_Remove_Table_And_Clear_Filters_Inside_A_Table()
    {
        var cut = Render(Book(Data()));
        await Select(cut, "A3");
        Assert.Contains(cut.Instance.CollectMenuItems(), i => i.Label == "Remove table");
        Assert.DoesNotContain(cut.Instance.CollectMenuItems(), i => i.Label == "Clear filters");
        await Apply(cut, 0, null, "Apple");
        await Select(cut, "A2");
        var clear = cut.Instance.CollectMenuItems().First(i => i.Label == "Clear filters");
        await cut.InvokeAsync(clear.Invoke);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, ShownRows(cut));
        Assert.False(cut.Instance.Sheets[0].Tables[0].Filters.Any());
    }

    // ── filtering ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_Value_Filter_Hides_Rows_Announces_The_Count_And_Undo_And_Redo_Move_It()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple", "Cherry");
        Assert.Equal(new[] { 1, 2, 4, 5 }, ShownRows(cut));
        Assert.Equal("3 of 5 rows shown", cut.Instance.LastAnnouncement);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, ShownRows(cut));
        Assert.Empty(cut.Instance.Sheets[0].Tables[0].Filters);
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        Assert.Equal(new[] { 1, 2, 4, 5 }, ShownRows(cut));
    }

    [Fact]
    public async Task A_Condition_Filter_Compares_Numbers_As_Numbers()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 1, new ColumnFilter { Operator = FilterOperator.GreaterThan, Value = "100" });
        Assert.Equal(new[] { 1, 3, 5 }, ShownRows(cut));   // 120 and 250
        Assert.Equal("2 of 5 rows shown", cut.Instance.LastAnnouncement);
    }

    [Fact]
    public async Task A_Condition_And_A_Value_List_Apply_Together_And_Across_Columns()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 1, new ColumnFilter { Operator = FilterOperator.GreaterThan, Value = "10" }, "30", "120", "250");
        Assert.Equal(new[] { 1, 3, 4, 5 }, ShownRows(cut));
        await cut.InvokeAsync(() => cut.Instance.ApplyTableFilterAsync(cut.Instance.Sheets[0].Tables[0], 0, new ColumnFilter { Operator = FilterOperator.StartsWith, Value = "a" }, null));
        Assert.Equal(new[] { 1, 5 }, ShownRows(cut));   // only the 250 Apple row passes both columns
    }

    [Fact]
    public async Task Clearing_A_Filter_Shows_The_Rows_And_Is_Undoable()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple");
        await Apply(cut, 0, null, null!);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, ShownRows(cut));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(new[] { 1, 2, 5 }, ShownRows(cut));
    }

    [Fact]
    public async Task Filters_Set_In_The_Model_Are_Honoured_On_The_First_Render()
    {
        var sheet = Data();
        sheet.Tables[0].Filters[0] = new HashSet<string> { "Cherry" };
        var cut = Render(Book(sheet));
        Assert.Equal(new[] { 1, 4 }, ShownRows(cut));
        Assert.Equal("true", FilterButton(cut, "A1").GetAttribute("data-filtered"));
        await Task.CompletedTask;
    }

    // ── the popover ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_Filter_Button_Opens_A_Popover_With_Sort_Conditions_And_Values()
    {
        var cut = Render(Book(Data()));
        OpenFilter(cut, "A1");
        var popup = Popup(cut);
        Assert.Contains("Sort A to Z", popup.TextContent);
        Assert.Contains("Sort Z to A", popup.TextContent);
        Assert.NotNull(popup.QuerySelector("[data-slot=column-filter-editor]"));
        var values = popup.QuerySelectorAll(".ss-tf-values [role=checkbox]");
        Assert.Equal(new[] { "Apple (2)", "banana", "Cherry", "Date" }, popup.QuerySelectorAll(".ss-tf-values label").Select(l => l.TextContent.Trim()).ToArray());
        Assert.All(values, v => Assert.Equal("true", v.GetAttribute("aria-checked")));
        Assert.Equal("true", FilterButton(cut, "A1").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void The_Popover_Is_Marked_So_The_Grid_Ignores_Presses_Inside_It()
    {
        var cut = Render(Book(Data()));
        OpenFilter(cut, "A1");
        Assert.NotNull(Popup(cut).Closest("[data-ss-popup]"));
        Assert.NotNull(FilterButton(cut, "A1").Closest("[data-ss-popup]"));
    }

    [Fact]
    public void Unchecking_Values_And_Pressing_Apply_Filters_By_Those_Values()
    {
        var cut = Render(Book(Data()));
        OpenFilter(cut, "A1");
        var boxes = Popup(cut).QuerySelectorAll(".ss-tf-values [role=checkbox]").ToList();   // Apple, banana, Cherry, Date
        boxes[1].Click();   // banana
        boxes[3].Click();   // Date
        Popup(cut).QuerySelectorAll(".ss-tf-actions button")[1].Click();   // Apply
        Assert.Equal(new[] { 1, 2, 4, 5 }, ShownRows(cut));
        Assert.Empty(cut.FindAll("[data-slot=spreadsheet-table-filter]"));   // the popover closed
        Assert.Equal("3 of 5 rows shown", cut.Instance.LastAnnouncement);
    }

    [Fact]
    public void Select_All_Unchecks_And_Checks_Every_Value()
    {
        var cut = Render(Book(Data()));
        OpenFilter(cut, "A1");
        var all = Popup(cut).QuerySelector(".ss-tf-section [role=checkbox]")!;   // the first checkbox of the values part
        all.Click();
        Assert.All(Popup(cut).QuerySelectorAll(".ss-tf-values [role=checkbox]"), v => Assert.Equal("false", v.GetAttribute("aria-checked")));
        Popup(cut).QuerySelector(".ss-tf-section [role=checkbox]")!.Click();
        Assert.All(Popup(cut).QuerySelectorAll(".ss-tf-values [role=checkbox]"), v => Assert.Equal("true", v.GetAttribute("aria-checked")));
    }

    [Fact]
    public void Keeping_Every_Value_Checked_Applies_No_Value_Filter()
    {
        var cut = Render(Book(Data()));
        OpenFilter(cut, "A1");
        Popup(cut).QuerySelectorAll(".ss-tf-actions button")[1].Click();
        Assert.Empty(cut.Instance.Sheets[0].Tables[0].Filters);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, ShownRows(cut));
    }

    [Fact]
    public void A_Condition_Typed_In_The_Popover_Filters_And_Numeric_Columns_Offer_Number_Comparisons()
    {
        var cut = Render(Book(Data()));
        OpenFilter(cut, "B1");
        var popup = Popup(cut);
        // the default comparison of a column of numbers is "equals"; type 30
        Assert.Contains("equals", popup.QuerySelector("[data-slot=column-filter-editor] button, [data-slot=column-filter-editor] [role=combobox]")!.TextContent, StringComparison.OrdinalIgnoreCase);
        popup.QuerySelector("input[aria-label]")!.Input("30");
        popup.QuerySelectorAll(".ss-tf-actions button")[1].Click();
        Assert.Equal(new[] { 1, 4 }, ShownRows(cut));
        var condition = cut.Instance.Sheets[0].Tables[0].Conditions[1];
        Assert.Equal(FilterOperator.Equals, condition.Operator);
        Assert.Equal("30", condition.Value);
        Assert.Equal("true", FilterButton(cut, "B1").GetAttribute("data-filtered"));
    }

    [Fact]
    public void The_Popover_Starts_From_The_Filter_Already_Applied()
    {
        var sheet = Data();
        sheet.Tables[0].Filters[0] = new HashSet<string> { "Apple" };
        sheet.Tables[0].Conditions[1] = new ColumnFilter { Operator = FilterOperator.GreaterThan, Value = "10" };
        var cut = Render(Book(sheet));
        OpenFilter(cut, "A1");
        var checks = Popup(cut).QuerySelectorAll(".ss-tf-values [role=checkbox]").Select(c => c.GetAttribute("aria-checked")).ToArray();
        Assert.Equal(new[] { "true", "false", "false", "false" }, checks);
        Popup(cut).Closest("[data-ss-popup]");   // still one popover
        cut.Instance.SetTableFilterOpen(sheet.Tables[0], 0, false);
    }

    [Fact]
    public void FilterOperators_ShowFilterConditions_And_ShowFilterValues_Shape_The_Popover()
    {
        var onlyValues = Render(Book(Data()), p => p.Add(s => s.ShowFilterConditions, false));
        OpenFilter(onlyValues, "A1");
        Assert.Null(Popup(onlyValues).QuerySelector("[data-slot=column-filter-editor]"));
        Assert.NotNull(Popup(onlyValues).QuerySelector(".ss-tf-values"));

        var onlyConditions = Render(Book(Data()), p => p.Add(s => s.ShowFilterValues, false));
        OpenFilter(onlyConditions, "A1");
        Assert.NotNull(Popup(onlyConditions).QuerySelector("[data-slot=column-filter-editor]"));
        Assert.Null(Popup(onlyConditions).QuerySelector(".ss-tf-values"));

        var custom = Render(Book(Data()), p => p.Add(s => s.FilterOperators, new[] { FilterOperator.Equals, FilterOperator.IsEmpty }));
        Assert.Equal(new[] { FilterOperator.Equals, FilterOperator.IsEmpty }, custom.Instance.OperatorsForTableColumn(custom.Instance.Sheets[0].Tables[0], 1));
        var defaults = Render(Book(Data()));
        Assert.Contains(FilterOperator.GreaterThan, defaults.Instance.OperatorsForTableColumn(defaults.Instance.Sheets[0].Tables[0], 1));   // numbers
        Assert.DoesNotContain(FilterOperator.GreaterThan, defaults.Instance.OperatorsForTableColumn(defaults.Instance.Sheets[0].Tables[0], 0));   // text
        Assert.Contains(FilterOperator.Contains, defaults.Instance.OperatorsForTableColumn(defaults.Instance.Sheets[0].Tables[0], 0));
    }

    // ── sorting ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Sorting_In_The_Popover_Orders_The_Data_Rows_Only_And_Is_One_Undo_Step()
    {
        var cut = Render(Book(Data()));
        var depth = cut.Instance.UndoDepth;
        OpenFilter(cut, "B1");
        Popup(cut).QuerySelectorAll(".ss-tf-section button")[0].Click();   // Sort A to Z
        Assert.Equal(new[] { "5", "30", "70", "120", "250" }, new[] { "B2", "B3", "B4", "B5", "B6" }.Select(a => Raw(cut, a)));
        Assert.Equal(new[] { "Apple", "Cherry", "Date", "banana", "Apple" }, new[] { "A2", "A3", "A4", "A5", "A6" }.Select(a => Raw(cut, a)));
        Assert.Equal("Name", Raw(cut, "A1"));
        Assert.Equal(depth + 1, cut.Instance.UndoDepth);
        Assert.Empty(cut.FindAll("[data-slot=spreadsheet-table-filter]"));
        Assert.Contains("Qty", cut.Instance.LastAnnouncement);

        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(new[] { "5", "120", "30", "250", "70" }, new[] { "B2", "B3", "B4", "B5", "B6" }.Select(a => Raw(cut, a)));
    }

    [Fact]
    public void Sorting_Descending_And_Sorting_Does_Not_Touch_Cells_Outside_The_Table()
    {
        var sheet = Data();
        sheet.Cells["D3"] = new SheetCell { Value = "side" };
        var cut = Render(Book(sheet));
        OpenFilter(cut, "A1");
        Popup(cut).QuerySelectorAll(".ss-tf-section button")[1].Click();   // Sort Z to A
        Assert.Equal(new[] { "Date", "Cherry", "banana", "Apple", "Apple" }, new[] { "A2", "A3", "A4", "A5", "A6" }.Select(a => Raw(cut, a)));
        Assert.Equal("side", Raw(cut, "D3"));
    }

    [Fact]
    public async Task Sorting_Keeps_The_Filter_On_The_Values_Not_On_The_Old_Positions()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple");
        await cut.InvokeAsync(() => cut.Instance.SortTableAsync(cut.Instance.Sheets[0].Tables[0], 1, ascending: false));
        // Apple rows are now at rows 2 (250) and 6 (5)... the rows shown are the ones that hold an Apple
        var shown = ShownRows(cut).Where(r => r > 1).ToList();
        Assert.All(shown, r => Assert.Equal("Apple", Raw(cut, "A" + r)));
        Assert.Equal(2, shown.Count);
    }

    // ── edits, hidden rows ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Filters_Are_Evaluated_Again_After_Every_Change()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple");
        Assert.Equal(new[] { 1, 2, 5 }, ShownRows(cut));
        await cut.InvokeAsync(() => cut.Instance.SetCellAsync("A2", "Zed"));   // no longer an Apple
        Assert.Equal(new[] { 1, 5 }, ShownRows(cut));
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(new[] { 1, 2, 5 }, ShownRows(cut));
        await cut.InvokeAsync(() => cut.Instance.SetCellAsync("A3", "Apple"));  // now an Apple: it appears
        Assert.Equal(new[] { 1, 2, 3, 5 }, ShownRows(cut));
    }

    [Fact]
    public async Task The_Active_Cell_Leaves_A_Row_That_The_Filter_Hides()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple");
        await Select(cut, "A2");
        await cut.InvokeAsync(() => cut.Instance.SetCellAsync("A2", "Zed"));
        Assert.False(cut.Instance.IsRowHidden(cut.Instance.ActiveRow));
    }

    [Fact]
    public async Task Clearing_And_Formatting_A_Selection_Leave_The_Hidden_Rows_Alone()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple");   // rows 3, 4, 6 are hidden
        await Select(cut, "A1:B6");
        await Key(cut, "b", ctrl: true);
        Assert.True(cut.Instance.Sheets[0].Cells["A2"].Bold);
        Assert.True(cut.Instance.Sheets[0].Cells["A5"].Bold);
        Assert.False(cut.Instance.Sheets[0].Cells["A3"].Bold);
        Assert.False(cut.Instance.Sheets[0].Cells["B4"].Bold);
        await Key(cut, "Delete");
        Assert.Equal("", Raw(cut, "A2"));
        Assert.Equal("", Raw(cut, "B5"));
        Assert.Equal("banana", Raw(cut, "A3"));   // hidden: kept
        Assert.Equal("30", Raw(cut, "B4"));
        Assert.Equal("Date", Raw(cut, "A6"));
    }

    [Fact]
    public async Task The_Arrow_Keys_Skip_Hidden_Rows()
    {
        var cut = Render(Book(Data()));
        await Apply(cut, 0, null, "Apple");
        await Select(cut, "A2");
        await Key(cut, "ArrowDown");
        Assert.Equal("A5", cut.Instance.ActiveCell);
    }

    // ── keyboard ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Alt_Arrow_Down_On_A_Heading_Opens_Its_Filter()
    {
        var cut = Render(Book(Data()));
        await Select(cut, "B1");
        await Key(cut, "ArrowDown", alt: true);
        Assert.NotNull(Popup(cut));
        Assert.Contains("Filter Qty", Popup(cut).TextContent);
        Assert.Equal("B1", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Alt_Arrow_Down_Elsewhere_Does_Not_Open_A_Filter_And_Plain_Arrow_Down_Still_Moves()
    {
        var cut = Render(Book(Data()));
        await Select(cut, "B2");
        await Key(cut, "ArrowDown", alt: true);
        Assert.Empty(cut.FindAll("[data-slot=spreadsheet-table-filter]"));
        await Select(cut, "B1");
        await Key(cut, "ArrowDown");
        Assert.Equal("B2", cut.Instance.ActiveCell);
        Assert.Empty(cut.FindAll("[data-slot=spreadsheet-table-filter]"));
    }

    [Fact]
    public void The_Key_Is_Registered_With_The_Grid_So_JS_Forwards_Alt_Arrow_Down()
    {
        var cut = Render(Book(Data()));
        Assert.NotEmpty(cut.Instance.KeyHandlers);
        Module.VerifyInvoke("attach");
    }

    // ── read-only ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ReadOnly_Still_Shows_The_Filters_But_Nothing_Can_Be_Changed()
    {
        var sheet = Data();
        sheet.Tables[0].Filters[0] = new HashSet<string> { "Apple" };
        var cut = Render(Book(sheet), p => p.Add(s => s.ReadOnly, true));
        Assert.Equal(new[] { 1, 2, 5 }, ShownRows(cut));
        Assert.True(FilterButton(cut, "A1").HasAttribute("disabled"));
        await Select(cut, "A1");
        await Key(cut, "ArrowDown", alt: true);
        Assert.Empty(cut.FindAll("[data-slot=spreadsheet-table-filter]"));
        Assert.Null(await cut.InvokeAsync(() => cut.Instance.AddTableAsync("D1:E3")));
        await cut.InvokeAsync(() => cut.Instance.ApplyTableFilterAsync(sheet.Tables[0], 0, null, null));
        await cut.InvokeAsync(() => cut.Instance.SortTableAsync(sheet.Tables[0], 1, true));
        Assert.Single(sheet.Tables[0].Filters);
        Assert.Equal("5", Raw(cut, "B2"));
        Assert.Equal(new[] { 1, 2, 5 }, ShownRows(cut));
    }

    // ── several tables, several sheets ───────────────────────────────────────────────────

    [Fact]
    public async Task Tables_On_Other_Sheets_Do_Not_Hide_Rows_Here()
    {
        var first = Data();
        first.Tables[0].Filters[0] = new HashSet<string> { "Apple" };
        var second = Sheet("Second", ("A1", "H"), ("A2", "1"), ("A3", "2"));
        var cut = Render(Book(first, second));
        Assert.Equal(new[] { 1, 2, 5 }, ShownRows(cut));
        await cut.InvokeAsync(() => cut.Instance.SwitchSheetAsync(1));
        Assert.Equal(new[] { 1, 2, 3 }, Enumerable.Range(1, 3).Where(r => RowShown(cut, r)).ToList());
    }

    [Fact]
    public async Task Two_Tables_Beside_Each_Other_Filter_Their_Own_Rows()
    {
        var sheet = Sheet("S", ("A1", "H"), ("A2", "x"), ("A3", "y"), ("D1", "H"), ("D2", "p"), ("D3", "q"));
        sheet.Tables.Add(new SheetTable { Range = "A1:A3", Filters = { [0] = new HashSet<string> { "x" } } });
        sheet.Tables.Add(new SheetTable { Range = "D1:D3" });
        var cut = Render(Book(sheet));
        Assert.Equal(new[] { 1, 2 }, Enumerable.Range(1, 3).Where(r => RowShown(cut, r)).ToList());   // a row hidden by one table is hidden for the whole sheet
        Assert.Equal(2, cut.FindAll("[data-slot=spreadsheet-table-filter-button]").Count);
    }
}
