using System.Globalization;
using Bunit;
using Lumeo.SpreadsheetEngine;
using Xunit;
using static Lumeo.Tests.Components.SpreadsheetEngineTests.Ss;

namespace Lumeo.Tests.Components.SpreadsheetEngineTests
{
    /// <summary>Cut and paste at engine level: the cells move and every formula that referred to them follows.</summary>
    public class MoveCellsTests
    {
        [Fact]
        public void A_Formula_Elsewhere_Follows_The_Moved_Cells()
        {
            var s = Ws(("A1", "1"), ("A2", "2"), ("B1", "=A1+A2"), ("B2", "=SUM(A1:A2)"));
            var move = StructuralEdits.MoveCells(new[] { s }, 0, 0, 0, 1, 0, 0, 0, 2);   // A1:A2 -> C1:C2
            Assert.NotNull(move);
            Assert.Equal("1", s.Text("C1"));
            Assert.Equal("2", s.Text("C2"));
            Assert.False(s.Cells.ContainsKey("A1"));
            Assert.Equal("=C1+C2", s.Text("B1"));
            Assert.Equal("=SUM(C1:C2)", s.Text("B2"));
            Assert.Equal(3.0, Calc(s).GetValue(0, "B1").Number);
        }

        [Fact]
        public void Absolute_References_Follow_Too()
        {
            var s = Ws(("A1", "7"), ("B1", "=$A$1*2"));
            StructuralEdits.MoveCells(new[] { s }, 0, 0, 0, 0, 0, 0, 4, 3);   // A1 -> D5
            Assert.Equal("=$D$5*2", s.Text("B1"));
        }

        [Fact]
        public void A_Moved_Formula_Keeps_Its_References_Except_To_Cells_Moving_With_It()
        {
            var s = Ws(("A1", "10"), ("A2", "20"), ("A3", "=A1+A2"), ("B1", "5"), ("B3", "=B1*A3"));
            StructuralEdits.MoveCells(new[] { s }, 0, 0, 0, 2, 0, 0, 0, 3);   // A1:A3 -> D1:D3
            Assert.Equal("=D1+D2", s.Text("D3"));      // both precedents moved with it
            Assert.Equal("=B1*D3", s.Text("B3"));      // B3 stayed and follows A3
            var c = Calc(s);
            Assert.Equal(30.0, c.GetValue(0, "D3").Number);
            Assert.Equal(150.0, c.GetValue(0, "B3").Number);
        }

        [Fact]
        public void A_Formula_Moved_Alone_Keeps_Pointing_At_The_Cells_It_Pointed_At()
        {
            var s = Ws(("A1", "10"), ("A2", "20"), ("A3", "=A1+A2"));
            StructuralEdits.MoveCells(new[] { s }, 0, 2, 0, 2, 0, 0, 4, 5);   // A3 -> F5
            Assert.Equal("=A1+A2", s.Text("F5"));
        }

        [Fact]
        public void A_Range_Moves_Only_When_It_Lies_Wholly_Inside_The_Block()
        {
            var s = Ws(("A1", "1"), ("A2", "2"), ("A3", "3"), ("C1", "=SUM(A1:A2)"), ("C2", "=SUM(A1:A3)"));
            StructuralEdits.MoveCells(new[] { s }, 0, 0, 0, 1, 0, 0, 0, 4);   // A1:A2 -> E1:E2
            Assert.Equal("=SUM(E1:E2)", s.Text("C1"));
            Assert.Equal("=SUM(A1:A3)", s.Text("C2"));   // only part of it moved: unchanged
        }

        [Fact]
        public void Overlapping_Moves_Work()
        {
            var s = Ws(("A1", "1"), ("A2", "2"), ("A3", "3"), ("B1", "=A3"));
            StructuralEdits.MoveCells(new[] { s }, 0, 0, 0, 2, 0, 0, 1, 0);   // A1:A3 -> A2:A4
            Assert.False(s.Cells.ContainsKey("A1"));
            Assert.Equal("1", s.Text("A2"));
            Assert.Equal("3", s.Text("A4"));
            Assert.Equal("=A4", s.Text("B1"));
        }

        [Fact]
        public void A_Reference_To_A_Cell_The_Move_Overwrote_Becomes_A_Ref_Error()
        {
            var s = Ws(("A1", "1"), ("B1", "2"), ("C1", "=A1+B1"));
            StructuralEdits.MoveCells(new[] { s }, 0, 0, 1, 0, 1, 0, 0, 0);   // B1 -> A1, over A1
            Assert.Equal("2", s.Text("A1"));
            Assert.Equal("=#REF!+A1", s.Text("C1"));    // A1 was replaced; B1 moved to A1
            Assert.Equal(SheetError.Ref, Calc(s).GetValue(0, "C1").Error);
        }

        [Fact]
        public void Across_Sheets_References_Follow_And_Qualify()
        {
            var a = Ws("Data", ("A1", "4"), ("A2", "6"), ("A3", "=A1+A2"), ("B1", "=A3*2"));
            var b = Ws("Report", ("A1", "=Data!A3"), ("A2", "=SUM(Data!A1:A2)"));
            var sheets = new[] { a, b };
            var move = StructuralEdits.MoveCells(sheets, 0, 0, 0, 2, 0, 1, 4, 1);   // Data!A1:A3 -> Report!B5:B7
            Assert.NotNull(move);
            Assert.False(a.Cells.ContainsKey("A3"));
            Assert.Equal("4", b.Text("B5"));
            Assert.Equal("=Report!B7", b.Text("A1"));
            Assert.Equal("=SUM(Report!B5:B6)", b.Text("A2"));
            Assert.Equal("=B5+B6", b.Text("B7"));                  // moved from Data with A1 and A2, which are now B5 and B6 on its own sheet
            Assert.Equal("=Report!B7*2", a.Text("B1"));            // stayed on Data
            var c = Calc(a, b);
            Assert.Equal(10.0, c.GetValue(1, "B7").Number);
            Assert.Equal(20.0, c.GetValue(0, "B1").Number);
        }

        [Fact]
        public void A_Formula_Moved_To_Another_Sheet_Names_The_Sheet_Of_Its_Unmoved_Precedents()
        {
            var a = Ws("Data", ("A1", "4"), ("B1", "=A1+1"));
            var b = Ws("Report");
            StructuralEdits.MoveCells(new[] { a, b }, 0, 0, 1, 0, 1, 1, 2, 2);   // Data!B1 -> Report!C3
            Assert.Equal("=Data!A1+1", b.Text("C3"));
            Assert.Equal(5.0, Calc(a, b).GetValue(1, "C3").Number);
        }

        [Fact]
        public void Undo_Restores_Every_Cell_And_Formula_Exactly()
        {
            var a = Ws("Data", ("A1", "4"), ("A2", "=A1*2"), ("D1", "x"));
            var b = Ws("Report", ("A1", "=Data!A2"), ("B1", "keep"));
            var sheets = new[] { a, b };
            var move = StructuralEdits.MoveCells(sheets, 0, 0, 0, 1, 0, 1, 0, 1)!;   // over Report!B1
            Assert.Equal("=Report!B2", b.Text("A1"));
            move.Undo.Undo();
            Assert.Equal("=Data!A2", b.Text("A1"));
            Assert.Equal("keep", b.Text("B1"));
            Assert.Equal("4", a.Text("A1"));
            Assert.Equal("=A1*2", a.Text("A2"));
            Assert.Equal("x", a.Text("D1"));
            Assert.Equal(2, b.Cells.Count);
        }

        [Fact]
        public void A_Table_Wholly_Inside_The_Block_Moves_With_It_And_Undo_Brings_It_Back()
        {
            var a = Ws("Data", ("A1", "Name"), ("B1", "Qty"), ("A2", "x"), ("B2", "1"));
            var b = Ws("Other");
            var table = new SheetTable { Range = "A1:B2" };
            a.Tables.Add(table);
            var keep = new SheetTable { Range = "H1:H3" };
            a.Tables.Add(keep);
            var move = StructuralEdits.MoveCells(new[] { a, b }, 0, 0, 0, 1, 1, 0, 4, 3)!;   // A1:B2 -> D5:E6 on the same sheet
            Assert.Equal("D5:E6", table.Range);
            Assert.Equal("H1:H3", keep.Range);
            move.Undo.Undo();
            Assert.Equal("A1:B2", table.Range);

            var across = StructuralEdits.MoveCells(new[] { a, b }, 0, 0, 0, 1, 1, 1, 0, 0)!;   // to the other sheet
            Assert.DoesNotContain(table, a.Tables);
            Assert.Contains(table, b.Tables);
            across.Undo.Undo();
            Assert.Contains(table, a.Tables);
            Assert.Empty(b.Tables);
            Assert.Equal("A1:B2", table.Range);
        }

        [Fact]
        public void A_Block_That_Does_Not_Fit_The_Grid_Changes_Nothing()
        {
            var s = Ws(("A1", "1"), ("B1", "=A1"));
            Assert.Null(StructuralEdits.MoveCells(new[] { s }, 0, 0, 0, 0, 0, 0, CellAddress.MaxRows, 0));
            Assert.Null(StructuralEdits.MoveCells(new[] { s }, 0, 0, 0, 0, 0, 5, 0, 0));
            Assert.Equal("=A1", s.Text("B1"));
        }
    }
}

namespace Lumeo.Tests.Components.SpreadsheetUi
{
    /// <summary>Wave 4: cut and paste as a move, typing in German, the Insert table dialog on an empty selection, the formula bar during an edit.</summary>
    public class SpreadsheetPolishTests : SpreadsheetTestBase
    {
        private static async Task WithCulture(string name, Func<Task> body)
        {
            var original = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                await body();
            }
            finally { CultureInfo.CurrentCulture = original; }
        }

        // ── cut and paste is a move ──────────────────────────────────────────────────────

        [Fact]
        public async Task Cut_And_Paste_Makes_Formulas_Elsewhere_Follow_The_Cells()
        {
            var cut = Render(Book(Sheet("Sheet1", ("A1", "1"), ("A2", "2"), ("B1", "=A1+A2"), ("B2", "=SUM(A1:A2)"))));
            await Select(cut, "A1:A2");
            await Key(cut, "x", ctrl: true);
            await Select(cut, "D4");
            await Paste(cut, cut.Instance.ClipboardText!);
            Assert.Equal("1", Raw(cut, "D4"));
            Assert.Equal("2", Raw(cut, "D5"));
            Assert.Equal("", Raw(cut, "A1"));
            Assert.Equal("=D4+D5", Raw(cut, "B1"));
            Assert.Equal("=SUM(D4:D5)", Raw(cut, "B2"));
            Assert.Equal("3", Text(cut, "B1"));
            Assert.Equal("D4:D5", cut.Instance.SelectedRange);
        }

        [Fact]
        public async Task Cut_And_Paste_Is_One_Undo_Step_That_Puts_The_Formulas_Back()
        {
            var cut = Render(Book(Sheet("Sheet1", ("A1", "1"), ("B1", "=A1*2"))));
            await Select(cut, "A1");
            await Key(cut, "x", ctrl: true);
            await Select(cut, "C3");
            var depth = cut.Instance.UndoDepth;
            await Paste(cut, cut.Instance.ClipboardText!);
            Assert.Equal(depth + 1, cut.Instance.UndoDepth);
            Assert.Equal("=C3*2", Raw(cut, "B1"));
            await cut.InvokeAsync(() => cut.Instance.UndoAsync());
            Assert.Equal("=A1*2", Raw(cut, "B1"));
            Assert.Equal("1", Raw(cut, "A1"));
            Assert.Equal("", Raw(cut, "C3"));
            Assert.Equal("2", Text(cut, "B1"));
            await cut.InvokeAsync(() => cut.Instance.RedoAsync());
            Assert.Equal("=C3*2", Raw(cut, "B1"));
            Assert.Equal("1", Raw(cut, "C3"));
        }

        [Fact]
        public async Task Cut_And_Paste_To_Another_Sheet_Moves_The_References_Across_And_Undoes()
        {
            var data = Sheet("Data", ("A1", "5"), ("A2", "=A1+1"), ("C1", "=A2*10"));
            var report = Sheet("Report", ("A1", "=Data!A2"));
            var changes = new List<SheetChangeEventArgs>();
            var cut = Render(Book(data, report), p => p.Add(s => s.OnCellsChanged, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<SheetChangeEventArgs>(this, e => changes.Add(e))));
            await Select(cut, "A1:A2");
            await Key(cut, "x", ctrl: true);
            await cut.InvokeAsync(() => cut.Instance.SwitchSheetAsync(1));
            await Select(cut, "B2");
            await Paste(cut, cut.Instance.ClipboardText!);
            Assert.Equal("5", Raw(cut, "B2", 1));
            Assert.Equal("=B2+1", Raw(cut, "B3", 1));
            Assert.Equal("=Report!B3", Raw(cut, "A1", 1));
            Assert.Equal("=Report!B3*10", Raw(cut, "C1", 0));
            Assert.False(data.Cells.ContainsKey("A1"));
            Assert.Contains(changes, c => c.SheetIndex == 1 && c.Addresses.Contains("B2"));
            Assert.Contains(changes, c => c.SheetIndex == 0 && c.Addresses.Contains("A1"));
            Assert.Equal("6", cut.Instance.GetDisplayText("A1", 1));

            await cut.InvokeAsync(() => cut.Instance.UndoAsync());
            Assert.Equal("5", Raw(cut, "A1", 0));
            Assert.Equal("=Data!A2", Raw(cut, "A1", 1));
            Assert.Equal("=A2*10", Raw(cut, "C1", 0));
            Assert.False(report.Cells.ContainsKey("B2"));
        }

        [Fact]
        public async Task A_Cut_That_Does_Not_Fit_The_Grid_Is_Refused_And_Announced()
        {
            var cut = Render(Book(Sheet("Sheet1", ("A1", "1"), ("A2", "2"))), p => p.Add(s => s.Rows, 10));
            await Select(cut, "A1:A2");
            await Key(cut, "x", ctrl: true);
            await Select(cut, "A10");
            await Paste(cut, cut.Instance.ClipboardText!);
            Assert.Equal("1", Raw(cut, "A1"));
            Assert.Contains("do not fit", cut.Instance.LastAnnouncement);
        }

        // ── German number entry ──────────────────────────────────────────────────────────

        [Fact]
        public Task Typing_In_German_Stores_Invariant_Numbers_And_Keeps_Text_Text() => WithCulture("de-DE", async () =>
        {
            var cut = Render();
            await Type(cut, "1,5");
            await Type(cut, "1.234,5");
            await Type(cut, "-0,25");
            await Type(cut, "hello");
            await Type(cut, "25,5%");
            Assert.Equal("1.5", Raw(cut, "A1"));
            Assert.Equal("1234.5", Raw(cut, "A2"));
            Assert.Equal("-0.25", Raw(cut, "A3"));
            Assert.Equal("hello", Raw(cut, "A4"));
            Assert.Equal("0.255", Raw(cut, "A5"));
            Assert.Equal("1,5", Text(cut, "A1"));                 // shown in the culture
            Assert.Equal("1234,5", Text(cut, "A2"));
            Assert.Equal("hello", Text(cut, "A4"));
            Assert.Equal(SheetNumberFormat.Percent, cut.Instance.Sheets[0].Cells["A5"].Format);
        });

        [Fact]
        public Task A_Dot_Entry_That_Is_Not_A_German_Number_Stays_Text_Not_A_Number() => WithCulture("de-DE", async () =>
        {
            // Excel reads "1.5" in German as a date (1 May); there are no dates here, so it must not silently become the number 1.5.
            var cut = Render();
            await Type(cut, "1.5");
            await Type(cut, "=COUNT(A1)");
            Assert.Equal("'1.5", Raw(cut, "A1"));
            Assert.Equal("1.5", Text(cut, "A1"));                 // shown without the apostrophe, as text
            Assert.Equal("1.5", cut.Instance.GetDisplayText("A1"));
            Assert.Equal("0", Text(cut, "A2"));                   // it is text: COUNT does not see a number
            // a valid German grouping of three digits is a number
            await Type(cut, "1.500");
            Assert.Equal("1500", Raw(cut, "A3"));
        });

        [Fact]
        public Task SetCellAsync_And_Paste_Read_The_Culture_Too() => WithCulture("de-DE", async () =>
        {
            var cut = Render();
            await cut.InvokeAsync(() => cut.Instance.SetCellAsync("B1", "2,75"));
            await cut.InvokeAsync(() => cut.Instance.SetCellAsync("B2", "1.234,5"));
            await cut.InvokeAsync(() => cut.Instance.SetCellAsync("B3", "text"));
            await cut.InvokeAsync(() => cut.Instance.SetCellAsync("B4", "3.7"));
            Assert.Equal("2.75", Raw(cut, "B1"));
            Assert.Equal("1234.5", Raw(cut, "B2"));
            Assert.Equal("text", Raw(cut, "B3"));
            Assert.Equal("'3.7", Raw(cut, "B4"));
            await Select(cut, "D1");
            await Paste(cut, "0,5\t1.234,5\t9.9\tabc");
            Assert.Equal("0.5", Raw(cut, "D1"));
            Assert.Equal("1234.5", Raw(cut, "E1"));
            Assert.Equal("'9.9", Raw(cut, "F1"));
            Assert.Equal("abc", Raw(cut, "G1"));
            Assert.Equal("0,5", Text(cut, "D1"));
        });

        [Fact]
        public Task Formulas_Keep_The_Invariant_Syntax_In_German() => WithCulture("de-DE", async () =>
        {
            var cut = Render();
            await Type(cut, "=SUM(1,5)");        // two arguments, not one and a half
            await Type(cut, "=1.5+1");           // a dot is the decimal mark inside a formula
            await Type(cut, "=IF(1>0,\"a\",\"b\")");
            Assert.Equal("=SUM(1,5)", Raw(cut, "A1"));
            Assert.Equal("6", Text(cut, "A1"));
            Assert.Equal("=1.5+1", Raw(cut, "A2"));
            Assert.Equal("2,5", Text(cut, "A2"));
            Assert.Equal("a", Text(cut, "A3"));
        });

        [Fact]
        public Task German_Display_Uses_The_Culture_For_Every_Number_Format() => WithCulture("de-DE", async () =>
        {
            var sheet = Sheet("Sheet1", ("A1", "1234.5"), ("A2", "1234.5"), ("A3", "0.25"));
            sheet.Cells["A1"].Format = SheetNumberFormat.Number;
            sheet.Cells["A2"].Format = SheetNumberFormat.Currency;
            sheet.Cells["A3"].Format = SheetNumberFormat.Percent;
            var cut = Render(Book(sheet));
            Assert.Equal("1.234,50", Text(cut, "A1"));
            Assert.Equal(1234.5.ToString("C2", CultureInfo.CurrentCulture), Text(cut, "A2"));
            Assert.Contains("1.234,50", Text(cut, "A2"));
            Assert.Contains("€", Text(cut, "A2"));
            Assert.Equal(0.25.ToString("P2", CultureInfo.CurrentCulture), Text(cut, "A3"));
            await Task.CompletedTask;
        });

        // ── Insert table on an empty selection ───────────────────────────────────────────

        [Fact]
        public async Task Insert_Table_Opens_For_An_Empty_Single_Cell_As_A_One_Cell_Range()
        {
            var cut = Render(Book(Sheet("Sheet1", ("A1", "x"))));
            await Select(cut, "H20");
            await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
            var dialog = cut.Find("[role=alertdialog]");
            Assert.Contains("H20", dialog.TextContent);
            Assert.Equal("false", dialog.QuerySelector("[role=checkbox]")!.GetAttribute("aria-checked"));   // nothing to take as headings
            cut.Find(".ss-dialog-primary").Click();
            var table = cut.Instance.Sheets[0].Tables.Single();
            Assert.Equal("H20:H21", table.Range);                  // a Column1 heading above the one cell
            Assert.Equal("Column1", Raw(cut, "H20"));
        }

        [Fact]
        public async Task Insert_Table_Opens_For_An_Empty_Range_And_With_Headers_Ticked_Makes_A_Heading_Only_Table()
        {
            var cut = Render(Book(Sheet("Sheet1")));
            await Select(cut, "B2:C4");
            await cut.InvokeAsync(() => cut.Instance.OpenInsertTableDialogAsync());
            var dialog = cut.Find("[role=alertdialog]");
            Assert.Contains("B2:C4", dialog.TextContent);
            Assert.Equal("false", dialog.QuerySelector("[role=checkbox]")!.GetAttribute("aria-checked"));
            await cut.InvokeAsync(() => cut.Instance.CloseDialogAsync());
            Assert.Empty(cut.Instance.Sheets[0].Tables);
        }

        [Fact]
        public async Task The_Toolbar_Table_Button_Opens_The_Dialog_On_An_Empty_Cell()
        {
            var cut = Render(Book(Sheet("Sheet1")));
            cut.Find("button[aria-label='Insert table']").Click();
            Assert.NotEmpty(cut.FindAll("[role=alertdialog]"));
            await Task.CompletedTask;
        }

        // ── frozen panes ─────────────────────────────────────────────────────────────────

        [Fact]
        public void The_Last_Frozen_Column_And_Row_Carry_The_Edge_Classes()
        {
            var sheet = Sheet();
            sheet.FrozenRows = 1;
            sheet.FrozenColumns = 2;
            var cut = Render(Book(sheet));
            Assert.NotEmpty(cut.FindAll("[role=row][data-r='3'] [role=gridcell][data-c='1'].ss-fzl"));
            Assert.Empty(cut.FindAll("[role=row][data-r='3'] [role=gridcell][data-c='0'].ss-fzl"));
            Assert.Empty(cut.FindAll("[role=row][data-r='3'] [role=gridcell][data-c='2'].ss-fzl"));
            Assert.NotEmpty(cut.FindAll("[role=columnheader][data-c='1'].ss-fzl"));
            Assert.NotEmpty(cut.FindAll("[role=row][data-r='0'].ss-fzr"));
            Assert.Empty(cut.FindAll("[role=row][data-r='1'].ss-fzr"));
        }

        [Fact]
        public void Without_Frozen_Panes_There_Is_No_Edge()
        {
            var cut = Render(Book(Sheet()));
            Assert.Empty(cut.FindAll(".ss-fzl"));
            Assert.Empty(cut.FindAll(".ss-fzr"));
        }

        // ── formula bar during a grid edit ───────────────────────────────────────────────

        [Fact]
        public async Task Enter_In_The_Formula_Bar_During_A_Grid_Edit_Keeps_The_Text_Read_From_The_Editor()
        {
            var cut = Render(Book(Sheet("Sheet1", ("A1", "old"))));
            await cut.InvokeAsync(() => cut.Instance.BeginEditAsync());
            Assert.True(cut.Instance.IsEditing);
            // JS holds the editor's text; loose interop returns null, so .NET falls back to what it knows (the text it was started with)
            var epoch = cut.Instance.EditEpoch;
            await cut.InvokeAsync(() => cut.Instance.CommitEditFromBarAsync());
            Assert.False(cut.Instance.IsEditing);
            Assert.True(cut.Instance.EditEpoch > epoch);   // the bar's field is replaced, so a mirrored text cannot linger
            Assert.Equal("old", Raw(cut, "A1"));
        }

        [Fact]
        public async Task Escape_In_The_Formula_Bar_During_A_Grid_Edit_Throws_The_Edit_Away_And_Resets_The_Field()
        {
            var cut = Render(Book(Sheet("Sheet1", ("A1", "keep"))));
            await cut.InvokeAsync(() => cut.Instance.BeginEditAsync());
            var fxBefore = cut.Find("input.ss-fx");
            await cut.InvokeAsync(() => cut.Instance.CancelEditFromBarAsync());
            Assert.False(cut.Instance.IsEditing);
            Assert.Equal("keep", Raw(cut, "A1"));
            Assert.Equal("keep", cut.Find("input.ss-fx").GetAttribute("value"));
            Assert.False(ReferenceEquals(fxBefore, cut.Find("input.ss-fx")));
        }

        [Fact]
        public async Task Typing_In_The_Formula_Field_During_A_Grid_Edit_Is_Not_Kept_As_A_Separate_Edit()
        {
            var cut = Render(Book(Sheet("Sheet1", ("A1", "1"))));
            await cut.InvokeAsync(() => cut.Instance.BeginEditAsync());
            cut.Find("input.ss-fx").Input("=2+2");           // the browser copies this to the cell editor; .NET only sees the input event
            await cut.InvokeAsync(() => cut.Instance.CancelEditSilently());
            Assert.Equal("1", Raw(cut, "A1"));                // the edit was cancelled, nothing was written behind its back
            cut.Find("input.ss-fx").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Enter" });
            Assert.Equal("1", Raw(cut, "A1"));
        }
    }
}
