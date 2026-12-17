using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>
/// The internal extension points the wave-3 features build on. A test-only feature fills the lists after the first render
/// (the lists are read at render time) and redraws with RefreshAsync, the same path a real feature uses.
/// </summary>
public class SpreadsheetExtensionPointTests : SpreadsheetTestBase
{
    private static Task Refresh(IRenderedComponent<Lumeo.Spreadsheet> cut, bool layout = false) =>
        cut.InvokeAsync(() =>
        {
            if (layout) cut.Instance.InvalidateLayout();
            return cut.Instance.RefreshAsync();
        });

    [Fact]
    public async Task A_Key_Handler_Can_Swallow_A_Key()
    {
        var cut = Render();
        var seen = new List<SpreadsheetKeyEvent>();
        cut.Instance.KeyHandlers.Add(e => { seen.Add(e); return Task.FromResult(e.Key == "ArrowDown"); });

        await Key(cut, "ArrowDown");       // swallowed
        Assert.Equal("A1", cut.Instance.ActiveCell);
        await Key(cut, "ArrowRight");      // not swallowed
        Assert.Equal("B1", cut.Instance.ActiveCell);

        Assert.Equal(2, seen.Count);
        Assert.Equal(new SpreadsheetKeyEvent("ArrowDown", false, false, false, false, false), seen[0]);
    }

    [Fact]
    public async Task A_Key_Handler_Is_Told_Whether_A_Cell_Is_Being_Edited()
    {
        var cut = Render();
        var seen = new List<bool>();
        cut.Instance.KeyHandlers.Add(e => { seen.Add(e.Editing); return Task.FromResult(false); });
        await Key(cut, "Escape");
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await Key(cut, "Escape");
        Assert.Equal(new[] { false, true }, seen);
    }

    [Fact]
    public async Task A_Column_Header_Extra_And_A_Cell_Decorator_Render()
    {
        var cut = Render(Book(Sheet("S", ("B2", "x"))));
        cut.Instance.ColumnHeaderExtras.Add(c => c == 1 ? (RenderFragment)(b => { b.OpenElement(0, "i"); b.AddAttribute(1, "class", "t-handle"); b.CloseElement(); }) : null);
        cut.Instance.RowHeaderExtras.Add(r => r == 0 ? (RenderFragment)(b => { b.OpenElement(0, "u"); b.AddAttribute(1, "class", "t-rowextra"); b.CloseElement(); }) : null);
        cut.Instance.CellDecorators.Add((r, c) => r == 1 && c == 1 ? (RenderFragment)(b => { b.OpenElement(0, "button"); b.AddAttribute(1, "class", "t-filter"); b.CloseElement(); }) : null);
        await Refresh(cut);

        Assert.Single(cut.FindAll(".t-handle"));
        Assert.NotNull(cut.Find("[role=columnheader][data-c='1'] .t-handle"));
        Assert.NotNull(cut.Find("[role=row][data-r='0'] [role=rowheader] .t-rowextra"));
        Assert.Single(cut.FindAll(".t-filter"));
        Assert.NotNull(CellEl(cut, "B2")!.QuerySelector(".t-filter"));
    }

    [Fact]
    public async Task A_Cell_Class_Contributor_Applies()
    {
        var cut = Render();
        cut.Instance.CellClassContributors.Add((r, c) => r == 0 ? "t-band" : null);
        await Refresh(cut);
        Assert.Contains("t-band", CellEl(cut, "C1")!.ClassName);
        Assert.Contains("ss-cell", CellEl(cut, "C1")!.ClassName);
        Assert.DoesNotContain("t-band", CellEl(cut, "C2")!.ClassName);
    }

    private static IRenderedComponent<Lumeo.Spreadsheet> WithHidden(SpreadsheetExtensionPointTests t, params int[] hidden)
    {
        var cut = t.Render(Book(Sheet("S", ("A1", "r1"), ("A2", "r2"), ("A3", "r3"), ("A4", "r4"), ("A5", "r5"))));
        var set = hidden.ToHashSet();
        cut.Instance.HiddenRowPredicates.Add(r => set.Contains(r));
        return cut;
    }

    [Fact]
    public async Task A_Hidden_Row_Is_Not_Rendered_And_Has_No_Height()
    {
        var cut = WithHidden(this, 1, 2);
        await Refresh(cut, layout: true);

        Assert.Empty(cut.FindAll("[role=row][data-r='1']"));
        Assert.Empty(cut.FindAll("[role=row][data-r='2']"));
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='0']"));
        Assert.NotEmpty(cut.FindAll("[role=row][data-r='3']"));
        Assert.Equal(0, cut.Instance.RowAxis.Size(1));
        Assert.Equal(cut.Instance.RowAxis.Offset(1), cut.Instance.RowAxis.Offset(3));
        Assert.Equal(24, cut.Instance.RowAxis.Size(3));
        Assert.Equal(98 * 24, cut.Instance.RowAxis.Total);
    }

    [Fact]
    public async Task Keyboard_Navigation_Skips_Hidden_Rows()
    {
        var cut = WithHidden(this, 1, 2);
        await Refresh(cut, layout: true);

        await Key(cut, "ArrowDown");
        Assert.Equal("A4", cut.Instance.ActiveCell);
        await Key(cut, "ArrowUp");
        Assert.Equal("A1", cut.Instance.ActiveCell);

        await Key(cut, "ArrowDown", shift: true);                  // the range grows over the hidden rows to the next visible one
        Assert.Equal("A1:A4", cut.Instance.SelectedRange);

        await Select(cut, "A1");
        await Key(cut, "ArrowDown", ctrl: true);                   // Ctrl+Arrow: A1 has a value, A2 and A3 are hidden, A4 is next
        Assert.Equal("A5", cut.Instance.ActiveCell);

        await Select(cut, "A1");
        await Key(cut, "PageDown");                                // ten visible rows down, not ten rows
        Assert.Equal("A13", cut.Instance.ActiveCell);              // 97 visible rows; row 0 + 10 visible = index 12
    }

    [Fact]
    public async Task Enter_After_Typing_Moves_To_The_Next_Visible_Row()
    {
        var cut = WithHidden(this, 1);
        await Refresh(cut, layout: true);
        await Type(cut, "x");
        Assert.Equal("A3", cut.Instance.ActiveCell);
    }

    [Fact]
    public async Task Copy_Skips_Hidden_Rows_And_Paste_Moves_Formulas_From_Their_Source_Row()
    {
        var cut = Render(Book(Sheet("S", ("A1", "1"), ("A2", "2"), ("A3", "3"), ("B3", "=A3"))));
        cut.Instance.HiddenRowPredicates.Add(r => r == 1);
        await Refresh(cut, layout: true);

        await Select(cut, "A1:B3");
        await Key(cut, "c", ctrl: true);
        Assert.Equal("1\t\n3\t3", cut.Instance.ClipboardText!.Replace("\r\n", "\n"));

        await Select(cut, "D1");
        await Paste(cut, cut.Instance.ClipboardText!);
        Assert.Equal("1", Raw(cut, "D1"));
        Assert.Equal("3", Raw(cut, "D2"));
        Assert.Equal("=D2", Raw(cut, "E2"));        // =A3 copied from row 3 to row 2 is =D2 shifted by the real distance
    }

    [Fact]
    public async Task Visible_Rows_Helpers_Agree_With_IsRowHidden()
    {
        var cut = WithHidden(this, 1, 3);
        Assert.Equal(new[] { 0, 2, 4 }, cut.Instance.VisibleRowsIn(0, 4).ToArray());
        Assert.True(cut.Instance.IsRowHidden(3));
        Assert.Equal(2, cut.Instance.NextVisibleRow(0, 1));
        Assert.Equal(-1, cut.Instance.NextVisibleRow(0, -1));
    }

    [Fact]
    public void Menu_And_Toolbar_Contributions_Are_Collected_In_Order()
    {
        var cut = Render();
        cut.Instance.MenuItemSources.Clear();      // the features register their own entries; this test is about the order of the lists
        cut.Instance.ToolbarItems.Clear();
        cut.Instance.MenuItemSources.Add(() => new[] { new SpreadsheetMenuItem("Second", () => Task.CompletedTask, Order: 20, Group: "b") });
        cut.Instance.MenuItemSources.Add(() => new[] { new SpreadsheetMenuItem("First", () => Task.CompletedTask, "Ctrl+X", Order: 10, Group: "a") });
        cut.Instance.ToolbarItems.Add(new SpreadsheetToolbarItem("view", 2, b => { }));

        // the features register their own entries too (tables add "Insert table"), so look at this test's groups only
        var items = cut.Instance.CollectMenuItems().Where(i => i.Group is "a" or "b").ToList();
        Assert.Equal(new[] { "First", "Second" }, items.Select(i => i.Label).ToArray());
        Assert.Equal("Ctrl+X", items[0].Shortcut);
        Assert.False(items[0].Disabled);
        Assert.Single(cut.Instance.ToolbarItems, i => i.Group == "view");
    }

    [Fact]
    public async Task After_Command_Handlers_Run_For_Edits_And_Undo()
    {
        var cut = Render();
        var count = 0;
        cut.Instance.AfterCommandHandlers.Add(_ => { count++; return Task.CompletedTask; });
        await Type(cut, "5");
        Assert.Equal(1, count);
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(2, count);
    }
}
