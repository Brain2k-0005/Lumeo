using System.Globalization;
using Lumeo.SpreadsheetEngine;

namespace Lumeo;

// The workbook, the sheet being shown, and the sheet tabs: add, rename, move, delete.
public partial class Spreadsheet
{
    private List<Worksheet>? _bound;
    private WorkbookCalculator? _calc;
    private int _active;
    private int _paramIndex = int.MinValue;
    private int _reportedActive = -1;
    private (int, int, int, int, int, int, int, int)? _paramSig;

    // What the sub-components compare to know whether they must render again.
    internal int GridVersion { get; set; }
    internal int BarVersion { get; set; }
    internal int TabsVersion { get; set; }

    private readonly Dictionary<Worksheet, SheetView> _views = new(ReferenceEqualityComparer.Instance);

    /// <summary>What is remembered about a sheet while another one is shown.</summary>
    private readonly record struct SheetView(int ActiveRow, int ActiveCol, int R1, int C1, int R2, int C2, int Top, int Left);

    /// <summary>The formula engine over the workbook.</summary>
    internal WorkbookCalculator Calc
    {
        get
        {
            if (_calc is null) EnsureWorkbook();
            return _calc!;
        }
    }

    /// <summary>The index of the sheet being shown.</summary>
    internal int ActiveIndex => _active;

    /// <summary>Reads the parameters: binds a new workbook, follows <see cref="ActiveSheetIndex"/>, and notes what changed.</summary>
    private void SyncParameters()
    {
        EnsureWorkbook();
        var sig = (Rows, Columns, ColumnWidth, ReadOnly ? 1 : 0, Sheets.Count, ShowFormulaBar ? 1 : 0, ShowSheetTabs ? 1 : 0, _active);
        if (_paramSig != sig)
        {
            _paramSig = sig;
            _layoutDirty = true;
            ClampSelectionToGrid();
            GridVersion++;
            BarVersion++;
            TabsVersion++;
        }
    }

    private void EnsureWorkbook()
    {
        Sheets ??= new List<Worksheet>();
        if (Sheets.Count == 0) Sheets.Add(new Worksheet { Name = "Sheet1" });
        if (!ReferenceEquals(Sheets, _bound) || _calc is null)
        {
            _bound = Sheets;
            _calc = new WorkbookCalculator(Sheets);
            _calc.Recalculate();
            _undo.Clear();
            _redo.Clear();
            _views.Clear();
            _editing = false;
            _layoutDirty = true;
            _paramIndex = int.MinValue;
            GridVersion++; BarVersion++; TabsVersion++;
        }
        if (ActiveSheetIndex != _paramIndex)
        {
            _paramIndex = ActiveSheetIndex;
            if (ActiveSheetIndex != _active || _reportedActive < 0) ShowSheet(Math.Clamp(ActiveSheetIndex, 0, Sheets.Count - 1), notify: false);
        }
        ClampActiveSheet();
    }

    private void ClampActiveSheet()
    {
        if (Sheets.Count == 0) return;
        if (_active < 0 || _active >= Sheets.Count) ShowSheet(Math.Clamp(_active, 0, Sheets.Count - 1), notify: false);
    }

    private void ClampSelectionToGrid()
    {
        var rmax = RowCount - 1;
        var cmax = ColCount - 1;
        _ar = Math.Clamp(_ar, 0, rmax); _ac = Math.Clamp(_ac, 0, cmax);
        _r1 = Math.Clamp(_r1, 0, rmax); _r2 = Math.Clamp(_r2, 0, rmax);
        _c1 = Math.Clamp(_c1, 0, cmax); _c2 = Math.Clamp(_c2, 0, cmax);
        if (_r1 > _r2) (_r1, _r2) = (_r2, _r1);
        if (_c1 > _c2) (_c1, _c2) = (_c2, _c1);
    }

    /// <summary>Switches the sheet shown, remembering the selection and scroll position of the one left and restoring those of the new one.</summary>
    private void ShowSheet(int index, bool notify = true)
    {
        index = Math.Clamp(index, 0, Math.Max(0, Sheets.Count - 1));
        var changed = index != _active || _reportedActive < 0;
        if (_reportedActive >= 0 && _active >= 0 && _active < Sheets.Count && index != _active)
            _views[Sheets[_active]] = new SheetView(_ar, _ac, _r1, _c1, _r2, _c2, _vpTop, _vpLeft);
        _active = index;
        if (!changed) return;
        _editing = false;
        _layoutDirty = true;
        if (_views.TryGetValue(Sheets[index], out var v))
        {
            _ar = v.ActiveRow; _ac = v.ActiveCol; _r1 = v.R1; _c1 = v.C1; _r2 = v.R2; _c2 = v.C2;
            _vpTop = v.Top; _vpLeft = v.Left;
        }
        else
        {
            _ar = _ac = _r1 = _c1 = _r2 = _c2 = 0;
            _vpTop = _vpLeft = 0;
        }
        ClampSelectionToGrid();
        _scrollRequested = true;
        _activeNotifyPending = notify;
        if (_reportedActive < 0) _reportedActive = _active;
        GridVersion++; BarVersion++; TabsVersion++;
    }

    private bool _activeNotifyPending;

    /// <summary>Reports a change of the shown sheet through <see cref="ActiveSheetIndexChanged"/>.</summary>
    private async Task FlushActiveSheetAsync()
    {
        if (_active == _reportedActive) { _activeNotifyPending = false; return; }
        _reportedActive = _active;
        ActiveSheetIndex = _active;
        _paramIndex = _active;
        if (_activeNotifyPending && ActiveSheetIndexChanged.HasDelegate)
        {
            _activeNotifyPending = false;
            await ActiveSheetIndexChanged.InvokeAsync(_active);
        }
        _activeNotifyPending = false;
    }

    /// <summary>Shows a sheet because the user chose its tab.</summary>
    internal async Task SwitchSheetAsync(int index)
    {
        if (index < 0 || index >= Sheets.Count || index == _active) return;
        if (_editing) await CommitEditAsync(_editText);
        ShowSheet(index);
        _lastNotified = "";
        await FlushActiveSheetAsync();
        await CompleteInteractionAsync();
    }

    // ── Names ────────────────────────────────────────────────────────────────────────────

    private static readonly char[] ForbiddenSheetNameChars = { '[', ']', ':', '*', '?', '/', '\\' };

    private bool NameUsed(string name, int exceptIndex = -1)
    {
        for (var i = 0; i < Sheets.Count; i++)
            if (i != exceptIndex && string.Equals(Sheets[i].Name, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>The next free <c>SheetN</c> name.</summary>
    internal string NextSheetName()
    {
        for (var n = Sheets.Count + 1; ; n++)
        {
            var name = "Sheet" + n.ToString(CultureInfo.InvariantCulture);
            if (!NameUsed(name)) return name;
        }
    }

    private string UniqueSheetName(string? wanted)
    {
        var name = new string((wanted ?? "").Where(ch => Array.IndexOf(ForbiddenSheetNameChars, ch) < 0).ToArray()).Trim();
        if (name.Length > 31) name = name[..31];
        if (name.Length == 0) return NextSheetName();
        if (!NameUsed(name)) return name;
        for (var n = 2; ; n++)
        {
            var suffix = n.ToString(CultureInfo.InvariantCulture);
            var candidate = (name.Length + suffix.Length > 31 ? name[..(31 - suffix.Length)] : name) + suffix;
            if (!NameUsed(candidate)) return candidate;
        }
    }

    /// <summary>Gets the text a cell shows: the result of its formula, formatted with its number format in the current culture.</summary>
    /// <param name="address">The cell, such as <c>B3</c>.</param>
    /// <param name="sheetIndex">The sheet's index, or <c>null</c> for the sheet being shown.</param>
    /// <returns>The text, or an empty string for an empty cell or an invalid address.</returns>
    public string GetDisplayText(string address, int? sheetIndex = null)
    {
        var index = sheetIndex ?? _active;
        if (index < 0 || index >= Sheets.Count || !CellAddress.TryParse(address, out var row, out var col)) return "";
        return Calc.GetDisplayText(index, row, col, CultureInfo.CurrentCulture);
    }

    // ── Public: sheets ───────────────────────────────────────────────────────────────────

    /// <summary>Adds a sheet after the last one and shows it.</summary>
    /// <param name="name">The sheet's name, or <c>null</c> to use the next free name, such as <c>Sheet2</c>. If the name is already used, a number is added.</param>
    /// <returns>The new sheet.</returns>
    /// <exception cref="InvalidOperationException">The spreadsheet is read-only.</exception>
    public async Task<Worksheet> AddSheetAsync(string? name = null)
    {
        if (ReadOnly) throw new InvalidOperationException("A read-only spreadsheet cannot get a new sheet.");
        CancelEditSilently();
        var sheet = new Worksheet { Name = UniqueSheetName(name) };
        await ExecuteAsync(new AddSheetCommand(Sheets, sheet, _active));
        Announce(L["Spreadsheet.SheetAdded", sheet.Name]);
        _focusActiveTab = true;
        await CompleteInteractionAsync();
        return sheet;
    }

    /// <summary>Removes a sheet, which can be undone. The last sheet cannot be removed. Formulas that referred to the removed sheet show <c>#REF!</c> until the sheet is restored.</summary>
    /// <param name="index">The index of the sheet.</param>
    /// <returns><c>true</c> when the sheet was removed.</returns>
    public async Task<bool> RemoveSheetAsync(int index)
    {
        if (ReadOnly || index < 0 || index >= Sheets.Count || Sheets.Count <= 1) return false;
        CancelEditSilently();
        var name = Sheets[index].Name;
        await ExecuteAsync(new RemoveSheetCommand(Sheets, index, _active));
        Announce(L["Spreadsheet.SheetDeleted", name]);
        _focusActiveTab = true;
        await CompleteInteractionAsync();
        return true;
    }

    /// <summary>Renames a sheet and updates formulas on every sheet that refer to it by name.</summary>
    /// <param name="index">The index of the sheet.</param>
    /// <param name="name">The new name.</param>
    /// <returns><c>true</c> when the sheet was renamed; <c>false</c> when the name is blank or already used by another sheet, or the spreadsheet is read-only.</returns>
    public async Task<bool> RenameSheetAsync(int index, string name)
    {
        if (ReadOnly || index < 0 || index >= Sheets.Count) return false;
        var cmd = new RenameSheetCommand(Sheets, index, name);
        if (!cmd.Applicable(out _)) return false;
        if (string.Equals(Sheets[index].Name, name.Trim(), StringComparison.Ordinal)) return true;
        await ExecuteAsync(cmd);
        Announce(L["Spreadsheet.SheetRenamed", Sheets[index].Name]);
        await CompleteInteractionAsync();
        return true;
    }

    /// <summary>Moves a sheet to another place in the tab order. Returns whether it moved.</summary>
    internal async Task<bool> MoveSheetAsync(int from, int to)
    {
        if (ReadOnly || from < 0 || from >= Sheets.Count || to < 0 || to >= Sheets.Count || from == to) return false;
        await ExecuteAsync(new MoveSheetCommand(Sheets, from, to));
        Announce(L["Spreadsheet.SheetMoved", Sheets[to].Name, to + 1]);
        await CompleteInteractionAsync();
        return true;
    }

    // ── The confirmation before a sheet is deleted ───────────────────────────────────────

    /// <summary>Asks before deleting a sheet; the last sheet cannot be deleted.</summary>
    internal async Task RequestDeleteSheetAsync(int index)
    {
        if (ReadOnly || index < 0 || index >= Sheets.Count) return;
        if (Sheets.Count <= 1)
        {
            Announce(L["Spreadsheet.LastSheet"]);
            StateHasChanged();
            return;
        }
        var sheet = Sheets[index];
        await OpenDialogAsync(new SpreadsheetDialogModel(
            L["Spreadsheet.DeleteTitle"],
            L["Spreadsheet.DeleteMessage", sheet.Name],
            L["Spreadsheet.DeleteSheet"],
            L["Spreadsheet.Cancel"],
            async () => { var i = Sheets.IndexOf(sheet); if (i >= 0) await RemoveSheetAsync(i); },
            Destructive: true,
            ReturnFocusId: TabId(Math.Min(_active, Sheets.Count - 1))));
    }

    internal string TabId(int index) => Uid + "-tab-" + index.ToString(CultureInfo.InvariantCulture);
}
