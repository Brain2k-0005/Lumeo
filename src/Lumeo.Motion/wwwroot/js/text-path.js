// TextPath: measures the repeating text unit against the path and drives pause state for the
// SVG (SMIL) animation the component renders. The motion itself is declarative SVG, so nothing here
// runs per frame; this module only (a) reports how long one text unit is as a fraction of the path,
// so the component can render exactly enough copies and loop seamlessly, and (b) pauses the animation
// for pause-on-hover, the Paused parameter, reduced motion and while the element is off screen.

const states = new WeakMap();

const reducedQuery = () =>
    typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : null;

function apply(s) {
    const stop = s.opts.paused || s.reduced || s.hover || s.offscreen;
    try {
        if (stop) s.svg.pauseAnimations();
        else s.svg.unpauseAnimations();
    } catch { /* not an SVG root */ }
}

function measure(s) {
    const path = s.svg.querySelector('.lumeo-text-path-geometry');
    const probe = s.svg.querySelector('.lumeo-text-path-probe');
    if (!path || !probe) return 0;
    try {
        const length = path.getTotalLength();
        const unit = probe.getComputedTextLength();
        if (!(length > 0) || !(unit > 0)) return 0;
        return unit / length;
    } catch {
        return 0;
    }
}

export async function init(root, svg, opts) {
    dispose(root);
    const q = reducedQuery();
    const s = {
        root, svg, opts: Object.assign({ paused: false, pauseOnHover: false }, opts),
        hover: false, offscreen: false, reduced: !!(q && q.matches), cleanup: [], disposed: false
    };
    states.set(root, s);

    const on = (target, type, fn) => {
        target.addEventListener(type, fn);
        s.cleanup.push(() => target.removeEventListener(type, fn));
    };
    on(root, 'pointerenter', () => { if (s.opts.pauseOnHover) { s.hover = true; apply(s); } });
    on(root, 'pointerleave', () => { s.hover = false; apply(s); });
    if (q) {
        const onChange = () => { s.reduced = q.matches; apply(s); };
        if (q.addEventListener) { q.addEventListener('change', onChange); s.cleanup.push(() => q.removeEventListener('change', onChange)); }
    }
    if (typeof IntersectionObserver === 'function') {
        const io = new IntersectionObserver((entries) => {
            s.offscreen = !entries[entries.length - 1].isIntersecting;
            apply(s);
        });
        io.observe(root);
        s.cleanup.push(() => io.disconnect());
    }
    apply(s);

    try { if (document.fonts && document.fonts.ready) await document.fonts.ready; } catch { /* ignore */ }
    if (s.disposed) return 0;
    return measure(s);
}

export async function remeasure(root) {
    const s = states.get(root);
    if (!s) return 0;
    try { if (document.fonts && document.fonts.ready) await document.fonts.ready; } catch { /* ignore */ }
    if (s.disposed) return 0;
    return measure(s);
}

export function update(root, opts) {
    const s = states.get(root);
    if (!s) return;
    Object.assign(s.opts, opts);
    if (!s.opts.pauseOnHover) s.hover = false;
    apply(s);
}

export function dispose(root) {
    const s = states.get(root);
    if (!s) return;
    s.disposed = true;
    s.cleanup.forEach(fn => fn());
    states.delete(root);
}
