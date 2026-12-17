using System.Diagnostics;
using Lumeo.SpreadsheetEngine;
using Xunit;
using static Lumeo.Tests.Components.SpreadsheetEngineTests.Ss;

namespace Lumeo.Tests.Components.SpreadsheetEngineTests;

public class RelocateTests
{
    [Theory]
    [InlineData("=A1+B2", 1, 1, "=B2+C3")]
    [InlineData("=$A$1+B2", 1, 1, "=$A$1+C3")]
    [InlineData("=$A1+B$2", 1, 1, "=$A2+C$2")]
    [InlineData("=SUM(A1:B2)", 2, 0, "=SUM(A3:B4)")]
    [InlineData("=SUM($A1:B$2)", 3, 3, "=SUM($A4:E$2)")]
    [InlineData("=Q1!B5+'My sheet'!C3", 1, 0, "=Q1!B6+'My sheet'!C4")]
    [InlineData("=A5", -1, 0, "=A4")]
    [InlineData("=A1+\"A1\"", 1, 0, "=A2+\"A1\"")]
    [InlineData("= sum( A1 , b2 )", 1, 1, "= sum( B2 , C3 )")]
    [InlineData("=A1", 0, 0, "=A1")]
    [InlineData("hello", 5, 5, "hello")]
    public void Relocates_relative_parts_only(string formula, int dr, int dc, string expected) =>
        Assert.Equal(expected, FormulaRewriter.Relocate(formula, dr, dc));

    [Fact]
    public void References_pushed_off_the_grid_become_ref_errors()
    {
        Assert.Equal("=#REF!", FormulaRewriter.Relocate("=A1", -1, 0));
        Assert.Equal("=#REF!+1", FormulaRewriter.Relocate("=A1+1", 0, -1));
        Assert.Equal("=#REF!", FormulaRewriter.Relocate("=XFD1", 0, 1));
        Assert.Equal("=#REF!", FormulaRewriter.Relocate("=A1048576", 1, 0));
        Assert.Equal("=SUM(#REF!)", FormulaRewriter.Relocate("=SUM(A1:B2)", -1, 0));
        Assert.Equal("=$A$1", FormulaRewriter.Relocate("=$A$1", -5, -5)); // absolute: stays
    }

    [Fact]
    public void Malformed_formulas_are_left_alone()
    {
        Assert.Equal("=1+", FormulaRewriter.Relocate("=1+", 1, 1));
        Assert.Equal("=\"abc", FormulaRewriter.Relocate("=\"abc", 1, 1));
    }
}

public class RenameSheetTests
{
    [Fact]
    public void Rewrites_every_reference_by_name_and_adds_or_removes_quotes()
    {
        var a = Ws("Q1", ("A1", "1"));
        var b = Ws("Other", ("A1", "=Q1!A1+q1!B2"), ("A2", "=SUM('Q1'!A1:A9)"), ("A3", "=A1"), ("A4", "=\"Q1!A1\""));
        var edit = StructuralEdits.RenameSheet(new[] { a, b }, 0, "Q1 sales");
        Assert.NotNull(edit);
        Assert.Equal("Q1 sales", a.Name);
        Assert.Equal("='Q1 sales'!A1+'Q1 sales'!B2", b.Text("A1"));
        Assert.Equal("=SUM('Q1 sales'!A1:A9)", b.Text("A2"));
        Assert.Equal("=A1", b.Text("A3"));
        Assert.Equal("=\"Q1!A1\"", b.Text("A4"));

        var back = StructuralEdits.RenameSheet(new[] { a, b }, 0, "Sales");
        Assert.Equal("=Sales!A1+Sales!B2", b.Text("A1"));
        Assert.NotNull(back);
    }

    [Fact]
    public void Quotes_in_the_new_name_are_doubled()
    {
        var a = Ws("A", ("A1", "1"));
        var b = Ws("B", ("A1", "=A!A1"));
        StructuralEdits.RenameSheet(new[] { a, b }, 0, "Bob's");
        Assert.Equal("='Bob''s'!A1", b.Text("A1"));
        Assert.Equal(N(1), Calc(a, b).GetValue(1, "A1"));
    }

    [Fact]
    public void Own_sheet_qualified_references_follow()
    {
        var a = Ws("A", ("A1", "=A!B1"), ("B1", "4"));
        StructuralEdits.RenameSheet(new[] { a }, 0, "Z");
        Assert.Equal("=Z!B1", a.Text("A1"));
    }

    [Theory]
    [InlineData("")] [InlineData("   ")] [InlineData("a:b")] [InlineData("a[1]")] [InlineData("who?")] [InlineData("a/b")]
    public void Invalid_names_are_refused_and_change_nothing(string name)
    {
        var a = Ws("A", ("A1", "1"));
        var b = Ws("B", ("A1", "=A!A1"));
        Assert.Null(StructuralEdits.RenameSheet(new[] { a, b }, 0, name));
        Assert.Equal("A", a.Name);
        Assert.Equal("=A!A1", b.Text("A1"));
    }

    [Fact]
    public void Duplicate_names_are_refused_but_a_case_change_of_the_own_name_is_fine()
    {
        var a = Ws("A", ("A1", "1"));
        var b = Ws("B");
        Assert.Null(StructuralEdits.RenameSheet(new[] { a, b }, 0, "b"));
        Assert.NotNull(StructuralEdits.RenameSheet(new[] { a, b }, 0, "a"));
        Assert.Equal("a", a.Name);
    }

    [Fact]
    public void Undo_restores_name_and_formulas()
    {
        var a = Ws("A", ("A1", "1"));
        var b = Ws("B", ("A1", "=A!A1"));
        var edit = StructuralEdits.RenameSheet(new[] { a, b }, 0, "New name")!;
        edit.Undo();
        Assert.Equal("A", a.Name);
        Assert.Equal("=A!A1", b.Text("A1"));
    }

    [Fact]
    public void A_removed_sheet_gives_ref_errors_until_it_comes_back()
    {
        var a = Ws("A", ("A1", "5"));
        var b = Ws("B", ("A1", "=A!A1"));
        Assert.Equal(N(5), Calc(a, b).GetValue(1, "A1"));
        Assert.Equal(E(SheetError.Ref), Calc(b).GetValue(0, "A1"));   // sheet A removed
        Assert.Equal(N(5), Calc(a, b).GetValue(1, "A1"));             // restored
    }
}

public class InsertDeleteTests
{
    private static List<Worksheet> One(Worksheet s) => new() { s };

    [Fact]
    public void Insert_rows_moves_cells_and_rewrites_references_including_absolute_ones()
    {
        var s = Ws(("A1", "1"), ("A2", "2"), ("A3", "3"), ("B1", "=A1+A3"), ("B2", "=$A$3*2"), ("B3", "=SUM(A1:A3)"), ("B4", "=A2"));
        StructuralEdits.InsertRows(One(s), 0, 1, 2); // two rows before row 2
        Assert.Equal("1", s.Text("A1"));
        Assert.Equal("", s.Text("A2"));
        Assert.Equal("", s.Text("A3"));
        Assert.Equal("2", s.Text("A4"));
        Assert.Equal("3", s.Text("A5"));
        Assert.Equal("=A1+A5", s.Text("B1"));
        Assert.Equal("=$A$5*2", s.Text("B4"));
        Assert.Equal("=SUM(A1:A5)", s.Text("B5"));  // inserting inside a range grows it
        Assert.Equal("=A4", s.Text("B6"));
        var c = Calc(s);
        Assert.Equal(N(4), c.GetValue(0, "B1"));
        Assert.Equal(N(6), c.GetValue(0, "B5"));
    }

    [Fact]
    public void Insert_at_the_start_or_end_of_a_range_follows_excels_rules()
    {
        var s = Ws(("A1", "=SUM(A3:A5)"));
        StructuralEdits.InsertRows(One(s), 0, 2, 1);   // before row 3 (start of range): whole range moves
        Assert.Equal("=SUM(A4:A6)", s.Text("A1"));
        StructuralEdits.InsertRows(One(s), 0, 6, 1);   // after the range: unchanged
        Assert.Equal("=SUM(A4:A6)", s.Text("A1"));
        StructuralEdits.InsertRows(One(s), 0, 5, 1);   // before the last row: grows
        Assert.Equal("=SUM(A4:A7)", s.Text("A1"));
    }

    [Fact]
    public void Insert_columns_rewrites_letters_and_moves_widths()
    {
        var s = Ws(("A1", "1"), ("B1", "2"), ("C1", "=A1+B1"), ("D1", "=SUM(A1:C1)"));
        s.ColumnWidths["B"] = 150;
        s.ColumnWidths["D"] = 80;
        StructuralEdits.InsertColumns(One(s), 0, 1, 1);
        Assert.Equal("1", s.Text("A1"));
        Assert.Equal("", s.Text("B1"));
        Assert.Equal("2", s.Text("C1"));
        Assert.Equal("=A1+C1", s.Text("D1"));
        Assert.Equal("=SUM(A1:D1)", s.Text("E1"));
        Assert.False(s.ColumnWidths.ContainsKey("A"));
        Assert.Equal(150, s.ColumnWidths["C"]);
        Assert.Equal(80, s.ColumnWidths["E"]);
    }

    [Fact]
    public void Delete_rows_moves_cells_up_and_shrinks_ranges()
    {
        var s = Ws(("A1", "1"), ("A2", "2"), ("A3", "3"), ("A4", "4"), ("A5", "5"), ("B1", "=SUM(A1:A5)"), ("B6", "=A5"));
        s.RowHeights[3] = 40;
        s.RowHeights[5] = 60;
        StructuralEdits.DeleteRows(One(s), 0, 1, 2);   // delete rows 2 and 3
        Assert.Equal("4", s.Text("A2"));
        Assert.Equal("5", s.Text("A3"));
        Assert.Equal("=SUM(A1:A3)", s.Text("B1"));
        Assert.Equal("=A3", s.Text("B4"));
        Assert.False(s.RowHeights.ContainsKey(5));
        Assert.Equal(60, s.RowHeights[3]);
        Assert.False(s.RowHeights.ContainsKey(2) && s.RowHeights[2] == 40);
        Assert.Equal(N(10), Calc(s).GetValue(0, "B1"));
    }

    [Fact]
    public void References_to_deleted_cells_become_ref_errors_inside_the_formula_text()
    {
        var s = Ws(("A1", "1"), ("A2", "2"), ("A3", "3"), ("B1", "=A2+A3"), ("C1", "=SUM(A2:A2)"), ("D1", "=SUM(A1:A3)"), ("E1", "=A$2"), ("F1", "=A2:A3"));
        StructuralEdits.DeleteRows(One(s), 0, 1, 1);
        Assert.Equal("=#REF!+A2", s.Text("B1"));
        Assert.Equal("=SUM(#REF!)", s.Text("C1"));
        Assert.Equal("=SUM(A1:A2)", s.Text("D1"));
        Assert.Equal("=#REF!", s.Text("E1"));
        Assert.Equal("=A2:A2", s.Text("F1"));
        var c = Calc(s);
        Assert.Equal(E(SheetError.Ref), c.GetValue(0, "B1"));
        Assert.Equal(E(SheetError.Ref), c.GetValue(0, "C1"));
        Assert.Equal(N(4), c.GetValue(0, "D1"));
    }

    [Theory]
    [InlineData(2, 3, "=SUM(#REF!)")]    // rows 3-5 deleted: everything gone
    [InlineData(0, 3, "=SUM(A1:A2)")]    // rows 1-3: A3 gone, A4:A5 move up
    [InlineData(4, 5, "=SUM(A3:A4)")]    // rows 5-9: A5 gone
    [InlineData(3, 1, "=SUM(A3:A4)")]    // row 4: middle row of the range
    public void Deleting_rows_around_a_range(int at, int count, string expected)
    {
        var s = Ws(("D1", "=SUM(A3:A5)"));
        s.Cells["D4"] = new SheetCell { Value = "=SUM(A3:A5)" }; // whichever formula cell is not deleted is checked
        StructuralEdits.DeleteRows(One(s), 0, at, count);
        var cell = s.Cells.Values.First(c => c.Value!.StartsWith("=SUM"));
        Assert.Equal(expected, cell.Value);
    }

    [Fact]
    public void Delete_columns_with_dollars_and_cross_sheet_references()
    {
        var a = Ws("A", ("A1", "1"), ("B1", "2"), ("C1", "3"), ("D1", "=$C$1+$A$1"));
        var b = Ws("B", ("A1", "=A!C1"), ("A2", "=A!$B$1:C1"), ("A3", "=C1"), ("A4", "='A'!B1"));
        StructuralEdits.DeleteColumns(new[] { a, b }, 0, 1, 1); // delete column B of sheet A
        Assert.Equal("3", a.Text("B1"));
        Assert.Equal("=$B$1+$A$1", a.Text("C1"));
        Assert.Equal("=A!B1", b.Text("A1"));
        Assert.Equal("=A!$B$1:B1", b.Text("A2"));
        Assert.Equal("=C1", b.Text("A3"));       // unqualified: refers to sheet B itself, untouched
        Assert.Equal("=#REF!", b.Text("A4"));
    }

    [Fact]
    public void Insert_on_one_sheet_does_not_touch_other_sheets_own_references()
    {
        var a = Ws("A", ("A1", "=B!A1"), ("A2", "=A1"));
        var b = Ws("B", ("A1", "7"), ("B1", "=A1"));
        StructuralEdits.InsertRows(new[] { a, b }, 1, 0, 1); // insert at top of sheet B
        Assert.Equal("=B!A2", a.Text("A1"));
        Assert.Equal("=A1", a.Text("A2"));
        Assert.Equal("=A2", b.Text("B2"));
        var c = Calc(a, b);
        Assert.Equal(N(7), c.GetValue(0, "A1"));
    }

    [Fact]
    public void Frozen_panes_and_tables_follow()
    {
        var s = Ws(("A1", "h"));
        s.FrozenRows = 2; s.FrozenColumns = 1;
        var t = new SheetTable { Range = "B3:D10" };
        t.Conditions[1] = new ColumnFilter { Operator = FilterOperator.Equals, Value = "x" };
        t.Filters[2] = new HashSet<string> { "a" };
        s.Tables.Add(t);

        StructuralEdits.InsertRows(One(s), 0, 5, 2);        // inside the table: grows
        Assert.Equal("B3:D12", t.Range);
        Assert.Equal(2, s.FrozenRows);                      // below the frozen block
        StructuralEdits.InsertRows(One(s), 0, 0, 1);        // above everything: table moves, frozen block grows
        Assert.Equal("B4:D13", t.Range);
        Assert.Equal(3, s.FrozenRows);

        StructuralEdits.InsertColumns(One(s), 0, 2, 1);     // inside the table at column C: offsets >= 1 shift
        Assert.Equal("B4:E13", t.Range);
        Assert.True(t.Conditions.ContainsKey(2));
        Assert.True(t.Filters.ContainsKey(3));
        Assert.Equal(1, s.FrozenColumns);

        StructuralEdits.DeleteColumns(One(s), 0, 0, 1);     // column A: table moves left
        Assert.Equal("A4:D13", t.Range);
        Assert.True(t.Conditions.ContainsKey(2));
        Assert.Equal(0, s.FrozenColumns);
    }

    [Fact]
    public void Deleting_a_table_header_or_whole_table_removes_it_and_undo_brings_it_back()
    {
        var s = Ws(("A1", "1"));
        var t = new SheetTable { Range = "A3:B6" };
        t.Filters[0] = new HashSet<string> { "x" };
        s.Tables.Add(t);
        var undo = StructuralEdits.DeleteRows(One(s), 0, 2, 1); // header row
        Assert.Empty(s.Tables);
        undo.Undo();
        Assert.Single(s.Tables);
        Assert.Equal("A3:B6", s.Tables[0].Range);
        Assert.Contains("x", s.Tables[0].Filters[0]);

        StructuralEdits.DeleteRows(One(s), 0, 3, 1);            // a data row: table shrinks
        Assert.Equal("A3:B5", s.Tables[0].Range);
    }

    [Fact]
    public void Deleting_the_frozen_rows_shrinks_the_frozen_block()
    {
        var s = Ws(("A1", "1"));
        s.FrozenRows = 3;
        StructuralEdits.DeleteRows(One(s), 0, 1, 5);
        Assert.Equal(1, s.FrozenRows);
    }

    [Fact]
    public void Cells_pushed_past_the_last_row_are_dropped_and_come_back_on_undo()
    {
        var s = Ws(("A1048576", "x"), ("A1", "y"));
        var undo = StructuralEdits.InsertRows(One(s), 0, 0, 1);
        Assert.False(s.Cells.ContainsKey("A1048576") && s.Cells["A1048576"].Value == "y");
        Assert.Equal("y", s.Text("A2"));
        Assert.DoesNotContain(s.Cells.Values, c => c.Value == "x");
        undo.Undo();
        Assert.Equal("x", s.Text("A1048576"));
        Assert.Equal("y", s.Text("A1"));
    }

    [Fact]
    public void Undo_restores_everything_exactly_including_cross_sheet_formulas()
    {
        var a = Ws("A", ("A1", "1"), ("A2", "2"), ("A3", "=A1+A2"), ("B1", "=SUM(A1:A3)"));
        a.ColumnWidths["B"] = 90;
        a.RowHeights[2] = 33;
        a.FrozenRows = 1;
        a.Tables.Add(new SheetTable { Range = "A1:B3" });
        var b = Ws("B", ("A1", "=A!A2"), ("A2", "=A!A1:B3"));
        var sheets = new[] { a, b };
        string Snap() => string.Join("|", sheets.SelectMany(s => s.Cells.OrderBy(k => k.Key).Select(k => s.Name + k.Key + "=" + k.Value.Value)))
            + string.Join(",", a.ColumnWidths.Select(k => k.Key + k.Value)) + string.Join(",", a.RowHeights.Select(k => k.Key + ":" + k.Value))
            + a.FrozenRows + string.Join(",", a.Tables.Select(t => t.Range));
        var before = Snap();

        foreach (var edit in new Func<EditUndo>[]
        {
            () => StructuralEdits.InsertRows(sheets, 0, 1, 3),
            () => StructuralEdits.DeleteRows(sheets, 0, 0, 2),
            () => StructuralEdits.InsertColumns(sheets, 0, 0, 2),
            () => StructuralEdits.DeleteColumns(sheets, 0, 0, 1),
        })
        {
            var undo = edit();
            Assert.NotEqual(before, Snap());
            undo.Undo();
            Assert.Equal(before, Snap());
            undo.Undo(); // idempotent
            Assert.Equal(before, Snap());
        }
    }

    [Fact]
    public void Undo_keeps_the_same_cell_objects_so_formatting_survives()
    {
        var s = Ws(("A1", "1"), ("A2", "2"));
        s.Cells["A2"].Bold = true;
        var obj = s.Cells["A2"];
        var undo = StructuralEdits.DeleteRows(One(s), 0, 1, 1);
        Assert.False(s.Cells.ContainsKey("A2"));
        undo.Undo();
        Assert.Same(obj, s.Cells["A2"]);
        Assert.True(s.Cells["A2"].Bold);
    }

    [Fact]
    public void Recalculation_after_a_structural_edit_gives_the_same_results_as_before()
    {
        var s = Ws(("A1", "1"), ("A2", "2"), ("A3", "3"), ("B1", "=SUM(A1:A3)"), ("B2", "=A1*A3"));
        StructuralEdits.InsertRows(One(s), 0, 0, 5);
        StructuralEdits.InsertColumns(One(s), 0, 0, 1);
        var c = Calc(s);
        Assert.Equal(N(6), c.GetValue(0, "C6"));
        Assert.Equal(N(3), c.GetValue(0, "C7"));
    }

    [Fact]
    public void Invalid_arguments_do_nothing()
    {
        var s = Ws(("A1", "1"));
        StructuralEdits.InsertRows(One(s), 0, -1, 1).Undo();
        StructuralEdits.InsertRows(One(s), 0, 0, 0).Undo();
        StructuralEdits.DeleteRows(One(s), 5, 0, 1).Undo();
        Assert.Equal("1", s.Text("A1"));
    }
}

public class PerformanceTests
{
    [Fact]
    public void Changing_one_cell_in_a_full_100x26_sheet_recalculates_in_under_50_ms()
    {
        const int rows = 100, cols = 26;
        var s = new Worksheet();
        for (var r = 1; r <= rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var addr = CellAddress.ColumnName(c) + r;
                string value;
                if (r == 1) value = (c + 1).ToString();                       // numbers in row 1
                else if (c == 0) value = $"=A{r - 1}+1";                      // a chain down column A
                else if (c % 5 == 0) value = $"=SUM({CellAddress.ColumnName(c - 1)}{r - 1}:{CellAddress.ColumnName(c - 1)}{r})"; // range sums
                else value = $"=({CellAddress.ColumnName(c - 1)}{r}+{CellAddress.ColumnName(c)}{r - 1})/2"; // average of left and above
                s.Cells[addr] = new SheetCell { Value = value };
            }
        }
        var calc = new WorkbookCalculator(new[] { s });
        var sw = Stopwatch.StartNew();
        calc.Recalculate();
        var full = sw.Elapsed.TotalMilliseconds;
        Assert.Equal(2600 - 26, s.Cells.Values.Count(c => c.Value!.StartsWith('=')));

        // Warm up (JIT), then measure several edits and take the slowest.
        s.Cells["A1"].Value = "3";
        calc.CellChanged(0, "A1");
        calc.RecalculateDirty();

        double worst = 0;
        var dirtied = 0;
        for (var i = 0; i < 5; i++)
        {
            s.Cells["B1"].Value = (10 + i).ToString();
            sw.Restart();
            calc.CellChanged(0, "B1");
            dirtied = calc.RecalculateDirty().Count;
            // read a far corner so a lazy implementation cannot cheat
            var v = calc.GetValue(0, "Z100");
            sw.Stop();
            Assert.False(v.IsError);
            worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine($"[spreadsheet perf] full recalc of 2574 formulas: {full:F1} ms; one-cell change recalculated {dirtied} cells, worst of 5: {worst:F2} ms");
        Assert.True(dirtied > 1000, "the edit should fan out to most of the sheet");
        Assert.True(worst < 50, $"one-cell recalculation took {worst:F1} ms");

        // the incremental result equals a from-scratch calculation
        var fresh = new WorkbookCalculator(new[] { s });
        fresh.Recalculate();
        foreach (var addr in new[] { "Z100", "M50", "F20", "B100", "A100" })
            Assert.Equal(fresh.GetValue(0, addr), calc.GetValue(0, addr));
    }
}
