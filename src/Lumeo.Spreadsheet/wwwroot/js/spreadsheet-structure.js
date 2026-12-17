// Lumeo.Spreadsheet: the browser side of structure editing (resizing, the context menu, fitting).
//
//   - the drag handles on the edge of a column heading and a row number: mouse, pen and finger, one drag = one resize
//   - double-click on a handle: fit the column or row to its contents
//   - the right-click position for the context menu, and the spot under the active cell for Shift+F10
//   - reading the clipboard for the menu's Paste
//   - measuring text with the grid's font, for fitting a column
//
// This module is separate from spreadsheet.js, which owns selection, typing and scrolling. Resizing never changes the
// selection: spreadsheet.js leaves presses on a handle alone.
//
// Exports: attach, detach, activeCellAnchor, readClipboard, measure.

const instances = new WeakMap();

const MIN_COL = 24, MAX_COL = 1000, MIN_ROW = 16, MAX_ROW = 400;
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const isRtl = el => getComputedStyle(el).direction === 'rtl';

export function attach(root, dotNet, bridge) {
    detach(root);
    const st = { root, dotNet, bridge, bound: [], drag: null, menuGuardUntil: 0 };
    instances.set(root, st);
    const on = (target, type, fn, opts) => { target.addEventListener(type, fn, opts); st.bound.push([target, type, fn, opts]); };

    on(root, 'pointerdown', e => {
        const handle = e.target.closest && e.target.closest('.ss-rsz');
        if (!handle || !root.contains(handle)) return;
        if (e.pointerType === 'mouse' && e.button !== 0) return;
        beginResize(st, e, handle);
    });

    // double-click on a handle fits to the contents
    on(root, 'dblclick', e => {
        const handle = e.target.closest && e.target.closest('.ss-rsz');
        if (!handle) return;
        e.preventDefault();
        if (handle.dataset.rsz === 'c') {
            const c = parseInt(handle.parentElement.dataset.c, 10);
            if (!Number.isNaN(c)) call(st.bridge, 'FitColumn', c);
        } else {
            const row = handle.closest('[data-r]');
            if (row) call(st.bridge, 'FitRow', parseInt(row.dataset.r, 10));
        }
    });

    // The grid's own effects (focus the grid after the press that opened the menu) can land after the menu took focus: for a
    // moment after the menu opens, a focus that falls back on the grid is moved to the menu again.
    on(root, 'focusin', e => {
        if (performance.now() > st.menuGuardUntil) return;
        const menu = openMenu(root);
        if (menu && !menu.contains(e.target)) menu.focus({ preventScroll: true });
    });

    // right-click: where the menu opens. In the cell editor the browser's own menu stays (cut, copy, paste of the text).
    on(root, 'contextmenu', e => {
        const t = e.target;
        if (t.closest && t.closest('.ss-editor')) { e.stopImmediatePropagation(); return; }
        if (!t.closest || !t.closest('[data-c],[data-rh],.ss-corner')) return;
        call(st.bridge, 'ContextMenuAt', e.clientX, e.clientY);
    }, true);
}

export function detach(root) {
    const st = instances.get(root);
    if (!st) return;
    endResize(st, true);
    if (st.menuObserver) st.menuObserver.disconnect();
    for (const [target, type, fn, opts] of st.bound) target.removeEventListener(type, fn, opts);
    instances.delete(root);
}

function call(ref, method, ...args) {
    try { return ref.invokeMethodAsync(method, ...args).catch(() => { }); }
    catch { return Promise.resolve(); }
}

// ── resizing ─────────────────────────────────────────────────────────────────────────────────

function beginResize(st, e, handle) {
    endResize(st, true);
    const isCol = handle.dataset.rsz === 'c';
    const head = handle.parentElement;
    const rowEl = isCol ? null : head.closest('[data-r]');
    const index = isCol ? parseInt(head.dataset.c, 10) : (rowEl ? parseInt(rowEl.dataset.r, 10) : NaN);
    if (Number.isNaN(index)) return;

    const rect = head.getBoundingClientRect();
    // The grid may be zoomed (data-zoom on .ss-scroll, in percent): sizes are in layout pixels, the pointer and the rects in screen
    // pixels. The factor comes from the attribute, not from rect/offset sizes, whose zoom semantics differ between browsers.
    const zoomed = head.closest('.ss-scroll');
    const zoomPct = zoomed ? parseFloat(zoomed.dataset.zoom) : NaN;
    const scale = zoomPct > 0 ? zoomPct / 100 : 1;
    const start = Math.round((isCol ? rect.width : rect.height) / scale);
    const rtl = isCol && isRtl(st.root);
    const guide = document.createElement('div');
    guide.className = 'ss-resize-guide ' + (isCol ? 'ss-resize-guide-c' : 'ss-resize-guide-r');
    guide.setAttribute('aria-hidden', 'true');
    // a child of the spreadsheet so it takes its colour variables; fixed, so it follows the pointer in the window
    const host = st.root.closest('[data-slot="spreadsheet"]') || document.body;
    host.appendChild(guide);

    const d = {
        id: e.pointerId, handle, isCol, index, start, scale, rtl, rect, guide, size: start, moved: false,
        x0: e.clientX, y0: e.clientY, min: isCol ? MIN_COL : MIN_ROW, max: isCol ? MAX_COL : MAX_ROW,
    };
    st.drag = d;
    try { handle.setPointerCapture(e.pointerId); } catch { /* pointer already gone */ }
    d.move = ev => { if (ev.pointerId === d.id) moveResize(st, ev); };
    d.up = ev => { if (ev.pointerId === d.id) { moveResize(st, ev); endResize(st, false); } };
    d.cancel = ev => { if (ev.pointerId === d.id) endResize(st, true); };
    d.key = ev => { if (ev.key === 'Escape') { ev.preventDefault(); endResize(st, true); } };
    handle.addEventListener('pointermove', d.move);
    handle.addEventListener('pointerup', d.up);
    handle.addEventListener('pointercancel', d.cancel);
    handle.addEventListener('lostpointercapture', d.cancel);
    document.addEventListener('keydown', d.key, true);
    document.body.classList.add(isCol ? 'ss-resizing-c' : 'ss-resizing-r');
    placeGuide(d);
}

function moveResize(st, e) {
    const d = st.drag;
    if (!d) return;
    const delta = d.isCol ? (e.clientX - d.x0) * (d.rtl ? -1 : 1) : (e.clientY - d.y0);
    const size = clamp(Math.round(d.start + delta / d.scale), d.min, d.max);
    if (size !== d.size) d.moved = true;
    d.size = size;
    placeGuide(d);
}

function placeGuide(d) {
    const s = d.guide.style;
    const r = d.rect;
    const scroll = d.handle.closest('.ss-scroll');
    const area = scroll ? scroll.getBoundingClientRect() : r;
    if (d.isCol) {
        const x = d.rtl ? r.right - d.size * d.scale : r.left + d.size * d.scale;
        s.left = Math.round(x) + 'px'; s.top = Math.round(area.top) + 'px'; s.height = Math.round(area.height) + 'px';
    } else {
        const y = r.top + d.size * d.scale;
        s.top = Math.round(y) + 'px'; s.left = Math.round(area.left) + 'px'; s.width = Math.round(area.width) + 'px';
    }
}

// ends a drag: committed (sizes the column or row once) or cancelled (nothing changes)
function endResize(st, cancelled) {
    const d = st.drag;
    if (!d) return;
    st.drag = null;
    d.handle.removeEventListener('pointermove', d.move);
    d.handle.removeEventListener('pointerup', d.up);
    d.handle.removeEventListener('pointercancel', d.cancel);
    d.handle.removeEventListener('lostpointercapture', d.cancel);
    document.removeEventListener('keydown', d.key, true);
    document.body.classList.remove('ss-resizing-c', 'ss-resizing-r');
    try { d.handle.releasePointerCapture(d.id); } catch { /* not captured */ }
    d.guide.remove();
    if (cancelled || !d.moved || d.size === d.start) return;
    call(st.dotNet, d.isCol ? 'ResizeColumn' : 'ResizeRow', d.index, d.size);
}

// ── context menu focus ───────────────────────────────────────────────────────────────────────

// The open context menu of the spreadsheet that owns the scrolling element (the menu is a sibling of the grid, not inside it).
function openMenu(root) {
    const host = root.closest('[data-slot="spreadsheet"]') || document;
    return host.querySelector('[data-slot="context-menu-content"][data-state="open"]');
}

// Puts focus on the open context menu, and keeps it there against the grid's own focus effects for a moment.
export function focusMenu(root) {
    const st = instances.get(root);
    if (st) st.menuGuardUntil = performance.now() + 500;
    const menu = openMenu(root);
    if (!menu) return;
    if (!menu.contains(document.activeElement)) menu.focus({ preventScroll: true });
    // when the menu closes, focus belongs on the grid unless something else (a dialog) took it
    if (st.menuObserver) st.menuObserver.disconnect();
    st.menuObserver = new MutationObserver(() => {
        if (menu.isConnected && menu.getAttribute('data-state') === 'open') return;
        st.menuObserver.disconnect();
        st.menuObserver = null;
        const settle = () => {
            const a = document.activeElement;
            const grid = root.querySelector('[role="grid"]');
            if (grid && (!a || a === document.body || menu.contains(a))) grid.focus({ preventScroll: true });
        };
        setTimeout(settle, 80);
        setTimeout(settle, 300);
    });
    st.menuObserver.observe(menu, { attributes: true, attributeFilter: ['data-state'] });
}

// ── keyboard anchor ──────────────────────────────────────────────────────────────────────────

// Where the context menu opens for Shift+F10: under the start of the active cell (its id is the grid's active descendant).
export function activeCellAnchor(root) {
    const grid = root.querySelector('[role="grid"]');
    const id = grid && grid.getAttribute('aria-activedescendant');
    const cell = id ? document.getElementById(id) : null;
    const box = root.getBoundingClientRect();
    if (!cell) return [Math.round(box.left + 56), Math.round(box.top + 32)];
    const r = cell.getBoundingClientRect();
    // clamp into the scrolling area, so a cell half behind a frozen pane still gives a visible spot
    const x = clamp(isRtl(root) ? r.right - 8 : r.left + 8, box.left + 8, box.right - 8);
    const y = clamp(r.bottom - 2, box.top + 8, box.bottom - 8);
    return [Math.round(x), Math.round(y)];
}

// ── clipboard ────────────────────────────────────────────────────────────────────────────────

// The text on the clipboard, or null when the page may not read it (no permission, no secure context, not supported).
export async function readClipboard() {
    try {
        if (navigator.clipboard && navigator.clipboard.readText) return await navigator.clipboard.readText();
    } catch { /* denied */ }
    return null;
}

// ── fit to contents ──────────────────────────────────────────────────────────────────────────

// groups: one array per column of { t: text, b: bold, i: italic, s: font size in px (0 = the grid's), f: family or null }.
// Returns the widest text of each group, measured with the font a cell of the grid has.
export function measure(root, groups) {
    const probe = root.querySelector('.ss-cell');
    const cs = probe ? getComputedStyle(probe) : getComputedStyle(root);
    const baseSize = parseFloat(cs.fontSize) || 13;
    const baseFamily = cs.fontFamily || 'sans-serif';
    const canvas = measure.canvas || (measure.canvas = document.createElement('canvas'));
    const ctx = canvas.getContext('2d');
    if (!ctx) return null;
    return groups.map(items => {
        let widest = 0;
        for (const it of items) {
            ctx.font = (it.i ? 'italic ' : '') + (it.b ? '700 ' : '400 ') + (it.s > 0 ? it.s : baseSize) + 'px ' + (it.f || baseFamily);
            const w = ctx.measureText(it.t).width;
            if (w > widest) widest = w;
        }
        return widest;
    });
}
