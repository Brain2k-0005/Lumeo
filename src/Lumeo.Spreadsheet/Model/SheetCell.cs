namespace Lumeo;

/// <summary>The contents and formatting of one cell.</summary>
public sealed class SheetCell
{
    /// <summary>
    /// Gets or sets the raw input: a number in invariant culture (<c>1.5</c>), text, or a formula
    /// starting with <c>=</c>. <c>null</c> or empty means the cell holds formatting only.
    /// </summary>
    public string? Value { get; set; }

    /// <summary>Gets or sets whether the text is bold.</summary>
    public bool Bold { get; set; }

    /// <summary>Gets or sets whether the text is italic.</summary>
    public bool Italic { get; set; }

    /// <summary>Gets or sets whether the text is underlined.</summary>
    public bool Underline { get; set; }

    /// <summary>Gets or sets the horizontal alignment.</summary>
    public SheetCellAlignment Alignment { get; set; }

    /// <summary>Gets or sets how a number is displayed.</summary>
    public SheetNumberFormat Format { get; set; }

    /// <summary>Gets or sets the font family, or <c>null</c> for the theme's font.</summary>
    public string? FontFamily { get; set; }

    /// <summary>Gets or sets the font size in points, or <c>null</c> for the default size.</summary>
    public double? FontSize { get; set; }

    /// <summary>Gets or sets the text color as a hex value such as <c>#B91C1C</c>. This is document content, saved with the cell.</summary>
    public string? Color { get; set; }

    /// <summary>Gets or sets the fill color as a hex value such as <c>#FEF3C7</c>. This is document content, saved with the cell.</summary>
    public string? Background { get; set; }
}
