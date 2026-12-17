using System.Globalization;
using AngleSharp.Dom;
using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>The formatting toolbar, fonts and colours, zoom, the status bar, full screen and export (the wave-3 "toolbar" feature).</summary>
public class SpreadsheetToolbarTests : SpreadsheetTestBase
{
    private static SheetCell CellAt(IRenderedComponent<Lumeo.Spreadsheet> cut, string address) => cut.Instance.Sheets[0].Cells[address];

    private static IElement Btn(IRenderedComponent<Lumeo.Spreadsheet> cut, string label) => cut.Find($"button[aria-label='{label}']");

    private static IElement ByTestId(IRenderedComponent<Lumeo.Spreadsheet> cut, string id) => cut.Find($"[data-testid='{id}']");

    private static async Task Press(IRenderedComponent<Lumeo.Spreadsheet> cut, IElement el)
    {
        await cut.InvokeAsync(() => el.Click());
    }

    private static async Task OpenMenu(IRenderedComponent<Lumeo.Spreadsheet> cut, string testId)
    {
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[role=menu]")));   // an earlier menu may still be fading out
        await Press(cut, ByTestId(cut, testId));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[role=menu]")));
    }

    private static IElement MenuEntry(IRenderedComponent<Lumeo.Spreadsheet> cut, string text) =>
        cut.FindAll("[role=menu] button").First(b => b.TextContent.Trim() == text);

    private static List<Worksheet> Numbers() => Book(Sheet("S", ("A1", "1"), ("A2", "2"), ("A3", "3"), ("B1", "text"), ("B2", "=A1+A2")));

    // ── the toolbar itself ───────────────────────────────────────────────────────────────

    [Fact]
    public void The_Toolbar_Is_An_Aria_Toolbar_With_A_Name()
    {
        var cut = Render();
        var bar = cut.Find("[role=toolbar]");
        Assert.Equal("Formatting", bar.GetAttribute("aria-label"));
        Assert.Equal("horizontal", bar.GetAttribute("aria-orientation"));
        Assert.NotNull(cut.Find("[data-slot=spreadsheet-toolbar]"));
    }

    [Fact]
    public void ShowToolbar_False_Removes_It_And_ShowStatusBar_False_Removes_The_Bar()
    {
        var cut = Render(configure: p => { p.Add(s => s.ShowToolbar, false); p.Add(s => s.ShowStatusBar, false); });
        Assert.Empty(cut.FindAll("[role=toolbar]"));
        Assert.Empty(cut.FindAll("[data-slot=spreadsheet-status]"));
    }

    [Fact]
    public async Task The_Shortcuts_Still_Work_Without_The_Toolbar()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.ShowToolbar, false));
        await Select(cut, "A1");
        await Key(cut, "b", ctrl: true);
        await Key(cut, "i", ctrl: true);
        await Key(cut, "u", ctrl: true);
        var cell = CellAt(cut, "A1");
        Assert.True(cell.Bold);
        Assert.True(cell.Italic);
        Assert.True(cell.Underline);
    }

    // ── toggles ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Bold_Italic_And_Underline_Toggle_The_Selection_And_Say_So_With_Aria_Pressed()
    {
        var cut = Render(Numbers());
        await Select(cut, "A1:A2");
        Assert.Equal("false", Btn(cut, "Bold (Ctrl+B)").GetAttribute("aria-pressed"));

        await Press(cut, Btn(cut, "Bold (Ctrl+B)"));
        await Press(cut, Btn(cut, "Italic (Ctrl+I)"));
        await Press(cut, Btn(cut, "Underline (Ctrl+U)"));

        Assert.True(CellAt(cut, "A1").Bold && CellAt(cut, "A2").Bold);
        Assert.True(CellAt(cut, "A1").Italic && CellAt(cut, "A2").Italic);
        Assert.True(CellAt(cut, "A1").Underline && CellAt(cut, "A2").Underline);
        cut.WaitForAssertion(() =>
        {
            Assert.Equal("true", Btn(cut, "Bold (Ctrl+B)").GetAttribute("aria-pressed"));
            Assert.Equal("true", Btn(cut, "Italic (Ctrl+I)").GetAttribute("aria-pressed"));
            Assert.Equal("true", Btn(cut, "Underline (Ctrl+U)").GetAttribute("aria-pressed"));
        });

        await Press(cut, Btn(cut, "Bold (Ctrl+B)"));
        Assert.False(CellAt(cut, "A1").Bold);
        cut.WaitForAssertion(() => Assert.Equal("false", Btn(cut, "Bold (Ctrl+B)").GetAttribute("aria-pressed")));
    }

    [Fact]
    public async Task The_Toggle_Labels_Carry_The_Shortcuts()
    {
        var cut = Render();
        Assert.Equal("Bold (Ctrl+B)", Btn(cut, "Bold (Ctrl+B)").GetAttribute("title"));
        Assert.Equal("Italic (Ctrl+I)", Btn(cut, "Italic (Ctrl+I)").GetAttribute("title"));
        Assert.Equal("Underline (Ctrl+U)", Btn(cut, "Underline (Ctrl+U)").GetAttribute("title"));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Alignment_Sets_Left_Center_Right_And_Pressing_It_Again_Puts_It_Back()
    {
        var cut = Render(Numbers());
        await Select(cut, "A1:A3");
        await Press(cut, Btn(cut, "Center"));
        Assert.All(new[] { "A1", "A2", "A3" }, a => Assert.Equal(SheetCellAlignment.Center, CellAt(cut, a).Alignment));
        cut.WaitForAssertion(() => Assert.Equal("true", Btn(cut, "Center").GetAttribute("aria-pressed")));

        await Press(cut, Btn(cut, "Align right"));
        Assert.Equal(SheetCellAlignment.Right, CellAt(cut, "A1").Alignment);
        await Press(cut, Btn(cut, "Align left"));
        Assert.Equal(SheetCellAlignment.Left, CellAt(cut, "A1").Alignment);
        await Press(cut, Btn(cut, "Align left"));
        Assert.Equal(SheetCellAlignment.General, CellAt(cut, "A1").Alignment);
    }

    // ── number format, font, size ────────────────────────────────────────────────────────

    [Fact]
    public async Task The_Number_Format_Menu_Offers_The_Four_Formats_And_Applies_One()
    {
        var cut = Render(Numbers());
        await Select(cut, "A1:A2");
        await OpenMenu(cut, "ss-format");
        Assert.Equal(new[] { "General", "Number", "Currency", "Percent" }, cut.FindAll("[role=menuitemradio]").Select(e => e.TextContent.Trim()));
        await Press(cut, MenuEntry(cut, "Percent"));
        Assert.Equal(SheetNumberFormat.Percent, CellAt(cut, "A1").Format);
        Assert.Equal(SheetNumberFormat.Percent, CellAt(cut, "A2").Format);
        cut.WaitForAssertion(() => Assert.Contains("Percent", ByTestId(cut, "ss-format").TextContent));
    }

    [Fact]
    public async Task The_Font_List_Starts_With_Default_And_Shows_Each_Font_In_Its_Own_Typeface()
    {
        var cut = Render(Numbers());
        await OpenMenu(cut, "ss-font");
        var items = cut.FindAll("[role=menuitemradio]");
        Assert.Equal("Default", items[0].TextContent.Trim());
        Assert.Equal(new[] { "Arial", "Calibri", "Cambria", "Courier New", "Georgia", "Segoe UI", "Times New Roman", "Verdana" },
            items.Skip(1).Select(e => e.TextContent.Trim()));
        Assert.Contains("font-family:'Georgia'", items.First(e => e.TextContent.Trim() == "Georgia").GetAttribute("style"));
        Assert.Null(items[0].GetAttribute("style"));

        await Press(cut, MenuEntry(cut, "Georgia"));
        Assert.Equal("Georgia", CellAt(cut, "A1").FontFamily);

        await OpenMenu(cut, "ss-font");
        await Press(cut, MenuEntry(cut, "Default"));
        Assert.Null(CellAt(cut, "A1").FontFamily);
    }

    [Fact]
    public async Task Fonts_Replaces_The_List()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.Fonts, new[] { "Fira Sans", "Inter" }));
        await OpenMenu(cut, "ss-font");
        Assert.Equal(new[] { "Default", "Fira Sans", "Inter" }, cut.FindAll("[role=menuitemradio]").Select(e => e.TextContent.Trim()));
    }

    [Fact]
    public async Task The_Size_List_Defaults_To_8_Through_24_And_Sets_The_Size()
    {
        var cut = Render(Numbers());
        await OpenMenu(cut, "ss-size");
        Assert.Equal(new[] { "Default", "8", "9", "10", "11", "12", "14", "16", "18", "20", "22", "24" },
            cut.FindAll("[role=menuitemradio]").Select(e => e.TextContent.Trim()));
        await Press(cut, MenuEntry(cut, "14"));
        Assert.Equal(14, CellAt(cut, "A1").FontSize);

        await OpenMenu(cut, "ss-size");
        await Press(cut, MenuEntry(cut, "Default"));
        Assert.Null(CellAt(cut, "A1").FontSize);
    }

    [Fact]
    public async Task FontSizes_Replaces_The_List()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.FontSizes, new[] { 6.0, 7.5, 30.0 }));
        await OpenMenu(cut, "ss-size");
        Assert.Equal(new[] { "Default", "6", "7.5", "30" }, cut.FindAll("[role=menuitemradio]").Select(e => e.TextContent.Trim()));
        await Press(cut, MenuEntry(cut, "7.5"));
        Assert.Equal(7.5, CellAt(cut, "A1").FontSize);
    }

    // ── colours ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_Default_Text_Colors_Are_Ten_Named_Entries_And_Each_Is_Resolved_From_Its_Css_Variable()
    {
        Module.Setup<string?>("resolveColor", _ => true).SetResult("#112233");
        var cut = Render(Numbers());
        await Select(cut, "A1:A2");
        await OpenMenu(cut, "ss-text-color");
        var entries = cut.FindAll("[role=menu] [role=menuitem]").Select(e => e.TextContent.Trim()).ToList();
        Assert.Equal(new[] { "Automatic", "Black", "Dark gray", "Dark red", "Dark orange", "Dark yellow", "Dark green", "Dark teal", "Dark blue", "Dark purple", "Dark pink" }, entries);
        Assert.Equal("background-color:var(--lumeo-spreadsheet-text-3)", cut.FindAll("[role=menu] .ss-swatch")[3].GetAttribute("style"));

        await Press(cut, MenuEntry(cut, "Dark red"));
        var call = Module.Invocations["resolveColor"].Last();
        Assert.Equal("--lumeo-spreadsheet-text-3", call.Arguments[1]);
        Assert.Equal("#112233", CellAt(cut, "A1").Color);
        Assert.Equal("#112233", CellAt(cut, "A2").Color);
    }

    [Fact]
    public async Task The_Default_Fill_Colors_Are_Nine_Named_Entries_And_No_Fill_Removes_The_Fill()
    {
        Module.Setup<string?>("resolveColor", _ => true).SetResult("#fef3c7");
        var cut = Render(Numbers());
        await OpenMenu(cut, "ss-fill-color");
        var entries = cut.FindAll("[role=menu] [role=menuitem]").Select(e => e.TextContent.Trim()).ToList();
        Assert.Equal(new[] { "No fill", "Light yellow", "Light orange", "Light red", "Light pink", "Light purple", "Light blue", "Light teal", "Light green", "Light gray" }, entries);

        await Press(cut, MenuEntry(cut, "Light yellow"));
        Assert.Equal("#fef3c7", CellAt(cut, "A1").Background);

        await OpenMenu(cut, "ss-fill-color");
        await Press(cut, MenuEntry(cut, "No fill"));
        Assert.Null(CellAt(cut, "A1").Background);
    }

    [Fact]
    public async Task Custom_Colors_Are_Offered_By_Name_And_Give_The_Cell_Their_Hex_Value()
    {
        var palette = new[] { new SpreadsheetColor("Brand", "#0055AA"), new SpreadsheetColor("Warning", "#FF9900"), new SpreadsheetColor("Broken", "javascript:alert(1)") };
        var cut = Render(Numbers(), p => { p.Add(s => s.TextColors, palette); p.Add(s => s.FillColors, palette); });
        await OpenMenu(cut, "ss-fill-color");
        Assert.Equal(new[] { "No fill", "Brand", "Warning" }, cut.FindAll("[role=menu] [role=menuitem]").Select(e => e.TextContent.Trim()));
        await Press(cut, MenuEntry(cut, "Warning"));
        Assert.Equal("#FF9900", CellAt(cut, "A1").Background);
        Assert.Empty(Module.Invocations["resolveColor"]);   // a custom colour needs no lookup

        await OpenMenu(cut, "ss-text-color");
        await Press(cut, MenuEntry(cut, "Brand"));
        Assert.Equal("#0055AA", CellAt(cut, "A1").Color);
    }

    [Fact]
    public async Task A_Default_Colour_That_Cannot_Be_Read_Changes_Nothing()
    {
        Module.Setup<string?>("resolveColor", _ => true).SetResult(null);
        var cut = Render(Numbers());
        await OpenMenu(cut, "ss-text-color");
        await Press(cut, MenuEntry(cut, "Black"));
        Assert.False(cut.Instance.Sheets[0].Cells["A1"].Color is not null);
    }

    [Fact]
    public async Task The_Colour_Names_Follow_The_App_Language()
    {
        var old = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("de");
            var cut = Render();
            await OpenMenu(cut, "ss-text-color");
            var entries = cut.FindAll("[role=menu] [role=menuitem]").Select(e => e.TextContent.Trim()).ToList();
            Assert.Contains("Dunkelrot", entries);
            Assert.Contains("Automatisch", entries);
            Assert.Equal("Formatierung", cut.Find("[role=toolbar]").GetAttribute("aria-label"));
            Assert.NotNull(cut.Find("button[aria-label='Fett (Strg+B)']"));
        }
        finally { CultureInfo.CurrentUICulture = old; }
    }

    // ── undo and ReadOnly ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Everything_The_Toolbar_Formats_Can_Be_Undone_In_One_Step_Each()
    {
        var cut = Render(Numbers());
        await Select(cut, "A1:A2");
        await Press(cut, Btn(cut, "Bold (Ctrl+B)"));
        await OpenMenu(cut, "ss-size");
        await Press(cut, MenuEntry(cut, "16"));
        Assert.Equal(2, cut.Instance.UndoDepth);

        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Null(CellAt(cut, "A1").FontSize);
        Assert.True(CellAt(cut, "A1").Bold);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.False(CellAt(cut, "A1").Bold);
        await cut.InvokeAsync(() => cut.Instance.RedoAsync());
        Assert.True(CellAt(cut, "A2").Bold);
    }

    [Fact]
    public void Under_ReadOnly_The_Formatting_Controls_Are_Disabled_And_Export_Is_Not()
    {
        var cut = Render(Numbers(), p => { p.Add(s => s.ReadOnly, true); p.Add(s => s.ExportFormats, new[] { SpreadsheetExportFormat.Excel }); });
        foreach (var label in new[] { "Bold (Ctrl+B)", "Italic (Ctrl+I)", "Underline (Ctrl+U)", "Align left", "Center", "Align right", "Text color", "Fill color" })
            Assert.True(Btn(cut, label).HasAttribute("disabled"), label);
        foreach (var id in new[] { "ss-format", "ss-font", "ss-size" })
            Assert.True(ByTestId(cut, id).HasAttribute("disabled"), id);
        Assert.False(ByTestId(cut, "ss-export").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Under_ReadOnly_A_Toolbar_Click_Changes_Nothing()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.ReadOnly, true));
        await cut.InvokeAsync(() => cut.Instance.ToggleBoldAsync());
        await cut.InvokeAsync(() => cut.Instance.SetFontSizeAsync(20));
        Assert.False(CellAt(cut, "A1").Bold);
        Assert.Null(CellAt(cut, "A1").FontSize);
        Assert.Equal(0, cut.Instance.UndoDepth);
    }

    // ── contributed items, More tools ────────────────────────────────────────────────────

    [Fact]
    public async Task Contributed_Items_Are_Grouped_And_Rendered_In_Order()
    {
        var cut = Render();
        cut.Instance.ToolbarItems.Clear();      // the other features contribute their own items; this test is about grouping and order
        cut.Instance.ToolbarItems.Add(new SpreadsheetToolbarItem("table", 20, b => { b.OpenElement(0, "span"); b.AddAttribute(1, "id", "t2"); b.CloseElement(); }));
        cut.Instance.ToolbarItems.Add(new SpreadsheetToolbarItem("freeze", 5, b => { b.OpenElement(0, "span"); b.AddAttribute(1, "id", "f1"); b.CloseElement(); }));
        cut.Instance.ToolbarItems.Add(new SpreadsheetToolbarItem("table", 10, b => { b.OpenElement(0, "span"); b.AddAttribute(1, "id", "t1"); b.CloseElement(); }));
        await cut.InvokeAsync(() => cut.Instance.RefreshAsync());

        var groups = cut.FindAll("[role=toolbar] [data-group]");
        Assert.Equal(new[] { "freeze", "table" }, groups.Select(g => g.GetAttribute("data-group")));
        Assert.Equal(new[] { "t1", "t2" }, groups[1].Children.Select(c => c.Id));
    }

    [Fact]
    public async Task More_Tools_Appears_Only_On_Overflow_And_Expands_With_Aria()
    {
        var cut = Render();
        Assert.Empty(cut.FindAll("[data-testid=ss-more]"));
        var bar = cut.FindComponent<SpreadsheetToolbar>();
        await cut.InvokeAsync(() => bar.Instance.SetOverflow(true));

        var more = ByTestId(cut, "ss-more");
        Assert.Equal("More tools", more.GetAttribute("aria-label"));
        Assert.Equal("false", more.GetAttribute("aria-expanded"));
        Assert.Equal(cut.Find("[role=toolbar]").Id, more.GetAttribute("aria-controls"));
        Assert.Null(cut.Find("[data-slot=spreadsheet-toolbar]").GetAttribute("data-expanded"));

        await Press(cut, more);
        Assert.Equal("true", ByTestId(cut, "ss-more").GetAttribute("aria-expanded"));
        Assert.Equal("true", cut.Find("[data-slot=spreadsheet-toolbar]").GetAttribute("data-expanded"));

        await Press(cut, ByTestId(cut, "ss-more"));
        Assert.Equal("false", ByTestId(cut, "ss-more").GetAttribute("aria-expanded"));

        await cut.InvokeAsync(() => bar.Instance.SetOverflow(false));
        Assert.Empty(cut.FindAll("[data-testid=ss-more]"));
    }

    [Fact]
    public async Task Leaving_Overflow_While_Expanded_Folds_The_Toolbar_Back()
    {
        var cut = Render();
        var bar = cut.FindComponent<SpreadsheetToolbar>();
        await cut.InvokeAsync(() => bar.Instance.SetOverflow(true));
        await Press(cut, ByTestId(cut, "ss-more"));
        await cut.InvokeAsync(() => bar.Instance.SetOverflow(false));
        Assert.Null(cut.Find("[data-slot=spreadsheet-toolbar]").GetAttribute("data-expanded"));
    }

    // ── status bar ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_Status_Bar_Shows_Sum_Average_And_Count_Of_The_Selected_Numbers()
    {
        var cut = Render(Numbers());
        await Select(cut, "A1:B2");   // 1, 2, 3 (formula =A1+A2) and the text "text"
        Assert.Equal("Sum: 6", ByTestId(cut, "ss-sum").TextContent);
        Assert.Equal("Average: 2", ByTestId(cut, "ss-average").TextContent);
        Assert.Equal("Count: 3", ByTestId(cut, "ss-count").TextContent);

        await Select(cut, "B1");
        Assert.Empty(cut.FindAll("[data-testid=ss-sum]"));
    }

    [Fact]
    public async Task The_Summary_Leaves_Out_Hidden_Rows_And_Uses_The_Current_Culture()
    {
        var old = CultureInfo.CurrentCulture;
        var oldUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            CultureInfo.CurrentUICulture = new CultureInfo("de");
            var sheets = Book(Sheet("S", ("A1", "1.5"), ("A2", "1000"), ("A3", "2")));
            var cut = Render(sheets);
            cut.Instance.HiddenRowPredicates.Add(r => r == 1);
            await cut.InvokeAsync(() => { cut.Instance.InvalidateLayout(); return cut.Instance.RefreshAsync(); });
            await Select(cut, "A1:A3");
            Assert.Equal("Summe: 3,5", ByTestId(cut, "ss-sum").TextContent);
            Assert.Equal("Anzahl: 2", ByTestId(cut, "ss-count").TextContent);
        }
        finally { CultureInfo.CurrentCulture = old; CultureInfo.CurrentUICulture = oldUi; }
    }

    [Fact]
    public async Task A_Huge_Selection_Is_Summed_From_The_Cells_That_Exist()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.Rows, 100000));
        await Press(cut, -1, -1);   // the corner: every cell
        var s = cut.Instance.SummarizeSelection();
        Assert.Equal(4, s.Count);   // A1, A2, A3 and the formula in B2
        Assert.Equal(9, s.Sum);
    }

    // ── zoom ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_Zoom_Level_Is_Clamped_To_25_Through_400()
    {
        Assert.Equal(400, Render(configure: p => p.Add(s => s.Zoom, 1000)).Instance.CurrentZoom);
        Assert.Equal(25, Render(configure: p => p.Add(s => s.Zoom, -5)).Instance.CurrentZoom);
        var cut = Render(configure: p => p.Add(s => s.Zoom, 150));
        Assert.Equal("150", cut.Find(".ss-scroll").GetAttribute("data-zoom"));
        Assert.Contains("zoom:1.5", cut.Find("[role=grid]").GetAttribute("style"));
    }

    [Fact]
    public async Task SetZoomAsync_Clamps_Reports_And_Announces()
    {
        var seen = new List<int>();
        var cut = Render(configure: p => p.Add(s => s.ZoomChanged, EventCallback.Factory.Create<int>(this, seen.Add)));
        await cut.InvokeAsync(() => cut.Instance.SetZoomAsync(5));
        Assert.Equal(25, cut.Instance.CurrentZoom);
        await cut.InvokeAsync(() => cut.Instance.SetZoomAsync(9000));
        Assert.Equal(400, cut.Instance.CurrentZoom);
        await cut.InvokeAsync(() => cut.Instance.SetZoomAsync(400));   // no change: nothing reported
        Assert.Equal(new[] { 25, 400 }, seen);
        Assert.Equal("Zoom 400%", cut.Instance.LastAnnouncement);
        Assert.Equal("400%", ByTestId(cut, "ss-zoom-level").TextContent.Trim());
        Assert.Equal("400", cut.Find(".ss-scroll").GetAttribute("data-zoom"));
    }

    [Fact]
    public async Task The_Buttons_Step_Through_50_To_200_And_The_Percentage_Resets()
    {
        var cut = Render();
        Assert.Equal("100%", ByTestId(cut, "ss-zoom-level").TextContent.Trim());
        var seen = new List<int>();
        foreach (var expected in new[] { 125, 150, 175, 200 })
        {
            await Press(cut, ByTestId(cut, "ss-zoom-in"));
            seen.Add(cut.Instance.CurrentZoom);
            Assert.Equal(expected, cut.Instance.CurrentZoom);
        }
        Assert.True(ByTestId(cut, "ss-zoom-in").HasAttribute("disabled"));

        await Press(cut, ByTestId(cut, "ss-zoom-level"));
        Assert.Equal(100, cut.Instance.CurrentZoom);
        Assert.Equal("Zoom 100%", cut.Instance.LastAnnouncement);

        foreach (var expected in new[] { 75, 50 })
        {
            await Press(cut, ByTestId(cut, "ss-zoom-out"));
            Assert.Equal(expected, cut.Instance.CurrentZoom);
        }
        Assert.True(ByTestId(cut, "ss-zoom-out").HasAttribute("disabled"));
    }

    [Fact]
    public async Task From_Outside_The_Ladder_The_Buttons_Move_To_The_Next_Step()
    {
        var cut = Render(configure: p => p.Add(s => s.Zoom, 400));
        await Press(cut, ByTestId(cut, "ss-zoom-out"));
        Assert.Equal(200, cut.Instance.CurrentZoom);
        await cut.InvokeAsync(() => cut.Instance.SetZoomAsync(30));
        await Press(cut, ByTestId(cut, "ss-zoom-in"));
        Assert.Equal(50, cut.Instance.CurrentZoom);
    }

    [Fact]
    public async Task A_Parent_That_Re_Renders_With_The_Same_Zoom_Does_Not_Undo_The_Users_Choice()
    {
        var cut = Render(configure: p => p.Add(s => s.Zoom, 100));
        await cut.InvokeAsync(() => cut.Instance.SetZoomAsync(150));
        cut.Render(p => p.Add(s => s.Zoom, 100));   // same parameter value again
        Assert.Equal(150, cut.Instance.CurrentZoom);
        cut.Render(p => p.Add(s => s.Zoom, 75));    // the parent changed it: that wins
        Assert.Equal(75, cut.Instance.CurrentZoom);
    }

    [Fact]
    public async Task Zooming_Scales_The_Grid_Only()
    {
        var cut = Render(configure: p => p.Add(s => s.Zoom, 200));
        Assert.Contains("zoom:2", cut.Find("[role=grid]").GetAttribute("style"));
        Assert.DoesNotContain("zoom", cut.Find("[role=toolbar]").GetAttribute("style") ?? "");
        Assert.DoesNotContain("zoom", cut.Find("[data-slot=spreadsheet-tabs]").GetAttribute("style") ?? "");
        await cut.InvokeAsync(() => cut.Instance.SetZoomAsync(100));
        Assert.DoesNotContain("zoom", cut.Find("[role=grid]").GetAttribute("style"));
    }

    [Fact]
    public async Task Pointer_Selection_Still_Maps_To_Cells_At_Any_Zoom()
    {
        // JS finds the cell under the pointer in the DOM and reports its row and column, so the .NET side sees the same cell
        // at every zoom level; the real hit-test at 50 % and 200 % is checked in the browser.
        foreach (var zoom in new[] { 50, 200 })
        {
            var cut = Render(configure: p => p.Add(s => s.Zoom, zoom));
            await Press(cut, 2, 1);
            await Drag(cut, 4, 3);
            Assert.Equal("B3:D5", cut.Instance.SelectedRange);
        }
    }

    // ── full screen ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Full_Screen_Covers_The_Window_Reports_And_Announces()
    {
        var seen = new List<bool>();
        var cut = Render(configure: p => p.Add(s => s.FullScreenChanged, EventCallback.Factory.Create<bool>(this, seen.Add)));
        Assert.Null(cut.Find("[data-slot=spreadsheet]").GetAttribute("data-fullscreen"));
        Assert.Equal("false", ByTestId(cut, "ss-fullscreen").GetAttribute("aria-pressed"));

        await Press(cut, ByTestId(cut, "ss-fullscreen"));
        Assert.Equal("true", cut.Find("[data-slot=spreadsheet]").GetAttribute("data-fullscreen"));
        Assert.Equal("true", ByTestId(cut, "ss-fullscreen").GetAttribute("aria-pressed"));
        Assert.Equal("Exit full screen", ByTestId(cut, "ss-fullscreen").GetAttribute("aria-label"));
        Assert.Equal("Full screen on", cut.Instance.LastAnnouncement);

        await Press(cut, ByTestId(cut, "ss-fullscreen"));
        Assert.Null(cut.Find("[data-slot=spreadsheet]").GetAttribute("data-fullscreen"));
        Assert.Equal("Full screen off", cut.Instance.LastAnnouncement);
        Assert.Equal(new[] { true, false }, seen);
    }

    [Fact]
    public void The_FullScreen_Parameter_Opens_It_And_AllowFullScreen_False_Hides_The_Button()
    {
        var cut = Render(configure: p => { p.Add(s => s.FullScreen, true); p.Add(s => s.AllowFullScreen, false); });
        Assert.Equal("true", cut.Find("[data-slot=spreadsheet]").GetAttribute("data-fullscreen"));
        Assert.Empty(cut.FindAll("[data-testid=ss-fullscreen]"));
    }

    [Fact]
    public async Task Escape_Leaves_Full_Screen_When_Nothing_Is_Edited_And_One_Cell_Is_Selected()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.FullScreen, true));
        await Select(cut, "B2");
        await Key(cut, "Escape");
        Assert.False(cut.Instance.IsFullScreen);
    }

    [Fact]
    public async Task Escape_Does_Not_Leave_Full_Screen_With_More_Than_One_Cell_Selected()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.FullScreen, true));
        await Select(cut, "A1:B2");
        await Key(cut, "Escape");
        Assert.True(cut.Instance.IsFullScreen);
    }

    [Fact]
    public async Task Escape_While_Editing_Throws_The_Edit_Away_And_Stays_In_Full_Screen()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.FullScreen, true));
        await Select(cut, "C1");
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        Assert.NotEmpty(cut.FindAll(".ss-editor"));
        await Key(cut, "Escape", editText: "abc");
        Assert.True(cut.Instance.IsFullScreen);
        Assert.Empty(cut.FindAll(".ss-editor"));
        await Key(cut, "Escape");
        Assert.False(cut.Instance.IsFullScreen);
    }

    [Fact]
    public async Task Escape_Is_Left_Alone_Outside_Full_Screen()
    {
        var cut = Render(Numbers());
        await Key(cut, "Escape");
        Assert.False(cut.Instance.IsFullScreen);
    }

    [Fact]
    public async Task ExitFullScreen_From_The_Toolbar_Leaves_It_Whatever_Is_Selected()
    {
        var cut = Render(Numbers(), p => p.Add(s => s.FullScreen, true));
        await Select(cut, "A1:B2");
        await cut.InvokeAsync(() => cut.Instance.ExitFullScreenAsync());
        Assert.False(cut.Instance.IsFullScreen);
    }

    [Fact]
    public async Task Full_Screen_Locks_The_Page_Scroll_And_Frees_It_Again()
    {
        var interop = new TrackingInteropService();
        Ctx.Services.AddSingleton<Lumeo.Services.IComponentInteropService>(interop);
        var cut = Render();
        Assert.Equal(0, interop.LockScrollCallCount);

        await cut.InvokeAsync(() => cut.Instance.SetFullScreenAsync(true));
        cut.WaitForAssertion(() => Assert.Equal(1, interop.LockScrollCallCount));
        await cut.InvokeAsync(() => cut.Instance.SetFullScreenAsync(false));
        cut.WaitForAssertion(() => Assert.Equal(1, interop.UnlockScrollCallCount));
    }

    [Fact]
    public async Task Full_Screen_Joins_The_Top_Layer_And_Leaves_It_Again()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.SetFullScreenAsync(true));
        cut.WaitForAssertion(() => Assert.Equal(true, Module.Invocations["setFullScreen"].Last().Arguments[1]));
        await cut.InvokeAsync(() => cut.Instance.SetFullScreenAsync(false));
        cut.WaitForAssertion(() => Assert.Equal(false, Module.Invocations["setFullScreen"].Last().Arguments[1]));
    }

    [Fact]
    public async Task Disposing_In_Full_Screen_Frees_The_Page_Scroll()
    {
        var interop = new TrackingInteropService();
        Ctx.Services.AddSingleton<Lumeo.Services.IComponentInteropService>(interop);
        var cut = Render(configure: p => p.Add(s => s.FullScreen, true));
        cut.WaitForAssertion(() => Assert.Equal(1, interop.LockScrollCallCount));
        await cut.Instance.DisposeAsync();
        Assert.Equal(1, interop.UnlockScrollCallCount);
    }

    // ── export ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ExportAsync_Returns_The_File_And_Has_The_Browser_Save_It()
    {
        var core = Ctx.SetupComponentsModule();
        var cut = Render(Numbers(), p => p.Add(s => s.ExportFileName, "budget"));

        var excel = await cut.InvokeAsync(() => cut.Instance.ExportAsync(SpreadsheetExportFormat.Excel));
        Assert.Equal("budget.xlsx", excel.FileName);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", excel.ContentType);
        Assert.Equal((byte)'P', excel.Content[0]);   // a zip
        var saved = core.Invocations["downloadFile"].Single();
        Assert.Equal("budget.xlsx", saved.Arguments[0]);
        Assert.Equal(Convert.ToBase64String(excel.Content), saved.Arguments[1]);
        Assert.Equal("Exported budget.xlsx", cut.Instance.LastAnnouncement);

        var csv = await cut.InvokeAsync(() => cut.Instance.ExportAsync(SpreadsheetExportFormat.Csv, "other"));
        Assert.Equal("other.csv", csv.FileName);
        Assert.Contains("text", System.Text.Encoding.UTF8.GetString(csv.Content));
        Assert.Equal(2, core.Invocations["downloadFile"].Count);
    }

    [Fact]
    public async Task Csv_Holds_The_Sheet_Being_Shown()
    {
        Ctx.SetupComponentsModule();
        var cut = Render(Book(Sheet("One", ("A1", "first")), Sheet("Two", ("A1", "second"))), p => p.Add(s => s.ActiveSheetIndex, 1));
        var csv = await cut.InvokeAsync(() => cut.Instance.ExportAsync(SpreadsheetExportFormat.Csv));
        var text = System.Text.Encoding.UTF8.GetString(csv.Content);
        Assert.Contains("second", text);
        Assert.DoesNotContain("first", text);
        Assert.Equal("workbook.csv", csv.FileName);
    }

    [Fact]
    public async Task The_Export_Menu_Offers_The_Listed_Formats_In_Order_And_Saves_On_Choice()
    {
        var core = Ctx.SetupComponentsModule();
        var cut = Render(Numbers(), p => p.Add(s => s.ExportFormats, new[] { SpreadsheetExportFormat.Csv, SpreadsheetExportFormat.Excel }));
        await OpenMenu(cut, "ss-export");
        Assert.Equal(new[] { "CSV (.csv)", "Excel workbook (.xlsx)" }, cut.FindAll("[role=menu] [role=menuitem]").Select(e => e.TextContent.Trim()));
        await Press(cut, MenuEntry(cut, "Excel workbook (.xlsx)"));
        cut.WaitForAssertion(() => Assert.Equal("workbook.xlsx", core.Invocations["downloadFile"].Single().Arguments[0]));
    }

    [Fact]
    public void Without_ExportFormats_There_Is_No_Export_Menu()
    {
        Assert.Empty(Render().FindAll("[data-testid=ss-export]"));
    }

    [Fact]
    public async Task Export_Works_Under_ReadOnly()
    {
        Ctx.SetupComponentsModule();
        var cut = Render(Numbers(), p => p.Add(s => s.ReadOnly, true));
        var file = await cut.InvokeAsync(() => cut.Instance.ExportAsync(SpreadsheetExportFormat.Excel));
        Assert.Equal("workbook.xlsx", file.FileName);
    }

    // ── a row grows with its text size ───────────────────────────────────────────────────

    private static string RowStyle(IRenderedComponent<Lumeo.Spreadsheet> cut, int row) => cut.Find($"[role=row][data-r='{row}']").GetAttribute("style")!;

    [Fact]
    public async Task A_Row_Grows_When_Its_Cells_Get_A_Larger_Size_And_Shrinks_Back_On_Undo()
    {
        var cut = Render(Numbers());
        Assert.Contains("height:24px", RowStyle(cut, 0));
        await Select(cut, "A1");
        await cut.InvokeAsync(() => cut.Instance.SetFontSizeAsync(18));
        Assert.Contains("height:35px", RowStyle(cut, 0));
        Assert.Contains("height:24px", RowStyle(cut, 1));
        Assert.Contains("line-height:34px", CellEl(cut, "A1")!.GetAttribute("style"));

        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Contains("height:24px", RowStyle(cut, 0));
    }

    [Fact]
    public async Task A_Size_Above_18_Points_Does_Not_Grow_The_Row_Further_And_Small_Sizes_Do_Not_Grow_It_At_All()
    {
        var cut = Render(Numbers());
        await Select(cut, "A1");
        await cut.InvokeAsync(() => cut.Instance.SetFontSizeAsync(40));
        Assert.Contains("height:35px", RowStyle(cut, 0));
        await cut.InvokeAsync(() => cut.Instance.SetFontSizeAsync(10));
        Assert.Contains("height:24px", RowStyle(cut, 0));
    }

    [Fact]
    public async Task An_Explicit_Row_Height_Wins_Over_The_Text_Size()
    {
        var sheets = Numbers();
        sheets[0].RowHeights[1] = 60;
        var cut = Render(sheets);
        await Select(cut, "A1");
        await cut.InvokeAsync(() => cut.Instance.SetFontSizeAsync(18));
        Assert.Contains("height:60px", RowStyle(cut, 0));
    }

    [Fact]
    public void Cells_Loaded_With_A_Large_Size_Make_Their_Row_Taller_At_Once()
    {
        var sheets = Numbers();
        sheets[0].Cells["A2"].FontSize = 16;
        var cut = Render(sheets);
        Assert.Contains("height:32px", RowStyle(cut, 1));
    }
}
