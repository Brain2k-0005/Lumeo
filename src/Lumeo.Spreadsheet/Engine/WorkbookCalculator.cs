using System.Globalization;

namespace Lumeo.SpreadsheetEngine;

internal enum CellStatus : byte { Clean, Dirty, InProgress }

/// <summary>A rectangle of cells on one sheet that a formula reads.</summary>
internal readonly struct Precedent
{
    public readonly int Sheet, R1, C1, R2, C2;
    public Precedent(int sheet, int r1, int c1, int r2, int c2) { Sheet = sheet; R1 = r1; C1 = c1; R2 = r2; C2 = c2; }
    public bool IsCell => R1 == R2 && C1 == C2;
}

/// <summary>A resolved range on one sheet (0-based, corners ordered).</summary>
internal readonly struct RangeArg
{
    public readonly int Sheet, R1, C1, R2, C2;
    public RangeArg(int sheet, int r1, int c1, int r2, int c2) { Sheet = sheet; R1 = r1; C1 = c1; R2 = r2; C2 = c2; }
    public int Rows => R2 - R1 + 1;
    public int Cols => C2 - C1 + 1;
    public long Area => (long)Rows * Cols;
}

internal sealed class CellState
{
    public int Sheet, Row, Col;
    public SheetCell Cell = null!;
    public Node? Ast;
    public bool IsFormula;
    public CellValue Value;
    public CellStatus Status;
    public bool Circ;
    public int StackIndex;
    public Precedent[] Precs = Array.Empty<Precedent>();
    public List<long>? OwnedCellDeps;
    public List<RangeSub>? OwnedSubs;
}

internal sealed class RangeSub
{
    public int R1, C1, R2, C2;
    public CellState Owner = null!;
}

internal sealed class SheetIndex
{
    public readonly Dictionary<long, CellState> States = new();
    public readonly List<RangeSub> Subs = new();
}

/// <summary>
/// Evaluates every formula of a workbook, tracks dependencies, and recalculates only what a change affects.
/// The model (<see cref="Sheet"/>) stays the source of truth: after changing it, tell the calculator with
/// <see cref="CellChanged(int,int,int)"/> (one cell) or <see cref="Recalculate"/> (anything else, e.g. after structural edits).
/// </summary>
internal sealed class WorkbookCalculator
{
    private readonly IReadOnlyList<Worksheet> _sheets;
    private SheetIndex[] _index = Array.Empty<SheetIndex>();
    private readonly Dictionary<string, int> _sheetByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, List<CellState>> _cellDeps = new();
    private readonly List<CellState> _dirty = new();
    private readonly EvalContext _ctx;
    private bool _built;

    public WorkbookCalculator(IReadOnlyList<Worksheet> sheets, Func<DateTime>? clock = null)
    {
        _sheets = sheets;
        Clock = clock ?? (() => DateTime.Now);
        _ctx = new EvalContext(this);
    }

    /// <summary>The time source for TODAY and NOW. Replaceable for tests.</summary>
    public Func<DateTime> Clock { get; set; }

    public IReadOnlyList<Worksheet> Sheets => _sheets;

    // ------------------------------------------------------------------ keys

    private static long CellKey(int row, int col) => ((long)row << 14) | (uint)col;
    private static long DepKey(int sheet, int row, int col) => ((long)sheet << 40) | ((long)row << 14) | (uint)col;

    // ------------------------------------------------------------------ public API

    /// <summary>Rebuilds the dependency index from the model and recalculates every formula.</summary>
    public void Recalculate()
    {
        Rebuild();
        RecalculateDirty();
    }

    /// <summary>Reads one cell of the model again after it was changed (value, formula, or removal) and marks its dependents dirty.</summary>
    public void CellChanged(int sheet, int row, int col)
    {
        if (!_built) { Recalculate(); return; }
        if (sheet < 0 || sheet >= _sheets.Count) return;

        var key = CellKey(row, col);
        var idx = _index[sheet];
        if (idx.States.TryGetValue(key, out var old))
        {
            Unregister(old);
            idx.States.Remove(key);
        }

        if (_sheets[sheet].Cells.TryGetValue(CellAddress.Format(row, col), out var cell))
        {
            var st = BuildState(sheet, row, col, cell);
            idx.States[key] = st;
            if (st.IsFormula)
            {
                Register(st);
                _dirty.Add(st); // BuildState left it Dirty
            }
        }
        MarkDependentsDirty(sheet, row, col);
    }

    public void CellChanged(int sheet, string address)
    {
        if (CellAddress.TryParse(address, out var r, out var c)) CellChanged(sheet, r, c);
    }

    /// <summary>Evaluates every dirty formula and returns the positions that were recalculated.</summary>
    public IReadOnlyList<(int Sheet, int Row, int Col)> RecalculateDirty()
    {
        if (!_built) Rebuild();
        var list = _dirty.ToArray();
        _dirty.Clear();
        var result = new List<(int, int, int)>(list.Length);
        foreach (var st in list)
        {
            EnsureClean(st);
            result.Add((st.Sheet, st.Row, st.Col));
        }
        return result;
    }

    /// <summary>The evaluated value of a cell (blank when the cell is empty or off the sheet).</summary>
    public CellValue GetValue(int sheet, int row, int col)
    {
        EnsureBuilt();
        return ReadCell(sheet, row, col);
    }

    public CellValue GetValue(int sheet, string address) =>
        CellAddress.TryParse(address, out var r, out var c) ? GetValue(sheet, r, c) : CellValue.Blank;

    /// <summary>The text a cell shows: its value formatted with the cell's number format in <paramref name="culture"/>.</summary>
    public string GetDisplayText(int sheet, string address, CultureInfo culture)
    {
        if (!CellAddress.TryParse(address, out var r, out var c)) return "";
        return GetDisplayText(sheet, r, c, culture);
    }

    public string GetDisplayText(int sheet, int row, int col, CultureInfo culture)
    {
        EnsureBuilt();
        if (sheet < 0 || sheet >= _sheets.Count) return "";
        var value = ReadCell(sheet, row, col);
        var format = SheetNumberFormat.General;
        if (_index[sheet].States.TryGetValue(CellKey(row, col), out var st)) format = st.Cell.Format;
        return SheetFormatter.Format(value, format, culture);
    }

    // ------------------------------------------------------------------ build

    private void EnsureBuilt()
    {
        if (!_built) Recalculate();
    }

    private void Rebuild()
    {
        _cellDeps.Clear();
        _dirty.Clear();
        _sheetByName.Clear();
        _index = new SheetIndex[_sheets.Count];
        for (var i = 0; i < _sheets.Count; i++)
        {
            _index[i] = new SheetIndex();
            _sheetByName.TryAdd(_sheets[i].Name ?? "", i);
        }
        for (var i = 0; i < _sheets.Count; i++)
        {
            var idx = _index[i];
            foreach (var kv in _sheets[i].Cells)
            {
                if (kv.Value is null || !CellAddress.TryParse(kv.Key, out var row, out var col)) continue;
                var st = BuildState(i, row, col, kv.Value);
                idx.States[CellKey(row, col)] = st;
            }
        }
        _built = true;
        for (var i = 0; i < _sheets.Count; i++)
        {
            foreach (var st in _index[i].States.Values)
            {
                if (!st.IsFormula) continue;
                Register(st);
                st.Status = CellStatus.Dirty;
                _dirty.Add(st);
            }
        }
    }

    private CellState BuildState(int sheet, int row, int col, SheetCell cell)
    {
        var st = new CellState { Sheet = sheet, Row = row, Col = col, Cell = cell };
        var raw = cell.Value;
        if (!string.IsNullOrEmpty(raw) && raw.Length > 1 && raw[0] == '=')
        {
            st.IsFormula = true;
            st.Status = CellStatus.Dirty;
            if (FormulaParser.TryParse(raw, out var ast)) st.Ast = ast;
            if (st.Ast is not null) st.Precs = CollectPrecedents(st.Ast, sheet);
        }
        else
        {
            st.Value = ParseLiteral(raw);
            st.Status = CellStatus.Clean;
        }
        return st;
    }

    /// <summary>Interprets the raw text of a non-formula cell: number (invariant), boolean, text, or blank.</summary>
    internal static CellValue ParseLiteral(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return CellValue.Blank;
        // A leading apostrophe marks text that would otherwise read as a number or a boolean (as in Excel); it is not part of the text.
        if (raw[0] == '\'') return CellValue.Of(raw[1..]);
        var t = raw.Trim();
        if (t.Length > 0)
        {
            var c = t[0];
            if (char.IsAsciiDigit(c) || c == '.' || c == '-' || c == '+')
            {
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
                    return CellValue.Of(d);
            }
            else if (t.Length is 4 or 5)
            {
                if (string.Equals(t, "TRUE", StringComparison.OrdinalIgnoreCase)) return CellValue.Of(true);
                if (string.Equals(t, "FALSE", StringComparison.OrdinalIgnoreCase)) return CellValue.Of(false);
            }
        }
        return CellValue.Of(raw);
    }

    // ------------------------------------------------------------------ dependencies

    private Precedent[] CollectPrecedents(Node ast, int ownSheet)
    {
        var list = new List<Precedent>();
        var seen = new HashSet<(int, int, int, int, int)>();
        Walk(ast);
        return list.ToArray();

        void Walk(Node n)
        {
            switch (n)
            {
                case RefNode r:
                {
                    var si = ownSheet;
                    if (r.Ref.Sheet is not null && !_sheetByName.TryGetValue(r.Ref.Sheet, out si)) return;
                    var d = r.Ref;
                    var r1 = Math.Min(d.Row1, d.Row2); var r2 = Math.Max(d.Row1, d.Row2);
                    var c1 = Math.Min(d.Col1, d.Col2); var c2 = Math.Max(d.Col1, d.Col2);
                    if (seen.Add((si, r1, c1, r2, c2))) list.Add(new Precedent(si, r1, c1, r2, c2));
                    break;
                }
                case UnaryNode u: Walk(u.Operand); break;
                case PercentNode p: Walk(p.Operand); break;
                case BinaryNode b:
                {
                    // Walk the left spine in a loop: a long a+b+c+... chain is as deep as it has terms.
                    var cur = b;
                    while (true)
                    {
                        Walk(cur.Right);
                        if (cur.Left is BinaryNode lb) cur = lb;
                        else { Walk(cur.Left); break; }
                    }
                    break;
                }
                case FuncNode f: foreach (var a in f.Args) Walk(a); break;
            }
        }
    }

    private void Register(CellState st)
    {
        foreach (var p in st.Precs)
        {
            if (p.IsCell)
            {
                var key = DepKey(p.Sheet, p.R1, p.C1);
                if (!_cellDeps.TryGetValue(key, out var list)) _cellDeps[key] = list = new List<CellState>(2);
                list.Add(st);
                (st.OwnedCellDeps ??= new List<long>()).Add(key);
            }
            else
            {
                var sub = new RangeSub { R1 = p.R1, C1 = p.C1, R2 = p.R2, C2 = p.C2, Owner = st };
                _index[p.Sheet].Subs.Add(sub);
                (st.OwnedSubs ??= new List<RangeSub>()).Add(sub);
            }
        }
    }

    private void Unregister(CellState st)
    {
        if (st.OwnedCellDeps is not null)
        {
            foreach (var key in st.OwnedCellDeps)
            {
                if (_cellDeps.TryGetValue(key, out var list))
                {
                    list.Remove(st);
                    if (list.Count == 0) _cellDeps.Remove(key);
                }
            }
            st.OwnedCellDeps = null;
        }
        if (st.OwnedSubs is not null)
        {
            var removeSet = new HashSet<RangeSub>(st.OwnedSubs);
            var sheets = new HashSet<int>();
            foreach (var p in st.Precs)
                if (!p.IsCell) sheets.Add(p.Sheet);
            foreach (var s in sheets)
                _index[s].Subs.RemoveAll(sub => removeSet.Contains(sub));
            st.OwnedSubs = null;
        }
        st.Status = CellStatus.Clean; // detached; ignore if still referenced by a dirty list
    }

    private void MarkDirty(CellState st)
    {
        if (st.Status == CellStatus.Dirty) return;
        st.Status = CellStatus.Dirty;
        st.Circ = false;
        _dirty.Add(st);
    }

    /// <summary>Marks every formula that (transitively) reads the cell as dirty.</summary>
    private void MarkDependentsDirty(int sheet, int row, int col)
    {
        var queue = new Queue<(int, int, int)>();
        queue.Enqueue((sheet, row, col));
        while (queue.Count > 0)
        {
            var (s, r, c) = queue.Dequeue();
            if (_cellDeps.TryGetValue(DepKey(s, r, c), out var list))
            {
                foreach (var dep in list)
                {
                    if (dep.Status == CellStatus.Dirty) continue;
                    MarkDirty(dep);
                    queue.Enqueue((dep.Sheet, dep.Row, dep.Col));
                }
            }
            foreach (var sub in _index[s].Subs)
            {
                if (r < sub.R1 || r > sub.R2 || c < sub.C1 || c > sub.C2) continue;
                var dep = sub.Owner;
                if (dep.Status == CellStatus.Dirty) continue;
                MarkDirty(dep);
                queue.Enqueue((dep.Sheet, dep.Row, dep.Col));
            }
        }
    }

    // ------------------------------------------------------------------ evaluation

    internal bool TryResolveSheet(string? name, int ownSheet, out int index)
    {
        if (name is null) { index = ownSheet; return true; }
        return _sheetByName.TryGetValue(name, out index);
    }

    /// <summary>Reads a cell, evaluating it first when it is a formula that is not up to date.</summary>
    internal CellValue ReadCell(int sheet, int row, int col)
    {
        if (sheet < 0 || sheet >= _index.Length) return CellValue.Blank;
        if (!_index[sheet].States.TryGetValue(CellKey(row, col), out var st)) return CellValue.Blank;
        if (st.Status != CellStatus.Clean) EnsureClean(st);
        return st.Value;
    }

    /// <summary>Visits every populated (non-blank) cell of a range. Visits in no particular order.</summary>
    internal void ForEachPopulated(RangeArg r, Action<int, int, CellValue> visit)
    {
        if (r.Sheet < 0 || r.Sheet >= _index.Length) return;
        var states = _index[r.Sheet].States;
        if (r.Area <= states.Count)
        {
            for (var row = r.R1; row <= r.R2; row++)
                for (var col = r.C1; col <= r.C2; col++)
                    if (states.TryGetValue(CellKey(row, col), out var st)) Visit(st);
        }
        else
        {
            foreach (var st in states.Values.ToArray())
                if (st.Row >= r.R1 && st.Row <= r.R2 && st.Col >= r.C1 && st.Col <= r.C2) Visit(st);
        }

        void Visit(CellState st)
        {
            if (st.Status != CellStatus.Clean) EnsureClean(st);
            if (st.Value.IsBlank) return;
            visit(st.Row, st.Col, st.Value);
        }
    }

    private void CollectDirtyPrecedents(CellState st, List<CellState> into)
    {
        foreach (var p in st.Precs)
        {
            var states = _index[p.Sheet].States;
            if (p.IsCell)
            {
                if (states.TryGetValue(CellKey(p.R1, p.C1), out var s) && s.Status != CellStatus.Clean) into.Add(s);
                continue;
            }
            var area = (long)(p.R2 - p.R1 + 1) * (p.C2 - p.C1 + 1);
            if (area <= states.Count)
            {
                for (var r = p.R1; r <= p.R2; r++)
                    for (var c = p.C1; c <= p.C2; c++)
                        if (states.TryGetValue(CellKey(r, c), out var s) && s.Status != CellStatus.Clean) into.Add(s);
            }
            else
            {
                foreach (var s in states.Values)
                    if (s.Status != CellStatus.Clean && s.Row >= p.R1 && s.Row <= p.R2 && s.Col >= p.C1 && s.Col <= p.C2) into.Add(s);
            }
        }
    }

    private sealed class Frame
    {
        public CellState State = null!;
        public List<CellState> Pending = new();
        public int Next;
    }

    /// <summary>
    /// Brings a formula (and everything it reads) up to date. Iterative on purpose: a chain of thousands of
    /// dependent cells must not overflow the stack. A reference to a cell that is already being evaluated is a
    /// cycle; every cell on the path from it to the top of the stack becomes <c>#CIRC!</c>.
    /// </summary>
    private void EnsureClean(CellState root)
    {
        if (root.Status == CellStatus.Clean) return;
        if (root.Status == CellStatus.InProgress) return; // re-entrant read during its own evaluation; value is provisional
        var stack = new List<Frame>();
        Push(root);

        while (stack.Count > 0)
        {
            var f = stack[^1];
            if (f.Next < f.Pending.Count)
            {
                var p = f.Pending[f.Next++];
                if (p.Status == CellStatus.Clean) continue;
                if (p.Status == CellStatus.InProgress)
                {
                    for (var i = p.StackIndex; i < stack.Count; i++) stack[i].State.Circ = true;
                    continue;
                }
                Push(p);
                continue;
            }

            stack.RemoveAt(stack.Count - 1);
            var st = f.State;
            if (st.Circ) st.Value = CellValue.CircError;
            else st.Value = EvaluateFormula(st);
            st.Status = CellStatus.Clean;
        }

        void Push(CellState s)
        {
            s.Status = CellStatus.InProgress;
            s.StackIndex = stack.Count;
            var frame = new Frame { State = s };
            CollectDirtyPrecedents(s, frame.Pending);
            stack.Add(frame);
        }
    }

    private CellValue EvaluateFormula(CellState st)
    {
        if (!st.IsFormula) return st.Value;
        if (st.Ast is null) return CellValue.NameError; // syntax error
        var saved = _ctx.Sheet;
        _ctx.Sheet = st.Sheet;
        try
        {
            var v = _ctx.Eval(st.Ast);
            return v.IsBlank ? CellValue.Of(0d) : v;
        }
        finally { _ctx.Sheet = saved; }
    }
}
