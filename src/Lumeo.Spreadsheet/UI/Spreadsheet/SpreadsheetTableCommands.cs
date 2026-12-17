using Lumeo.SpreadsheetEngine;

namespace Lumeo;

/// <summary>
/// Turns a range into a table. Without a heading row, a row is inserted above the data first (so formulas that refer to the data
/// follow it) and given the headings Column1, Column2, and so on; blank headings of a range that has them are filled the same way.
/// The whole thing undoes as one step.
/// </summary>
internal sealed class AddTableCommand : SpreadsheetCommand
{
    private readonly List<Worksheet> _sheets;
    private readonly int _sheet;
    private readonly TableBounds _source;
    private readonly bool _insertHeading;
    private readonly List<(string Address, CellData Before)> _headings = new();
    private EditUndo? _insert;

    public AddTableCommand(List<Worksheet> sheets, int sheetIndex, TableBounds source, bool insertHeading)
    {
        _sheets = sheets;
        _sheet = sheetIndex;
        _source = source;
        _insertHeading = insertHeading;
        Table = new SheetTable();
    }

    /// <summary>The table this command adds (the same instance after an undo and a redo).</summary>
    public SheetTable Table { get; }

    private TableBounds Result => _insertHeading ? _source with { R2 = _source.R2 + 1 } : _source;

    public override void Do()
    {
        var sheet = _sheets[_sheet];
        if (_insertHeading) _insert = StructuralEdits.InsertRows(_sheets, _sheet, _source.R1, 1);
        _headings.Clear();
        var b = Result;
        for (var c = b.C1; c <= b.C2; c++)
        {
            var address = CellAddress.Format(b.R1, c);
            sheet.Cells.TryGetValue(address, out var existing);
            var before = CellData.From(existing);
            // a heading that already has text keeps it; only a blank one gets a name
            if (!string.IsNullOrWhiteSpace(before.Value)) continue;
            _headings.Add((address, before));
            (before with { Value = "Column" + (c - b.C1 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) }).ApplyTo(sheet, address);
        }
        Table.Range = b.Range;
        sheet.Tables.Add(Table);
    }

    public override void Undo()
    {
        var sheet = _sheets[_sheet];
        sheet.Tables.Remove(Table);
        for (var i = _headings.Count - 1; i >= 0; i--) _headings[i].Before.ApplyTo(sheet, _headings[i].Address);
        _insert?.Undo();
        _insert = null;
    }

    public override bool Structural => _insertHeading;
    public override IReadOnlyList<string> Touched => _headings.Select(h => h.Address).ToList();
    public override int SheetIndex => _sheet;
    public override int SheetAfterDo => _sheet;
    public override int SheetAfterUndo => _sheet;
    public override (int R1, int C1, int R2, int C2)? SelectionAfterDo => (Result.R1, Result.C1, Result.R2, Result.C2);
    public override (int R1, int C1, int R2, int C2)? SelectionAfterUndo => (_source.R1, _source.C1, _source.R2, _source.C2);
}

/// <summary>Turns a table back into plain cells. Its filters go with it, so every row it hid is shown again; undo brings the table, its filters and the hidden rows back.</summary>
internal sealed class RemoveTableCommand : SpreadsheetCommand
{
    private readonly IList<Worksheet> _sheets;
    private readonly int _sheet;
    private readonly SheetTable _table;
    private int _at;

    public RemoveTableCommand(IList<Worksheet> sheets, int sheetIndex, SheetTable table)
    {
        _sheets = sheets;
        _sheet = sheetIndex;
        _table = table;
    }

    public override void Do()
    {
        var list = _sheets[_sheet].Tables;
        _at = Math.Max(0, list.IndexOf(_table));
        list.Remove(_table);
    }

    public override void Undo()
    {
        var list = _sheets[_sheet].Tables;
        if (!list.Contains(_table)) list.Insert(Math.Min(_at, list.Count), _table);
    }

    public override int SheetIndex => _sheet;
    public override int SheetAfterDo => _sheet;
    public override int SheetAfterUndo => _sheet;
}

/// <summary>Sets the conditions and value lists of a table (one column's filter, or all of them cleared) as one undoable step.</summary>
internal sealed class TableFilterCommand : SpreadsheetCommand
{
    private readonly int _sheet;
    private readonly SheetTable _table;
    private readonly Dictionary<int, ColumnFilter> _beforeConditions;
    private readonly Dictionary<int, HashSet<string>> _beforeFilters;
    private readonly Dictionary<int, ColumnFilter> _afterConditions;
    private readonly Dictionary<int, HashSet<string>> _afterFilters;

    public TableFilterCommand(int sheetIndex, SheetTable table, Dictionary<int, ColumnFilter> conditions, Dictionary<int, HashSet<string>> filters)
    {
        _sheet = sheetIndex;
        _table = table;
        _beforeConditions = CloneConditions(table.Conditions);
        _beforeFilters = CloneFilters(table.Filters);
        _afterConditions = CloneConditions(conditions);
        _afterFilters = CloneFilters(filters);
    }

    /// <summary>A copy of the table's filters with one column's condition and value list replaced (<c>null</c> removes it).</summary>
    public static TableFilterCommand ForColumn(int sheetIndex, SheetTable table, int offset, ColumnFilter? condition, IEnumerable<string>? keep)
    {
        var conditions = CloneConditions(table.Conditions);
        var filters = CloneFilters(table.Filters);
        if (TableEdits.IsActive(condition))
            conditions[offset] = new ColumnFilter { Operator = condition!.Operator, Value = condition.Value, Value2 = condition.Value2 };
        else conditions.Remove(offset);
        if (keep is null) filters.Remove(offset);
        else filters[offset] = new HashSet<string>(keep, StringComparer.Ordinal);
        return new TableFilterCommand(sheetIndex, table, conditions, filters);
    }

    /// <summary>Removes every condition and value list of a table.</summary>
    public static TableFilterCommand ClearAll(int sheetIndex, SheetTable table) =>
        new(sheetIndex, table, new Dictionary<int, ColumnFilter>(), new Dictionary<int, HashSet<string>>());

    private static Dictionary<int, ColumnFilter> CloneConditions(Dictionary<int, ColumnFilter> source) =>
        source.ToDictionary(kv => kv.Key, kv => new ColumnFilter { Operator = kv.Value.Operator, Value = kv.Value.Value, Value2 = kv.Value.Value2 });

    private static Dictionary<int, HashSet<string>> CloneFilters(Dictionary<int, HashSet<string>> source) =>
        source.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value, StringComparer.Ordinal));

    public override void Do()
    {
        _table.Conditions = CloneConditions(_afterConditions);
        _table.Filters = CloneFilters(_afterFilters);
    }

    public override void Undo()
    {
        _table.Conditions = CloneConditions(_beforeConditions);
        _table.Filters = CloneFilters(_beforeFilters);
    }

    public override int SheetIndex => _sheet;
    public override int SheetAfterDo => _sheet;
    public override int SheetAfterUndo => _sheet;
}
