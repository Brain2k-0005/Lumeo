namespace Lumeo;

/// <summary>A named color offered by a color menu.</summary>
/// <param name="Name">The name shown in the menu and read aloud by screen readers.</param>
/// <param name="Value">The hex value a cell receives, such as <c>#FEF3C7</c>.</param>
public sealed record SpreadsheetColor(string Name, string Value);

/// <summary>An exported file.</summary>
/// <param name="FileName">The file name with its extension.</param>
/// <param name="ContentType">The media type.</param>
/// <param name="Content">The file's bytes.</param>
public sealed record ExportFile(string FileName, string ContentType, byte[] Content);

/// <summary>Describes cells that changed.</summary>
public sealed class SheetChangeEventArgs
{
    /// <summary>Gets or sets the index of the sheet that changed.</summary>
    public int SheetIndex { get; set; }

    /// <summary>Gets or sets the sheet that changed.</summary>
    public Worksheet Sheet { get; set; } = default!;

    /// <summary>Gets or sets the addresses of the cells that changed, such as <c>B3</c>.</summary>
    public IReadOnlyList<string> Addresses { get; set; } = Array.Empty<string>();
}

/// <summary>Describes the selection after it moved.</summary>
public sealed class SheetSelectionEventArgs
{
    /// <summary>Gets or sets the index of the sheet being shown.</summary>
    public int SheetIndex { get; set; }

    /// <summary>Gets or sets the address of the active cell, such as <c>B3</c>.</summary>
    public string ActiveCell { get; set; } = "A1";

    /// <summary>Gets or sets the selected range, such as <c>B3:D8</c>, or the active cell's address for one cell.</summary>
    public string Range { get; set; } = "A1";
}
