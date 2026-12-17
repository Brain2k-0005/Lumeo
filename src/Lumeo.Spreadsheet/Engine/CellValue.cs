using System.Globalization;

namespace Lumeo.SpreadsheetEngine;

/// <summary>The error codes a cell can evaluate to.</summary>
internal enum SheetError : byte
{
    None = 0,
    DivZero,
    Value,
    Ref,
    Name,
    Num,
    NA,
    Circ,
}

internal enum ValueKind : byte
{
    Blank,
    Number,
    Text,
    Bool,
    Error,
}

internal static class SheetErrors
{
    public static string Code(SheetError e) => e switch
    {
        SheetError.DivZero => "#DIV/0!",
        SheetError.Value => "#VALUE!",
        SheetError.Ref => "#REF!",
        SheetError.Name => "#NAME?",
        SheetError.Num => "#NUM!",
        SheetError.NA => "#N/A",
        SheetError.Circ => "#CIRC!",
        _ => "",
    };

    public static readonly string[] AllCodes = { "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#N/A", "#CIRC!" };

    public static bool TryParse(string? text, out SheetError error)
    {
        error = SheetError.None;
        if (text is null) return false;
        switch (text.ToUpperInvariant())
        {
            case "#DIV/0!": error = SheetError.DivZero; return true;
            case "#VALUE!": error = SheetError.Value; return true;
            case "#REF!": error = SheetError.Ref; return true;
            case "#NAME?": error = SheetError.Name; return true;
            case "#NUM!": error = SheetError.Num; return true;
            case "#N/A": error = SheetError.NA; return true;
            case "#CIRC!": error = SheetError.Circ; return true;
        }
        return false;
    }
}

/// <summary>An evaluated cell value: blank, number, text, boolean or error.</summary>
internal readonly struct CellValue : IEquatable<CellValue>
{
    private readonly double _number;
    private readonly string? _text;
    private readonly SheetError _error;

    public ValueKind Kind { get; }

    private CellValue(ValueKind kind, double number, string? text, SheetError error)
    {
        Kind = kind; _number = number; _text = text; _error = error;
    }

    public static CellValue Blank => default;
    public static CellValue Of(double d) => new(ValueKind.Number, d, null, SheetError.None);
    public static CellValue Of(string s) => new(ValueKind.Text, 0, s, SheetError.None);
    public static CellValue Of(bool b) => new(ValueKind.Bool, b ? 1 : 0, null, SheetError.None);
    public static CellValue Err(SheetError e) => new(ValueKind.Error, 0, null, e);

    public static readonly CellValue DivZero = Err(SheetError.DivZero);
    public static readonly CellValue ValueError = Err(SheetError.Value);
    public static readonly CellValue RefError = Err(SheetError.Ref);
    public static readonly CellValue NameError = Err(SheetError.Name);
    public static readonly CellValue NumError = Err(SheetError.Num);
    public static readonly CellValue NAError = Err(SheetError.NA);
    public static readonly CellValue CircError = Err(SheetError.Circ);

    public bool IsBlank => Kind == ValueKind.Blank;
    public bool IsNumber => Kind == ValueKind.Number;
    public bool IsText => Kind == ValueKind.Text;
    public bool IsBool => Kind == ValueKind.Bool;
    public bool IsError => Kind == ValueKind.Error;

    /// <summary>The numeric value of a number, or 1/0 for a boolean.</summary>
    public double Number => _number;
    public string Text => _text ?? "";
    public bool Bool => _number != 0;
    public SheetError Error => _error;

    public bool Equals(CellValue other) =>
        Kind == other.Kind && _number.Equals(other._number) && string.Equals(_text, other._text, StringComparison.Ordinal) && _error == other._error;

    public override bool Equals(object? obj) => obj is CellValue v && Equals(v);
    public override int GetHashCode() => HashCode.Combine(Kind, _number, _text, _error);
    public static bool operator ==(CellValue a, CellValue b) => a.Equals(b);
    public static bool operator !=(CellValue a, CellValue b) => !a.Equals(b);

    /// <summary>Text form used by concatenation and text functions (invariant culture).</summary>
    public string ToDisplayInvariant() => Kind switch
    {
        ValueKind.Blank => "",
        ValueKind.Number => NumberText(_number),
        ValueKind.Text => Text,
        ValueKind.Bool => Bool ? "TRUE" : "FALSE",
        ValueKind.Error => SheetErrors.Code(_error),
        _ => "",
    };

    internal static string NumberText(double d)
    {
        if (d == 0) return "0";
        return d.ToString("G15", CultureInfo.InvariantCulture);
    }

    public override string ToString() => Kind switch
    {
        ValueKind.Blank => "<blank>",
        ValueKind.Text => "\"" + Text + "\"",
        _ => ToDisplayInvariant(),
    };
}
