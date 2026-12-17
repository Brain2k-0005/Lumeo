using System.Globalization;

namespace Lumeo.SpreadsheetEngine;

/// <summary>Evaluates formula ASTs against a <see cref="WorkbookCalculator"/>. Functions receive the context and their unevaluated arguments.</summary>
internal sealed class EvalContext
{
    internal readonly WorkbookCalculator Calc;

    /// <summary>The sheet the formula being evaluated lives on (unqualified references resolve here).</summary>
    public int Sheet;

    public EvalContext(WorkbookCalculator calc) { Calc = calc; }

    /// <summary>Excel's limit for the text in one cell. Text built by a formula is refused past it, before it is allocated.</summary>
    public const int MaxTextLength = 32767;

    public static readonly DateTime SerialEpoch = new(1899, 12, 30);

    // ------------------------------------------------------------------ scalar evaluation

    public CellValue Eval(Node n)
    {
        switch (n)
        {
            case NumberNode x: return CellValue.Of(x.Value);
            case TextNode t: return CellValue.Of(t.Value);
            case BoolNode b: return CellValue.Of(b.Value);
            case ErrorNode e: return CellValue.Err(e.Error);
            case MissingNode: return CellValue.Blank;
            case NameNode: return CellValue.NameError;
            case RefNode r: return EvalRef(r.Ref);
            case UnaryNode u:
            {
                var v = Eval(u.Operand);
                if (!u.Negate) return v;
                if (!ToNumber(v, out var d, out var err)) return err;
                return Number(-d);
            }
            case PercentNode p:
            {
                var v = Eval(p.Operand);
                if (!ToNumber(v, out var d, out var err)) return err;
                return Number(d / 100);
            }
            case BinaryNode bn: return EvalBinary(bn);
            case FuncNode f:
            {
                if (!FunctionTable.TryGet(f.Name, out var impl)) return CellValue.NameError;
                return impl(this, f.Args);
            }
        }
        return CellValue.ValueError;
    }

    private CellValue EvalRef(RefData d)
    {
        if (!Calc.TryResolveSheet(d.Sheet, Sheet, out var si)) return CellValue.RefError;
        if (d.IsRange && (d.Row1 != d.Row2 || d.Col1 != d.Col2)) return CellValue.ValueError;
        return Calc.ReadCell(si, d.Row1, d.Col1);
    }

    /// <summary>
    /// Evaluates a chain of binary operators. The left spine is walked in a loop, so a formula such as
    /// <c>=1+1+1+...</c> with thousands of terms does not need a stack frame per term.
    /// </summary>
    private CellValue EvalBinary(BinaryNode top)
    {
        if (top.Left is not BinaryNode) return Apply(top.Op, Eval(top.Left), Eval(top.Right));
        var spine = new List<BinaryNode>();
        Node cur = top;
        while (cur is BinaryNode b) { spine.Add(b); cur = b.Left; }
        var acc = Eval(cur);
        for (var i = spine.Count - 1; i >= 0; i--)
            acc = Apply(spine[i].Op, acc, Eval(spine[i].Right));
        return acc;
    }

    private static CellValue Apply(BinOp op, CellValue l, CellValue r)
    {
        switch (op)
        {
            case BinOp.Concat:
            {
                if (l.IsError) return l;
                if (r.IsError) return r;
                var ls = l.ToDisplayInvariant();
                var rs = r.ToDisplayInvariant();
                if ((long)ls.Length + rs.Length > MaxTextLength) return CellValue.ValueError;
                return CellValue.Of(ls + rs);
            }
            case BinOp.Eq:
            case BinOp.Ne:
            case BinOp.Lt:
            case BinOp.Gt:
            case BinOp.Le:
            case BinOp.Ge:
            {
                if (!TryCompare(l, r, out var cmp, out var err)) return err;
                return CellValue.Of(op switch
                {
                    BinOp.Eq => cmp == 0,
                    BinOp.Ne => cmp != 0,
                    BinOp.Lt => cmp < 0,
                    BinOp.Gt => cmp > 0,
                    BinOp.Le => cmp <= 0,
                    _ => cmp >= 0,
                });
            }
        }
        if (!ToNumber(l, out var x, out var e1)) return e1;
        if (!ToNumber(r, out var y, out var e2)) return e2;
        switch (op)
        {
            case BinOp.Add: return Number(x + y);
            case BinOp.Sub: return Number(x - y);
            case BinOp.Mul: return Number(x * y);
            case BinOp.Div: return y == 0 ? CellValue.DivZero : Number(x / y);
            case BinOp.Pow: return Power(x, y);
        }
        return CellValue.ValueError;
    }

    // ------------------------------------------------------------------ coercion

    public static CellValue Number(double d) => double.IsFinite(d) ? CellValue.Of(d) : CellValue.NumError;

    public static CellValue Power(double x, double y)
    {
        if (x == 0 && y < 0) return CellValue.DivZero;
        if (x == 0 && y == 0) return CellValue.NumError;
        return Number(Math.Pow(x, y));
    }

    /// <summary>Excel coercion to a number: blank = 0, TRUE = 1, numeric text parses, anything else is #VALUE!.</summary>
    public static bool ToNumber(CellValue v, out double d, out CellValue err)
    {
        err = default;
        switch (v.Kind)
        {
            case ValueKind.Number: d = v.Number; return true;
            case ValueKind.Bool: d = v.Number; return true;
            case ValueKind.Blank: d = 0; return true;
            case ValueKind.Text:
                if (TryParseNumber(v.Text, out d)) return true;
                err = CellValue.ValueError;
                return false;
            default:
                d = 0; err = v; return false;
        }
    }

    public static bool TryParseNumber(string s, out double d)
    {
        d = 0;
        var t = s.Trim();
        if (t.Length == 0) return false;
        var c = t[0];
        if (!(char.IsAsciiDigit(c) || c == '.' || c == '-' || c == '+')) return false;
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && double.IsFinite(d);
    }

    public static bool ToText(CellValue v, out string s, out CellValue err)
    {
        err = default;
        if (v.IsError) { s = ""; err = v; return false; }
        s = v.ToDisplayInvariant();
        return true;
    }

    public static bool ToBool(CellValue v, out bool b, out CellValue err)
    {
        err = default;
        switch (v.Kind)
        {
            case ValueKind.Bool: b = v.Bool; return true;
            case ValueKind.Number: b = v.Number != 0; return true;
            case ValueKind.Blank: b = false; return true;
            case ValueKind.Text:
                if (string.Equals(v.Text, "TRUE", StringComparison.OrdinalIgnoreCase)) { b = true; return true; }
                if (string.Equals(v.Text, "FALSE", StringComparison.OrdinalIgnoreCase)) { b = false; return true; }
                b = false; err = CellValue.ValueError; return false;
            default:
                b = false; err = v; return false;
        }
    }

    /// <summary>Excel ordering: numbers &lt; text &lt; booleans; text compares case-insensitively; blank matches the other operand's type.</summary>
    public static bool TryCompare(CellValue a, CellValue b, out int cmp, out CellValue err)
    {
        cmp = 0; err = default;
        if (a.IsError) { err = a; return false; }
        if (b.IsError) { err = b; return false; }
        if (a.IsBlank && b.IsBlank) return true;
        if (a.IsBlank) a = DefaultOf(b);
        if (b.IsBlank) b = DefaultOf(a);
        var ra = Rank(a); var rb = Rank(b);
        if (ra != rb) { cmp = ra.CompareTo(rb); return true; }
        cmp = a.Kind switch
        {
            ValueKind.Number => a.Number.CompareTo(b.Number),
            ValueKind.Text => string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase),
            _ => a.Bool.CompareTo(b.Bool),
        };
        cmp = Math.Sign(cmp);
        return true;
    }

    private static int Rank(CellValue v) => v.Kind switch { ValueKind.Number => 0, ValueKind.Text => 1, _ => 2 };

    private static CellValue DefaultOf(CellValue other) => other.Kind switch
    {
        ValueKind.Text => CellValue.Of(""),
        ValueKind.Bool => CellValue.Of(false),
        _ => CellValue.Of(0d),
    };

    // ------------------------------------------------------------------ argument helpers for functions

    public static bool HasArg(Node[] a, int i) => i < a.Length && a[i] is not MissingNode;

    public bool Num(Node n, out double d, out CellValue err) => ToNumber(Eval(n), out d, out err);
    public bool Str(Node n, out string s, out CellValue err) => ToText(Eval(n), out s, out err);
    public bool Bool(Node n, out bool b, out CellValue err) => ToBool(Eval(n), out b, out err);

    /// <summary>Resolves a reference argument (a cell counts as a 1x1 range). Fails with #REF! for an unknown sheet and #VALUE! for a non-reference.</summary>
    public bool TryGetRange(Node n, out RangeArg range, out CellValue err)
    {
        range = default; err = default;
        if (n is not RefNode r) { err = CellValue.ValueError; return false; }
        var d = r.Ref;
        if (!Calc.TryResolveSheet(d.Sheet, Sheet, out var si)) { err = CellValue.RefError; return false; }
        range = new RangeArg(si, Math.Min(d.Row1, d.Row2), Math.Min(d.Col1, d.Col2), Math.Max(d.Row1, d.Row2), Math.Max(d.Col1, d.Col2));
        return true;
    }

    /// <summary>The cells of a range in row-major order, blanks included.</summary>
    public IEnumerable<CellValue> Cells(RangeArg r)
    {
        for (var row = r.R1; row <= r.R2; row++)
            for (var col = r.C1; col <= r.C2; col++)
                yield return Calc.ReadCell(r.Sheet, row, col);
    }

    public CellValue ReadCell(int sheet, int row, int col) => Calc.ReadCell(sheet, row, col);
}
