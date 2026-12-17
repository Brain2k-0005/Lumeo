using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

public class SpreadsheetReadOnlyTests : SpreadsheetTestBase
{
    private List<Worksheet> Book2() => Book(Sheet("One", ("A1", "1"), ("B1", "=A1+1")), Sheet("Two"));

    [Fact]
    public void The_Grid_Says_It_Is_Read_Only_And_Stays_In_The_Tab_Order()
    {
        var cut = Render(Book2(), p => p.Add(s => s.ReadOnly, true));
        Assert.Equal("true", Grid(cut).GetAttribute("aria-readonly"));
        Assert.Equal("0", Grid(cut).GetAttribute("tabindex"));
        Assert.Equal("2", Text(cut, "B1"));
    }

    [Fact]
    public async Task Cells_Can_Still_Be_Selected_And_Copied()
    {
        var cut = Render(Book2(), p => p.Add(s => s.ReadOnly, true));
        await Select(cut, "A1:B1");
        await Key(cut, "ArrowDown");
        Assert.Equal("A2", cut.Instance.ActiveCell);
        await Select(cut, "A1:B1");
        await Key(cut, "c", ctrl: true);
        Assert.Equal("1\t2", cut.Instance.ClipboardText);
    }

    [Fact]
    public async Task Typing_Editing_Clearing_Pasting_Formatting_And_Cutting_Change_Nothing()
    {
        var sheets = Book2();
        var cut = Render(sheets, p => p.Add(s => s.ReadOnly, true));
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        Assert.Empty(cut.FindAll(".ss-editor"));
        await Key(cut, "F2");
        await Key(cut, "Enter");
        Assert.Empty(cut.FindAll(".ss-editor"));
        await Key(cut, "Delete");
        await Key(cut, "b", ctrl: true);
        await Paste(cut, "99");
        await Key(cut, "x", ctrl: true);
        await cut.InvokeAsync(() => cut.Instance.PointerDoubleClickAsync(0, 0));
        Assert.Equal("1", sheets[0].Cells["A1"].Value);
        Assert.False(sheets[0].Cells["A1"].Bold);
        Assert.Equal(0, cut.Instance.UndoDepth);
        Assert.False(await cut.InvokeAsync(() => cut.Instance.SetCellAsync("C1", "x")));
        Assert.False(sheets[0].Cells.ContainsKey("C1"));
    }

    [Fact]
    public async Task Sheets_Cannot_Be_Added_Renamed_Moved_Or_Deleted()
    {
        var sheets = Book2();
        var cut = Render(sheets, p => p.Add(s => s.ReadOnly, true));
        Assert.Empty(cut.FindAll("button[aria-label='Add sheet']"));
        Assert.Empty(cut.FindAll("button[aria-label='Sheet options']"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cut.InvokeAsync(() => cut.Instance.AddSheetAsync()));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.RenameSheetAsync(0, "X")));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.RemoveSheetAsync(1)));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.MoveSheetAsync(0, 1)));
        cut.FindAll("[role=tab]")[0].DoubleClick();
        Assert.Empty(cut.FindAll("input.ss-tab-rename"));
        Assert.Equal(new[] { "One", "Two" }, sheets.Select(s => s.Name));
    }

    [Fact]
    public void The_Tabs_Still_Switch_Sheets()
    {
        var cut = Render(Book2(), p => p.Add(s => s.ReadOnly, true));
        cut.FindAll("[role=tab]")[1].Click();
        Assert.Equal("Two", cut.Instance.ActiveSheet.Name);
    }

    [Fact]
    public void The_Formula_Bar_Is_Read_Only_But_Reachable()
    {
        var cut = Render(Book2(), p => p.Add(s => s.ReadOnly, true));
        var fx = cut.Find("input.ss-fx");
        Assert.True(fx.HasAttribute("readonly"));
        Assert.Equal("1", fx.GetAttribute("value"));
    }
}

public class SpreadsheetFormulaBarTests : SpreadsheetTestBase
{
    [Fact]
    public async Task The_Bar_Shows_The_Active_Cell_And_Its_Raw_Contents()
    {
        var cut = Render(Book(Sheet("Sheet1", ("B2", "=1+2"))));
        Assert.Equal("A1", cut.Find("input.ss-name").GetAttribute("value"));
        await Select(cut, "B2");
        Assert.Equal("B2", cut.Find("input.ss-name").GetAttribute("value"));
        Assert.Equal("=1+2", cut.Find("input.ss-fx").GetAttribute("value"));
    }

    [Fact]
    public void Both_Fields_Are_Labelled()
    {
        var cut = Render();
        Assert.Equal("Cell reference", cut.Find("input.ss-name").GetAttribute("aria-label"));
        Assert.Equal("Cell contents", cut.Find("input.ss-fx").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Enter_In_The_Reference_Box_Selects_The_Cell_Or_Range_And_Returns_To_The_Grid()
    {
        var cut = Render();
        var name = cut.Find("input.ss-name");
        name.Input("C3:E5");
        name.KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("C3", cut.Instance.ActiveCell);
        Assert.Equal("C3:E5", cut.Instance.SelectedRange);
        Module.VerifyInvoke("focusGrid");
        await Task.CompletedTask;
    }

    [Fact]
    public void A_Bad_Reference_Is_Flagged_And_Does_Not_Move()
    {
        var cut = Render();
        var name = cut.Find("input.ss-name");
        name.Input("nowhere");
        name.KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("A1", cut.Instance.ActiveCell);
        Assert.Equal("true", cut.Find("input.ss-name").GetAttribute("aria-invalid"));
        Assert.Contains("nowhere", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task Enter_In_The_Content_Field_Commits_And_Returns_To_The_Grid()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "1"))));
        await Select(cut, "B1");
        var fx = cut.Find("input.ss-fx");
        fx.Input("=A1*5");
        fx.KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("=A1*5", Raw(cut, "B1"));
        Assert.Equal("5", Text(cut, "B1"));
        Assert.Equal("B1", cut.Instance.ActiveCell);
        Module.VerifyInvoke("focusGrid");
    }

    [Fact]
    public async Task Escape_In_The_Content_Field_Discards_The_Change()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "keep"))));
        var fx = cut.Find("input.ss-fx");
        fx.Input("lost");
        fx.KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("keep", Raw(cut, "A1"));
        Assert.Equal("keep", cut.Find("input.ss-fx").GetAttribute("value"));
        Assert.Equal(0, cut.Instance.UndoDepth);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Leaving_The_Content_Field_After_A_Change_Keeps_It_In_The_Cell_It_Was_Typed_For()
    {
        var cut = Render();
        await Select(cut, "C3");
        var fx = cut.Find("input.ss-fx");
        fx.Input("kept");
        await Press(cut, 5, 5);                                  // the click that moves the selection arrives first
        fx = cut.Find("input.ss-fx");
        fx.Blur();
        Assert.Equal("kept", Raw(cut, "C3"));
        Assert.Equal("", Raw(cut, "F6"));
    }

    [Fact]
    public async Task A_Number_Typed_In_The_Bar_Is_Stored_Invariant()
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var cut = Render();
            var fx = cut.Find("input.ss-fx");
            fx.Input("2,75");
            fx.KeyDown(new KeyboardEventArgs { Key = "Enter" });
            Assert.Equal("2.75", Raw(cut, "A1"));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = original; }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Typing_In_The_Bar_Does_Not_Render_The_Grid()
    {
        var cut = Render();
        var before = cut.RenderCount;
        var fx = cut.Find("input.ss-fx");
        for (var i = 0; i < 5; i++) fx.Input("x" + i);
        Assert.Equal(before, cut.RenderCount);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Undo_Of_A_Bar_Edit_Restores_The_Cell()
    {
        var cut = Render(Book(Sheet("Sheet1", ("A1", "one"))));
        var fx = cut.Find("input.ss-fx");
        fx.Input("two");
        fx.KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("two", Raw(cut, "A1"));
        await Key(cut, "z", ctrl: true);
        Assert.Equal("one", Raw(cut, "A1"));
        Assert.Equal("one", cut.Find("input.ss-fx").GetAttribute("value"));
    }
}

public class SpreadsheetAccessibilityTests : SpreadsheetTestBase
{
    [Fact]
    public async Task Copy_Paste_Clear_And_Sheet_Deletion_Are_Announced_Politely()
    {
        var cut = Render(Book(Sheet("A", ("A1", "1")), Sheet("B")));
        var live = () => cut.Find("[role=status]").TextContent;
        await Key(cut, "c", ctrl: true);
        Assert.Contains("Copied", live());
        await Select(cut, "C1");
        await Paste(cut, "9");
        Assert.Contains("Pasted", live());
        await Key(cut, "Delete");
        Assert.Contains("Cleared", live());
        await cut.InvokeAsync(() => cut.Instance.RemoveSheetAsync(1));
        Assert.Contains("deleted", live());
    }

    [Fact]
    public async Task Repeating_An_Announcement_Changes_The_Live_Region_Text_So_It_Is_Read_Again()
    {
        var cut = Render(Book(Sheet("A", ("A1", "1"))));
        await Key(cut, "c", ctrl: true);
        var first = cut.Find("[role=status]").TextContent;
        await Key(cut, "c", ctrl: true);
        var second = cut.Find("[role=status]").TextContent;
        Assert.NotEqual(first, second);
        Assert.Equal(first.Trim(), second.Trim());
    }

    [Fact]
    public void The_Tab_Key_Is_Never_Handled_By_The_Grid_Script()
    {
        // Tab must reach the browser so focus is not trapped: the script lists the keys it handles, and Tab is not one of them.
        var js = File.ReadAllText(FindRepoFile("src/Lumeo.Spreadsheet/wwwroot/js/spreadsheet.js"));
        var navKeys = js[js.IndexOf("const NAV_KEYS", StringComparison.Ordinal)..];
        navKeys = navKeys[..navKeys.IndexOf(';')];
        Assert.DoesNotContain("'Tab'", navKeys);
        // outside the cell editor the keydown handler never calls preventDefault for Tab
        var grid = js[js.IndexOf("// characters typed before", StringComparison.Ordinal)..];
        Assert.DoesNotContain("'Tab'", grid[..grid.IndexOf("// Tab, Escape and everything else", StringComparison.Ordinal)]);
    }

    [Fact]
    public async Task Tab_In_The_Cell_Editor_Commits_And_Moves_So_It_Never_Traps_Focus()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await Key(cut, "Tab", editText: "x");
        Assert.Empty(cut.FindAll(".ss-editor"));
        Assert.Equal("B1", cut.Instance.ActiveCell);
    }

    [Fact]
    public void Headings_And_Cells_Carry_Aria_Indexes_For_The_Rows_And_Columns_That_Are_Not_Rendered()
    {
        var cut = Render(configure: p => p.Add(s => s.Rows, 1000));
        Assert.Equal("1", cut.Find("[role=row][aria-rowindex='1']").GetAttribute("aria-rowindex"));
        Assert.Equal("2", cut.Find("[role=row][data-r='0']").GetAttribute("aria-rowindex"));
        Assert.Equal("2", CellEl(cut, "A1")!.GetAttribute("aria-colindex"));
        Assert.Equal("4", CellEl(cut, "C3")!.GetAttribute("aria-colindex"));
    }

    [Fact]
    public void Spreadsheet_Strings_Are_Localised()
    {
        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var cut = Render();
            Assert.Equal("Tabelle", Grid(cut).GetAttribute("aria-label"));
            Assert.Equal("Zellbezug", cut.Find("input.ss-name").GetAttribute("aria-label"));
            Assert.Equal("Blatt hinzufügen", cut.Find("button[title='Blatt hinzufügen']").GetAttribute("aria-label"));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public void Every_Spreadsheet_Key_Exists_In_English_And_German()
    {
        var options = new Lumeo.Services.Localization.LumeoLocalizationOptions();
        Lumeo.Services.Localization.LumeoDefaultStrings.ApplyDefaults(options);
        var localizer = new Lumeo.Services.Localization.LumeoLocalizer(Microsoft.Extensions.Options.Options.Create(options));
        var source = File.ReadAllText(FindRepoFile("src/Lumeo/Services/Localization/LumeoDefaultStrings.cs"));
        var keys = System.Text.RegularExpressions.Regex.Matches(source, "\\[\"(Spreadsheet\\.[A-Za-z.]+)\"\\]").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(keys.Count >= 25);
        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (var culture in new[] { "en-US", "de-DE" })
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                foreach (var key in keys) Assert.True(localizer.TryGet(key, out var v) && v != key, $"{key} in {culture}");
            }
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = original; }
    }

    private static string FindRepoFile(string relative)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Lumeo.slnx"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir!, relative);
    }
}
