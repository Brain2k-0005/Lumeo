namespace Lumeo;

/// <summary>A range of a sheet shown as a table, with a heading row, banded rows, and column filters.</summary>
public sealed class SheetTable
{
    /// <summary>Gets or sets the table's range, such as <c>A1:D20</c>. The first row holds the column headings.</summary>
    public string Range { get; set; } = "";

    /// <summary>Gets or sets the comparison filter per column, keyed by the 0-based column offset within the table.</summary>
    public Dictionary<int, ColumnFilter> Conditions { get; set; } = new();

    /// <summary>Gets or sets the values to keep per column, keyed by the 0-based column offset within the table.</summary>
    public Dictionary<int, HashSet<string>> Filters { get; set; } = new();
}

/// <summary>A comparison that decides which rows of a table column stay visible.</summary>
public sealed class ColumnFilter
{
    /// <summary>Gets or sets the comparison to apply.</summary>
    public FilterOperator Operator { get; set; }

    /// <summary>Gets or sets the value to compare with.</summary>
    public string? Value { get; set; }

    /// <summary>Gets or sets the upper value for range comparisons such as "between".</summary>
    public string? Value2 { get; set; }
}
