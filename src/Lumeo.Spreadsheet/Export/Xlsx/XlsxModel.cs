namespace Lumeo.Xlsx;

// Neutral intermediate model for the OOXML writer. It deliberately knows nothing about the public
// Sheet / SheetCell types: the exporter maps those onto this, and the writer maps this onto
// SpreadsheetML. All rows and columns are ZERO-based here (row 0 = Excel row 1, col 0 = column A).

internal enum XlsxValueKind { Blank, Number, Text, Bool, Error }

/// <summary>A cell result: a literal value, or the cached result of a formula.</summary>
internal readonly record struct XlsxValue(XlsxValueKind Kind, double Number = 0, string? Text = null, bool Bool = false)
{
    public static XlsxValue Blank => default;
    public static XlsxValue FromNumber(double n) => new(XlsxValueKind.Number, Number: n);
    public static XlsxValue FromText(string s) => new(XlsxValueKind.Text, Text: s);
    public static XlsxValue FromBool(bool b) => new(XlsxValueKind.Bool, Bool: b);
    /// <summary>An error code such as <c>#DIV/0!</c>. Codes Excel does not know (e.g. <c>#CIRC!</c>) are written as <c>#VALUE!</c>.</summary>
    public static XlsxValue FromError(string code) => new(XlsxValueKind.Error, Text: code);
}

internal enum XlsxHAlign { General, Left, Center, Right }

internal enum XlsxNumberFormat
{
    General,
    /// <summary><c>#,##0.00</c> (Excel built-in 4), the same display as .NET "N2".</summary>
    Number,
    /// <summary>Culture currency, see <see cref="XlsxWriter"/> for the mapping.</summary>
    Currency,
    /// <summary><c>0.00%</c> (Excel built-in 10), 0.25 shows as 25.00%.</summary>
    Percent,
}

internal sealed record XlsxStyle
{
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public XlsxHAlign Align { get; init; }
    public XlsxNumberFormat Format { get; init; }
    /// <summary>Null = workbook default (Calibri).</summary>
    public string? FontFamily { get; init; }
    /// <summary>Points. Null = 11.</summary>
    public double? FontSize { get; init; }
    /// <summary>CSS hex (<c>#RGB</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>); unparsable values are ignored.</summary>
    public string? FontColor { get; init; }
    public string? FillColor { get; init; }

    public static XlsxStyle Default { get; } = new();
}

internal sealed class XlsxCell
{
    /// <summary>Formula without the leading "=", comma separators, invariant numbers. Null for a literal cell.</summary>
    public string? Formula { get; set; }
    /// <summary>The literal value, or the cached result when <see cref="Formula"/> is set.</summary>
    public XlsxValue Value { get; set; }
    public XlsxStyle Style { get; set; } = XlsxStyle.Default;
}

internal sealed class XlsxSheet
{
    public XlsxSheet(string name) => Name = name;

    /// <summary>Requested name; the writer sanitises it (see <see cref="XlsxNames"/>).</summary>
    public string Name { get; set; }
    public int FrozenRows { get; set; }
    public int FrozenColumns { get; set; }
    /// <summary>Column index (0-based) to width in CSS px.</summary>
    public Dictionary<int, double> ColumnWidthsPx { get; } = new();
    /// <summary>Row index (0-based) to height in CSS px.</summary>
    public Dictionary<int, double> RowHeightsPx { get; } = new();
    /// <summary>Width for columns without an explicit width. Null = Excel default (64 px).</summary>
    public double? DefaultColumnWidthPx { get; set; }
    /// <summary>Height for rows without an explicit height. Null = Excel default (20 px).</summary>
    public double? DefaultRowHeightPx { get; set; }
    public Dictionary<(int Row, int Col), XlsxCell> Cells { get; } = new();

    public XlsxCell Set(int row, int col, XlsxCell cell)
    {
        XlsxWriter.CheckAddress(row, col);
        Cells[(row, col)] = cell;
        return cell;
    }
}

internal sealed class XlsxWorkbook
{
    public List<XlsxSheet> Sheets { get; } = new();
    /// <summary>Written to docProps/core.xml. Fixed default keeps output deterministic; pass a real date if you want one.</summary>
    public DateTime CreatedUtc { get; set; } = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public string Creator { get; set; } = "Lumeo.Spreadsheet";
    /// <summary>
    /// Writes <c>fullCalcOnLoad="1"</c> into the workbook's calculation settings so Excel works every formula out
    /// again when the file opens (the cached results then only matter to readers that do not calculate).
    /// Default false.
    /// </summary>
    public bool FullCalcOnLoad { get; set; }
}
