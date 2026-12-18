// chapter-rail.js: pointer scrubbing and the preview card for the ChapterRail component.
//
// Blazor renders the segments and owns the value. This module makes scrubbing smooth: it moves
// the playhead and the played fill straight in the DOM (one CSS variable), shows the preview card
// on hover, focus and drag, and reports the pointer position to .NET at most every REPORT_MS.
// .NET decides the final value (snapping and rounding), so the script and the component agree
// on one result. Configuration is read from data-* attributes on the root element.

const REPORT_MS = 60;
const SNAP_PX = 5;
const states = new WeakMap();

const num = (v, d = 0) => {
    const n = parseFloat(v);
    return Number.isFinite(n) ? n : d;
};
const round6 = (v) => Math.round(v * 1e6) / 1e6;

export function formatTime(seconds) {
    if (!Number.isFinite(seconds) || seconds < 0) seconds = 0;
    const whole = Math.floor(seconds + 1e-6);
    const h = Math.floor(whole / 3600);
    const m = Math.floor((whole % 3600) / 60);
    const s = whole % 60;
    const two = (n) => String(n).padStart(2, '0');
    return h > 0 ? `${h}:${two(m)}:${two(s)}` : `${m}:${two(s)}`;
}

function cfg(st) {
    const d = st.root.dataset;
    if (d.chapters !== st.chapKey) {
        st.chapKey = d.chapters;
        try {
            st.chapters = (JSON.parse(d.chapters || '[]') || []).map((c) => ({ start: c[0], title: c[1], thumb: c[2] }));
        } catch {
            st.chapters = [];
        }
    }
    return {
        duration: num(d.duration),
        value: num(d.value),
        step: num(d.step, 1) || 1,
        snap: d.snap === 'true',
        preview: d.preview === 'true',
        disabled: d.disabled === 'true',
        vt: d.vt || '{0} of {1}, Chapter: {2}',
        vtPlain: d.vtPlain || '{0} of {1}',
        chapters: st.chapters
    };
}

function chapterAt(chapters, t) {
    let found = null;
    for (const c of chapters) {
        if (c.start <= t + 1e-9) found = c;
        else break;
    }
    return found;
}

// Same rule as ChapterRailMath.Resolve in the component: a chapter start within SNAP_PX wins,
// otherwise round to the step.
function resolve(c, raw, widthPx) {
    raw = Math.min(Math.max(raw, 0), c.duration);
    if (c.snap && widthPx > 0 && c.duration > 0) {
        let best = null;
        let bestPx = SNAP_PX;
        for (const ch of c.chapters) {
            const px = (Math.abs(ch.start - raw) / c.duration) * widthPx;
            if (px <= bestPx) {
                best = ch;
                bestPx = px;
            }
        }
        if (best) return round6(best.start);
    }
    if (c.step > 0) raw = Math.round(raw / c.step) * c.step;
    return round6(Math.min(Math.max(raw, 0), c.duration));
}

function fill(template, ...args) {
    return template.replace(/\{(\d)\}/g, (_, i) => (args[+i] ?? ''));
}

function barOf(st) {
    return st.root.querySelector('[data-cr-bar]');
}

function rawAt(st, clientX) {
    const c = cfg(st);
    const rect = barOf(st).getBoundingClientRect();
    if (rect.width <= 0) return { raw: 0, width: 0, rect };
    return { raw: ((clientX - rect.left) / rect.width) * c.duration, width: rect.width, rect };
}

// Moves playhead, fill, header and accessible value without a Blazor render.
function paintValue(st, t) {
    const root = st.root;
    const c = cfg(st);
    const bar = barOf(st);
    root.dataset.value = String(t);
    root.style.setProperty('--lumeo-cr-pos', String(c.duration > 0 ? round6(t / c.duration) : 0));
    const ch = chapterAt(c.chapters, t);
    const elapsed = formatTime(t);
    bar.setAttribute('aria-valuenow', String(t));
    bar.setAttribute(
        'aria-valuetext',
        ch && ch.title ? fill(c.vt, elapsed, formatTime(c.duration), ch.title) : fill(c.vtPlain, elapsed, formatTime(c.duration)));
    const el = root.querySelector('[data-cr-elapsed]');
    if (el) el.textContent = elapsed;
    const title = root.querySelector('[data-cr-title]');
    if (title) title.textContent = ch ? ch.title : '';
}

function showPreview(st, t) {
    const c = cfg(st);
    if (!c.preview) return;
    const card = st.root.querySelector('[data-cr-preview]');
    if (!card) return;
    const ch = chapterAt(c.chapters, t);
    const img = card.querySelector('[data-cr-preview-img]');
    if (img) {
        if (ch && ch.thumb) {
            if (img.getAttribute('src') !== ch.thumb) img.setAttribute('src', ch.thumb);
            img.hidden = false;
        } else {
            img.hidden = true;
        }
    }
    const title = card.querySelector('[data-cr-preview-title]');
    if (title) {
        title.textContent = ch ? ch.title : '';
        title.hidden = !(ch && ch.title);
    }
    const time = card.querySelector('[data-cr-preview-time]');
    if (time) time.textContent = formatTime(t);

    const rootRect = st.root.getBoundingClientRect();
    const barRect = barOf(st).getBoundingClientRect();
    const x = barRect.left - rootRect.left + (c.duration > 0 ? (t / c.duration) * barRect.width : 0);
    const w = card.offsetWidth || num(getComputedStyle(st.root).getPropertyValue('--lumeo-cr-pw'), 148);
    const left = Math.min(Math.max(x - w / 2, 0), Math.max(0, rootRect.width - w));
    card.style.left = left + 'px';
    card.hidden = false;
}

function hidePreview(st) {
    const card = st.root.querySelector('[data-cr-preview]');
    if (card) card.hidden = true;
}

export function init(root, dotnet) {
    dispose(root);
    const st = {
        root,
        dotnet,
        chapKey: null,
        chapters: [],
        drag: null,
        hover: false,
        focus: false,
        lastReport: 0,
        reportTimer: 0,
        pending: null,
        mo: null,
        listeners: []
    };
    states.set(root, st);
    const bar = barOf(st);
    if (!bar) return;

    const on = (target, type, fn, opts) => {
        target.addEventListener(type, fn, opts);
        st.listeners.push(() => target.removeEventListener(type, fn, opts));
    };

    on(bar, 'pointerdown', (ev) => onDown(st, ev));
    on(bar, 'pointermove', (ev) => onHover(st, ev));
    on(bar, 'pointerleave', () => {
        st.hover = false;
        if (!st.drag && !st.focus) hidePreview(st);
    });
    on(bar, 'focus', () => {
        // Only keyboard focus shows the card; a click already shows it through the drag.
        if (!bar.matches(':focus-visible')) return;
        st.focus = true;
        showPreview(st, num(root.dataset.value));
    });
    on(bar, 'blur', () => {
        st.focus = false;
        if (!st.drag && !st.hover) hidePreview(st);
    });
    on(bar, 'keydown', (ev) => {
        if (cfg(st).disabled) return;
        if (['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'PageUp', 'PageDown', 'Home', 'End'].includes(ev.key)) {
            ev.preventDefault();
        }
    });

    // Keyboard seeks re-render the component; keep the card in step with the new value.
    st.mo = new MutationObserver(() => {
        if (st.focus && !st.drag) showPreview(st, num(root.dataset.value));
    });
    st.mo.observe(bar, { attributes: true, attributeFilter: ['aria-valuenow'] });
}

export function dispose(root) {
    const st = states.get(root);
    if (!st) return;
    states.delete(root);
    st.listeners.forEach((off) => off());
    if (st.mo) st.mo.disconnect();
    if (st.reportTimer) clearTimeout(st.reportTimer);
    st.dotnet = null;
}

function onHover(st, ev) {
    if (st.drag || ev.pointerType === 'touch') return;
    const c = cfg(st);
    if (c.disabled || !c.preview || c.duration <= 0) return;
    st.hover = true;
    const { raw, width } = rawAt(st, ev.clientX);
    showPreview(st, resolve(c, raw, width));
}

function onDown(st, ev) {
    if (ev.pointerType === 'mouse' && ev.button !== 0) return;
    const c = cfg(st);
    if (c.disabled || c.duration <= 0) return;
    const bar = barOf(st);
    st.drag = { pointerId: ev.pointerId, raw: 0, width: 0 };
    try { bar.setPointerCapture(ev.pointerId); } catch { /* ignore */ }
    st.root.setAttribute('data-dragging', 'true');

    const move = (m) => onMove(st, m);
    const up = (u) => onUp(st, u, move, up);
    bar.addEventListener('pointermove', move);
    bar.addEventListener('pointerup', up);
    bar.addEventListener('pointercancel', up);
    bar.addEventListener('lostpointercapture', up);
    st.drag.cleanup = () => {
        bar.removeEventListener('pointermove', move);
        bar.removeEventListener('pointerup', up);
        bar.removeEventListener('pointercancel', up);
        bar.removeEventListener('lostpointercapture', up);
    };
    update(st, ev.clientX);
}

function onMove(st, ev) {
    if (!st.drag || ev.pointerId !== st.drag.pointerId) return;
    update(st, ev.clientX);
}

function update(st, clientX) {
    const c = cfg(st);
    const { raw, width } = rawAt(st, clientX);
    st.drag.raw = raw;
    st.drag.width = width;
    const t = resolve(c, raw, width);
    paintValue(st, t);
    showPreview(st, t);
    st.pending = [raw, width];
    const wait = REPORT_MS - (performance.now() - st.lastReport);
    if (wait <= 0) flush(st);
    else if (!st.reportTimer) st.reportTimer = setTimeout(() => flush(st), wait);
}

function flush(st) {
    if (st.reportTimer) {
        clearTimeout(st.reportTimer);
        st.reportTimer = 0;
    }
    if (!st.pending) return;
    const [raw, width] = st.pending;
    st.pending = null;
    st.lastReport = performance.now();
    send(st, 'OnDragFromJs', raw, width);
}

function onUp(st, ev, move, up) {
    const d = st.drag;
    if (!d) return;
    if (ev.pointerId !== undefined && ev.pointerId !== d.pointerId) return;
    st.drag = null;
    d.cleanup && d.cleanup();
    try { barOf(st).releasePointerCapture(d.pointerId); } catch { /* ignore */ }
    st.root.removeAttribute('data-dragging');
    if (st.reportTimer) {
        clearTimeout(st.reportTimer);
        st.reportTimer = 0;
    }
    st.pending = null;
    send(st, 'OnCommitFromJs', d.raw, d.width);
    if (!st.hover && !st.focus) hidePreview(st);
}

function send(st, method, a, b) {
    if (!st.dotnet) return;
    try {
        const p = st.dotnet.invokeMethodAsync(method, a, b);
        if (p && p.catch) p.catch(() => { /* component gone */ });
    } catch { /* component gone */ }
}
