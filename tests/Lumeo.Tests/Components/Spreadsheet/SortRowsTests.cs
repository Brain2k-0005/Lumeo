using Lumeo.SpreadsheetEngine;
using Xunit;
using static Lumeo.Tests.Components.SpreadsheetEngineTests.Ss;

namespace Lumeo.Tests.Components.SpreadsheetEngineTests;

/// <summary>StructuralEdits.SortRows: Excel's ordering, formulas that follow their rows, exact undo.</summary>
public class SortRowsTests
{
    private static EditUndo Sort(Worksheet sheet, int r1, int r2, int c1, int c2, int key, bool desc = false)
    {
        var calc = Calc(sheet);
        var undo = StructuralEdits.SortRows(new[] { sheet }, calc, 0, r1, r2, c1, c2, key, desc, StringComparer.OrdinalIgnoreCase);
        calc.Recalculate();
        return undo;
    }

    private static string[] Column(Worksheet s, string col, int rows) =>
        Enumerable.Range(1, rows).Select(r => s.Text(col + r)).ToArray();

    [Fact]
    public void Rows_hidden_by_a_filter_stay_in_place_and_only_the_visible_rows_are_reordered()
    {
        var s = Ws(("A1", "5"), ("B1", "e"), ("A2", "9"), ("B2", "hidden"), ("A3", "1"), ("B3", "a"), ("A4", "3"), ("B4", "c"));
        var calc = Calc(s);
        var undo = StructuralEdits.SortRows(new[] { s }, calc, 0, 0, 3, 0, 1, 0, false, StringComparer.OrdinalIgnoreCase, r => r == 1);
        Assert.Equal(new[] { "1", "9", "3", "5" }, Column(s, "A", 4));       // row 2 (hidden) did not move
        Assert.Equal(new[] { "a", "hidden", "c", "e" }, Column(s, "B", 4));  // the cells moved with their rows
        undo.Undo();
        Assert.Equal(new[] { "5", "9", "1", "3" }, Column(s, "A", 4));
    }

    [Fact]
    public void Table_sort_shares_the_engine_and_keeps_hidden_rows_in_place()
    {
        var s = Ws(("A1", "H"), ("A2", "3"), ("A3", "9"), ("A4", "1"), ("A5", "2"));
        TableBounds.TryParse("A1:A5", out var b);
        var calc = Calc(s);
        var order = TableEdits.SortOrder(b, 0, true, (r, c) => calc.GetValue(0, r, c), r => r == 2);
        Assert.Equal(new[] { 3, 2, 4, 1 }.Select(x => x).ToArray(), order);
    }

    [Fact]
    public void Sorts_numbers_ascending_and_descending()
    {
        var s = Ws(("A1", "3"), ("A2", "1"), ("A3", "2"));
        Sort(s, 0, 2, 0, 0, 0);
        Assert.Equal(new[] { "1", "2", "3" }, Column(s, "A", 3));
        Sort(s, 0, 2, 0, 0, 0, desc: true);
        Assert.Equal(new[] { "3", "2", "1" }, Column(s, "A", 3));
    }

    [Fact]
    public void Numbers_come_before_text_and_text_before_logical_values_and_errors()
    {
        var s = Ws(("A1", "banana"), ("A2", "10"), ("A3", "=1=1"), ("A4", "apple"), ("A5", "2"), ("A6", "=1/0"));
        Sort(s, 0, 5, 0, 0, 0);
        Assert.Equal(new[] { "2", "10", "apple", "banana", "=1=1", "=1/0" }, Column(s, "A", 6));
    }

    [Fact]
    public void Descending_reverses_the_kinds_too_as_Excel_does()
    {
        var s = Ws(("A1", "b"), ("A2", "1"), ("A3", "a"), ("A4", "5"));
        Sort(s, 0, 3, 0, 0, 0, desc: true);
        Assert.Equal(new[] { "b", "a", "5", "1" }, Column(s, "A", 4));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_cells_go_last_either_way(bool desc)
    {
        var s = Ws(("A1", "2"), ("B1", "row1"), ("B2", "row2"), ("A3", "1"), ("B3", "row3"), ("A4", "3"), ("B4", "row4"));
        Sort(s, 0, 3, 0, 1, 0, desc);
        var a = Column(s, "A", 4);
        Assert.Equal("", a[3]);                                   // the empty key sorted last
        Assert.Equal(desc ? new[] { "3", "2", "1" } : new[] { "1", "2", "3" }, a[..3]);
        Assert.Equal("row2", s.Text("B4"));                      // and its row went with it
    }

    [Fact]
    public void Text_is_compared_ignoring_case_and_equal_rows_keep_their_order()
    {
        var s = Ws(("A1", "b"), ("B1", "1"), ("A2", "A"), ("B2", "2"), ("A3", "a"), ("B3", "3"));
        Sort(s, 0, 2, 0, 1, 0);
        Assert.Equal(new[] { "A", "a", "b" }, Column(s, "A", 3));
        Assert.Equal(new[] { "2", "3", "1" }, Column(s, "B", 3));
    }

    [Fact]
    public void Only_the_given_columns_move()
    {
        var s = Ws(("A1", "2"), ("B1", "x"), ("C1", "keep1"), ("A2", "1"), ("B2", "y"), ("C2", "keep2"));
        Sort(s, 0, 1, 0, 1, 0);
        Assert.Equal(new[] { "1", "2" }, Column(s, "A", 2));
        Assert.Equal(new[] { "y", "x" }, Column(s, "B", 2));
        Assert.Equal(new[] { "keep1", "keep2" }, Column(s, "C", 2));
    }

    [Fact]
    public void Sorts_by_the_key_column_inside_the_block()
    {
        var s = Ws(("A1", "z"), ("B1", "2"), ("A2", "y"), ("B2", "1"));
        Sort(s, 0, 1, 0, 1, key: 1);
        Assert.Equal(new[] { "y", "z" }, Column(s, "A", 2));
    }

    [Fact]
    public void Formulas_move_with_their_row_and_their_relative_references_follow()
    {
        var s = Ws(("A1", "3"), ("B1", "=A1*10"), ("A2", "1"), ("B2", "=A2*10"), ("A3", "2"), ("B3", "=A3*10"), ("D1", "=$A$1"));
        Sort(s, 0, 2, 0, 1, 0);
        Assert.Equal(new[] { "1", "2", "3" }, Column(s, "A", 3));
        Assert.Equal(new[] { "=A1*10", "=A2*10", "=A3*10" }, Column(s, "B", 3));
        Assert.Equal("=$A$1", s.Text("D1"));              // outside the block: untouched
        var calc = Calc(s);
        Assert.Equal(new[] { 10.0, 20.0, 30.0 }, new[] { "B1", "B2", "B3" }.Select(a => calc.GetValue(0, a).Number));
    }

    [Fact]
    public void A_reference_to_another_row_shifts_like_a_copy_and_can_fall_off_the_sheet()
    {
        // Excel moves a sorted formula like a pasted one: =A1 on row 2 (the row above) stays "the row above"
        var s = Ws(("A1", "5"), ("A2", "1"), ("B2", "=A1"), ("A3", "3"), ("B3", "=A2"));
        Sort(s, 1, 2, 0, 1, 0);              // sorts rows 2..3 by A: row 2 (1) stays above row 3 (3), nothing moves
        Assert.Equal("=A1", s.Text("B2"));
        Assert.Equal("=A2", s.Text("B3"));

        var t = Ws(("A1", "2"), ("B1", "=A1"), ("A2", "1"), ("B2", "=A1"));
        Sort(t, 0, 1, 0, 1, 0);
        Assert.Equal("1", t.Text("A1"));
        Assert.Equal("=#REF!", t.Text("B1"));           // it was =A1 on row 2; moved up one row it points above the sheet
    }

    [Fact]
    public void Formatting_moves_with_the_cell()
    {
        var s = Ws(("A1", "b"), ("A2", "a"));
        s.Cells["A1"].Bold = true;
        Sort(s, 0, 1, 0, 0, 0);
        Assert.Equal("a", s.Text("A1"));
        Assert.False(s.Cells["A1"].Bold);
        Assert.True(s.Cells["A2"].Bold);
    }

    [Fact]
    public void Undo_restores_every_cell_and_formula_exactly()
    {
        var s = Ws(("A1", "3"), ("B1", "=A1*2"), ("A2", "1"), ("B2", "=A2*2"), ("A3", "2"), ("C3", "tail"));
        var before = s.Cells.ToDictionary(kv => kv.Key, kv => kv.Value.Value);
        var undo = Sort(s, 0, 2, 0, 2, 0);
        Assert.NotEqual(before["A1"], s.Text("A1"));
        undo.Undo();
        Assert.Equal(before.Count, s.Cells.Count);
        foreach (var kv in before) Assert.Equal(kv.Value, s.Text(kv.Key));
    }

    [Fact]
    public void An_already_sorted_block_changes_nothing()
    {
        var s = Ws(("A1", "1"), ("A2", "2"), ("B1", "=A1"));
        var undo = Sort(s, 0, 1, 0, 1, 0);
        Assert.Equal("=A1", s.Text("B1"));
        undo.Undo();
        Assert.Equal("=A1", s.Text("B1"));
    }

    [Fact]
    public void A_key_outside_the_block_or_a_bad_range_is_ignored()
    {
        var s = Ws(("A1", "2"), ("A2", "1"));
        var calc = Calc(s);
        StructuralEdits.SortRows(new[] { s }, calc, 0, 0, 1, 0, 0, keyColumn: 3, descending: false).Undo();
        StructuralEdits.SortRows(new[] { s }, calc, 0, 1, 0, 0, 0, 0, false).Undo();
        StructuralEdits.SortRows(new[] { s }, calc, 5, 0, 1, 0, 0, 0, false).Undo();
        Assert.Equal(new[] { "2", "1" }, Column(s, "A", 2));
    }

    [Fact]
    public void Sorts_by_what_a_formula_works_out_to()
    {
        var s = Ws(("A1", "=10-7"), ("A2", "=10-9"), ("A3", "=10-8"));
        Sort(s, 0, 2, 0, 0, 0);
        Assert.Equal(new[] { "=10-9", "=10-8", "=10-7" }, Column(s, "A", 3));
    }
}
