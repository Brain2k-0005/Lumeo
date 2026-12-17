namespace Lumeo;

/// <summary>One sheet (worksheet) of a workbook: its cells, frozen panes, column and row sizes, and tables.</summary>
public sealed class Worksheet
{
    /// <summary>Gets or sets the sheet's name, shown on its tab and used by formulas on other sheets, as in <c>Sheet1!A1</c>.</summary>
    public string Name { get; set; } = "Sheet1";

    /// <summary>
    /// Gets or sets the cells by A1 address, such as <c>B3</c>. Addresses are case-insensitive.
    /// Empty cells are absent.
    /// </summary>
    public Dictionary<string, SheetCell> Cells { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the number of rows at the top that stay in view while the sheet scrolls.</summary>
    public int FrozenRows { get; set; }

    /// <summary>Gets or sets the number of columns at the start that stay in view while the sheet scrolls.</summary>
    public int FrozenColumns { get; set; }

    /// <summary>Gets or sets the column widths in pixels, keyed by column letters such as <c>B</c>.</summary>
    public Dictionary<string, int> ColumnWidths { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the row heights in pixels, keyed by the 1-based row number.</summary>
    public Dictionary<int, int> RowHeights { get; set; } = new();

    /// <summary>Gets or sets the tables on the sheet.</summary>
    public List<SheetTable> Tables { get; set; } = new();
}
