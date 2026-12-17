using Lumeo.SpreadsheetEngine;

namespace Lumeo.Tests.Components.SpreadsheetEngineTests;

internal static class Ss
{
    public static Worksheet Ws(string name, params (string Addr, string? Val)[] cells)
    {
        var s = new Worksheet { Name = name };
        foreach (var (a, v) in cells) s.Cells[a] = new SheetCell { Value = v };
        return s;
    }

    public static Worksheet Ws(params (string Addr, string? Val)[] cells) => Ws("Sheet1", cells);

    public static WorkbookCalculator Calc(params Worksheet[] sheets)
    {
        var c = new WorkbookCalculator(sheets, () => new DateTime(2024, 3, 15, 12, 0, 0));
        c.Recalculate();
        return c;
    }

    /// <summary>Evaluates a formula placed in Z99 of a sheet holding the given cells.</summary>
    public static CellValue Eval(string formula, params (string Addr, string? Val)[] cells)
    {
        var all = cells.Append(("Z99", formula)).ToArray();
        return Calc(Ws(all)).GetValue(0, "Z99");
    }

    public static CellValue N(double d) => CellValue.Of(d);
    public static CellValue T(string s) => CellValue.Of(s);
    public static CellValue B(bool b) => CellValue.Of(b);
    public static CellValue E(SheetError e) => CellValue.Err(e);

    public static string Text(this Worksheet s, string addr) => s.Cells.TryGetValue(addr, out var c) ? c.Value ?? "" : "";
}
