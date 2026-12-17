using Lumeo.SpreadsheetEngine;
using Xunit;
using static Lumeo.Tests.Components.SpreadsheetEngineTests.Ss;

namespace Lumeo.Tests.Components.SpreadsheetEngineTests;

/// <summary>The engine side of tables: filters, the distinct values of a column, sorting the data rows, the region around a cell, and how structural edits move a table.</summary>
public class TableEditsTests
{
    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    private static (Worksheet Sheet, WorkbookCalculator Calc, TableBounds Bounds) Sample(params (string, string?)[] extra)
    {
        // heading in row 1, five data rows
        var cells = new List<(string, string?)>
        {
            ("A1", "Name"), ("B1", "Qty"),
            ("A2", "Apple"), ("B2", "5"),
            ("A3", "banana"), ("B3", "120"),
            ("A4", "Cherry"), ("B4", "30"),
            ("A5", "Apple"), ("B5", "250"),
            ("A6", null), ("B6", null),
        };
        cells.AddRange(extra);
        var sheet = Ws(cells.ToArray());
        sheet.Tables.Add(new SheetTable { Range = "A1:B6" });
        var calc = Calc(sheet);
        TableBounds.TryParse("A1:B6", out var b);
        return (sheet, calc, b);
    }

    private static HashSet<int> Hidden(SheetTable t, WorkbookCalculator calc, TableBounds b) =>
        TableEdits.HiddenRows(t, b, (r, c) => calc.GetValue(0, r, c), (r, c) => calc.GetDisplayText(0, r, c, Inv));

    // ── conditions ───────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(FilterOperator.Contains, "AN", null, new[] { 2 })]
    [InlineData(FilterOperator.NotContains, "an", null, new[] { 1, 3, 4, 5 })]   // the blank row passes "does not contain"
    [InlineData(FilterOperator.Equals, "apple", null, new[] { 1, 4 })]
    [InlineData(FilterOperator.NotEquals, "apple", null, new[] { 2, 3, 5 })]
    [InlineData(FilterOperator.StartsWith, "c", null, new[] { 3 })]
    [InlineData(FilterOperator.EndsWith, "A", null, new[] { 2 })]
    [InlineData(FilterOperator.IsEmpty, null, null, new[] { 5 })]
    [InlineData(FilterOperator.IsNotEmpty, null, null, new[] { 1, 2, 3, 4 })]
    public void Text_conditions_pick_the_rows_a_datagrid_filter_would(FilterOperator op, string? value, string? value2, int[] passing)
    {
        var (sheet, calc, b) = Sample();
        sheet.Tables[0].Conditions[0] = new ColumnFilter { Operator = op, Value = value, Value2 = value2 };
        var hidden = Hidden(sheet.Tables[0], calc, b);
        var shown = Enumerable.Range(1, 5).Where(r => !hidden.Contains(r)).ToArray();
        Assert.Equal(passing, shown);
    }

    [Theory]
    [InlineData(FilterOperator.Equals, "30", null, new[] { 3 })]
    [InlineData(FilterOperator.NotEquals, "30", null, new[] { 1, 2, 4, 5 })]
    [InlineData(FilterOperator.GreaterThan, "100", null, new[] { 2, 4 })]
    [InlineData(FilterOperator.GreaterThanOrEqual, "120", null, new[] { 2, 4 })]
    [InlineData(FilterOperator.LessThan, "30", null, new[] { 1 })]
    [InlineData(FilterOperator.LessThanOrEqual, "30", null, new[] { 1, 3 })]
    [InlineData(FilterOperator.Between, "30", "120", new[] { 2, 3 })]
    public void Number_conditions_compare_numbers_not_text(FilterOperator op, string value, string? value2, int[] passing)
    {
        var (sheet, calc, b) = Sample();
        sheet.Tables[0].Conditions[1] = new ColumnFilter { Operator = op, Value = value, Value2 = value2 };
        var hidden = Hidden(sheet.Tables[0], calc, b);
        var shown = Enumerable.Range(1, 5).Where(r => !hidden.Contains(r)).ToArray();   // row 5 is blank: only "does not equal" lets it through
        Assert.Equal(passing, shown);
    }

    [Fact]
    public void A_condition_without_the_value_it_needs_filters_nothing()
    {
        var (sheet, calc, b) = Sample();
        sheet.Tables[0].Conditions[0] = new ColumnFilter { Operator = FilterOperator.Equals, Value = "" };
        Assert.Empty(Hidden(sheet.Tables[0], calc, b));
        Assert.False(TableEdits.HasAnyFilter(sheet.Tables[0]));
        Assert.False(TableEdits.IsFiltered(sheet.Tables[0], 0));
    }

    [Fact]
    public void Between_needs_both_values()
    {
        Assert.False(TableEdits.IsActive(new ColumnFilter { Operator = FilterOperator.Between, Value = "1" }));
        Assert.True(TableEdits.IsActive(new ColumnFilter { Operator = FilterOperator.Between, Value = "1", Value2 = "2" }));
    }

    [Fact]
    public void A_number_cell_is_not_greater_than_text()
    {
        Assert.False(TableEdits.Passes(new ColumnFilter { Operator = FilterOperator.GreaterThan, Value = "abc" }, CellValue.Of(5), "5"));
        Assert.True(TableEdits.Passes(new ColumnFilter { Operator = FilterOperator.Contains, Value = "5" }, CellValue.Of(25), "25"));
    }

    // ── values ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_value_list_keeps_only_the_listed_values_ignoring_case()
    {
        var (sheet, calc, b) = Sample();
        sheet.Tables[0].Filters[0] = new HashSet<string> { "APPLE", "Cherry" };
        Assert.Equal(new[] { 2, 5 }, Hidden(sheet.Tables[0], calc, b).OrderBy(r => r));
    }

    [Fact]
    public void An_empty_value_list_hides_every_row_and_blanks_are_the_empty_text()
    {
        var (sheet, calc, b) = Sample();
        sheet.Tables[0].Filters[0] = new HashSet<string>();
        Assert.Equal(5, Hidden(sheet.Tables[0], calc, b).Count);
        sheet.Tables[0].Filters[0] = new HashSet<string> { "" };
        Assert.Equal(new[] { 1, 2, 3, 4 }, Hidden(sheet.Tables[0], calc, b).OrderBy(r => r));
    }

    [Fact]
    public void Conditions_and_values_and_columns_all_have_to_pass()
    {
        var (sheet, calc, b) = Sample();
        var t = sheet.Tables[0];
        t.Conditions[1] = new ColumnFilter { Operator = FilterOperator.GreaterThan, Value = "20" };   // 120, 30, 250
        t.Filters[0] = new HashSet<string> { "Apple", "Cherry" };                                       // rows 1, 3, 4
        t.Conditions[0] = new ColumnFilter { Operator = FilterOperator.IsNotEmpty };
        var hidden = Hidden(t, calc, b);
        Assert.Equal(new[] { 3, 4 }, Enumerable.Range(1, 5).Where(r => !hidden.Contains(r)).ToArray());
    }

    [Fact]
    public void Distinct_values_merge_case_count_and_sort_numbers_before_text_with_blanks_last()
    {
        var (_, calc, b) = Sample();
        var names = TableEdits.DistinctValues(b, 0, (r, c) => calc.GetValue(0, r, c), (r, c) => calc.GetDisplayText(0, r, c, Inv));
        Assert.Equal(new[] { "Apple", "banana", "Cherry", "" }, names.Select(v => v.Text));
        Assert.Equal(2, names[0].Count);
        var qty = TableEdits.DistinctValues(b, 1, (r, c) => calc.GetValue(0, r, c), (r, c) => calc.GetDisplayText(0, r, c, Inv));
        Assert.Equal(new[] { "5", "30", "120", "250", "" }, qty.Select(v => v.Text));
    }

    [Fact]
    public void A_column_of_mostly_numbers_is_numeric()
    {
        var (_, calc, b) = Sample();
        Assert.True(TableEdits.IsNumericColumn(b, 1, (r, c) => calc.GetValue(0, r, c)));
        Assert.False(TableEdits.IsNumericColumn(b, 0, (r, c) => calc.GetValue(0, r, c)));
    }

    // ── sorting ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Sort_orders_only_the_data_rows_and_keeps_the_heading_and_other_columns_with_their_row()
    {
        var (sheet, calc, b) = Sample(("D1", "outside"), ("D2", "stay"));
        var order = TableEdits.SortOrder(b, 1, ascending: true, (r, c) => calc.GetValue(0, r, c));
        TableEdits.SortRows(new[] { sheet }, 0, b, order);
        Assert.Equal("Name", sheet.Text("A1"));
        Assert.Equal(new[] { "5", "30", "120", "250" }, new[] { "B2", "B3", "B4", "B5" }.Select(sheet.Text));
        Assert.Equal(new[] { "Apple", "Cherry", "banana", "Apple" }, new[] { "A2", "A3", "A4", "A5" }.Select(sheet.Text));
        Assert.Null(sheet.Cells["A6"].Value);   // the blank row stays last
        Assert.Equal("stay", sheet.Text("D2"));          // outside the table's columns: untouched
    }

    [Fact]
    public void Sort_descending_keeps_blanks_last_and_text_after_numbers()
    {
        var sheet = Ws(("A1", "H"), ("A2", "b"), ("A3", "10"), ("A4", null), ("A5", "9"), ("A6", "a"));
        TableBounds.TryParse("A1:A6", out var b);
        var calc = Calc(sheet);
        var asc = TableEdits.SortOrder(b, 0, true, (r, c) => calc.GetValue(0, r, c));
        Assert.Equal(new[] { 4, 2, 5, 1, 3 }, asc);   // 9, 10, a, b, blank
        var desc = TableEdits.SortOrder(b, 0, false, (r, c) => calc.GetValue(0, r, c));
        Assert.Equal(new[] { 1, 5, 2, 4, 3 }, desc);   // b, a, 10, 9, and the blank row (3) is last in both directions
    }

    [Fact]
    public void Sort_is_stable_and_detects_a_sorted_column()
    {
        var (sheet, calc, b) = Sample();
        var asc = TableEdits.SortOrder(b, 0, true, (r, c) => calc.GetValue(0, r, c));
        Assert.Equal(new[] { 1, 4, 2, 3, 5 }, asc);   // the two Apples keep their order
        TableEdits.SortRows(new[] { sheet }, 0, b, asc);
        Assert.True(TableEdits.IsIdentity(b, TableEdits.SortOrder(b, 0, true, (r, c) => Calc(sheet).GetValue(0, r, c))));
    }

    [Fact]
    public void Sort_moves_formulas_so_a_reference_to_its_own_row_stays_on_that_row_and_undo_restores_everything()
    {
        var sheet = Ws(("A1", "N"), ("B1", "Double"), ("A2", "30"), ("B2", "=A2*2"), ("A3", "10"), ("B3", "=A3*2"), ("A4", "20"), ("B4", "=A4*2"));
        sheet.Cells["A3"].Bold = true;
        sheet.Tables.Add(new SheetTable { Range = "A1:B4" });
        TableBounds.TryParse("A1:B4", out var b);
        var calc = Calc(sheet);
        var order = TableEdits.SortOrder(b, 0, true, (r, c) => calc.GetValue(0, r, c));
        var undo = TableEdits.SortRows(new[] { sheet }, 0, b, order);

        Assert.Equal(new[] { "10", "20", "30" }, new[] { "A2", "A3", "A4" }.Select(sheet.Text));
        Assert.Equal(new[] { "=A2*2", "=A3*2", "=A4*2" }, new[] { "B2", "B3", "B4" }.Select(sheet.Text));
        Assert.True(sheet.Cells["A2"].Bold);   // formatting moves with the cell

        undo.Undo();
        Assert.Equal(new[] { "30", "10", "20" }, new[] { "A2", "A3", "A4" }.Select(sheet.Text));
        Assert.Equal(new[] { "=A2*2", "=A3*2", "=A4*2" }, new[] { "B2", "B3", "B4" }.Select(sheet.Text));
        Assert.True(sheet.Cells["A3"].Bold);
        Assert.False(sheet.Cells["A2"].Bold);
    }

    // ── insert table ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_current_region_is_the_block_of_filled_cells_around_a_cell()
    {
        var sheet = Ws(("B2", "a"), ("C2", "b"), ("B3", "c"), ("C4", "d"), ("F9", "far"));
        bool Filled(int r, int c) => sheet.Cells.TryGetValue(Lumeo.SpreadsheetEngine.CellAddress.Format(r, c), out var cell) && !string.IsNullOrEmpty(cell.Value);
        Assert.Equal(new TableBounds(1, 1, 3, 2), TableEdits.CurrentRegion(Filled, 1, 1, 100, 26));   // B2:C4
        Assert.Equal(new TableBounds(1, 1, 3, 2), TableEdits.CurrentRegion(Filled, 3, 2, 100, 26));
        Assert.Equal(new TableBounds(10, 10, 10, 10), TableEdits.CurrentRegion(Filled, 10, 10, 100, 26));   // nothing around it
    }

    [Fact]
    public void Bounds_parse_order_and_overlap()
    {
        Assert.True(TableBounds.TryParse("D4:B2", out var b));
        Assert.Equal(new TableBounds(1, 1, 3, 3), b);
        Assert.Equal("B2:D4", b.Range);
        Assert.False(TableBounds.TryParse("nonsense", out _));
        Assert.True(b.Overlaps(new TableBounds(3, 3, 5, 5)));
        Assert.False(b.Overlaps(new TableBounds(4, 1, 5, 3)));
    }

    // ── structural edits move and resize a table ────────────────────────────────────────

    private static Worksheet WithTable()
    {
        var s = Ws(("B3", "h1"), ("C3", "h2"), ("B4", "1"), ("C4", "2"), ("B5", "3"), ("C5", "4"));
        s.Tables.Add(new SheetTable { Range = "B3:C5", Conditions = { [1] = new ColumnFilter { Operator = FilterOperator.IsNotEmpty } } });
        return s;
    }

    [Fact]
    public void Inserting_rows_above_moves_the_table_and_inside_grows_it()
    {
        var s = WithTable();
        var above = StructuralEdits.InsertRows(new[] { s }, 0, 0, 2);
        Assert.Equal("B5:C7", s.Tables[0].Range);
        above.Undo();
        Assert.Equal("B3:C5", s.Tables[0].Range);

        var inside = StructuralEdits.InsertRows(new[] { s }, 0, 4, 1);   // between the data rows
        Assert.Equal("B3:C6", s.Tables[0].Range);
        inside.Undo();
        Assert.Equal("B3:C5", s.Tables[0].Range);

        var atHeading = StructuralEdits.InsertRows(new[] { s }, 0, 2, 1);   // at the heading row: the table moves down
        Assert.Equal("B4:C6", s.Tables[0].Range);
        Assert.Equal("h1", s.Text("B4"));
        atHeading.Undo();
        Assert.Equal("B3:C5", s.Tables[0].Range);
    }

    [Fact]
    public void Deleting_rows_shrinks_the_table_and_deleting_the_heading_removes_it_until_undo()
    {
        var s = WithTable();
        var data = StructuralEdits.DeleteRows(new[] { s }, 0, 3, 1);
        Assert.Equal("B3:C4", s.Tables[0].Range);
        data.Undo();
        Assert.Equal("B3:C5", s.Tables[0].Range);

        var heading = StructuralEdits.DeleteRows(new[] { s }, 0, 2, 1);
        Assert.Empty(s.Tables);
        heading.Undo();
        Assert.Single(s.Tables);
        Assert.Equal("B3:C5", s.Tables[0].Range);
    }

    [Fact]
    public void Column_edits_move_the_table_and_its_per_column_filters()
    {
        var s = WithTable();
        StructuralEdits.InsertColumns(new[] { s }, 0, 2, 1);   // before the table's second column
        Assert.Equal("B3:D5", s.Tables[0].Range);
        Assert.True(s.Tables[0].Conditions.ContainsKey(2));   // the filter followed its column
        Assert.False(s.Tables[0].Conditions.ContainsKey(1));
    }
}
