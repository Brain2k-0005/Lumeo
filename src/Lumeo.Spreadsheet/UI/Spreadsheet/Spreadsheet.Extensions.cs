using Microsoft.AspNetCore.Components;

namespace Lumeo;

// Internal extension points. Each wave-3 feature lives in its own partial file and fills the lists below from the
// registration hook it owns, so the features never edit the same lines of the shared files. Nothing here is public API.
//
//   RegisterToolbarFeature    toolbar, formatting, fonts and colours, zoom, status bar, full screen
//   RegisterStructureFeature  freeze panes, resize, context menu, insert and delete, sort
//   RegisterTablesFeature     tables and filters
//
// The hooks run once from OnInitialized, before the first render. The lists are read at render time, so a feature that
// changes what they return calls RefreshAsync (or InvalidateLayout first, when row visibility or sizes changed).

/// <summary>A key as the grid or its cell editor received it. JS folds the Command key into <see cref="Ctrl"/>, so <see cref="Meta"/> is only set by callers that build the event themselves.</summary>
internal sealed record SpreadsheetKeyEvent(string Key, bool Ctrl, bool Shift, bool Alt, bool Meta, bool Editing);

/// <summary>An entry of the context menu. Entries with a different <see cref="Group"/> are separated; entries sort by <see cref="Order"/> within the menu.</summary>
internal sealed record SpreadsheetMenuItem(string Label, Func<Task> Invoke, string? Shortcut = null, bool Disabled = false, string Group = "", int Order = 0);

/// <summary>A piece of the toolbar. Items of one <see cref="Group"/> sit together; they sort by <see cref="Order"/>.</summary>
internal sealed record SpreadsheetToolbarItem(string Group, int Order, RenderFragment Content);

public partial class Spreadsheet
{
    // ── Registration hooks (each feature implements exactly one, in its own file) ─────────

    partial void RegisterToolbarFeature();
    partial void RegisterStructureFeature();
    partial void RegisterTablesFeature();

    private void RegisterFeatures()
    {
        RegisterToolbarFeature();
        RegisterStructureFeature();
        RegisterTablesFeature();
    }

    // ── Keys ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Consulted first for every key. A handler that returns <c>true</c> has handled the key and the built-in handling is skipped. A handler that changed state renders it itself (RefreshAsync).</summary>
    internal List<Func<SpreadsheetKeyEvent, Task<bool>>> KeyHandlers { get; } = new();

    // ── Menus and toolbar ─────────────────────────────────────────────────────────────────

    /// <summary>Sources of context-menu entries; each is called when the menu opens.</summary>
    internal List<Func<IEnumerable<SpreadsheetMenuItem>>> MenuItemSources { get; } = new();

    /// <summary>Contributions to the toolbar.</summary>
    internal List<SpreadsheetToolbarItem> ToolbarItems { get; } = new();

    /// <summary>The context-menu entries of every source, in order.</summary>
    internal IReadOnlyList<SpreadsheetMenuItem> CollectMenuItems() =>
        MenuItemSources.SelectMany(s => s()).OrderBy(i => i.Order).ToList();

    // ── Grid decorations (rendered by SpreadsheetGrid only when the list is not empty) ────

    /// <summary>Extra content inside each column heading (resize handles).</summary>
    internal List<Func<int, RenderFragment?>> ColumnHeaderExtras { get; } = new();

    /// <summary>Extra content inside each row heading.</summary>
    internal List<Func<int, RenderFragment?>> RowHeaderExtras { get; } = new();

    /// <summary>Extra content inside each cell that is not being edited (filter buttons). Arguments: row, column, both 0-based.</summary>
    internal List<Func<int, int, RenderFragment?>> CellDecorators { get; } = new();

    /// <summary>Extra CSS classes of each cell (banding, heading styles). Arguments: row, column, both 0-based.</summary>
    internal List<Func<int, int, string?>> CellClassContributors { get; } = new();

    // ── Hidden rows ───────────────────────────────────────────────────────────────────────

    /// <summary>Predicates over a 0-based row; a row is hidden when any returns <c>true</c>. Call <see cref="InvalidateLayout"/> and <see cref="RefreshAsync"/> after the answers change.</summary>
    internal List<Func<int, bool>> HiddenRowPredicates { get; } = new();

    /// <summary>Whether the row is hidden. The one answer layout, rendering, keyboard navigation, copy and fills use.</summary>
    internal bool IsRowHidden(int row)
    {
        var p = HiddenRowPredicates;
        for (var i = 0; i < p.Count; i++)
            if (p[i](row)) return true;
        return false;
    }

    /// <summary>The rows of <paramref name="r1"/>..<paramref name="r2"/> that are not hidden, in order. What copy, fills and sums iterate.</summary>
    internal IEnumerable<int> VisibleRowsIn(int r1, int r2)
    {
        for (var r = r1; r <= r2; r++)
            if (!IsRowHidden(r)) yield return r;
    }

    /// <summary>The nearest visible row after (<paramref name="dir"/> = 1) or before (-1) <paramref name="from"/>, or -1 when there is none.</summary>
    internal int NextVisibleRow(int from, int dir)
    {
        for (var r = from + dir; r >= 0 && r < RowCount; r += dir)
            if (!IsRowHidden(r)) return r;
        return -1;
    }

    /// <summary>Moves <paramref name="steps"/> visible rows from <paramref name="from"/> (negative = up), stopping at the last visible row.</summary>
    internal int MoveVisibleRows(int from, int steps)
    {
        var dir = Math.Sign(steps);
        var r = from;
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            var n = NextVisibleRow(r, dir);
            if (n < 0) break;
            r = n;
        }
        return r;
    }

    /// <summary>The first row that is not hidden (0 when every row is hidden).</summary>
    internal int FirstVisibleRow() => IsRowHidden(0) ? Math.Max(0, NextVisibleRow(0, 1)) : 0;

    // ── Reacting to changes ───────────────────────────────────────────────────────────────

    /// <summary>Called after every command is executed, undone or redone (tables re-apply their filters here).</summary>
    internal List<Func<ISpreadsheetCommand, Task>> AfterCommandHandlers { get; } = new();

    private async Task RunAfterCommandHandlersAsync(ISpreadsheetCommand command)
    {
        if (AfterCommandHandlers.Count == 0) return;
        foreach (var h in AfterCommandHandlers.ToArray()) await h(command);
    }

    /// <summary>Redraws the grid, formula bar and tabs. After changing what the hooks return, call <see cref="InvalidateLayout"/> first when row visibility or sizes changed.</summary>
    internal Task RefreshAsync()
    {
        GridVersion++;
        BarVersion++;
        TabsVersion++;
        return InvokeAsync(StateHasChanged);
    }
}
