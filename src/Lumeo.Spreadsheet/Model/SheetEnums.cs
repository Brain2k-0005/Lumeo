namespace Lumeo;

/// <summary>Horizontal alignment of a cell's content.</summary>
public enum SheetCellAlignment
{
    /// <summary>Text is aligned to the start and numbers to the end, as in Excel.</summary>
    General = 0,
    /// <summary>Aligned to the start of the cell.</summary>
    Left = 1,
    /// <summary>Centered in the cell.</summary>
    Center = 2,
    /// <summary>Aligned to the end of the cell.</summary>
    Right = 3,
}

/// <summary>How a numeric cell value is displayed.</summary>
public enum SheetNumberFormat
{
    /// <summary>The shortest form that reads back as the same number, up to ten significant digits.</summary>
    General = 0,
    /// <summary>A number with two decimal places and group separators, in the current culture.</summary>
    Number = 1,
    /// <summary>A currency amount with two decimal places, in the current culture.</summary>
    Currency = 2,
    /// <summary>A percentage with two decimal places: 0.25 is shown as 25.00 %.</summary>
    Percent = 3,
}

/// <summary>The file formats a spreadsheet can be exported to.</summary>
public enum SpreadsheetExportFormat
{
    /// <summary>An Excel workbook (.xlsx).</summary>
    Excel = 0,
    /// <summary>Comma-separated values (.csv) of one sheet.</summary>
    Csv = 1,
}
