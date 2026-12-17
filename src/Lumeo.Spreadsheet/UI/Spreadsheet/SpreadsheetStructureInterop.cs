using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Lumeo;

/// <summary>
/// The browser side of structure editing (<c>spreadsheet-structure.js</c>): the drag handles that resize columns and rows,
/// where to open the context menu for the keyboard, the clipboard read behind the menu's Paste, and measuring text to fit a
/// column. It is a separate module so the grid's own module stays as it is. A module that cannot be loaded (a dropped
/// connection, a missing file) only switches these features off: the grid itself keeps working.
/// </summary>
internal sealed class SpreadsheetStructureInterop : IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private Task<IJSObjectReference>? _loading;
    private bool _disposed;

    public SpreadsheetStructureInterop(IJSRuntime js) => _js = js;

    private async ValueTask<IJSObjectReference?> ModuleAsync()
    {
        if (_disposed) return null;
        try
        {
            _loading ??= _js.InvokeAsync<IJSObjectReference>("import", "./_content/Lumeo.Spreadsheet/js/spreadsheet-structure.js").AsTask();
            return await _loading;
        }
        catch (Exception)
        {
            _loading = null;
            return null;
        }
    }

    private async ValueTask<T?> Call<T>(string method, params object?[] args)
    {
        var m = await ModuleAsync();
        if (m is null) return default;
        try { return await m.InvokeAsync<T>(method, args); }
        catch (Exception) { return default; }
    }

    public async ValueTask AttachAsync(ElementReference root, object spreadsheet, object bridge, object options) =>
        await Call<object?>("attach", root, spreadsheet, bridge, options);

    public async ValueTask DetachAsync(ElementReference root) => await Call<object?>("detach", root);

    /// <summary>The viewport position (x, y) just under the start of the active cell, or <c>null</c> when it is not on screen.</summary>
    public async ValueTask<double[]?> ActiveCellAnchorAsync(ElementReference root) => await Call<double[]?>("activeCellAnchor", root);

    /// <summary>Puts focus on the open context menu and keeps it there against the grid's own focus effects for a moment.</summary>
    public async ValueTask FocusMenuAsync(ElementReference root) => await Call<object?>("focusMenu", root);

    /// <summary>The text on the system clipboard, or <c>null</c> when the browser does not let the page read it.</summary>
    public async ValueTask<string?> ReadClipboardAsync() => await Call<string?>("readClipboard");

    /// <summary>The widest text of each group, in pixels, measured with the grid's font; <c>null</c> when it cannot be measured.</summary>
    public async ValueTask<double[]?> MeasureAsync(ElementReference root, object groups) => await Call<double[]?>("measure", root, groups);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        var loading = _loading;
        _loading = null;
        if (loading is null) return;
        try { await (await loading).DisposeAsync(); }
        catch (Exception) { }
    }
}
