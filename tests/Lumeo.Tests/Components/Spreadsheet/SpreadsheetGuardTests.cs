using System.Diagnostics;
using Bunit;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>ReadOnly stops every entry point that changes anything, and one area cap bounds every operation.</summary>
public class SpreadsheetGuardTests : SpreadsheetTestBase
{
    private (IRenderedComponent<Lumeo.Spreadsheet> Cut, List<Worksheet> Sheets) EditedThenReadOnly()
    {
        var sheets = Book(Sheet("One", ("A1", "1"), ("B1", "2")), Sheet("Two"));
        var cut = Render(sheets);
        cut.InvokeAsync(() => cut.Instance.SetCellAsync("C1", "3")).GetAwaiter().GetResult();   // something to undo
        cut.InvokeAsync(() => cut.Instance.UndoAsync()).GetAwaiter().GetResult();               // and something to redo
        cut.InvokeAsync(() => cut.Instance.SetCellAsync("C1", "4")).GetAwaiter().GetResult();
        cut.InvokeAsync(() => cut.Instance.UndoAsync()).GetAwaiter().GetResult();
        cut.Render(p => { p.Add(s => s.Sheets, sheets); p.Add(s => s.ReadOnly, true); });
        return (cut, sheets);
    }

    private static string Snapshot(List<Worksheet> sheets) =>
        string.Join("|", sheets.Select(s => s.Name + ":" + string.Join(",", s.Cells.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value.Value}/{c.Value.Bold}"))));

    [Fact]
    public async Task Redo_Is_Blocked_When_ReadOnly_Was_Turned_On_After_Edits()
    {
        var (cut, sheets) = EditedThenReadOnly();
        var before = Snapshot(sheets);
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        await Key(cut, "y", ctrl: true);
        Assert.Equal(before, Snapshot(sheets));
    }

    [Fact]
    public async Task Undo_Is_Blocked_When_ReadOnly_Was_Turned_On_After_Edits()
    {
        var sheets = Book(Sheet("One", ("A1", "1")));
        var cut = Render(sheets);
        await cut.InvokeAsync(() => cut.Instance.SetCellAsync("A1", "99"));
        cut.Render(p => { p.Add(s => s.Sheets, sheets); p.Add(s => s.ReadOnly, true); });
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        await Key(cut, "z", ctrl: true);
        Assert.Equal("99", sheets[0].Cells["A1"].Value);
    }

    [Fact]
    public async Task Every_Mutating_Entry_Point_Does_Nothing_When_ReadOnly()
    {
        var (cut, sheets) = EditedThenReadOnly();
        var before = Snapshot(sheets);
        await cut.InvokeAsync(() => cut.Instance.SetCellAsync("D4", "x"));
        await cut.InvokeAsync(() => cut.Instance.PasteTextAsync("7\t8"));
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await Key(cut, "Enter", editText: "typed");
        await Key(cut, "F2");
        await cut.InvokeAsync(() => cut.Instance.PointerDoubleClickAsync(0, 0));
        await Key(cut, "Delete");
        await Key(cut, "Backspace");
        await Key(cut, "b", ctrl: true);
        await Key(cut, "i", ctrl: true);
        await Key(cut, "u", ctrl: true);
        await Key(cut, "x", ctrl: true);
        await cut.InvokeAsync(() => cut.Instance.CommitFormulaBarAsync("z", 0, 0, 0));
        await cut.InvokeAsync(() => cut.Instance.RenameSheetAsync(0, "Renamed"));
        await cut.InvokeAsync(() => cut.Instance.RemoveSheetAsync(1));
        await cut.InvokeAsync(() => cut.Instance.MoveSheetAsync(0, 1));
        await cut.InvokeAsync(() => cut.Instance.RequestDeleteSheetAsync(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cut.InvokeAsync(() => cut.Instance.AddSheetAsync()));
        Assert.Empty(cut.FindAll("[role=alertdialog]"));
        Assert.Empty(cut.FindAll(".ss-editor"));
        Assert.Equal(before, Snapshot(sheets));
        Assert.Equal(2, sheets.Count);
    }

    // ── the area cap ─────────────────────────────────────────────────────────────────────

    private IRenderedComponent<Lumeo.Spreadsheet> Huge(out List<Worksheet> sheets)
    {
        sheets = Book(Sheet("Sheet1", ("A1", "1"), ("B2", "text"), ("C3", "=A1+1")));
        return Render(sheets, p => { p.Add(s => s.Rows, 1_000_000); p.Add(s => s.Columns, 26); });
    }

    [Fact]
    public async Task Copying_Everything_Copies_Only_The_Used_Part_And_Is_Fast()
    {
        var cut = Huge(out _);
        await Key(cut, "a", ctrl: true);
        var memory = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        await Key(cut, "c", ctrl: true);
        sw.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - memory;
        Assert.Equal("1\t\t\n\ttext\t\n\t\t2", cut.Instance.ClipboardText);
        Assert.True(sw.ElapsedMilliseconds < 2000, sw.ElapsedMilliseconds + " ms");
        Assert.True(allocated < 64_000_000, allocated + " bytes");
    }

    [Fact]
    public async Task Any_Selection_Shape_Is_Clamped_To_The_Used_Bounds_On_Copy()
    {
        var cut = Huge(out _);
        await Select(cut, "A1:Z900000");
        await Key(cut, "c", ctrl: true);
        Assert.Equal("1\t\t\n\ttext\t\n\t\t2", cut.Instance.ClipboardText);
    }

    [Fact]
    public async Task Filling_A_Huge_Selection_Is_Refused_And_Announced()
    {
        var cut = Huge(out var sheets);
        await Key(cut, "a", ctrl: true);
        var sw = Stopwatch.StartNew();
        await Paste(cut, "7");
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 2000);
        Assert.Equal("1", sheets[0].Cells["A1"].Value);
        Assert.Equal(3, sheets[0].Cells.Count);
        Assert.Contains("too large", cut.Find("[role=status]").TextContent);
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    [Fact]
    public async Task The_Refusal_Is_Localised()
    {
        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var cut = Huge(out _);
            await Key(cut, "a", ctrl: true);
            await Paste(cut, "7");
            Assert.Contains("zu groß", cut.Find("[role=status]").TextContent);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public async Task Delete_On_Everything_Is_Bounded_By_The_Cells_That_Exist()
    {
        var cut = Huge(out var sheets);
        await Key(cut, "a", ctrl: true);
        var sw = Stopwatch.StartNew();
        await Key(cut, "Delete");
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 2000);
        Assert.Empty(sheets[0].Cells);
    }

    [Fact]
    public async Task Formatting_A_Huge_Selection_Is_Refused()
    {
        var cut = Huge(out var sheets);
        await Key(cut, "a", ctrl: true);
        await Key(cut, "b", ctrl: true);
        Assert.False(sheets[0].Cells["A1"].Bold);
        Assert.Contains("too large", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task A_Selection_Within_The_Cap_Still_Fills()
    {
        var cut = Render(configure: p => { p.Add(s => s.Rows, 1000); p.Add(s => s.Columns, 26); });
        await Select(cut, "A1:Z100");
        await Paste(cut, "5");
        Assert.Equal(2600, cut.Instance.Sheets[0].Cells.Count);
    }

    [Fact]
    public async Task A_Paste_Of_Many_Cells_Past_The_Cap_Is_Refused()
    {
        var cut = Render(configure: p => { p.Add(s => s.Rows, 1_000_000); });
        var big = string.Join("\n", Enumerable.Range(0, 5000).Select(_ => string.Join("\t", Enumerable.Repeat("1", 26))));
        await Paste(cut, big);                       // 130,000 cells
        Assert.Empty(cut.Instance.Sheets[0].Cells);
        Assert.Contains("too large", cut.Find("[role=status]").TextContent);
    }
}
