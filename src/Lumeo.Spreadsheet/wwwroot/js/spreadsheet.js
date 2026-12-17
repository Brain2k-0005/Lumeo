// Lumeo.Spreadsheet: the browser side of the Spreadsheet component.
//
// What lives here is only what the browser must do synchronously or cannot be done from .NET at all:
//   - deciding, in the keydown handler, which keys the spreadsheet handles (so Tab is never trapped)
//   - holding typed characters until the cell's input exists (BeginTyping)
//   - pointer gestures: press, drag with auto-scroll, touch rules, double-click, context menu
//   - the clipboard (paste event, writing text on copy)
//   - reporting the scroll position when it leaves the rendered window (virtualization)
//   - focus, scrolling, the confirmation dialog's focus trap, and long-press on the sheet tabs
// Everything else (selection, editing, formulas) is decided in .NET, which JS calls through the DotNetObjectReference.
//
// Zoom: the grid is scaled with CSS zoom, so the scroll element's scrollTop, scrollLeft and client size are in zoomed
// pixels while .NET works in unzoomed ones (the sizes it lays the sheet out with). Everything that crosses to or from .NET is
// converted here with the factor from the element's data-zoom attribute. Hit-testing needs no conversion because it asks the
// browser which element is under the pointer.
//
// Exports: attach, detach, setWindow, scrollTo, focusGrid, focusEditor, setEditor, endTyping, writeClipboard,
// focusId, openDialog, closeDialog, attachTabs, detachTabs, attachToolbar, detachToolbar, setFullScreen, resolveColor.

const instances = new WeakMap();   // scroll element -> state
const tabInstances = new WeakMap();
let activeDialog = null;

const ARROWS = ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'];
const NAV_KEYS = new Set([...ARROWS, 'Home', 'End', 'PageUp', 'PageDown', 'Enter', 'F2', 'Delete', 'Backspace']);
const CTRL_KEYS = new Set(['a', 'z', 'y', 'b', 'i', 'u', 'c', 'x']);
const EDGE_ZONE = 28;       // px from the edge of the grid where dragging starts to scroll
const TAP_SLOP = 8;         // px of movement that still counts as a tap

function call(st, method, ...args) {
    // fire and forget: a rejected call means the circuit or component is gone
    try { return st.dotNet.invokeMethodAsync(method, ...args).catch(() => { }); }
    catch { return Promise.resolve(); }
}

function isRtl(el) { return getComputedStyle(el).direction === 'rtl'; }
function zoomOf(el) { const z = parseFloat(el.dataset.zoom); return z > 0 ? z / 100 : 1; }
function scrollStart(el) { return Math.abs(el.scrollLeft); }

function isPrintable(e) {
    if (e.key.length !== 1) return false;
    const graph = e.getModifierState && e.getModifierState('AltGraph');
    if ((e.ctrlKey || e.metaKey || e.altKey) && !graph) return false;
    return true;
}

// ── attach ───────────────────────────────────────────────────────────────────────────────────

export function attach(root, dotNet, options) {
    detach(root);
    const grid = root.querySelector('[role="grid"]');
    const st = {
        root, grid, dotNet, options: options || {},
        typing: null,             // { buf } while the cell input is being created
        win: null,                // the rendered window, in content pixels
        notified: false,
        drag: null,
        touch: null,
        raf: 0,
        timer: 0,
        ro: null,
        bound: [],
    };
    instances.set(root, st);

    const on = (target, type, fn, opts) => { target.addEventListener(type, fn, opts); st.bound.push([target, type, fn, opts]); };

    // ---- virtualization: tell .NET when the visible area gets close to the edge of what is rendered
    const check = () => {
        st.raf = 0;
        const w = st.win;
        if (!w) { notify(st); return; }
        const z = zoomOf(root);
        const top = root.scrollTop / z, bottom = top + root.clientHeight / z;
        const left = scrollStart(root) / z, right = left + root.clientWidth / z;
        const needY = (w.top > 0 && top < w.top + w.marginY) || (w.bottom < w.totalH && bottom > w.bottom - w.marginY);
        const needX = (w.left > 0 && left < w.left + w.marginX) || (w.right < w.totalW && right > w.right - w.marginX);
        if (needY || needX) notify(st);
    };
    st.check = () => { if (!st.raf) st.raf = requestAnimationFrame(check); };
    on(root, 'scroll', st.check, { passive: true });
    st.ro = new ResizeObserver(() => notify(st));
    st.ro.observe(root);
    notify(st);

    // ---- zoom: keep what is at the top left of the view when the level changes, then tell .NET the new viewport
    st.zoom = zoomOf(root);
    st.cTop = root.scrollTop / st.zoom;
    st.cLeft = scrollStart(root) / st.zoom;
    on(root, 'scroll', () => { st.cTop = root.scrollTop / st.zoom; st.cLeft = scrollStart(root) / st.zoom; }, { passive: true });
    st.mo = new MutationObserver(() => {
        const z = zoomOf(root);
        if (z === st.zoom) return;
        st.zoom = z;
        scrollTo(root, st.cTop, st.cLeft);
        st.notified = false;
        notify(st);
    });
    st.mo.observe(root, { attributes: true, attributeFilter: ['data-zoom'] });

    // ---- Escape on the toolbar or the status bar leaves full screen (in the grid, .NET decides: see the key handlers)
    const host = root.closest('[data-slot="spreadsheet"]');
    if (host) {
        on(host, 'keydown', e => {
            if (e.key !== 'Escape' || e.defaultPrevented || host.dataset.fullscreen !== 'true') return;
            const t = e.target;
            if (!t.closest || !t.closest('.ss-toolbar-bar, .ss-statusbar')) return;
            if (t.closest('[role="menu"], [role="dialog"]')) return;
            if (host.querySelector('[aria-expanded="true"]:not(.ss-more)')) return;   // an open menu takes the key first
            call(st, 'ExitFullScreen');
        });
    }

    // ---- keyboard
    on(root, 'keydown', e => keydown(st, e));

    // ---- clipboard
    on(root, 'paste', e => {
        if (e.target.closest && e.target.closest('.ss-editor,[data-ss-popup]')) return;
        const text = e.clipboardData ? e.clipboardData.getData('text/plain') : '';
        e.preventDefault();
        call(st, 'PasteText', text);
    });
    const copyish = (key) => e => {
        if (e.target.closest && e.target.closest('.ss-editor,[data-ss-popup]')) return;
        e.preventDefault();
        call(st, 'KeyDown', key, true, false, false, null);
    };
    on(root, 'copy', copyish('c'));
    on(root, 'cut', copyish('x'));

    // ---- pointer
    on(root, 'pointerdown', e => pointerdown(st, e));
    on(root, 'pointermove', e => pointermove(st, e));
    on(root, 'pointerup', e => pointerup(st, e));
    on(root, 'pointercancel', e => pointercancel(st, e));
    on(root, 'lostpointercapture', e => { if (st.drag && st.drag.id === e.pointerId) endDrag(st); });
    on(root, 'dblclick', e => {
        const h = hit(st, e.target);
        if (h && h.r >= 0 && h.c >= 0) call(st, 'PointerDoubleClick', h.r, h.c);
    });
    on(root, 'contextmenu', e => {
        const h = hit(st, e.target);
        if (!h) return;
        call(st, 'PointerContext', h.r, h.c);
        if (st.options.contextMenu) e.preventDefault();
    });

    // ---- a cell input that loses focus to something outside the spreadsheet keeps what was typed
    on(root, 'focusout', e => {
        const t = e.target;
        if (!(t.classList && t.classList.contains('ss-editor'))) return;
        const next = e.relatedTarget;
        if (next && !(root.parentElement && root.parentElement.contains(next))) {
            call(st, 'KeyDown', 'Enter', false, false, false, t.value);
        }
    });
}

export function detach(root) {
    const st = instances.get(root);
    if (!st) return;
    for (const [target, type, fn, opts] of st.bound) target.removeEventListener(type, fn, opts);
    if (st.ro) st.ro.disconnect();
    if (st.mo) st.mo.disconnect();
    setFullScreen(root, false);
    if (st.raf) cancelAnimationFrame(st.raf);
    if (st.timer) clearInterval(st.timer);
    instances.delete(root);
}

function notify(st) {
    if (st.notified) return;
    st.notified = true;
    const r = st.root;
    const z = zoomOf(r);
    const p = st.dotNet.invokeMethodAsync('Viewport', Math.round(r.scrollTop / z), Math.round(scrollStart(r) / z), Math.round(r.clientWidth / z), Math.round(r.clientHeight / z), isRtl(r));
    const done = () => { st.notified = false; };
    p.then(done, done);
}

export function setWindow(root, win) {
    const st = instances.get(root);
    if (st) st.win = win;
}

export function scrollTo(root, top, left) {
    const rtl = isRtl(root);
    const z = zoomOf(root);
    root.scrollTo({ top: top * z, left: (rtl ? -left : left) * z, behavior: 'instant' });
}

export function focusGrid(root) {
    const g = root.querySelector('[role="grid"]');
    if (g) g.focus({ preventScroll: true });
}

export function focusId(id, select) {
    const el = document.getElementById(id);
    if (!el) return;
    el.focus({ preventScroll: true });
    if (select && el.select) el.select();
}

// ── typing ───────────────────────────────────────────────────────────────────────────────────

function beginTyping(st, ch) {
    st.typing = { buf: ch };
    call(st, 'BeginTyping');
}

export function endTyping(root) {
    const st = instances.get(root);
    if (st) st.typing = null;
}

// Called by .NET after it rendered the cell input: puts the typed characters in it and focuses it.
export function focusEditor(root) {
    const st = instances.get(root);
    const ed = root.querySelector('.ss-editor');
    if (!ed) { if (st) st.typing = null; return; }
    if (st && st.typing) {
        ed.value = st.typing.buf;
        st.typing = null;
    }
    ed.focus({ preventScroll: true });
    const n = ed.value.length;
    ed.setSelectionRange(n, n);
}

export function setEditor(root, text, caret) {
    const ed = root.querySelector('.ss-editor');
    if (!ed) return;
    ed.value = text;
    ed.setSelectionRange(caret, caret);
    ed.focus({ preventScroll: true });
}

// ── keyboard ─────────────────────────────────────────────────────────────────────────────────

function keydown(st, e) {
    const t = e.target;
    const inEditor = t.classList && t.classList.contains('ss-editor');
    if (!inEditor && t !== st.grid) return;
    if (e.isComposing || e.key === 'Process') return;
    const ctrl = e.ctrlKey || e.metaKey;
    const k = e.key;

    if (inEditor) {
        if (k === 'Enter' || k === 'Tab' || k === 'Escape') {
            e.preventDefault();
            call(st, 'KeyDown', k, ctrl, e.shiftKey, e.altKey, t.value);
        } else if (ARROWS.includes(k) && !ctrl && !e.altKey && !e.shiftKey && t.dataset.typing === '1') {
            e.preventDefault();
            call(st, 'KeyDown', k, false, false, false, t.value);
        }
        return;
    }

    // characters typed before the cell input exists are kept, in order
    if (st.typing) {
        if (isPrintable(e)) { st.typing.buf += k; e.preventDefault(); }
        else if (k === 'Backspace') { st.typing.buf = st.typing.buf.slice(0, -1); e.preventDefault(); }
        return;
    }

    // Keys the features add on top of the built-ins. .NET offers them to its key handlers; the options say which exist.
    const opts = st.options;
    if (opts.contextMenu || opts.extraKeys) {
        if (k === 'ContextMenu' || (k === 'F10' && e.shiftKey)) {
            e.preventDefault();   // never the browser's own menu
            if (opts.extraKeys) call(st, 'KeyDown', k, ctrl, e.shiftKey, e.altKey, null);
            return;
        }
    }
    if (opts.extraKeys) {
        if (k === 'ArrowDown' && e.altKey && !ctrl) {
            e.preventDefault();
            call(st, 'KeyDown', k, false, e.shiftKey, true, null);
            return;
        }
        if (k === 'Escape') {   // outside an edit; the browser still gets it
            call(st, 'KeyDown', k, ctrl, e.shiftKey, e.altKey, null);
            return;
        }
    }

    if (ctrl && !e.altKey) {
        const lower = k.toLowerCase();
        if (CTRL_KEYS.has(lower) || ARROWS.includes(k) || k === 'Home' || k === 'End' || k === ' ') {
            e.preventDefault();
            call(st, 'KeyDown', k, true, e.shiftKey, false, null);
        }
        return;   // Ctrl+V is left to the browser: it fires the paste event with the clipboard text
    }
    if (k === ' ' && e.shiftKey) {
        e.preventDefault();
        call(st, 'KeyDown', k, false, true, false, null);
        return;
    }
    if (NAV_KEYS.has(k) && !e.altKey) {
        e.preventDefault();
        call(st, 'KeyDown', k, false, e.shiftKey, false, null);
        return;
    }
    if (isPrintable(e)) {
        e.preventDefault();
        beginTyping(st, k);
    }
    // Tab, Escape and everything else go to the browser, so focus is never trapped.
}

// ── clipboard ────────────────────────────────────────────────────────────────────────────────

export async function writeClipboard(text) {
    try {
        if (navigator.clipboard && navigator.clipboard.writeText) {
            await navigator.clipboard.writeText(text);
            return;
        }
    } catch { /* fall back */ }
    const ta = document.createElement('textarea');
    ta.value = text;
    ta.setAttribute('readonly', '');
    ta.style.position = 'fixed';
    ta.style.opacity = '0';
    document.body.appendChild(ta);
    const prev = document.activeElement;
    ta.select();
    try { document.execCommand('copy'); } catch { /* nothing more to try */ }
    document.body.removeChild(ta);
    if (prev && prev.focus) prev.focus({ preventScroll: true });
}

// ── pointer ──────────────────────────────────────────────────────────────────────────────────

// The cell, heading or corner under an element: { r, c } with -1 for a heading axis.
function hit(st, target) {
    // a popup inside a cell (a table's filter) is not the cell: presses, double clicks and menus in it are its own
    if (target && target.closest && target.closest('[data-ss-popup]')) return null;
    const el = target && target.closest ? target.closest('[data-c],[data-rh],.ss-corner') : null;
    if (!el || !st.grid.contains(el)) return null;
    const row = el.closest('[data-r]');
    return {
        el,
        r: row ? parseInt(row.dataset.r, 10) : -1,
        c: el.hasAttribute('data-c') ? parseInt(el.dataset.c, 10) : -1,
    };
}

function editorOf(st) { return st.root.querySelector('.ss-editor'); }

function pointerdown(st, e) {
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    if (e.target.closest && e.target.closest('.ss-editor, .ss-rsz')) return;   // a resize handle belongs to spreadsheet-structure.js
    const h = hit(st, e.target);
    if (!h) return;

    if (e.pointerType === 'touch') {
        st.touch = {
            id: e.pointerId, x: e.clientX, y: e.clientY, h,
            inSelection: h.el.getAttribute('aria-selected') === 'true',
            dragging: false, moved: false,
        };
        return;
    }

    const ed = editorOf(st);
    if (ed) {
        // a formula being typed: the press points at a cell, so the editor must keep focus
        if (ed.value.startsWith('=')) e.preventDefault();
        call(st, 'SyncEdit', ed.value, ed.selectionStart == null ? ed.value.length : ed.selectionStart);
    }
    call(st, 'PointerDown', h.r, h.c, e.shiftKey);
    beginDrag(st, e, h);
}

function beginDrag(st, e, h) {
    st.drag = { id: e.pointerId, x: e.clientX, y: e.clientY, last: h.r + ':' + h.c, busy: false, pending: null };
    try { st.root.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
}

function endDrag(st) {
    if (!st.drag) return;
    const id = st.drag.id;
    st.drag = null;
    if (st.timer) { clearInterval(st.timer); st.timer = 0; }
    try { st.root.releasePointerCapture(id); } catch { /* not captured */ }
    call(st, 'PointerUp');
}

function pointermove(st, e) {
    const t = st.touch;
    if (t && t.id === e.pointerId && !t.dragging) {
        const dx = e.clientX - t.x, dy = e.clientY - t.y;
        if (Math.hypot(dx, dy) > TAP_SLOP) {
            t.moved = true;
            // a drag from the active cell or inside the selection selects; anywhere else the browser scrolls
            if (t.inSelection) {
                t.dragging = true;
                call(st, 'PointerDown', t.h.r, t.h.c, false);
                beginDrag(st, e, t.h);
            }
        }
        return;
    }
    const d = st.drag;
    if (!d || d.id !== e.pointerId) return;
    d.x = e.clientX; d.y = e.clientY;
    extendAt(st);
    ensureAutoScroll(st);
}

// The cell under the pointer, with the pointer held inside the scrolling area so that dragging past an edge still finds a cell.
function cellUnderPointer(st) {
    const d = st.drag;
    const rect = st.root.getBoundingClientRect();
    const corner = st.grid.querySelector('.ss-corner');
    const hw = corner ? corner.getBoundingClientRect().width : 48 * zoomOf(st.root);
    const hh = corner ? corner.getBoundingClientRect().height : 24 * zoomOf(st.root);
    const sw = st.root.offsetWidth - st.root.clientWidth;      // vertical scrollbar width
    const sh = st.root.offsetHeight - st.root.clientHeight;    // horizontal scrollbar height
    const rtl = isRtl(st.root);
    const minX = (rtl ? rect.left + sw : rect.left + hw) + 2;
    const maxX = (rtl ? rect.right - hw : rect.right - sw) - 2;
    const minY = rect.top + hh + 2;
    const maxY = rect.bottom - sh - 2;
    const x = Math.min(Math.max(d.x, minX), maxX);
    const y = Math.min(Math.max(d.y, minY), maxY);
    const el = document.elementFromPoint(x, y);
    return el ? hit(st, el) : null;
}

function extendAt(st) {
    const d = st.drag;
    if (!d) return;
    const h = cellUnderPointer(st);
    if (!h) return;
    // a heading under the pointer extends along its axis only (the .NET side knows what is being dragged)
    const key = h.r + ':' + h.c;
    if (key === d.last) return;
    d.last = key;
    if (d.busy) { d.pending = h; return; }
    d.busy = true;
    const send = (cell) => {
        st.dotNet.invokeMethodAsync('PointerExtend', cell.r, cell.c).catch(() => { }).then(() => {
            if (d.pending) { const n = d.pending; d.pending = null; send(n); } else d.busy = false;
        });
    };
    send(h);
}

function ensureAutoScroll(st) {
    if (st.timer || !st.drag) return;
    st.timer = setInterval(() => {
        const d = st.drag;
        if (!d) { clearInterval(st.timer); st.timer = 0; return; }
        const rect = st.root.getBoundingClientRect();
        const corner = st.grid.querySelector('.ss-corner');
        const hw = corner ? corner.getBoundingClientRect().width : 48 * zoomOf(st.root);
        const hh = corner ? corner.getBoundingClientRect().height : 24 * zoomOf(st.root);
        const rtl = isRtl(st.root);
        const speed = (dist) => Math.min(48, 6 + Math.max(0, dist) * 0.6);
        let dx = 0, dy = 0;
        const left = rect.left + hw, right = rect.right, top = rect.top + hh, bottom = rect.bottom;
        if (d.x < left + EDGE_ZONE) dx = -speed(left + EDGE_ZONE - d.x);
        else if (d.x > right - EDGE_ZONE) dx = speed(d.x - (right - EDGE_ZONE));
        if (d.y < top + EDGE_ZONE) dy = -speed(top + EDGE_ZONE - d.y);
        else if (d.y > bottom - EDGE_ZONE) dy = speed(d.y - (bottom - EDGE_ZONE));
        if (dx === 0 && dy === 0) return;
        st.root.scrollBy({ left: rtl ? -dx : dx, top: dy, behavior: 'instant' });
        extendAt(st);
    }, 40);
}

function pointerup(st, e) {
    const t = st.touch;
    if (t && t.id === e.pointerId) {
        const wasDragging = t.dragging;
        st.touch = null;
        if (wasDragging) { endDrag(st); return; }
        // a tap selects (editing is done in the formula bar on touch screens)
        if (!t.moved) {
            call(st, 'PointerDown', t.h.r, t.h.c, false);
            call(st, 'PointerUp');
        }
        return;
    }
    if (st.drag && st.drag.id === e.pointerId) endDrag(st);
}

function pointercancel(st, e) {
    const t = st.touch;
    if (t && t.id === e.pointerId) { st.touch = null; if (t.dragging) endDrag(st); return; }
    if (st.drag && st.drag.id === e.pointerId) endDrag(st);
}

// ── dialog ───────────────────────────────────────────────────────────────────────────────────

export function openDialog(dialog, dotNet, returnFocusId) {
    closeDialog();
    const previous = document.activeElement;
    const focusables = () => Array.from(dialog.querySelectorAll('button, [href], input, select, textarea, [tabindex]:not([tabindex="-1"])'))
        .filter(el => !el.disabled && el.offsetParent !== null);
    const onKey = e => {
        if (e.key === 'Escape') {
            e.preventDefault();
            e.stopPropagation();
            dotNet.invokeMethodAsync('CloseDialog').catch(() => { });
        } else if (e.key === 'Tab') {
            const list = focusables();
            if (list.length === 0) { e.preventDefault(); return; }
            const first = list[0], last = list[list.length - 1];
            if (e.shiftKey && (document.activeElement === first || !dialog.contains(document.activeElement))) { e.preventDefault(); last.focus(); }
            else if (!e.shiftKey && (document.activeElement === last || !dialog.contains(document.activeElement))) { e.preventDefault(); first.focus(); }
        }
    };
    // a focus that escapes (a script, a screen reader) is brought back
    const onFocusIn = e => {
        if (!dialog.contains(e.target)) { const list = focusables(); if (list.length) list[0].focus(); }
    };
    document.addEventListener('keydown', onKey, true);
    document.addEventListener('focusin', onFocusIn);
    activeDialog = { dialog, onKey, onFocusIn, previous, returnFocusId };
    const auto = dialog.querySelector('[data-autofocus]') || focusables()[0];
    if (auto) auto.focus();
}

export function closeDialog() {
    const d = activeDialog;
    if (!d) return;
    activeDialog = null;
    document.removeEventListener('keydown', d.onKey, true);
    document.removeEventListener('focusin', d.onFocusIn);
    const target = (d.returnFocusId && document.getElementById(d.returnFocusId)) || d.previous;
    if (target && target.focus && document.contains(target)) target.focus({ preventScroll: true });
}

// ── sheet tabs: long press opens the sheet menu on touch screens ───────────────────────────────

export function attachTabs(tablist, dotNet) {
    detachTabs(tablist);
    let timer = 0, start = null;
    const clear = () => { if (timer) { clearTimeout(timer); timer = 0; } start = null; };
    const down = e => {
        if (e.pointerType === 'mouse') return;
        const tab = e.target.closest && e.target.closest('[role="tab"]');
        if (!tab) return;
        const tabs = Array.from(tablist.querySelectorAll('[role="tab"]'));
        const index = tabs.indexOf(tab);
        start = { x: e.clientX, y: e.clientY };
        timer = setTimeout(() => {
            timer = 0;
            dotNet.invokeMethodAsync('SheetMenu', index).catch(() => { });
        }, 500);
    };
    const move = e => { if (start && Math.hypot(e.clientX - start.x, e.clientY - start.y) > 10) clear(); };
    tablist.addEventListener('pointerdown', down);
    tablist.addEventListener('pointermove', move);
    tablist.addEventListener('pointerup', clear);
    tablist.addEventListener('pointercancel', clear);
    tabInstances.set(tablist, { down, move, clear, clearTimer: clear });
}

export function detachTabs(tablist) {
    const s = tabInstances.get(tablist);
    if (!s) return;
    tablist.removeEventListener('pointerdown', s.down);
    tablist.removeEventListener('pointermove', s.move);
    tablist.removeEventListener('pointerup', s.clear);
    tablist.removeEventListener('pointercancel', s.clear);
    s.clear();
    tabInstances.delete(tablist);
}

// ── toolbar: overflow ("More tools") and palette colours ───────────────────────────────────────

const toolbarInstances = new WeakMap();

// Tells .NET whether the toolbar's controls are wider than the room for them, so it can show the More tools button.
export function attachToolbar(wrap, dotNet) {
    detachToolbar(wrap);
    const bar = wrap.querySelector('.ss-toolbar');
    if (!bar) return;
    const s = { last: null, raf: 0, ro: null, mo: null };
    const measure = () => {
        s.raf = 0;
        const gap = parseFloat(getComputedStyle(bar).columnGap) || 0;
        const wcs = getComputedStyle(wrap);
        const avail = wrap.clientWidth - (parseFloat(wcs.paddingLeft) || 0) - (parseFloat(wcs.paddingRight) || 0);
        const kids = Array.from(bar.children);
        let need = gap * Math.max(0, kids.length - 1);
        for (const k of kids) need += k.getBoundingClientRect().width;
        const overflow = need > avail + 1;
        if (overflow !== s.last) {
            s.last = overflow;
            dotNet.invokeMethodAsync('SetOverflow', overflow).catch(() => { });
        }
    };
    const schedule = () => { if (!s.raf) s.raf = requestAnimationFrame(measure); };
    s.ro = new ResizeObserver(schedule);
    const observeKids = () => { s.ro.disconnect(); s.ro.observe(wrap); Array.from(bar.children).forEach(k => s.ro.observe(k)); };
    s.mo = new MutationObserver(() => { observeKids(); schedule(); });
    s.mo.observe(bar, { childList: true });
    observeKids();
    toolbarInstances.set(wrap, s);
    measure();
}

// Full screen: the spreadsheet joins the browser's top layer (a manual popover), which paints above every other element whatever
// stacking contexts or scroll containers surround it. Browsers without the Popover API fall back to the CSS z-index.
export function setFullScreen(root, on) {
    const host = root.closest('[data-slot="spreadsheet"]');
    if (!host) return;
    try {
        if (on) {
            if (!host.hasAttribute('popover')) host.setAttribute('popover', 'manual');
            if (host.showPopover && !host.matches(':popover-open')) host.showPopover();
        } else {
            if (host.hidePopover && host.matches(':popover-open')) host.hidePopover();
            host.removeAttribute('popover');
        }
    } catch { /* the popover API is unavailable: the z-index is the fallback */ }
}

export function detachToolbar(wrap) {
    const s = toolbarInstances.get(wrap);
    if (!s) return;
    if (s.ro) s.ro.disconnect();
    if (s.mo) s.mo.disconnect();
    if (s.raf) cancelAnimationFrame(s.raf);
    toolbarInstances.delete(wrap);
}

// The colour a CSS custom property has on the spreadsheet, as #rrggbb (any CSS colour syntax is understood), or null.
export function resolveColor(root, name) {
    const raw = getComputedStyle(root).getPropertyValue(name).trim();
    if (!raw) return null;
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = 1;
    const g = canvas.getContext('2d', { willReadFrequently: true });
    if (!g) return null;
    g.fillStyle = '#010203';
    g.fillStyle = raw;
    if (g.fillStyle === '#010203' && raw.toLowerCase() !== '#010203') return null;   // not a colour
    g.fillRect(0, 0, 1, 1);
    const d = g.getImageData(0, 0, 1, 1).data;
    const hex = n => n.toString(16).padStart(2, '0');
    return '#' + hex(d[0]) + hex(d[1]) + hex(d[2]);
}
