using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Lumeo;

// The JS module, the [JSInvokable] entry points that are not about selection or editing, announcements to screen
// readers, and the dialog. The things JS must do after a render (focus, scroll, report the rendered window) are
// requested with flags and carried out by RunEffectsAsync, which the shell and the grid both call after rendering.
public partial class Spreadsheet
{
    internal readonly string Uid = "ss" + Guid.NewGuid().ToString("N")[..10];

    internal string GridId => Uid + "-grid";
    internal string HintId => Uid + "-hint";

    private string RootClass => Cx.Merge("lumeo-spreadsheet", Class);

    internal SpreadsheetInterop Interop { get; private set; } = default!;
    private DotNetObjectReference<Spreadsheet>? _self;
    internal ElementReference _scroll;
    private bool _attached;
    private bool _disposed;
    private readonly SemaphoreSlim _effectsGate = new(1, 1);

    // effects to run after the next render
    private bool _focusGrid;
    private bool _focusEditor;
    private bool _focusActiveTab;
    private string? _focusElementId;
    private bool _closeDialogJs;
    private string? _pushedWindow;
    private string? _announcement;
    private bool _announceFlip;

    /// <summary>Says something to screen readers through the polite live region.</summary>
    internal void Announce(string text)
    {
        _announceFlip = !_announceFlip;
        _announcement = _announceFlip ? text : text + " ";
    }

    /// <summary>Says something to screen readers and renders it now, for the parts that report outside a spreadsheet interaction.</summary>
    internal void AnnounceNow(string text)
    {
        Announce(text);
        StateHasChanged();
    }

    /// <summary>The text last announced, for tests.</summary>
    internal string? LastAnnouncement => _announcement?.TrimEnd(' ');

    /// <summary>The id of the active cell when it is rendered, for <c>aria-activedescendant</c>.</summary>
    internal string ActiveCellId => Uid + "-active";

    // ── Effects after render ─────────────────────────────────────────────────────────────

    /// <summary>Attaches the JS module on the first render and then carries out what was asked of it: the rendered window, scrolling, focus.</summary>
    internal async Task RunEffectsAsync()
    {
        if (_disposed || _scroll.Id is null) return;
        await _effectsGate.WaitAsync();
        try
        {
            if (_disposed) return;
            if (!_attached)
            {
                _attached = true;
                await Interop.AttachAsync(_scroll, _self!, new { contextMenu = MenuItemSources.Count > 0, extraKeys = KeyHandlers.Count > 0 });
            }
            var win = ComputeWindow();
            var key = win.ToString() + "|" + RowAxis.Total + "|" + ColAxis.Total;
            if (key != _pushedWindow)
            {
                _pushedWindow = key;
                await Interop.SetWindowAsync(_scroll, WindowForJs(win));
            }
            if (_scrollRequested)
            {
                _scrollRequested = false;
                await Interop.ScrollToAsync(_scroll, _vpTop, _vpLeft);
            }
            if (_closeDialogJs)
            {
                _closeDialogJs = false;
                await Interop.CloseDialogAsync();
            }
            if (_focusEditor)
            {
                _focusEditor = false;
                _focusGrid = false;
                await Interop.FocusEditorAsync(_scroll);
            }
            else if (_focusGrid)
            {
                _focusGrid = false;
                await Interop.FocusGridAsync(_scroll);
            }
            if (_focusActiveTab)
            {
                _focusActiveTab = false;
                _focusElementId = TabId(_active);
            }
            if (_focusElementId is not null)
            {
                var id = _focusElementId;
                _focusElementId = null;
                await Interop.FocusIdAsync(id);
            }
            await SyncFullScreenLockAsync();
        }
        finally
        {
            _effectsGate.Release();
        }
    }

    /// <summary>The reference JS uses to call back into this component.</summary>
    internal DotNetObjectReference<Spreadsheet> SelfReference => _self!;

    /// <summary>Asks for focus to move to the tab of the sheet being shown after the next render.</summary>
    internal void RequestFocusActiveTab() { _focusActiveTab = true; StateHasChanged(); }

    /// <summary>Asks for focus to move to a sheet's tab after the next render.</summary>
    internal void RequestFocusTab(int index) { _focusElementId = TabId(index); StateHasChanged(); }

    /// <summary>Moves focus to the grid, on the active cell.</summary>
    /// <returns>A task that completes once focus has moved.</returns>
    public async Task FocusAsync()
    {
        _focusGrid = true;
        StateHasChanged();
        await RunEffectsAsync();
    }

    // ── From JS ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Reports the scroll position and size of the grid, and its direction. Called by <c>Spreadsheet.attach</c> when it
    /// attaches, when the grid resizes, and when scrolling gets close to the edge of what is rendered. The reply is the
    /// new rendered window.
    /// </summary>
    [JSInvokable("Viewport")]
    public void Viewport(int top, int left, int width, int height, bool rtl)
    {
        _vpTop = Math.Max(0, top);
        _vpLeft = Math.Max(0, left);
        _vpW = Math.Max(1, width);
        _vpH = Math.Max(1, height);
        _rtl = rtl;
        GridVersion++;
        StateHasChanged();
    }

    /// <summary>Opens the sheet menu for a tab. Called by <c>Spreadsheet.attachTabs</c> on a long press.</summary>
    [JSInvokable("SheetMenu")]
    public void SheetMenu(int index)
    {
        if (index < 0 || index >= Sheets.Count) return;
        OpenSheetMenuRequested?.Invoke(index);
    }

    /// <summary>Set by the sheet tabs so a long press (reported by JS) and the keyboard can open the sheet menu.</summary>
    internal Action<int>? OpenSheetMenuRequested { get; set; }

    // ── Dialog ───────────────────────────────────────────────────────────────────────────

    private SpreadsheetDialogModel? _dialog;

    internal SpreadsheetDialogModel? Dialog => _dialog;

    internal Task OpenDialogAsync(SpreadsheetDialogModel model)
    {
        _dialog = model;
        StateHasChanged();
        return Task.CompletedTask;
    }

    /// <summary>Closes the dialog without doing anything and returns focus to where it was. Called by the dialog's Escape handling in <c>Spreadsheet.openDialog</c>, by Cancel, and by a press on the backdrop.</summary>
    /// <returns>A task that completes once the dialog is closed.</returns>
    [JSInvokable("CloseDialog")]
    public Task CloseDialogAsync()
    {
        if (_dialog is null) return Task.CompletedTask;
        _dialog = null;
        _closeDialogJs = true;
        StateHasChanged();
        return Task.CompletedTask;
    }

    /// <summary>Runs the dialog's action and closes it.</summary>
    internal async Task ConfirmDialogAsync()
    {
        var model = _dialog;
        if (model is null) return;
        _dialog = null;
        _closeDialogJs = true;
        await model.OnConfirm();
        StateHasChanged();
    }
}

/// <summary>What a confirmation dialog says and does.</summary>
/// <param name="Title">The dialog's title.</param>
/// <param name="Message">The explanation.</param>
/// <param name="ConfirmLabel">The label of the action button.</param>
/// <param name="CancelLabel">The label of the safe button, which has focus first.</param>
/// <param name="OnConfirm">What the action button does.</param>
/// <param name="Destructive">Whether the action is styled as destructive.</param>
/// <param name="ReturnFocusId">The id of the element that gets focus back when the dialog closes.</param>
/// <param name="Body">Controls shown between the message and the buttons (the "My table has headers" checkbox), or <c>null</c>.</param>
internal sealed record SpreadsheetDialogModel(
    string Title, string Message, string ConfirmLabel, string CancelLabel, Func<Task> OnConfirm, bool Destructive = false, string? ReturnFocusId = null,
    Microsoft.AspNetCore.Components.RenderFragment? Body = null);
