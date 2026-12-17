using Microsoft.JSInterop;

namespace Lumeo;

/// <summary>
/// The spreadsheet's own JS module (<c>spreadsheet.js</c>), loaded on first use. Every call is safe to make after the
/// circuit or page has gone: a disconnected or disposed runtime is swallowed, which is what cleanup paths need.
/// </summary>
internal sealed partial class SpreadsheetInterop : IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private Task<IJSObjectReference>? _loading;
    private bool _disposed;

    public SpreadsheetInterop(IJSRuntime js) => _js = js;

    private async ValueTask<IJSObjectReference?> ModuleAsync()
    {
        if (_disposed) return null;
        try
        {
            // one import shared by concurrent callers, so calls reach the module in the order they were made
            _loading ??= _js.InvokeAsync<IJSObjectReference>("import", "./_content/Lumeo.Spreadsheet/js/spreadsheet.js").AsTask();
            return await _loading;
        }
        catch (Exception e) when (IsIgnorable(e))
        {
            _loading = null;
            return null;
        }
    }

    internal static bool IsIgnorable(Exception e) =>
        e is JSDisconnectedException or ObjectDisposedException or TaskCanceledException or OperationCanceledException
        || (e is InvalidOperationException ioe && ioe.Message.Contains("JavaScript interop calls cannot be issued", StringComparison.Ordinal));

    private async ValueTask Void(string method, params object?[] args)
    {
        var m = await ModuleAsync();
        if (m is null) return;
        try { await m.InvokeVoidAsync(method, args); }
        catch (Exception e) when (IsIgnorable(e)) { }
    }

    private async ValueTask<T?> Value<T>(string method, params object?[] args)
    {
        var m = await ModuleAsync();
        if (m is null) return default;
        try { return await m.InvokeAsync<T>(method, args); }
        catch (Exception e) when (IsIgnorable(e)) { return default; }
    }

    /// <summary>The text in the cell editor right now (the browser holds it while the person types), or <c>null</c> when there is no editor.</summary>
    public ValueTask<string?> ReadEditorAsync(Microsoft.AspNetCore.Components.ElementReference root) => Value<string?>("readEditor", root);
    public ValueTask AttachAsync(Microsoft.AspNetCore.Components.ElementReference root, object dotNetRef, object options) => Void("attach", root, dotNetRef, options);
    public ValueTask DetachAsync(Microsoft.AspNetCore.Components.ElementReference root) => Void("detach", root);
    public ValueTask SetWindowAsync(Microsoft.AspNetCore.Components.ElementReference root, object window) => Void("setWindow", root, window);
    public ValueTask ScrollToAsync(Microsoft.AspNetCore.Components.ElementReference root, int top, int left) => Void("scrollTo", root, top, left);
    public ValueTask FocusGridAsync(Microsoft.AspNetCore.Components.ElementReference root) => Void("focusGrid", root);
    public ValueTask FocusEditorAsync(Microsoft.AspNetCore.Components.ElementReference root) => Void("focusEditor", root);
    public ValueTask SetEditorAsync(Microsoft.AspNetCore.Components.ElementReference root, string text, int caret) => Void("setEditor", root, text, caret);
    public ValueTask EndTypingAsync(Microsoft.AspNetCore.Components.ElementReference root) => Void("endTyping", root);
    public ValueTask WriteClipboardAsync(string text) => Void("writeClipboard", text);
    public ValueTask FocusIdAsync(string id, bool select = false) => Void("focusId", id, select);
    public ValueTask OpenDialogAsync(Microsoft.AspNetCore.Components.ElementReference dialog, object dotNetRef, string? returnFocusId) => Void("openDialog", dialog, dotNetRef, returnFocusId);
    public ValueTask CloseDialogAsync() => Void("closeDialog");
    public ValueTask AttachTabsAsync(Microsoft.AspNetCore.Components.ElementReference tabs, object dotNetRef) => Void("attachTabs", tabs, dotNetRef);
    public ValueTask DetachTabsAsync(Microsoft.AspNetCore.Components.ElementReference tabs) => Void("detachTabs", tabs);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        var loading = _loading;
        _loading = null;
        if (loading is null) return;
        try { await (await loading).DisposeAsync(); }
        catch (Exception e) when (IsIgnorable(e)) { }
    }
}
