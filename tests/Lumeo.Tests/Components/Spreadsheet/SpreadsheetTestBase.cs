using AngleSharp.Dom;
using Bunit;
using Lumeo.SpreadsheetEngine;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>Renders a <see cref="Lumeo.Spreadsheet"/> in bUnit and drives it the way its JS module does: through the [JSInvokable] methods.</summary>
public abstract class SpreadsheetTestBase : IAsyncLifetime
{
    protected readonly BunitContext Ctx = new();
    protected readonly BunitJSModuleInterop Module;

    protected SpreadsheetTestBase()
    {
        Ctx.AddLumeoServices();
        Module = Ctx.JSInterop.SetupModule("./_content/Lumeo.Spreadsheet/js/spreadsheet.js");
        Module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await Ctx.DisposeAsync();

    protected static Worksheet Sheet(string name = "Sheet1", params (string Addr, string? Value)[] cells)
    {
        var s = new Worksheet { Name = name };
        foreach (var (a, v) in cells) s.Cells[a] = new SheetCell { Value = v };
        return s;
    }

    protected static List<Worksheet> Book(params Worksheet[] sheets) => sheets.ToList();

    protected IRenderedComponent<Lumeo.Spreadsheet> Render(List<Worksheet>? sheets = null, Action<ComponentParameterCollectionBuilder<Lumeo.Spreadsheet>>? configure = null) =>
        Ctx.Render<Lumeo.Spreadsheet>(p =>
        {
            p.Add(s => s.Sheets, sheets ?? Book(Sheet()));
            configure?.Invoke(p);
        });

    // ── driving ──────────────────────────────────────────────────────────────────────────

    protected static Task<bool> Select(IRenderedComponent<Lumeo.Spreadsheet> cut, string range) => cut.InvokeAsync(() => cut.Instance.SelectAsync(range));

    protected static Task Key(IRenderedComponent<Lumeo.Spreadsheet> cut, string key, bool ctrl = false, bool shift = false, bool alt = false, string? editText = null) =>
        cut.InvokeAsync(() => cut.Instance.KeyDownAsync(key, ctrl, shift, alt, editText));

    /// <summary>Types into the active cell as a person does: the first character starts the edit, Enter keeps it.</summary>
    protected static async Task Type(IRenderedComponent<Lumeo.Spreadsheet> cut, string text, string end = "Enter")
    {
        await cut.InvokeAsync(() => cut.Instance.BeginTypingAsync());
        await cut.InvokeAsync(() => cut.Instance.KeyDownAsync(end, false, false, false, text));
    }

    protected static Task Press(IRenderedComponent<Lumeo.Spreadsheet> cut, int row, int col, bool shift = false) =>
        cut.InvokeAsync(() => cut.Instance.PointerDownAsync(row, col, shift));

    protected static Task Drag(IRenderedComponent<Lumeo.Spreadsheet> cut, int row, int col) =>
        cut.InvokeAsync(() => cut.Instance.PointerExtendAsync(row, col));

    protected static Task Paste(IRenderedComponent<Lumeo.Spreadsheet> cut, string text) => cut.InvokeAsync(() => cut.Instance.PasteTextAsync(text));

    // ── reading ──────────────────────────────────────────────────────────────────────────

    protected static IElement? CellEl(IRenderedComponent<Lumeo.Spreadsheet> cut, string address)
    {
        CellAddress.TryParse(address, out var r, out var c);
        return cut.Find("[role=grid]").QuerySelector($"[role=row][data-r='{r}'] [role=gridcell][data-c='{c}']");
    }

    protected static string Text(IRenderedComponent<Lumeo.Spreadsheet> cut, string address) => CellEl(cut, address)?.TextContent ?? "<not rendered>";

    protected static string Raw(IRenderedComponent<Lumeo.Spreadsheet> cut, string address, int sheet = 0) =>
        cut.Instance.Sheets[sheet].Cells.TryGetValue(address, out var c) ? c.Value ?? "" : "";

    protected static IElement Grid(IRenderedComponent<Lumeo.Spreadsheet> cut) => cut.Find("[role=grid]");
}
