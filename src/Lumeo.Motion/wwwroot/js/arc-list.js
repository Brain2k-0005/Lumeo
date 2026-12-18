// ArcList: turns a list of titles along an arc. Blazor renders the items and the preview; this module owns the
// continuous position (wheel, drag, inertia, autoplay, easing) and writes transforms straight to the DOM, so
// nothing re-renders per frame. The active index is reported back to .NET only when it changes.
const states = new WeakMap();
const mod = (a, n) => ((a % n) + n) % n;
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const reduced = () => !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);

function currentIndex(st, pos) {
    const n = st.items.length;
    if (n === 0) return 0;
    const r = Math.round(pos);
    return st.o.loop ? mod(r, n) : clamp(r, 0, n - 1);
}

// Signed distance (in items) of item i from the position, the short way round when looping.
function delta(st, i, pos) {
    const n = st.items.length;
    const d = i - pos;
    if (!st.o.loop) return d;
    return mod(d + n / 2, n) - n / 2;
}

function place(st, el, d) {
    const o = st.o;
    const step = o.itemHeight / o.radius;                       // radians per item
    const th = d * step;
    const sign = o.side === 'right' ? -1 : 1;                   // list on the right bends away from a preview on the left
    const x = sign * o.radius * (1 - Math.cos(th));
    const y = o.radius * Math.sin(th);
    const a = Math.abs(d);
    const edge = clamp(o.visible + 0.8 - a, 0, 1);
    const angleFade = clamp((o.arcAngle * Math.PI / 180 - Math.abs(th)) / step, 0, 1);
    const opacity = Math.min(edge, angleFade) * Math.max(0, 1 - o.fade * a);
    const scale = Math.max(0.4, 1 - o.shrink * a);
    el.style.transform = `translate3d(${x.toFixed(2)}px, ${y.toFixed(2)}px, 0) translateY(-50%) scale(${scale.toFixed(3)})`;
    el.style.opacity = opacity.toFixed(3);
    el.style.zIndex = String(100 - Math.round(a * 10));
    const hidden = opacity < 0.01;
    el.style.visibility = hidden ? 'hidden' : 'visible';
    el.style.pointerEvents = hidden ? 'none' : '';
}

function render(st) {
    const els = st.items;
    for (let i = 0; i < els.length; i++) place(st, els[i], delta(st, i, st.pos));
    const idx = currentIndex(st, st.target);
    if (idx !== st.reported) {
        st.reported = idx;
        if (st.o.reportActive) st.dotnet.invokeMethodAsync('NotifyActive', idx).catch(() => { });
    }
}

function frame(st, t) {
    st.raf = 0;
    if (st.disposed) return;
    const dt = Math.min(0.1, Math.max(0.001, (t - st.last) / 1000));
    st.last = t;
    if (!st.dragging) {
        const tau = Math.max(0.03, st.o.smoothing / 4);
        const diff = st.target - st.pos;
        if (Math.abs(diff) < 0.0008) st.pos = st.target;
        else st.pos += diff * (1 - Math.exp(-dt / tau));
    }
    render(st);
    if (st.dragging || st.pos !== st.target) st.raf = requestAnimationFrame((tt) => frame(st, tt));
}

function kick(st) {
    if (st.disposed) return;
    if (reduced()) { st.pos = st.target; render(st); return; }
    if (!st.raf) { st.last = performance.now(); st.raf = requestAnimationFrame((tt) => frame(st, tt)); }
}

function bounded(st, t) {
    const n = st.items.length;
    return st.o.loop ? t : clamp(t, 0, Math.max(0, n - 1));
}

function moveTo(st, index, instant) {
    const n = st.items.length;
    if (n === 0) return;
    const cur = Math.round(st.target);
    let next;
    if (st.o.loop) next = cur + (mod(index - cur + n / 2, n) - n / 2);
    else next = clamp(index, 0, n - 1);
    st.target = next;
    if (instant) st.pos = next;
    kick(st);
    scheduleAutoplay(st);
}

function canAutoplay(st) {
    return st.o.autoplay && !reduced() && st.items.length > 1;
}

function scheduleAutoplay(st) {
    clearTimeout(st.timer);
    st.timer = 0;
    if (st.disposed || !canAutoplay(st)) return;
    st.timer = setTimeout(() => {
        st.timer = 0;
        const paused = st.hover || st.focus || st.dragging || !st.inView || document.hidden;
        if (!paused) {
            const n = st.items.length;
            const cur = Math.round(st.target);
            if (st.o.loop) moveTo(st, mod(cur, n) + 1, false);
            else moveTo(st, cur + 1 >= n ? 0 : cur + 1, false);
        } else scheduleAutoplay(st);
    }, Math.max(500, st.o.interval));
}

function collect(st) {
    st.items = Array.from(st.el.querySelectorAll('[data-arc-item]'));
}

function applyOptions(st, o) {
    st.o = {
        radius: Math.max(40, +o.radius || 280),
        itemHeight: Math.max(16, +o.itemHeight || 64),
        arcAngle: Math.max(5, +o.arcAngle || 60),
        visible: Math.max(1, Math.round(+o.visible || 3)),
        fade: clamp(+o.fade || 0, 0, 1),
        shrink: clamp(+o.shrink || 0, 0, 1),
        loop: !!o.loop,
        wheel: !!o.wheel,
        draggable: !!o.draggable,
        autoplay: !!o.autoplay,
        interval: +o.interval || 3500,
        smoothing: clamp(+o.smoothing || 0, 0, 3),
        inertia: clamp(+o.inertia || 0, 0, 1),
        side: o.side === 'right' ? 'right' : 'left',
        reportActive: !!o.reportActive,
    };
}

export function init(el, opts, dotnet) {
    if (!el || states.has(el)) return;
    const root = el.closest('[data-slot="arc-list"]') || el;
    const st = {
        el, root, dotnet, items: [], o: null, pos: 0, target: 0, raf: 0, last: 0, timer: 0,
        dragging: false, moved: false, hover: false, focus: false, inView: true, disposed: false,
        reported: -1, suppressClick: false, wheelAcc: 0, wheelAt: 0, drag: null, io: null, handlers: [],
    };
    applyOptions(st, opts);
    collect(st);
    st.pos = st.target = bounded(st, +opts.active || 0);
    st.reported = currentIndex(st, st.target);
    states.set(el, st);

    const on = (target, type, fn, options) => { target.addEventListener(type, fn, options); st.handlers.push([target, type, fn, options]); };

    on(el, 'keydown', (e) => {
        if (e.target !== el || e.altKey || e.ctrlKey || e.metaKey) return;
        if (!['ArrowDown', 'ArrowUp', 'ArrowLeft', 'ArrowRight', 'Home', 'End', 'PageDown', 'PageUp', 'Enter', ' '].includes(e.key)) return;
        e.preventDefault();
        if (e.repeat && (e.key === 'Enter' || e.key === ' ')) return;
        dotnet.invokeMethodAsync('HandleKey', e.key).catch(() => { });
    });

    on(el, 'wheel', (e) => {
        if (!st.o.wheel || st.items.length < 2 || e.ctrlKey) return;
        if (Math.abs(e.deltaX) > Math.abs(e.deltaY)) return;
        const dy = e.deltaMode === 1 ? e.deltaY * 16 : e.deltaY;
        const cur = Math.round(st.target);
        const n = st.items.length;
        const atEdge = !st.o.loop && ((dy < 0 && cur <= 0) || (dy > 0 && cur >= n - 1));
        if (atEdge) return;                                      // let the page scroll past the ends
        e.preventDefault();
        const now = performance.now();
        if (now - st.wheelAt > 250) st.wheelAcc = 0;
        st.wheelAt = now;
        st.wheelAcc += dy;
        if (Math.abs(st.wheelAcc) >= 40) {
            const dir = st.wheelAcc > 0 ? 1 : -1;
            st.wheelAcc = 0;
            moveTo(st, Math.round(st.target) + dir, false);
        }
    }, { passive: false });

    on(el, 'pointerdown', (e) => {
        if (!st.o.draggable || e.button !== 0 || st.items.length < 2) return;
        st.drag = { id: e.pointerId, y0: e.clientY, pos0: st.pos, lastY: e.clientY, lastT: performance.now(), v: 0 };
        st.moved = false;
    });
    on(el, 'pointermove', (e) => {
        const d = st.drag;
        if (!d || e.pointerId !== d.id) return;
        const dy = e.clientY - d.y0;
        if (!st.moved) {
            if (Math.abs(dy) < 5) return;
            st.moved = true;
            st.dragging = true;
            st.root.setAttribute('data-dragging', '');
            try { el.setPointerCapture(e.pointerId); } catch { /* ignore */ }
            clearTimeout(st.timer);
        }
        const now = performance.now();
        const next = bounded(st, d.pos0 - dy / st.o.itemHeight);
        const dt = Math.max(8, now - d.lastT) / 1000;                 // synthetic bursts of events must not read as an enormous speed
        d.v = d.v * 0.6 + ((next - st.pos) / dt) * 0.4;
        d.lastT = now;
        st.pos = st.target = next;
        render(st);
    });
    const end = (e) => {
        const d = st.drag;
        if (!d || (e && e.pointerId !== d.id)) return;
        st.drag = null;
        if (!st.moved) return;
        st.dragging = false;
        st.root.removeAttribute('data-dragging');
        try { el.releasePointerCapture(d.id); } catch { /* ignore */ }
        st.suppressClick = true;
        setTimeout(() => { st.suppressClick = false; }, 0);
        const fling = reduced() ? 0 : clamp(d.v * st.o.inertia * 0.35, -3, 3);      // a flick carries at most three items
        st.target = bounded(st, Math.round(st.pos + fling));
        kick(st);
        scheduleAutoplay(st);
    };
    on(el, 'pointerup', end);
    on(el, 'pointercancel', end);
    // A drag must not end in a click on whatever item is under the pointer.
    on(el, 'click', (e) => { if (st.suppressClick) { e.stopPropagation(); e.preventDefault(); } }, true);

    on(root, 'pointerenter', (e) => { if (e.pointerType === 'mouse') st.hover = true; });
    on(root, 'pointerleave', () => { st.hover = false; });
    on(root, 'focusin', () => { st.focus = true; });
    on(root, 'focusout', () => { st.focus = false; });

    if ('IntersectionObserver' in window) {
        st.io = new IntersectionObserver((entries) => {
            for (const en of entries) st.inView = en.isIntersecting;
        });
        st.io.observe(root);
    }

    render(st);
    scheduleAutoplay(st);
}

export function configure(el, opts) {
    const st = states.get(el);
    if (!st) return;
    applyOptions(st, opts);
    collect(st);
    const idx = Math.round(+opts.active || 0);
    if (st.items.length === 0) { st.pos = st.target = 0; return; }
    if (currentIndex(st, st.target) !== currentIndex(st, idx)) moveTo(st, idx, false);
    else { st.target = bounded(st, st.target); if (!st.dragging && !st.raf) st.pos = st.target; }
    render(st);
    scheduleAutoplay(st);
}

export function goTo(el, index, instant) {
    const st = states.get(el);
    if (!st) return;
    moveTo(st, Math.round(+index || 0), !!instant);
}

export function dispose(el) {
    const st = states.get(el);
    if (!st) return;
    st.disposed = true;
    cancelAnimationFrame(st.raf);
    clearTimeout(st.timer);
    if (st.io) st.io.disconnect();
    for (const [t, type, fn, opt] of st.handlers) t.removeEventListener(type, fn, opt);
    st.handlers.length = 0;
    states.delete(el);
}
