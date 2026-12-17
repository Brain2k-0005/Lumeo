using System.Globalization;

namespace Lumeo.SpreadsheetEngine;

internal delegate CellValue FunctionImpl(EvalContext ctx, Node[] args);

/// <summary>
/// The built-in worksheet functions, looked up by case-insensitive name. Each receives its arguments unevaluated
/// so that IF and IFERROR can be lazy and aggregates can read ranges without copying them. Later waves add
/// functions with <see cref="Register"/>.
/// </summary>
internal static class FunctionTable
{
    private static readonly Dictionary<string, FunctionImpl> Table = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SUM"] = Sum,
        ["AVERAGE"] = Average,
        ["COUNT"] = Count,
        ["COUNTA"] = CountA,
        ["COUNTBLANK"] = CountBlank,
        ["MIN"] = (c, a) => MinMax(c, a, true),
        ["MAX"] = (c, a) => MinMax(c, a, false),
        ["PRODUCT"] = Product,
        ["MEDIAN"] = Median,
        ["ROUND"] = (c, a) => Round(c, a, 0),
        ["ROUNDUP"] = (c, a) => Round(c, a, 1),
        ["ROUNDDOWN"] = (c, a) => Round(c, a, 2),
        ["INT"] = (c, a) => Math1(c, a, Math.Floor),
        ["ABS"] = (c, a) => Math1(c, a, Math.Abs),
        ["SQRT"] = Sqrt,
        ["POWER"] = Power,
        ["MOD"] = Mod,
        ["PI"] = (c, a) => a.Length == 0 ? CellValue.Of(Math.PI) : CellValue.ValueError,
        ["IF"] = If,
        ["IFERROR"] = IfError,
        ["AND"] = (c, a) => Logical(c, a, true),
        ["OR"] = (c, a) => Logical(c, a, false),
        ["NOT"] = Not,
        ["TRUE"] = (c, a) => a.Length == 0 ? CellValue.Of(true) : CellValue.ValueError,
        ["FALSE"] = (c, a) => a.Length == 0 ? CellValue.Of(false) : CellValue.ValueError,
        ["SUMIF"] = SumIf,
        ["COUNTIF"] = CountIf,
        ["AVERAGEIF"] = AverageIf,
        ["LEN"] = (c, a) => Text1(c, a, s => CellValue.Of((double)s.Length)),
        ["UPPER"] = (c, a) => Text1(c, a, s => CellValue.Of(s.ToUpperInvariant())),
        ["LOWER"] = (c, a) => Text1(c, a, s => CellValue.Of(s.ToLowerInvariant())),
        ["TRIM"] = (c, a) => Text1(c, a, Trim),
        ["LEFT"] = (c, a) => LeftRight(c, a, true),
        ["RIGHT"] = (c, a) => LeftRight(c, a, false),
        ["MID"] = Mid,
        ["CONCAT"] = Concat,
        ["CONCATENATE"] = Concat,
        ["TEXTJOIN"] = TextJoin,
        ["TODAY"] = (c, a) => a.Length == 0 ? CellValue.Of(Math.Floor((c.Calc.Clock().Date - EvalContext.SerialEpoch).TotalDays)) : CellValue.ValueError,
        ["NOW"] = (c, a) => a.Length == 0 ? CellValue.Of((c.Calc.Clock() - EvalContext.SerialEpoch).TotalDays) : CellValue.ValueError,
        ["VLOOKUP"] = (c, a) => Lookup(c, a, true),
        ["HLOOKUP"] = (c, a) => Lookup(c, a, false),
        ["INDEX"] = Index,
        ["MATCH"] = Match,
    };

    public static bool TryGet(string name, out FunctionImpl impl) => Table.TryGetValue(name, out impl!);

    /// <summary>Adds or replaces a function.</summary>
    public static void Register(string name, FunctionImpl impl) => Table[name] = impl;

    public static IEnumerable<string> Names => Table.Keys;

    // ------------------------------------------------------------------ helpers

    private static bool Arity(Node[] a, int min, int max) => a.Length >= min && a.Length <= max;

    /// <summary>Feeds every number of the arguments to the visitor. Ranges and references ignore text, booleans and blanks; direct arguments coerce.</summary>
    private static CellValue? Collect(EvalContext ctx, Node[] args, Action<double> onNumber)
    {
        foreach (var a in args)
        {
            if (a is MissingNode) continue;
            if (a is RefNode)
            {
                if (!ctx.TryGetRange(a, out var r, out var err)) return err;
                CellValue? bad = null;
                ctx.Calc.ForEachPopulated(r, (_, _, v) =>
                {
                    if (v.IsError) { bad ??= v; }
                    else if (v.IsNumber) onNumber(v.Number);
                });
                if (bad.HasValue) return bad;
                continue;
            }
            var val = ctx.Eval(a);
            switch (val.Kind)
            {
                case ValueKind.Error: return val;
                case ValueKind.Number:
                case ValueKind.Bool: onNumber(val.Number); break;
                case ValueKind.Text:
                    if (!EvalContext.TryParseNumber(val.Text, out var d)) return CellValue.ValueError;
                    onNumber(d);
                    break;
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ aggregates

    private static CellValue Sum(EvalContext c, Node[] a)
    {
        double sum = 0;
        var err = Collect(c, a, d => sum += d);
        return err ?? EvalContext.Number(sum);
    }

    private static CellValue Average(EvalContext c, Node[] a)
    {
        double sum = 0; long n = 0;
        var err = Collect(c, a, d => { sum += d; n++; });
        if (err.HasValue) return err.Value;
        return n == 0 ? CellValue.DivZero : EvalContext.Number(sum / n);
    }

    private static CellValue Count(EvalContext c, Node[] a)
    {
        double n = 0;
        foreach (var arg in a)
        {
            if (arg is MissingNode) continue;
            if (arg is RefNode)
            {
                if (!c.TryGetRange(arg, out var r, out var err)) return err;
                c.Calc.ForEachPopulated(r, (_, _, v) => { if (v.IsNumber) n++; });
                continue;
            }
            var val = c.Eval(arg);
            if (val.IsNumber || val.IsBool) n++;
            else if (val.IsText && EvalContext.TryParseNumber(val.Text, out _)) n++;
        }
        return CellValue.Of(n);
    }

    private static CellValue CountA(EvalContext c, Node[] a)
    {
        double n = 0;
        foreach (var arg in a)
        {
            if (arg is MissingNode) { n++; continue; }
            if (arg is RefNode)
            {
                if (!c.TryGetRange(arg, out var r, out var err)) return err;
                c.Calc.ForEachPopulated(r, (_, _, _) => n++);
                continue;
            }
            n++;
        }
        return CellValue.Of(n);
    }

    private static CellValue CountBlank(EvalContext c, Node[] a)
    {
        if (!Arity(a, 1, 1)) return CellValue.ValueError;
        if (!c.TryGetRange(a[0], out var r, out var err)) return err;
        double nonBlank = 0;
        c.Calc.ForEachPopulated(r, (_, _, v) => { if (!(v.IsText && v.Text.Length == 0)) nonBlank++; });
        return CellValue.Of((double)r.Area - nonBlank);
    }

    private static CellValue MinMax(EvalContext c, Node[] a, bool min)
    {
        double best = 0; var any = false;
        var err = Collect(c, a, d =>
        {
            if (!any) { best = d; any = true; }
            else best = min ? Math.Min(best, d) : Math.Max(best, d);
        });
        return err ?? CellValue.Of(any ? best : 0d);
    }

    private static CellValue Product(EvalContext c, Node[] a)
    {
        double p = 1; var any = false;
        var err = Collect(c, a, d => { p *= d; any = true; });
        if (err.HasValue) return err.Value;
        return any ? EvalContext.Number(p) : CellValue.Of(0d);
    }

    private static CellValue Median(EvalContext c, Node[] a)
    {
        var list = new List<double>();
        var err = Collect(c, a, list.Add);
        if (err.HasValue) return err.Value;
        if (list.Count == 0) return CellValue.NumError;
        list.Sort();
        var mid = list.Count / 2;
        return CellValue.Of(list.Count % 2 == 1 ? list[mid] : (list[mid - 1] + list[mid]) / 2);
    }

    // ------------------------------------------------------------------ math

    private static CellValue Math1(EvalContext c, Node[] a, Func<double, double> f)
    {
        if (!Arity(a, 1, 1)) return CellValue.ValueError;
        if (!c.Num(a[0], out var d, out var err)) return err;
        return EvalContext.Number(f(d));
    }

    private static CellValue Sqrt(EvalContext c, Node[] a)
    {
        if (!Arity(a, 1, 1)) return CellValue.ValueError;
        if (!c.Num(a[0], out var d, out var err)) return err;
        return d < 0 ? CellValue.NumError : CellValue.Of(Math.Sqrt(d));
    }

    private static CellValue Power(EvalContext c, Node[] a)
    {
        if (!Arity(a, 2, 2)) return CellValue.ValueError;
        if (!c.Num(a[0], out var x, out var e1)) return e1;
        if (!c.Num(a[1], out var y, out var e2)) return e2;
        return EvalContext.Power(x, y);
    }

    private static CellValue Mod(EvalContext c, Node[] a)
    {
        if (!Arity(a, 2, 2)) return CellValue.ValueError;
        if (!c.Num(a[0], out var n, out var e1)) return e1;
        if (!c.Num(a[1], out var d, out var e2)) return e2;
        if (d == 0) return CellValue.DivZero;
        return EvalContext.Number(n - d * Math.Floor(n / d));
    }

    /// <summary>ROUND (mode 0, half away from zero), ROUNDUP (1, away from zero), ROUNDDOWN (2, toward zero). Uses decimal arithmetic so 2.675 rounds to 2.68 as in Excel.</summary>
    private static CellValue Round(EvalContext c, Node[] a, int mode)
    {
        if (!Arity(a, 2, 2)) return CellValue.ValueError;
        if (!c.Num(a[0], out var x, out var e1)) return e1;
        if (!c.Num(a[1], out var dd, out var e2)) return e2;
        var digits = (int)Math.Truncate(Math.Clamp(dd, -400, 400));
        return EvalContext.Number(RoundValue(x, digits, mode));
    }

    internal static double RoundValue(double x, int digits, int mode)
    {
        if (x == 0) return 0;
        try
        {
            if (digits > 28 || digits < -28) throw new OverflowException();
            // Through 15 significant digits, as Excel does, not the (decimal) cast: how many digits
            // that cast keeps differs between runtimes and platforms (2.675 became 2.67499… on the
            // Linux CI runner and rounded to 2.67).
            var m = decimal.Parse(
                x.ToString("G15", System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture);
            var scale = 1m;
            for (var i = 0; i < Math.Abs(digits); i++) scale *= 10m;
            var scaled = digits >= 0 ? m * scale : m / scale;
            var r = mode switch
            {
                0 => Math.Round(scaled, 0, MidpointRounding.AwayFromZero),
                1 => scaled >= 0 ? Math.Ceiling(scaled) : Math.Floor(scaled),
                _ => Math.Truncate(scaled),
            };
            return (double)(digits >= 0 ? r / scale : r * scale);
        }
        catch (OverflowException)
        {
            var p = Math.Pow(10, digits);
            var scaled = x * p;
            var r = mode switch
            {
                0 => Math.Round(scaled, MidpointRounding.AwayFromZero),
                1 => scaled >= 0 ? Math.Ceiling(scaled) : Math.Floor(scaled),
                _ => Math.Truncate(scaled),
            };
            return r / p;
        }
    }

    // ------------------------------------------------------------------ logic

    private static CellValue If(EvalContext c, Node[] a)
    {
        if (!Arity(a, 2, 3)) return CellValue.ValueError;
        if (!c.Bool(a[0], out var cond, out var err)) return err;
        if (cond) return a[1] is MissingNode ? CellValue.Of(0d) : c.Eval(a[1]);
        if (a.Length < 3) return CellValue.Of(false);
        return a[2] is MissingNode ? CellValue.Of(0d) : c.Eval(a[2]);
    }

    private static CellValue IfError(EvalContext c, Node[] a)
    {
        if (!Arity(a, 2, 2)) return CellValue.ValueError;
        var v = c.Eval(a[0]);
        if (!v.IsError) return v;
        return a[1] is MissingNode ? CellValue.Of(0d) : c.Eval(a[1]);
    }

    private static CellValue Logical(EvalContext c, Node[] a, bool and)
    {
        if (a.Length == 0) return CellValue.ValueError;
        var any = false;
        var result = and;
        foreach (var arg in a)
        {
            if (arg is RefNode)
            {
                if (!c.TryGetRange(arg, out var r, out var err)) return err;
                CellValue? bad = null;
                c.Calc.ForEachPopulated(r, (_, _, v) =>
                {
                    if (v.IsError) { bad ??= v; return; }
                    if (v.IsBool || v.IsNumber)
                    {
                        any = true;
                        var b = v.Number != 0;
                        result = and ? result && b : result || b;
                    }
                });
                if (bad.HasValue) return bad.Value;
                continue;
            }
            if (arg is MissingNode) continue;
            var val = c.Eval(arg);
            if (!EvalContext.ToBool(val, out var bv, out var e2)) return e2;
            any = true;
            result = and ? result && bv : result || bv;
        }
        return any ? CellValue.Of(result) : CellValue.ValueError;
    }

    private static CellValue Not(EvalContext c, Node[] a)
    {
        if (!Arity(a, 1, 1)) return CellValue.ValueError;
        if (!c.Bool(a[0], out var b, out var err)) return err;
        return CellValue.Of(!b);
    }

    // ------------------------------------------------------------------ conditional aggregates

    private static CellValue SumIf(EvalContext c, Node[] a) => ConditionalAggregate(c, a, 0);
    private static CellValue AverageIf(EvalContext c, Node[] a) => ConditionalAggregate(c, a, 1);

    private static CellValue ConditionalAggregate(EvalContext c, Node[] a, int mode)
    {
        if (!Arity(a, 2, 3)) return CellValue.ValueError;
        if (!c.TryGetRange(a[0], out var range, out var err)) return err;
        var critValue = c.Eval(a[1]);
        if (critValue.IsError) return critValue;
        var crit = Criterion.Parse(critValue);
        var sumRange = range;
        var hasSumRange = false;
        if (a.Length == 3 && a[2] is not MissingNode)
        {
            if (!c.TryGetRange(a[2], out var sr, out err)) return err;
            sumRange = new RangeArg(sr.Sheet, sr.R1, sr.C1, sr.R1 + range.Rows - 1, sr.C1 + range.Cols - 1);
            hasSumRange = true;
        }
        double sum = 0, n = 0;
        CellValue? bad = null;
        ForEachCandidate(c, range, crit, (row, col, v) =>
        {
            if (!crit.Matches(v)) return;
            var target = hasSumRange ? c.ReadCell(sumRange.Sheet, sumRange.R1 + (row - range.R1), sumRange.C1 + (col - range.C1)) : v;
            if (target.IsError) { bad ??= target; return; }
            if (target.IsNumber) { sum += target.Number; n++; }
        });
        if (bad.HasValue) return bad.Value;
        if (mode == 0) return EvalContext.Number(sum);
        return n == 0 ? CellValue.DivZero : EvalContext.Number(sum / n);
    }

    private static CellValue CountIf(EvalContext c, Node[] a)
    {
        if (!Arity(a, 2, 2)) return CellValue.ValueError;
        if (!c.TryGetRange(a[0], out var range, out var err)) return err;
        var critValue = c.Eval(a[1]);
        if (critValue.IsError) return critValue;
        var crit = Criterion.Parse(critValue);
        double n = 0;
        ForEachCandidate(c, range, crit, (_, _, v) => { if (crit.Matches(v)) n++; });
        return CellValue.Of(n);
    }

    /// <summary>Visits the cells a criterion could match: all of them when the criterion can match blanks (and the range is small), else only populated ones.</summary>
    private static void ForEachCandidate(EvalContext c, RangeArg range, Criterion crit, Action<int, int, CellValue> visit)
    {
        if (crit.MatchesBlank && range.Area <= 1_000_000)
        {
            for (var r = range.R1; r <= range.R2; r++)
                for (var col = range.C1; col <= range.C2; col++)
                    visit(r, col, c.ReadCell(range.Sheet, r, col));
        }
        else c.Calc.ForEachPopulated(range, visit);
    }

    // ------------------------------------------------------------------ text

    private static CellValue Text1(EvalContext c, Node[] a, Func<string, CellValue> f)
    {
        if (!Arity(a, 1, 1)) return CellValue.ValueError;
        if (!c.Str(a[0], out var s, out var err)) return err;
        return f(s);
    }

    private static CellValue Trim(string s) =>
        CellValue.Of(string.Join(" ", s.Split(' ', StringSplitOptions.RemoveEmptyEntries)));

    private static CellValue LeftRight(EvalContext c, Node[] a, bool left)
    {
        if (!Arity(a, 1, 2)) return CellValue.ValueError;
        if (!c.Str(a[0], out var s, out var err)) return err;
        double n = 1;
        if (EvalContext.HasArg(a, 1) && !c.Num(a[1], out n, out err)) return err;
        if (n < 0) return CellValue.ValueError;
        var k = (int)Math.Min(Math.Truncate(n), s.Length);
        return CellValue.Of(left ? s[..k] : s[^k..]);
    }

    private static CellValue Mid(EvalContext c, Node[] a)
    {
        if (!Arity(a, 3, 3)) return CellValue.ValueError;
        if (!c.Str(a[0], out var s, out var err)) return err;
        if (!c.Num(a[1], out var start, out err)) return err;
        if (!c.Num(a[2], out var len, out err)) return err;
        if (start < 1 || len < 0) return CellValue.ValueError;
        var i = (int)Math.Min(Math.Truncate(start) - 1, s.Length);
        var k = (int)Math.Min(Math.Truncate(len), s.Length - i);
        return CellValue.Of(s.Substring(i, k));
    }

    private static CellValue Concat(EvalContext c, Node[] a)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var arg in a)
        {
            if (arg is MissingNode) continue;
            if (arg is RefNode)
            {
                if (!c.TryGetRange(arg, out var r, out var err)) return err;
                if (r.Area > 1_000_000) return CellValue.ValueError;
                foreach (var v in c.Cells(r))
                {
                    if (v.IsError) return v;
                    var piece = v.ToDisplayInvariant();
                    if (sb.Length + (long)piece.Length > EvalContext.MaxTextLength) return CellValue.ValueError;
                    sb.Append(piece);
                }
                continue;
            }
            var val = c.Eval(arg);
            if (val.IsError) return val;
            var text = val.ToDisplayInvariant();
            if (sb.Length + (long)text.Length > EvalContext.MaxTextLength) return CellValue.ValueError;
            sb.Append(text);
        }
        return CellValue.Of(sb.ToString());
    }

    private static CellValue TextJoin(EvalContext c, Node[] a)
    {
        if (a.Length < 3) return CellValue.ValueError;
        if (!c.Str(a[0], out var delim, out var err)) return err;
        if (!c.Bool(a[1], out var ignoreEmpty, out err)) return err;
        var parts = new List<string>();
        long total = 0;
        CellValue? Add(string part)
        {
            total += part.Length + (parts.Count > 0 ? delim.Length : 0);
            if (total > EvalContext.MaxTextLength) return CellValue.ValueError;
            parts.Add(part);
            return null;
        }
        for (var i = 2; i < a.Length; i++)
        {
            var arg = a[i];
            if (arg is MissingNode) { if (!ignoreEmpty && Add("") is { } m) return m; continue; }
            if (arg is RefNode)
            {
                if (!c.TryGetRange(arg, out var r, out err)) return err;
                if (r.Area > 1_000_000) return CellValue.ValueError;
                foreach (var v in c.Cells(r))
                {
                    if (v.IsError) return v;
                    var t = v.ToDisplayInvariant();
                    if (ignoreEmpty && t.Length == 0) continue;
                    if (Add(t) is { } tooLong) return tooLong;
                }
                continue;
            }
            var val = c.Eval(arg);
            if (val.IsError) return val;
            var s = val.ToDisplayInvariant();
            if (ignoreEmpty && s.Length == 0) continue;
            if (Add(s) is { } over) return over;
        }
        return CellValue.Of(string.Join(delim, parts));
    }

    // ------------------------------------------------------------------ lookup

    /// <summary>True when two values are equal for lookup purposes (text compares case-insensitively and honours * and ? wildcards in the lookup value).</summary>
    private static bool LookupEquals(CellValue needle, CellValue cell)
    {
        if (needle.IsText && cell.IsText)
        {
            return Criterion.WildcardMatch(needle.Text, cell.Text);
        }
        if (needle.Kind != cell.Kind) return false;
        return needle.Kind switch
        {
            ValueKind.Number => needle.Number == cell.Number,
            ValueKind.Bool => needle.Bool == cell.Bool,
            _ => false,
        };
    }

    /// <summary>Position of the last value that is &lt;= (or &gt;= when descending) the needle, assuming sorted data; -1 when none.</summary>
    private static int ApproximateIndex(CellValue needle, IReadOnlyList<CellValue> values, bool descending)
    {
        var best = -1;
        for (var i = 0; i < values.Count; i++)
        {
            var v = values[i];
            if (v.IsBlank || v.IsError) continue;
            if (v.Kind != needle.Kind) continue; // only same-type values are comparable
            EvalContext.TryCompare(v, needle, out var cmp, out _);
            if (!descending)
            {
                if (cmp <= 0) best = i; else break;
            }
            else
            {
                if (cmp >= 0) best = i; else break;
            }
        }
        return best;
    }

    private static CellValue Lookup(EvalContext c, Node[] a, bool vertical)
    {
        if (!Arity(a, 3, 4)) return CellValue.ValueError;
        var needle = c.Eval(a[0]);
        if (needle.IsError) return needle;
        if (!c.TryGetRange(a[1], out var t, out var err)) return err;
        if (!c.Num(a[2], out var idxD, out err)) return err;
        var exact = false;
        if (EvalContext.HasArg(a, 3))
        {
            if (!c.Bool(a[3], out var approx, out err)) return err;
            exact = !approx;
        }
        var idx = (int)Math.Truncate(idxD);
        if (idx < 1) return CellValue.ValueError;
        var span = vertical ? t.Cols : t.Rows;
        if (idx > span) return CellValue.RefError;
        var len = vertical ? t.Rows : t.Cols;
        if ((long)len > 1_000_000) return CellValue.ValueError;
        var keys = new List<CellValue>(len);
        for (var i = 0; i < len; i++)
            keys.Add(vertical ? c.ReadCell(t.Sheet, t.R1 + i, t.C1) : c.ReadCell(t.Sheet, t.R1, t.C1 + i));

        var found = -1;
        if (exact)
        {
            for (var i = 0; i < keys.Count; i++)
                if (LookupEquals(needle, keys[i])) { found = i; break; }
        }
        else found = ApproximateIndex(needle, keys, false);
        if (found < 0) return CellValue.NAError;
        return vertical
            ? c.ReadCell(t.Sheet, t.R1 + found, t.C1 + idx - 1)
            : c.ReadCell(t.Sheet, t.R1 + idx - 1, t.C1 + found);
    }

    private static CellValue Index(EvalContext c, Node[] a)
    {
        if (!Arity(a, 2, 3)) return CellValue.ValueError;
        if (!c.TryGetRange(a[0], out var r, out var err)) return err;
        if (!c.Num(a[1], out var rowD, out err)) return err;
        double colD = 0;
        var hasCol = EvalContext.HasArg(a, 2);
        if (hasCol && !c.Num(a[2], out colD, out err)) return err;
        var row = (int)Math.Truncate(rowD);
        var col = (int)Math.Truncate(colD);
        if (!hasCol)
        {
            // One index into a single-row range picks the column.
            if (r.Rows == 1) { col = row; row = 1; }
            else col = r.Cols == 1 ? 1 : 0;
        }
        if (row < 0 || col < 0) return CellValue.ValueError;
        if (row == 0 || col == 0) return CellValue.ValueError; // whole row/column would need arrays
        if (row > r.Rows || col > r.Cols) return CellValue.RefError;
        return c.ReadCell(r.Sheet, r.R1 + row - 1, r.C1 + col - 1);
    }

    private static CellValue Match(EvalContext c, Node[] a)
    {
        if (!Arity(a, 2, 3)) return CellValue.ValueError;
        var needle = c.Eval(a[0]);
        if (needle.IsError) return needle;
        if (!c.TryGetRange(a[1], out var r, out var err)) return err;
        double type = 1;
        if (EvalContext.HasArg(a, 2) && !c.Num(a[2], out type, out err)) return err;
        if (r.Rows != 1 && r.Cols != 1) return CellValue.NAError;
        if (r.Area > 1_000_000) return CellValue.ValueError;
        var values = c.Cells(r).ToList();
        var found = -1;
        if (type == 0)
        {
            for (var i = 0; i < values.Count; i++)
                if (LookupEquals(needle, values[i])) { found = i; break; }
        }
        else found = ApproximateIndex(needle, values, type < 0);
        return found < 0 ? CellValue.NAError : CellValue.Of((double)(found + 1));
    }
}

/// <summary>A COUNTIF / SUMIF criterion such as <c>&gt;100</c>, <c>abc</c> or <c>&lt;&gt;x</c>.</summary>
internal sealed class Criterion
{
    private enum Op { Eq, Ne, Lt, Gt, Le, Ge }

    private Op _op;
    private bool _numeric;
    private bool _isBool;
    private double _number;
    private string _text = "";

    /// <summary>True when a blank cell can satisfy the criterion.</summary>
    public bool MatchesBlank => Matches(CellValue.Blank);

    public static Criterion Parse(CellValue v)
    {
        var c = new Criterion { _op = Op.Eq };
        switch (v.Kind)
        {
            case ValueKind.Number: c._numeric = true; c._number = v.Number; return c;
            case ValueKind.Bool: c._isBool = true; c._number = v.Number; return c;
            case ValueKind.Blank: c._text = ""; return c;
        }
        var s = v.Text;
        var i = 0;
        if (s.StartsWith("<=", StringComparison.Ordinal)) { c._op = Op.Le; i = 2; }
        else if (s.StartsWith(">=", StringComparison.Ordinal)) { c._op = Op.Ge; i = 2; }
        else if (s.StartsWith("<>", StringComparison.Ordinal)) { c._op = Op.Ne; i = 2; }
        else if (s.StartsWith('<')) { c._op = Op.Lt; i = 1; }
        else if (s.StartsWith('>')) { c._op = Op.Gt; i = 1; }
        else if (s.StartsWith('=')) { c._op = Op.Eq; i = 1; }
        var operand = s[i..];
        if (EvalContext.TryParseNumber(operand, out var d)) { c._numeric = true; c._number = d; }
        else if (string.Equals(operand, "TRUE", StringComparison.OrdinalIgnoreCase)) { c._isBool = true; c._number = 1; }
        else if (string.Equals(operand, "FALSE", StringComparison.OrdinalIgnoreCase)) { c._isBool = true; c._number = 0; }
        else c._text = operand;
        return c;
    }

    public bool Matches(CellValue v)
    {
        if (v.IsError) return false;
        if (_numeric)
        {
            double n;
            if (v.IsNumber) n = v.Number;
            else if (v.IsText && (_op == Op.Eq || _op == Op.Ne) && EvalContext.TryParseNumber(v.Text, out n)) { }
            else return _op == Op.Ne;
            return Cmp(n.CompareTo(_number));
        }
        if (_isBool)
        {
            if (!v.IsBool) return _op == Op.Ne;
            return Cmp(v.Number.CompareTo(_number));
        }
        // text operand
        switch (_op)
        {
            case Op.Eq:
                if (v.IsBlank) return _text.Length == 0;
                return v.IsText && WildcardMatch(_text, v.Text);
            case Op.Ne:
                if (v.IsBlank) return _text.Length != 0;
                return !(v.IsText && WildcardMatch(_text, v.Text));
            default:
                if (!v.IsText) return false;
                return Cmp(string.Compare(v.Text, _text, StringComparison.OrdinalIgnoreCase));
        }
    }

    private bool Cmp(int c) => _op switch
    {
        Op.Eq => c == 0,
        Op.Ne => c != 0,
        Op.Lt => c < 0,
        Op.Gt => c > 0,
        Op.Le => c <= 0,
        _ => c >= 0,
    };

    /// <summary>Case-insensitive match where <c>*</c> is any run, <c>?</c> any one character and <c>~</c> escapes the next character.</summary>
    public static bool WildcardMatch(string pattern, string text)
    {
        if (pattern.IndexOfAny(new[] { '*', '?', '~' }) < 0)
            return string.Equals(pattern, text, StringComparison.OrdinalIgnoreCase);
        return Match(pattern, text);
    }

    /// <summary>Linear greedy matching: remember the last <c>*</c> and fall back only to it, so the cost is O(text x pattern), never exponential.</summary>
    private static bool Match(string p, string t)
    {
        int pi = 0, ti = 0, starPi = -1, starTi = 0;
        while (ti < t.Length)
        {
            if (pi < p.Length && p[pi] == '*')
            {
                starPi = pi++;
                starTi = ti;
                continue;
            }
            if (pi < p.Length)
            {
                var pc = p[pi];
                var step = 1;
                var literal = false;
                if (pc == '~' && pi + 1 < p.Length) { pc = p[pi + 1]; step = 2; literal = true; }
                if ((!literal && pc == '?') || char.ToUpperInvariant(pc) == char.ToUpperInvariant(t[ti]))
                {
                    pi += step;
                    ti++;
                    continue;
                }
            }
            if (starPi < 0) return false;
            pi = starPi + 1;
            ti = ++starTi;
        }
        while (pi < p.Length && p[pi] == '*') pi++;
        return pi == p.Length;
    }
}

/// <summary>Formats an evaluated value for display with a cell's number format.</summary>
internal static class SheetFormatter
{
    public static string Format(CellValue v, SheetNumberFormat format, CultureInfo culture)
    {
        switch (v.Kind)
        {
            case ValueKind.Blank: return "";
            case ValueKind.Text: return v.Text;
            case ValueKind.Bool: return v.Bool ? "TRUE" : "FALSE";
            case ValueKind.Error: return SheetErrors.Code(v.Error);
        }
        var d = v.Number;
        return format switch
        {
            SheetNumberFormat.Number => d.ToString("N2", culture),
            SheetNumberFormat.Currency => d.ToString("C2", culture),
            SheetNumberFormat.Percent => d.ToString("P2", culture),
            _ => d == 0 ? "0" : d.ToString("G10", culture),
        };
    }
}
