/* ===================================================== *
 * Lumeo.Motion — motion primitives JS module           *
 * ----------------------------------------------------- *
 * NumberTicker, TextReveal, BlurFade helpers.           *
 * All are RAF / IntersectionObserver driven and         *
 * deregister cleanly via dispose helpers.               *
 *                                                       *
 * Loaded lazily as _content/Lumeo.Motion/js/motion.js  *
 * by ComponentInteropService.GetMotionModuleAsync().    *
 * ===================================================== */

const motionTickers = new Map();       // elementId -> rafId
const motionObservers = new Map();     // elementId -> IntersectionObserver
const morphPopovers = new Map();      // rootId -> { rect, label, phase } (MorphPopover geometry cache)

/* ---------- Reduced-motion gate ----------
 * Single source of truth for `prefers-reduced-motion: reduce`. Every motion
 * primitive that animates via JS (rAF / canvas / inline transforms) — where a
 * CSS `@media` block can't reach — calls this to decide whether to no-op or
 * snap to the end state. CSS-only animations stay gated in lumeo.css. Kept as
 * a function (not a cached boolean) so a user toggling the OS setting mid-
 * session is honoured on the next interaction. Guarded for SSR / non-browser
 * (bUnit) hosts where matchMedia is undefined. */
function prefersReducedMotion() {
    return typeof window !== 'undefined'
        && typeof window.matchMedia === 'function'
        && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

function formatNumber(value, decimals, separator, decimalSeparator) {
    const sep = separator !== undefined && separator !== null ? separator : ',';
    const dec = decimalSeparator !== undefined && decimalSeparator !== null ? decimalSeparator : '.';
    // toFixed always emits '.' as the decimal point — split on it, then re-join
    // with the locale-aware grouping/decimal separators supplied by NumberTicker.
    const fixed = value.toFixed(decimals);
    const [whole, frac] = fixed.split('.');
    const withSep = sep ? whole.replace(/\B(?=(\d{3})+(?!\d))/g, sep) : whole;
    return frac !== undefined ? `${withSep}${dec}${frac}` : withSep;
}

/* ---------- NumberTicker speed blur (#687) ----------
 * While the count runs, each digit is its own inline-block span with a per-place horizontal SVG blur
 * (stdDeviation "x 0"). A digit's blur follows how many units of ITS place the value moves per frame, so
 * the last digits smear longest and the leading ones stay crisp. All per-frame work is DOM/attribute
 * writes inside the existing rAF loop; the settled number is written back as plain text. */
const motionTickerBlur = new Map();    // elementId -> { svg, filters, key, spans, prev, prevNow }
const SVG_NS = 'http://www.w3.org/2000/svg';

function tickerBlurSettings(el) {
    const strength = parseFloat(el.dataset.blurStrength);
    const max = parseFloat(el.dataset.maxBlur);
    const s = Number.isFinite(strength) ? Math.max(0, strength) : 0;
    const m = Number.isFinite(max) ? Math.max(0, Math.min(64, max)) : 14;
    return { strength: s, max: m };
}

function tickerBlurRender(elementId, el, st, text, current, now, decimals, cfg) {
    const key = text.replace(/\d/g, '0');
    if (st.key !== key) {
        // (Re)build the digit spans when the number's shape (length / separators) changes.
        const svg = document.createElementNS(SVG_NS, 'svg');
        svg.setAttribute('width', '0'); svg.setAttribute('height', '0');
        svg.setAttribute('aria-hidden', 'true');
        svg.style.cssText = 'position:absolute;width:0;height:0;overflow:hidden';
        const defs = document.createElementNS(SVG_NS, 'defs');
        svg.appendChild(defs);
        const digitCount = (text.match(/\d/g) || []).length;
        const filters = [];
        for (let r = 0; r < digitCount; r++) {
            const f = document.createElementNS(SVG_NS, 'filter');
            f.setAttribute('id', elementId + '-blur-' + r);
            f.setAttribute('x', '-100%'); f.setAttribute('width', '300%');
            f.setAttribute('y', '0'); f.setAttribute('height', '100%');
            const g = document.createElementNS(SVG_NS, 'feGaussianBlur');
            g.setAttribute('stdDeviation', '0 0');
            f.appendChild(g); defs.appendChild(f); filters.push(g);
        }
        const spans = [];
        const frag = document.createDocumentFragment();
        frag.appendChild(svg);
        let r = digitCount;
        for (const ch of text) {
            const sp = document.createElement('span');
            sp.style.display = 'inline-block';
            if (/\d/.test(ch)) { r--; sp.dataset.place = String(r); }
            spans.push(sp); frag.appendChild(sp);
        }
        el.replaceChildren(frag);
        st.svg = svg; st.filters = filters; st.spans = spans; st.key = key;
    }
    // Units of each digit's place the value moved this frame (normalised to a 60 fps frame).
    const dtScale = st.prevNow >= 0 ? 16.67 / Math.max(1, Math.min(100, now - st.prevNow)) : 0;
    const moved = st.prev === null ? 0 : Math.abs(current - st.prev) * dtScale;
    st.prev = current; st.prevNow = now;
    let i = 0;
    for (const ch of text) {
        const sp = st.spans[i++];
        if (sp.textContent !== ch) sp.textContent = ch;
        const place = sp.dataset.place;
        if (place === undefined) continue;
        const c = moved / Math.pow(10, Number(place) - decimals);
        const blur = Math.min(cfg.max, cfg.strength * 2.2 * Math.log2(1 + c));
        const filter = st.filters[Number(place)];
        if (blur < 0.3) {
            if (sp.style.filter) sp.style.filter = '';
        } else {
            filter.setAttribute('stdDeviation', blur.toFixed(2) + ' 0');
            sp.style.filter = 'url(#' + elementId + '-blur-' + place + ')';
        }
    }
}

/* ---------- SpoilerText helpers ---------- */
const motionSpoilers = new Map();      // elementId -> state
const SPOILER_PAD = 48;                // canvas bleed so scattered particles stay visible
const SPOILER_DENSITY = 0.14;          // particles per CSS px² of covered area
const SPOILER_MAX = 1400;
const SPOILER_SCATTER_MS = 700;

function spoilerMeasure(st) {
    const el = st.el, cv = st.canvas;
    const rects = Array.from(el.getClientRects()).filter(r => r.width > 0.5 && r.height > 0.5);
    if (!rects.length) { st.rects = []; st.union = null; return false; }
    let l = Infinity, t = Infinity, r = -Infinity, b = -Infinity;
    for (const q of rects) { l = Math.min(l, q.left); t = Math.min(t, q.top); r = Math.max(r, q.right); b = Math.max(b, q.bottom); }
    // Where does the canvas sit with left/top 0? The containing block of an absolutely
    // positioned child of a wrapped inline is browser-defined, so measure instead of guess.
    cv.style.left = '0px'; cv.style.top = '0px';
    const base = cv.getBoundingClientRect();
    cv.style.left = (l - SPOILER_PAD - base.left) + 'px';
    cv.style.top = (t - SPOILER_PAD - base.top) + 'px';
    const w = r - l + SPOILER_PAD * 2, h = b - t + SPOILER_PAD * 2;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    cv.style.width = w + 'px'; cv.style.height = h + 'px';
    cv.width = Math.ceil(w * dpr); cv.height = Math.ceil(h * dpr);
    st.dpr = dpr;
    st.union = { l, t, w: r - l, h: b - t };
    // Rects relative to the union origin (the canvas origin is shifted by PAD).
    st.rects = rects.map(q => ({ x: q.left - l, y: q.top - t, w: q.width, h: q.height }));
    st.color = getComputedStyle(el).color;
    return true;
}

function spoilerSeed(st) {
    const parts = [];
    let area = 0;
    for (const q of st.rects) area += q.w * q.h;
    const total = Math.min(SPOILER_MAX, Math.max(1, Math.round(area * SPOILER_DENSITY)));
    for (const q of st.rects) {
        const n = Math.max(1, Math.round(total * (q.w * q.h) / Math.max(1, area)));
        for (let i = 0; i < n; i++) {
            const a = Math.random() * Math.PI * 2, sp = 6 + Math.random() * 14; // px/s drift
            parts.push({
                x: q.x + Math.random() * q.w, y: q.y + Math.random() * q.h, rect: q,
                vx: Math.cos(a) * sp, vy: Math.sin(a) * sp,
                s: 0.7 + Math.random() * 1.1, a: 0.35 + Math.random() * 0.65, vsx: 0, vsy: 0,
            });
        }
    }
    st.particles = parts;
}

function spoilerDraw(st, fade) {
    const { ctx, canvas } = st;
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    ctx.setTransform(st.dpr, 0, 0, st.dpr, SPOILER_PAD * st.dpr, SPOILER_PAD * st.dpr);
    ctx.fillStyle = st.color || 'currentColor';
    // Three alpha tiers keep this to three fills instead of one per particle.
    for (let tier = 0; tier < 3; tier++) {
        ctx.globalAlpha = Math.max(0, (0.45 + tier * 0.27) * fade);
        ctx.beginPath();
        for (const p of st.particles) {
            if (Math.min(2, Math.floor(p.a * 3)) !== tier) continue;
            ctx.moveTo(p.x + p.s, p.y);
            ctx.arc(p.x, p.y, p.s, 0, Math.PI * 2);
        }
        ctx.fill();
    }
    ctx.globalAlpha = 1;
}

function spoilerStepIdle(st, dt) {
    for (const p of st.particles) {
        const q = p.rect;
        p.x += p.vx * dt; p.y += p.vy * dt;
        if (p.x < q.x) { p.x = q.x; p.vx = Math.abs(p.vx); } else if (p.x > q.x + q.w) { p.x = q.x + q.w; p.vx = -Math.abs(p.vx); }
        if (p.y < q.y) { p.y = q.y; p.vy = Math.abs(p.vy); } else if (p.y > q.y + q.h) { p.y = q.y + q.h; p.vy = -Math.abs(p.vy); }
    }
}

function spoilerShouldRun(st) {
    return st.revealed === false && st.onScreen && !document.hidden && !prefersReducedMotion()
        && st.particles.length > 0 && !st.scatter;
}

function spoilerUpdate(st) {
    if (spoilerShouldRun(st)) {
        if (!st.raf) { st.last = 0; st.raf = requestAnimationFrame((t) => spoilerTick(st, t)); }
    } else if (st.raf && !st.scatter) {
        cancelAnimationFrame(st.raf); st.raf = 0;
    }
}

function spoilerTick(st, t) {
    st.raf = 0;
    if (!spoilerShouldRun(st)) return;
    const dt = st.last ? Math.min(0.05, (t - st.last) / 1000) : 0.016;
    st.last = t;
    if ((++st.frame % 45) === 0) st.color = getComputedStyle(st.el).color; // follow theme switches
    spoilerStepIdle(st, dt);
    spoilerDraw(st, 1);
    st.raf = requestAnimationFrame((n) => spoilerTick(st, n));
}

function spoilerRemeasure(st) {
    if (st.revealed !== false || st.pending) return;
    st.pending = requestAnimationFrame(() => {
        st.pending = 0;
        if (st.revealed !== false || st.scatter) return;
        if (spoilerMeasure(st)) { spoilerSeed(st); spoilerDraw(st, 1); }
        spoilerUpdate(st);
    });
}

function spoilerObservers(st, on) {
    if (st.io) { st.io.disconnect(); st.io = null; }
    if (st.ro) { st.ro.disconnect(); st.ro = null; }
    if (st.mo) { st.mo.disconnect(); st.mo = null; }
    if (!on) return;
    st.io = new IntersectionObserver((entries) => {
        st.onScreen = entries[entries.length - 1].isIntersecting;
        spoilerUpdate(st);
    });
    st.io.observe(st.el);
    // Line wrapping changes with the container width; an inline element itself
    // reports no ResizeObserver size, so watch its block parent plus its content.
    const parent = st.el.parentElement;
    if (typeof ResizeObserver === 'function' && parent) {
        st.ro = new ResizeObserver(() => spoilerRemeasure(st));
        st.ro.observe(parent);
    }
    st.mo = new MutationObserver(() => spoilerRemeasure(st));
    st.mo.observe(st.el, { childList: true, characterData: true, subtree: true });
}

function spoilerCover(st) {
    // (Re)start the hidden state. Reduced motion keeps only the static CSS cover.
    spoilerTeardown(st);
    st.canvas.hidden = false;
    if (prefersReducedMotion()) { st.canvas.hidden = true; return; }
    if (spoilerMeasure(st)) { spoilerSeed(st); spoilerDraw(st, 1); }
    spoilerObservers(st, true);
    spoilerUpdate(st);
}

function spoilerScatter(st, x, y) {
    if (st.raf) { cancelAnimationFrame(st.raf); st.raf = 0; }
    spoilerObservers(st, false);
    const u = st.union;
    // Scatter origin in union space: the pointer, else the middle of the box.
    const ox = (x == null || !u) ? (u ? u.w / 2 : 0) : x - u.l;
    const oy = (y == null || !u) ? (u ? u.h / 2 : 0) : y - u.t;
    for (const p of st.particles) {
        let dx = p.x - ox, dy = p.y - oy;
        let d = Math.hypot(dx, dy);
        if (d < 0.001) { const a = Math.random() * Math.PI * 2; dx = Math.cos(a); dy = Math.sin(a); d = 1; }
        // Nearer the pointer = blown harder; a little angular jitter avoids a perfect ring.
        const speed = (140 + Math.random() * 260) * (1 + 70 / (d + 24));
        const jitter = (Math.random() - 0.5) * 0.7;
        const c = Math.cos(jitter), s = Math.sin(jitter);
        const ux = dx / d, uy = dy / d;
        p.vsx = (ux * c - uy * s) * speed; p.vsy = (ux * s + uy * c) * speed;
    }
    st.scatter = { start: 0 };
    const step = (t) => {
        if (!st.scatter) return;
        if (!st.scatter.start) { st.scatter.start = t; st.last = t; }
        const k = Math.min(1, (t - st.scatter.start) / SPOILER_SCATTER_MS);
        const dt = Math.min(0.05, (t - st.last) / 1000); st.last = t;
        const drag = Math.pow(0.04, dt); // exponential slow-down per second
        for (const p of st.particles) {
            p.x += p.vsx * dt; p.y += p.vsy * dt;
            p.vsx *= drag; p.vsy *= drag;
        }
        spoilerDraw(st, Math.pow(1 - k, 1.6));
        if (k < 1 && st.el.isConnected) st.raf = requestAnimationFrame(step);
        else { st.raf = 0; spoilerTeardown(st); }
    };
    st.raf = requestAnimationFrame(step);
}

function spoilerTeardown(st) {
    if (st.raf) { cancelAnimationFrame(st.raf); st.raf = 0; }
    if (st.pending) { cancelAnimationFrame(st.pending); st.pending = 0; }
    spoilerObservers(st, false);
    st.scatter = null;
    st.particles = [];
    if (st.ctx) { st.ctx.setTransform(1, 0, 0, 1, 0, 0); st.ctx.clearRect(0, 0, st.canvas.width, st.canvas.height); }
    if (st.revealed) st.canvas.hidden = true;
}

/* ---------- HoldButton ----------
 * Press-and-hold-to-confirm. The whole gesture lives here: Blazor renders the
 * three label slots once and never re-renders while the user holds. The fill
 * sweep, the early-release drain and the check draw are CSS transitions keyed on
 * `data-state` ("idle" | "holding" | "complete") on the button, so a release
 * mid-hold simply retargets the transition from wherever the fill currently is.
 * The only thing sent to .NET is the completed hold (NotifyHoldComplete). */
const holdButtons = new Map();          // element -> controller
let holdAnnouncer = null;               // single shared polite live region

function holdAnnounce(text) {
    if (!text) return;
    if (!holdAnnouncer) {
        holdAnnouncer = document.createElement('div');
        holdAnnouncer.setAttribute('role', 'status');
        holdAnnouncer.setAttribute('aria-live', 'polite');
        holdAnnouncer.setAttribute('aria-atomic', 'true');
        holdAnnouncer.setAttribute('data-lumeo-hold-announcer', '');
        holdAnnouncer.style.cssText =
            'position:absolute;width:1px;height:1px;margin:-1px;padding:0;overflow:hidden;clip:rect(0,0,0,0);white-space:nowrap;border:0;';
        document.body.appendChild(holdAnnouncer);
    }
    // Clear first so repeating the same text (a second hold) is announced again.
    holdAnnouncer.textContent = '';
    const node = holdAnnouncer;
    setTimeout(() => { node.textContent = text; }, 30);
}

function normalizeHoldOptions(options) {
    const holdMs = Math.max(50, Number(options && options.holdMs) || 1200);
    const raw = options && options.resetAfterMs;
    const resetAfterMs = raw == null ? 1800 : Math.max(0, Number(raw) || 0);
    return { holdMs, resetAfterMs };
}

function createHoldButton(el, dotNetRef, options) {
    let opts = normalizeHoldOptions(options);
    let ref = dotNetRef;
    let state = 'idle';
    let holdTimer = 0;
    let resetTimer = 0;
    let pointerId = null;
    let keyHeld = false;

    const slotText = (name) => {
        const slot = el.querySelector('[data-hold-slot="' + name + '"]');
        return slot ? (slot.textContent || '').trim() : '';
    };
    const setState = (next) => {
        state = next;
        el.setAttribute('data-state', next);
    };

    const complete = () => {
        holdTimer = 0;
        if (state !== 'holding') return;
        setState('complete');
        const completeSlot = el.querySelector('[data-hold-slot="complete"]');
        holdAnnounce((completeSlot && completeSlot.getAttribute('data-hold-announce')) || slotText('complete'));
        try {
            const p = ref.invokeMethodAsync('NotifyHoldComplete');
            if (p && p.catch) p.catch(() => { /* circuit gone / component disposed */ });
        } catch (e) { /* disposed reference */ }
        if (opts.resetAfterMs > 0) {
            resetTimer = setTimeout(() => { resetTimer = 0; if (state === 'complete') setState('idle'); }, opts.resetAfterMs);
        }
    };

    const start = () => {
        if (state !== 'idle' || el.disabled) return false;
        setState('holding');
        holdAnnounce(slotText('holding'));
        holdTimer = setTimeout(complete, opts.holdMs);
        return true;
    };

    // Early release: never reaches NotifyHoldComplete. Going back to idle retargets the
    // fill's transition from its current value, which is the smooth drain.
    const release = () => {
        pointerId = null;
        keyHeld = false;
        if (state !== 'holding') return;
        clearTimeout(holdTimer);
        holdTimer = 0;
        setState('idle');
    };

    const reset = () => {
        clearTimeout(resetTimer);
        resetTimer = 0;
        if (state === 'complete' || state === 'holding') {
            clearTimeout(holdTimer);
            holdTimer = 0;
            pointerId = null;
            keyHeld = false;
            setState('idle');
        }
    };

    const isHoldKey = (e) => e.key === ' ' || e.key === 'Spacebar' || e.key === 'Enter';

    const onPointerDown = (e) => {
        if (!e.isPrimary || (e.pointerType === 'mouse' && e.button !== 0)) return;
        if (start()) pointerId = e.pointerId;
    };
    const onPointerEnd = (e) => { if (pointerId !== null && e.pointerId === pointerId) release(); };
    // Touch pointers are implicitly captured, so pointerleave never fires while the finger
    // slides off the button: hit-test on move instead.
    const onPointerMove = (e) => {
        if (state !== 'holding' || pointerId === null || e.pointerId !== pointerId) return;
        const r = el.getBoundingClientRect();
        if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) release();
    };
    const onKeyDown = (e) => {
        if (e.key === 'Escape') { release(); return; }
        if (!isHoldKey(e)) return;
        // Enter/Space would otherwise click (and submit a surrounding form).
        e.preventDefault();
        // Auto-repeat must neither restart nor re-fire the hold.
        if (e.repeat || keyHeld) return;
        if (start()) keyHeld = true;
    };
    const onKeyUp = (e) => {
        if (!isHoldKey(e)) return;
        e.preventDefault();
        if (keyHeld) release();
    };
    const onClick = (e) => { e.preventDefault(); };
    const onContextMenu = (e) => { if (pointerId !== null) e.preventDefault(); };
    const onBlur = () => release();
    const onVisibility = () => { if (document.hidden) release(); };

    el.addEventListener('pointerdown', onPointerDown);
    el.addEventListener('pointerup', onPointerEnd);
    el.addEventListener('pointercancel', onPointerEnd);
    el.addEventListener('pointerleave', onPointerEnd);
    el.addEventListener('pointermove', onPointerMove);
    el.addEventListener('keydown', onKeyDown);
    el.addEventListener('keyup', onKeyUp);
    el.addEventListener('click', onClick);
    el.addEventListener('contextmenu', onContextMenu);
    el.addEventListener('blur', onBlur);
    document.addEventListener('visibilitychange', onVisibility);

    // A button that becomes disabled mid-hold (or while complete) is cancelled outright.
    const mo = new MutationObserver(() => { if (el.disabled) reset(); });
    mo.observe(el, { attributes: true, attributeFilter: ['disabled'] });

    return {
        update(newRef, newOptions) { ref = newRef; opts = normalizeHoldOptions(newOptions); },
        reset,
        dispose() {
            clearTimeout(holdTimer);
            clearTimeout(resetTimer);
            el.removeEventListener('pointerdown', onPointerDown);
            el.removeEventListener('pointerup', onPointerEnd);
            el.removeEventListener('pointercancel', onPointerEnd);
            el.removeEventListener('pointerleave', onPointerEnd);
            el.removeEventListener('pointermove', onPointerMove);
            el.removeEventListener('keydown', onKeyDown);
            el.removeEventListener('keyup', onKeyUp);
            el.removeEventListener('click', onClick);
            el.removeEventListener('contextmenu', onContextMenu);
            el.removeEventListener('blur', onBlur);
            document.removeEventListener('visibilitychange', onVisibility);
            mo.disconnect();
            el.removeAttribute('data-state');
        }
    };
}

export const motion = {
    /* ---------- Reduced-motion query ----------
     * Exposed so the C# side (and Wave-3 components) can branch in Blazor
     * before scheduling any JS animation, mirroring the internal gate above. */
    prefersReducedMotion() {
        return prefersReducedMotion();
    },

    /* ---------- NumberTicker ---------- */
    tickNumber(elementId, from, to, durationMs, decimals, separator, decimalSeparator) {
        const el = document.getElementById(elementId);
        if (!el) return;

        // Cancel any in-flight animation on the same element.
        const prev = motionTickers.get(elementId);
        if (prev) cancelAnimationFrame(prev);

        const dec = Math.max(0, decimals | 0);
        const sep = separator !== undefined ? separator : ',';
        const decSep = decimalSeparator !== undefined ? decimalSeparator : '.';

        // Reduced motion: skip the count-up and show the final value immediately.
        if (prefersReducedMotion()) {
            el.textContent = formatNumber(to, dec, sep, decSep);
            motionTickers.delete(elementId);
            motionTickerBlur.delete(elementId);
            return;
        }

        // start is set on the FIRST step() callback rather than at schedule time.
        // When a tab loads in the background, RAF is paused, so the original
        // `start = performance.now()` would either freeze the ticker at "0" forever
        // or — when the tab becomes visible — jump straight to the end value because
        // (now - start) already exceeds duration. Deferring start guarantees the
        // animation runs for `dur` ms regardless of when RAF first fires.
        let start = -1;
        const delta = to - from;
        const dur = Math.max(1, durationMs | 0);

        // Speed blur (#687): off when BlurStrength is 0 / MaxBlur is 0 or there is nothing to animate.
        const cfg = tickerBlurSettings(el);
        const blurOn = cfg.strength > 0 && cfg.max > 0 && delta !== 0;
        const blurState = blurOn ? { key: null, svg: null, filters: [], spans: [], prev: null, prevNow: -1 } : null;
        if (blurState) motionTickerBlur.set(elementId, blurState); else motionTickerBlur.delete(elementId);

        const step = (now) => {
            if (start < 0) start = now;
            const t = Math.min(1, (now - start) / dur);
            // easeOutCubic — snappy, settles nicely
            const eased = 1 - Math.pow(1 - t, 3);
            const current = from + delta * eased;
            if (blurState && t < 1) tickerBlurRender(elementId, el, blurState, formatNumber(current, dec, sep, decSep), current, now, dec, cfg);
            else el.textContent = formatNumber(current, dec, sep, decSep);
            if (t < 1) {
                const id = requestAnimationFrame(step);
                motionTickers.set(elementId, id);
            } else {
                el.textContent = formatNumber(to, dec, sep, decSep);
                motionTickers.delete(elementId);
                motionTickerBlur.delete(elementId);
            }
        };
        const id = requestAnimationFrame(step);
        motionTickers.set(elementId, id);
    },

    disposeTicker(elementId) {
        const id = motionTickers.get(elementId);
        if (id) cancelAnimationFrame(id);
        motionTickers.delete(elementId);
        motionTickerBlur.delete(elementId);
    },

    /* ---------- TextReveal ---------- */
    revealText(elementId, options) {
        const el = document.getElementById(elementId);
        if (!el) return;

        // Per-word transition-delay is rendered declaratively by the Blazor component
        // (style="transition-delay:Nms"), so it stays in sync with the bound Text:
        // added words re-stagger and an intentional Stagger of 0 is honored. JS only
        // wires up the reveal trigger here — no transitionDelay assignment.

        // Explicit null/undefined check (NOT `|| 0.3`) so an intentional threshold of 0
        // is honored, then clamp to the IntersectionObserver-legal [0,1] range so an
        // out-of-range value can't throw and leave the text permanently hidden.
        const rawThreshold = (options && options.threshold != null) ? options.threshold : 0.3;
        const threshold = Math.min(1, Math.max(0, rawThreshold));

        const observer = new IntersectionObserver((entries) => {
            for (const entry of entries) {
                if (entry.isIntersecting) {
                    el.setAttribute('data-motion-revealed', 'true');
                    observer.disconnect();
                    motionObservers.delete(elementId);
                    break;
                }
            }
        }, { threshold });
        observer.observe(el);
        motionObservers.set(elementId, observer);
    },

    /* ---------- BlurFade ----------
     * Paired with the CSS that now defaults to visible. If the element is already
     * in view when the observer attaches, leave it alone (prerender-friendly). If
     * it's out of view, explicitly hide it with data-motion-visible="false" so the
     * scroll-in animation still plays when it enters. */
    blurFade(elementId, options) {
        const el = document.getElementById(elementId);
        if (!el) return;

        const delayMs = (options && options.delayMs) || 0;
        const once = !options || options.once !== false;
        const forceHidden = !!(options && options.forceHidden);

        // Check viewport position synchronously. Out-of-view → hide first so the
        // fade-in animation has somewhere to animate from when the observer fires.
        // forceHidden=true overrides viewport check — always hide first so docs demos
        // and Replay buttons reliably animate even when above the fold.
        const rect = el.getBoundingClientRect();
        const viewportH = window.innerHeight || document.documentElement.clientHeight;
        const isAboveFold = rect.top < viewportH && rect.bottom > 0;
        if (forceHidden || !isAboveFold) {
            el.setAttribute('data-motion-visible', 'false');
        }

        const observer = new IntersectionObserver((entries) => {
            for (const entry of entries) {
                if (entry.isIntersecting) {
                    setTimeout(() => {
                        el.setAttribute('data-motion-visible', 'true');
                    }, delayMs);
                    if (once) {
                        observer.disconnect();
                        motionObservers.delete(elementId);
                    }
                } else if (!once) {
                    el.setAttribute('data-motion-visible', 'false');
                }
            }
        }, { threshold: 0.15 });
        observer.observe(el);
        motionObservers.set(elementId, observer);
    },

    disposeObserver(elementId) {
        const obs = motionObservers.get(elementId);
        if (obs) {
            obs.disconnect();
            motionObservers.delete(elementId);
        }
    },

    /* ---------- AnimatedBeam ----------
     * Magic UI port: SVG path connects two DOM nodes, a gradient "beam"
     * travels along the path via stroke-dashoffset animation.
     *
     * Key difference from previous: coordinates are measured relative to
     * the CONTAINER element (containerId), not the SVG itself — exactly
     * like Magic UI's containerRef pattern. The SVG is sized to the container.
     *
     * If containerId is null/missing, falls back to using the SVG's parent. */
    animatedBeam(svgId, fromId, toId, options) {
        const svg = document.getElementById(svgId);
        if (!svg) return;

        const durationMs = (options && options.durationMs) || 3000;
        const delayMs    = (options && options.delayMs)    || 0;
        const curvature  = (options && options.curvature  !== undefined) ? options.curvature : 0;
        const reverse    = !!(options && options.reverse);
        const containerId = options && options.containerId;

        const trackEl = document.getElementById(svgId + '-track');
        const beamEl  = document.getElementById(svgId + '-beam');
        const gradEl  = document.getElementById(svgId.replace('lumeo-animated-beam-', 'lumeo-beam-grad-'));
        // Find gradient by querying defs inside this SVG
        const gradient = svg.querySelector('linearGradient');
        if (!trackEl || !beamEl) return;

        const getContainer = () => {
            if (containerId) return document.getElementById(containerId);
            return svg.parentElement;
        };

        const calcPath = () => {
            const container = getContainer();
            const fromEl = document.getElementById(fromId);
            const toEl   = document.getElementById(toId);
            if (!container || !fromEl || !toEl) return null;

            const cr  = container.getBoundingClientRect();
            const fr  = fromEl.getBoundingClientRect();
            const tr  = toEl.getBoundingClientRect();

            // Resize SVG to match container exactly
            svg.setAttribute('width',  cr.width);
            svg.setAttribute('height', cr.height);
            svg.setAttribute('viewBox', `0 0 ${cr.width} ${cr.height}`);

            const x1 = fr.left + fr.width  / 2 - cr.left;
            const y1 = fr.top  + fr.height / 2 - cr.top;
            const x2 = tr.left + tr.width  / 2 - cr.left;
            const y2 = tr.top  + tr.height / 2 - cr.top;

            // Quadratic bezier — control point is midX at (y - curvature)
            const mx  = (x1 + x2) / 2;
            const my  = (y1 + y2) / 2 - curvature;

            // Update gradient to span the actual path endpoints
            if (gradient) {
                gradient.setAttribute('x1', x1);
                gradient.setAttribute('y1', y1);
                gradient.setAttribute('x2', x2);
                gradient.setAttribute('y2', y2);
            }

            return `M ${x1},${y1} Q ${mx},${my} ${x2},${y2}`;
        };

        // Inject per-instance keyframes into <head>
        const kfId = `lumeo-beam-kf-${svgId}`;
        const injectKeyframes = (len) => {
            const existing = document.getElementById(kfId);
            if (existing) existing.remove();
            const dashLen = len * 0.3;   // beam head = 30% of path
            const gapLen  = len + dashLen + 10;  // gap large enough to hide rest

            // forward: dashoffset goes from +(len+dashLen) → -(dashLen)
            // reverse: dashoffset goes from -(dashLen) → +(len+dashLen)
            const from = reverse ? `${-(dashLen).toFixed(1)}` : `${(len + dashLen).toFixed(1)}`;
            const to   = reverse ? `${(len + dashLen).toFixed(1)}` : `${-(dashLen).toFixed(1)}`;

            const style = document.createElement('style');
            style.id = kfId;
            style.textContent =
                `@keyframes lumeo-beam-anim-${svgId} {` +
                `from { stroke-dashoffset: ${from}; }` +
                `to   { stroke-dashoffset: ${to}; } }`;
            document.head.appendChild(style);
            return { dashLen, gapLen };
        };

        const applyAnimation = () => {
            const d = calcPath();
            if (!d) return;

            trackEl.setAttribute('d', d);
            beamEl.setAttribute('d', d);

            // Measure path length after setting 'd'
            const rawLen = beamEl.getTotalLength ? beamEl.getTotalLength() : 0;
            const len = rawLen > 1 ? rawLen : 200;

            const { dashLen, gapLen } = injectKeyframes(len);

            // Force reflow so animation restarts cleanly
            beamEl.style.animation = 'none';
            beamEl.style.strokeDasharray  = `${dashLen.toFixed(1)} ${gapLen.toFixed(1)}`;
            beamEl.style.strokeDashoffset = reverse ? `${-(dashLen).toFixed(1)}` : `${(len + dashLen).toFixed(1)}`;
            void beamEl.getBoundingClientRect();
            beamEl.style.animation =
                `lumeo-beam-anim-${svgId} ${durationMs}ms linear ${delayMs}ms infinite`;
        };

        // Initial run: set path without measuring, then measure on next frame
        // (getTotalLength() returns 0 until the path is painted)
        const d0 = calcPath();
        if (d0) { trackEl.setAttribute('d', d0); beamEl.setAttribute('d', d0); }

        // Reduced motion: draw the connecting path statically (track + a quiet
        // beam stroke) but never start the travelling dash animation. We still
        // observe resizes so the static path stays anchored to its endpoints.
        const reduced = prefersReducedMotion();
        const drawStatic = () => {
            const d = calcPath();
            if (!d) return;
            trackEl.setAttribute('d', d);
            beamEl.setAttribute('d', d);
            beamEl.style.animation = 'none';
            beamEl.style.strokeDasharray = 'none';
            beamEl.style.strokeDashoffset = '0';
        };

        if (reduced) {
            requestAnimationFrame(() => { drawStatic(); requestAnimationFrame(drawStatic); });
        } else {
            requestAnimationFrame(() => {
                applyAnimation();
                // Second rAF covers browsers that need two paint cycles
                requestAnimationFrame(applyAnimation);
            });
        }

        // Re-measure when container or nodes resize
        const ro = new ResizeObserver(() => (reduced ? drawStatic() : applyAnimation()));
        const container = getContainer();
        const fromEl2 = document.getElementById(fromId);
        const toEl2   = document.getElementById(toId);
        if (container) ro.observe(container);
        if (fromEl2)   ro.observe(fromEl2);
        if (toEl2)     ro.observe(toEl2);

        motionObservers.set(svgId + '-beam-ro', {
            disconnect: () => {
                ro.disconnect();
                const kfStyle = document.getElementById(kfId);
                if (kfStyle) kfStyle.remove();
            }
        });
    },

    disposeAnimatedBeam(svgId) {
        const ro = motionObservers.get(svgId + '-beam-ro');
        if (ro) { ro.disconnect(); motionObservers.delete(svgId + '-beam-ro'); }
    },

    /* ---------- Dock ----------
     * Magnifies dock children based on a focal point's proximity. Three focal
     * sources are wired so the effect is not mouse-only (the old gap):
     *   - pointermove  → cursor / pen / single-touch drag along the dock
     *   - focusin      → keyboard Tab onto an item magnifies it + neighbours
     *   - pointerleave / focusout → reset
     * prefers-reduced-motion: skip entirely (CSS already drops the per-item
     * transform transition; here we also avoid setting the transform at all so
     * items stay at rest). */
    dock(elementId, options) {
        const el = document.getElementById(elementId);
        if (!el) return;

        const maxScale = (options && options.maxScale) || 1.8;
        const magnifyRadius = (options && options.magnifyRadius) || 100;

        const reset = () => {
            for (const item of el.children) item.style.transform = '';
        };

        // Apply magnification using a single horizontal focal coordinate
        // (clientX). A vertical dock would key off clientY, but the macOS dock
        // metaphor is horizontal and matches the CSS transform-origin.
        const magnifyAt = (focalX) => {
            if (prefersReducedMotion()) { reset(); return; }
            for (const item of el.children) {
                const rect = item.getBoundingClientRect();
                const itemCx = rect.left + rect.width / 2;
                const dist = Math.abs(focalX - itemCx);
                const t = Math.max(0, 1 - dist / magnifyRadius);
                const scale = 1 + (maxScale - 1) * t;
                item.style.transform = `scale(${scale.toFixed(3)})`;
            }
        };

        const onPointerMove = (e) => magnifyAt(e.clientX);
        const onPointerLeave = () => reset();

        // Keyboard: when an item (or something inside it) receives focus, centre
        // the magnification on that item so Tab-navigation mirrors hover.
        const onFocusIn = (e) => {
            const item = [...el.children].find((c) => c === e.target || c.contains(e.target));
            if (!item) return;
            const rect = item.getBoundingClientRect();
            magnifyAt(rect.left + rect.width / 2);
        };
        // Reset only when focus leaves the dock entirely (not when moving
        // between two items inside it).
        const onFocusOut = (e) => {
            if (!e.relatedTarget || !el.contains(e.relatedTarget)) reset();
        };

        el.addEventListener('pointermove', onPointerMove);
        el.addEventListener('pointerleave', onPointerLeave);
        el.addEventListener('focusin', onFocusIn);
        el.addEventListener('focusout', onFocusOut);

        motionObservers.set(elementId + '-dock', { disconnect: () => {
            el.removeEventListener('pointermove', onPointerMove);
            el.removeEventListener('pointerleave', onPointerLeave);
            el.removeEventListener('focusin', onFocusIn);
            el.removeEventListener('focusout', onFocusOut);
        }});
    },

    disposeDock(elementId) {
        const ref = motionObservers.get(elementId + '-dock');
        if (ref) { ref.disconnect(); motionObservers.delete(elementId + '-dock'); }
    },

    /* ---------- SlideToConfirm ----------
     * The whole drag runs here (pointer events, so mouse + touch + pen behave the same);
     * Blazor only hears about the one confirm event. The thumb position lives in JS as
     * a pixel offset along the inline axis (negated under dir="rtl").
     *
     * Release rules: confirm when the thumb is past CONFIRM_AT of its travel, or when it
     * was released moving toward the end faster than FLICK_VELOCITY px/ms (measured over
     * the last ~100 ms) after at least FLICK_MIN of travel. Otherwise it springs back.
     *
     * Blazor owns the lifecycle through root[data-state] = idle | confirming | done. A
     * MutationObserver follows it: leaving "idle" parks the thumb at the end (covers the
     * keyboard path, where no drag happened), returning to "idle" slides it home and
     * re-arms the drag. */
    slideToConfirm(elementId, dotNetRef) {
        const root = document.getElementById(elementId);
        if (!root) return;
        const thumb = root.querySelector('[data-part="thumb"]');
        const fill = root.querySelector('[data-part="fill"]');
        const label = root.querySelector('[data-part="label"]');
        if (!thumb) return;

        motion.disposeSlideToConfirm(elementId);

        const CONFIRM_AT = 0.9, FLICK_VELOCITY = 0.6, FLICK_MIN = 0.2;
        let x = 0, max = 0, locked = false, drag = null;

        const sign = () => getComputedStyle(root).direction === 'rtl' ? -1 : 1;
        const measure = () => {
            const pad = (root.clientHeight - thumb.offsetHeight) / 2;
            max = Math.max(0, root.clientWidth - thumb.offsetWidth - 2 * pad);
            return pad;
        };
        const state = () => root.getAttribute('data-state') || 'idle';
        const render = () => {
            const pad = measure();
            const p = max > 0 ? x / max : 0;
            thumb.style.transform = 'translateX(' + (sign() * x) + 'px)';
            if (fill) fill.style.width = (x + thumb.offsetWidth + pad) + 'px';
            // The prompt only fades while the user is still sliding; the confirming/done
            // texts must stay readable with the thumb parked at the end.
            if (label) label.style.opacity = state() === 'idle' ? String(Math.max(0, 1 - p * 1.5)) : '';
            thumb.setAttribute('data-progress', p.toFixed(3));
        };
        const moveTo = (px) => { measure(); x = Math.min(Math.max(px, 0), max); render(); };

        const onDown = (e) => {
            if (locked || state() !== 'idle' || thumb.disabled || (e.pointerType === 'mouse' && e.button !== 0)) return;
            measure();
            drag = { id: e.pointerId, startX: e.clientX, startPos: x, samples: [{ t: e.timeStamp, x }] };
            root.setAttribute('data-dragging', 'true');
            try { thumb.setPointerCapture(e.pointerId); } catch { }
            e.preventDefault();
        };
        const onMove = (e) => {
            if (!drag || e.pointerId !== drag.id) return;
            x = Math.min(Math.max(drag.startPos + sign() * (e.clientX - drag.startX), 0), max);
            drag.samples.push({ t: e.timeStamp, x });
            if (drag.samples.length > 12) drag.samples.shift();
            render();
        };
        const end = (e, cancelled) => {
            if (!drag || e.pointerId !== drag.id) return;
            const samples = drag.samples;
            drag = null;
            root.removeAttribute('data-dragging');
            try { thumb.releasePointerCapture(e.pointerId); } catch { }
            const progress = max > 0 ? x / max : 0;
            // Velocity over the last ~100 ms before release, in px/ms toward the end. A pointer
            // that rested before letting go has no recent samples and so no velocity.
            let v = 0;
            const recent = samples.filter((smp) => e.timeStamp - smp.t <= 100);
            if (recent.length >= 2) {
                const first = recent[0], last = recent[recent.length - 1];
                const dt = last.t - first.t;
                if (dt > 0 && e.timeStamp - last.t <= 80) v = (last.x - first.x) / dt;
            }
            const flick = v >= FLICK_VELOCITY && progress >= FLICK_MIN;
            if (!cancelled && (progress >= CONFIRM_AT || flick)) {
                locked = true;
                moveTo(max);
                try { dotNetRef.invokeMethodAsync('OnSlideConfirmed').catch(() => { }); } catch { /* circuit gone */ }
            } else {
                moveTo(0);
            }
        };
        const onUp = (e) => end(e, false);
        const onCancel = (e) => end(e, true);

        const sync = () => {
            if (drag) return;
            if (state() === 'idle') { locked = false; moveTo(0); }
            else { locked = true; moveTo(max || Number.MAX_SAFE_INTEGER); }
        };
        const mo = new MutationObserver(sync);
        mo.observe(root, { attributes: true, attributeFilter: ['data-state'] });
        const ro = (typeof ResizeObserver !== 'undefined')
            ? new ResizeObserver(() => { if (!drag) { measure(); moveTo(locked ? max : Math.min(x, max)); } })
            : null;
        if (ro) ro.observe(root);

        thumb.addEventListener('pointerdown', onDown);
        thumb.addEventListener('pointermove', onMove);
        thumb.addEventListener('pointerup', onUp);
        thumb.addEventListener('pointercancel', onCancel);
        thumb.addEventListener('lostpointercapture', onCancel);

        sync();
        motionObservers.set(elementId + '-stc', {
            disconnect() {
                mo.disconnect();
                if (ro) ro.disconnect();
                thumb.removeEventListener('pointerdown', onDown);
                thumb.removeEventListener('pointermove', onMove);
                thumb.removeEventListener('pointerup', onUp);
                thumb.removeEventListener('pointercancel', onCancel);
                thumb.removeEventListener('lostpointercapture', onCancel);
                root.removeAttribute('data-dragging');
            }
        });
    },

    disposeSlideToConfirm(elementId) {
        const ref = motionObservers.get(elementId + '-stc');
        if (ref) { ref.disconnect(); motionObservers.delete(elementId + '-stc'); }
    },

    /* ---------- Confetti ----------
     * Custom canvas-based confetti burst. No third-party deps. */
    confettiInit(elementId) {
        // Nothing to do at init for confetti — canvas is ready in DOM.
        // We just record that it's registered.
        motionObservers.set(elementId + '-confetti', { disconnect: () => {} });
    },

    confettiFire(elementId, options) {
        const triggerEl = document.getElementById(elementId);
        if (!triggerEl) return;

        const canvas = document.getElementById(elementId + '-canvas');
        if (!canvas) return;

        const tickerKey = elementId + '-confetti';

        // prefers-reduced-motion: emit nothing. A confetti burst is purely
        // decorative, so the correct reduced-motion behaviour is a no-op (no
        // instant "flash" of particles either). Clear any leftover pixels and
        // cancel an in-flight loop so a setting change mid-burst settles.
        if (prefersReducedMotion()) {
            const prevId = motionTickers.get(tickerKey);
            if (prevId) cancelAnimationFrame(prevId);
            motionTickers.delete(tickerKey);
            const c = canvas.getContext('2d');
            if (c) c.clearRect(0, 0, canvas.width, canvas.height);
            return;
        }

        // Cancel any in-flight rAF loop for this confetti before starting a
        // fresh one. Repeated Fire() calls otherwise stack parallel loops
        // that each run until their particles fade — each loop costs CPU
        // until then, and the loops keep running even after the component
        // is disposed (only this tracker is consulted by disposeConfetti).
        const prev = motionTickers.get(tickerKey);
        if (prev) cancelAnimationFrame(prev);

        const particleCount = (options && options.particleCount !== undefined) ? options.particleCount : 80;
        const spread = (options && options.spread !== undefined) ? options.spread : 70;
        const colors = (options && options.colors) || ['#ff595e','#ffca3a','#6a4c93','#1982c4','#8ac926'];
        const originX = (options && options.origin && options.origin.x) !== undefined ? options.origin.x : 0.5;
        const originY = (options && options.origin && options.origin.y) !== undefined ? options.origin.y : 0.5;

        // Burst BEYOND the trigger's own box so the confetti reads as a real
        // celebration rather than being clipped to a small button. Use position:FIXED
        // (viewport-relative), not absolute: a fixed element never expands the
        // document's scrollable area, so the oversized burst canvas can paint past the
        // trigger without adding a page scrollbar. pointer-events:none keeps it from
        // swallowing clicks, and it only covers the trigger + a margin (not the whole
        // viewport), so it never acts as a global click-eating overlay.
        const elRect = triggerEl.getBoundingClientRect();
        const margin = 140; // px the burst may travel past each edge of the trigger
        const tw = Math.max(1, Math.round(elRect.width));
        const th = Math.max(1, Math.round(elRect.height));
        const w = tw + margin * 2;
        const h = th + margin * 2;
        canvas.style.position = 'fixed';
        canvas.style.left = (elRect.left - margin) + 'px';
        canvas.style.top = (elRect.top - margin) + 'px';
        canvas.style.transform = 'none';
        canvas.style.width = w + 'px';
        canvas.style.height = h + 'px';
        canvas.style.pointerEvents = 'none';
        canvas.style.zIndex = '9999';
        canvas.width = w;
        canvas.height = h;

        const ctx = canvas.getContext('2d');
        const particles = [];

        // Origin stays trigger-relative (0-1 over the trigger's own box), shifted
        // into the larger canvas by the burst margin so OriginX/OriginY keep their
        // meaning.
        const ox = margin + tw * originX;
        const oy = margin + th * originY;
        const spreadRad = (spread * Math.PI) / 180;

        for (let i = 0; i < particleCount; i++) {
            const angle = -Math.PI / 2 + (Math.random() - 0.5) * spreadRad * 2;
            const speed = 4 + Math.random() * 6;
            particles.push({
                x: ox, y: oy,
                vx: Math.cos(angle) * speed,
                vy: Math.sin(angle) * speed,
                color: colors[Math.floor(Math.random() * colors.length)],
                alpha: 1,
                size: 5 + Math.random() * 5,
                rotation: Math.random() * Math.PI * 2,
                rotationSpeed: (Math.random() - 0.5) * 0.3
            });
        }

        let rafId;
        const animate = () => {
            ctx.clearRect(0, 0, canvas.width, canvas.height);
            let alive = false;
            for (const p of particles) {
                if (p.alpha <= 0) continue;
                alive = true;
                p.x += p.vx;
                p.y += p.vy;
                p.vy += 0.15; // gravity
                p.vx *= 0.99;
                p.alpha -= 0.012;
                p.rotation += p.rotationSpeed;
                ctx.save();
                ctx.globalAlpha = Math.max(0, p.alpha);
                ctx.translate(p.x, p.y);
                ctx.rotate(p.rotation);
                ctx.fillStyle = p.color;
                ctx.fillRect(-p.size / 2, -p.size / 4, p.size, p.size / 2);
                ctx.restore();
            }
            if (alive) {
                rafId = requestAnimationFrame(animate);
                motionTickers.set(tickerKey, rafId);
            } else {
                ctx.clearRect(0, 0, canvas.width, canvas.height);
                motionTickers.delete(tickerKey);
            }
        };
        rafId = requestAnimationFrame(animate);
        motionTickers.set(tickerKey, rafId);
    },

    disposeConfetti(elementId) {
        // Cancel any in-flight burst before tearing down the observer record.
        // Without this, a Confetti.Fire() call that's still mid-animation
        // would keep its rAF loop running after the component dispose, and
        // the loop would only stop when the last particle's alpha drops to 0.
        const tickerKey = elementId + '-confetti';
        const id = motionTickers.get(tickerKey);
        if (id) cancelAnimationFrame(id);
        motionTickers.delete(tickerKey);

        const ref = motionObservers.get(tickerKey);
        if (ref) { ref.disconnect(); motionObservers.delete(tickerKey); }
    },

    /* ---------- SpoilerText ----------
     * Canvas particle cover for an INLINE element. One canvas per instance, sized
     * to the union of the element's line boxes (getClientRects) so a spoiler that
     * wraps over several lines is covered line by line. Particles are drawn in the
     * element's computed text colour. The rAF loop runs only while the cover is
     * hidden, on screen (IntersectionObserver), the tab is visible and the user has
     * no reduced-motion preference. A reveal scatters the particles away from the
     * pointer and fades them, then everything is torn down.
     * Idempotent: the first call wires the element up, later calls act only when
     * `revealed` actually changes. x/y are viewport (client) coordinates or null. */
    spoiler(elementId, revealed, x, y) {
        const el = document.getElementById(elementId);
        if (!el) return;
        let st = motionSpoilers.get(elementId);
        if (!st) {
            const canvas = el.querySelector('canvas.lumeo-spoiler-canvas');
            const ctx = canvas && canvas.getContext ? canvas.getContext('2d') : null;
            if (!ctx) return;
            st = {
                el, canvas, ctx, revealed: null, particles: [], rects: [], union: null,
                color: '', raf: 0, last: 0, frame: 0, onScreen: true, scatter: null,
                io: null, ro: null, mo: null, pending: 0, dpr: 1,
            };
            // Space on a role=button span would scroll the page; Enter is harmless.
            st.onKey = (e) => { if (e.key === ' ' && st.revealed === false && e.target === el) e.preventDefault(); };
            st.onVis = () => spoilerUpdate(st);
            el.addEventListener('keydown', st.onKey);
            document.addEventListener('visibilitychange', st.onVis);
            motionSpoilers.set(elementId, st);
        }
        if (st.revealed === revealed) return;
        const first = st.revealed === null;
        st.revealed = revealed;
        if (!revealed) { spoilerCover(st); return; }
        if (first || prefersReducedMotion()) { spoilerTeardown(st); return; }
        if (!st.particles.length) {
            // Never got a cover (e.g. revealed before the first measure): just reveal.
            spoilerTeardown(st);
            return;
        }
        spoilerScatter(st, x, y);
    },

    disposeSpoiler(elementId) {
        const st = motionSpoilers.get(elementId);
        if (!st) return;
        spoilerTeardown(st);
        st.el.removeEventListener('keydown', st.onKey);
        document.removeEventListener('visibilitychange', st.onVis);
        motionSpoilers.delete(elementId);
    },

    /* ---------- HoldButton ---------- */
    holdButton(element, dotNetRef, options) {
        if (!element) return;
        const existing = holdButtons.get(element);
        if (existing) { existing.update(dotNetRef, options); return; }
        holdButtons.set(element, createHoldButton(element, dotNetRef, options));
    },

    resetHoldButton(element) {
        const c = element && holdButtons.get(element);
        if (c) c.reset();
    },

    disposeHoldButton(element) {
        const c = element && holdButtons.get(element);
        if (!c) return;
        c.dispose();
        holdButtons.delete(element);
        if (holdButtons.size === 0 && holdAnnouncer) {
            holdAnnouncer.remove();
            holdAnnouncer = null;
        }
    },

    /* ---------- MorphPopover ----------
     * FLIP for one continuous surface: Blazor has already rendered the target phase
     * (closed | open | sent), so the surface sits at its final size; we measure the
     * "first" geometry (live trigger box when leaving `closed`, the cached box
     * otherwise, the in-flight box when interrupted), then run one Web Animations
     * tween over width / height / border-radius plus a translate on the label group.
     * Reduced motion degrades to a short opacity fade. No per-frame Blazor renders. */
    morphPopover(rootId, phase) {
        const root = document.getElementById(rootId);
        if (!root) return;
        const surface = root.querySelector('[data-morph-surface]');
        const trigger = root.querySelector('[data-morph-label="trigger"]')?.parentElement;
        if (!surface) return;

        const radiusOf = (el, w, h) => {
            const r = parseFloat(getComputedStyle(el).borderTopLeftRadius) || 0;
            return Math.min(r, w / 2, h / 2);
        };
        const measure = () => {
            const b = surface.getBoundingClientRect();
            return { w: b.width, h: b.height, r: radiusOf(surface, b.width, b.height) };
        };
        const labelRect = (p) => {
            const el = root.querySelector('[data-morph-label="' + (p === 'closed' ? 'trigger' : 'title') + '"]');
            if (!el) return null;
            const b = el.getBoundingClientRect(), o = root.getBoundingClientRect();
            return { el, x: b.left - o.left, y: b.top - o.top };
        };

        const st = morphPopovers.get(rootId);
        // Already tweened to this phase (the observer below beat the Blazor round trip).
        if (st && st.phase === phase) return;
        // Only our own tweens count: the CSS color transition on the surface is also an Animation.
        const ours = (el) => el.getAnimations().filter(a => a.id === 'lumeo-morph');
        const running = ours(surface).length > 0;
        let first = null, firstLabel = null;
        if (st) {
            firstLabel = st.label;
            if (running) first = measure();
            else if (st.phase === 'closed' && trigger) {
                const b = trigger.getBoundingClientRect();
                first = { w: b.width, h: b.height, r: st.rect ? Math.min(st.rect.r, b.height / 2) : 0 };
            } else first = st.rect;
        }
        ours(surface).forEach(a => a.cancel());
        root.querySelectorAll('[data-morph-label]').forEach(el => ours(el).forEach(a => a.cancel()));

        const last = measure();
        const lastLabel = labelRect(phase);
        // The observer starts the tween in the same task as Blazor's DOM patch, before the
        // next paint, so a slow circuit (Blazor Server) never flashes the final size first.
        let observer = st ? st.observer : null;
        if (!observer && typeof MutationObserver === 'function') {
            observer = new MutationObserver(() => {
                const next = root.getAttribute('data-state');
                if (next) motion.morphPopover(rootId, next);
            });
            observer.observe(root, { attributes: true, attributeFilter: ['data-state'] });
        }
        morphPopovers.set(rootId, {
            rect: last,
            label: lastLabel ? { x: lastLabel.x, y: lastLabel.y } : null,
            phase,
            observer
        });
        if (!st || !first || (st.phase === phase && !running)) return;

        const duration = 320, easing = 'cubic-bezier(0.32, 0.72, 0, 1)';
        if (prefersReducedMotion()) {
            surface.animate([{ opacity: 0 }, { opacity: 1 }], { id: 'lumeo-morph', duration: 150, easing: 'ease-out' });
            return;
        }
        surface.animate([
            { width: first.w + 'px', height: first.h + 'px', borderRadius: first.r + 'px' },
            { width: last.w + 'px', height: last.h + 'px', borderRadius: last.r + 'px' }
        ], { id: 'lumeo-morph', duration, easing });

        if (lastLabel && firstLabel) {
            const dx = firstLabel.x - lastLabel.x, dy = firstLabel.y - lastLabel.y;
            if (dx || dy) {
                lastLabel.el.animate([
                    { transform: 'translate(' + dx + 'px,' + dy + 'px)' },
                    { transform: 'translate(0,0)' }
                ], { id: 'lumeo-morph', duration, easing });
            }
        }
    },

    disposeMorphPopover(rootId) {
        const st = morphPopovers.get(rootId);
        if (st && st.observer) st.observer.disconnect();
        morphPopovers.delete(rootId);
        const root = document.getElementById(rootId);
        if (!root) return;
        root.querySelectorAll('[data-morph-surface],[data-morph-label]').forEach(el => el.getAnimations().filter(a => a.id === 'lumeo-morph').forEach(a => a.cancel()));
    },

    /* ===== PhotoStraighten (#604) — begin ===== */
    straightenInit(elementId, dotNetRef, options) { psInit(elementId, dotNetRef, options); },
    straightenSet(elementId, angle, animate) { psSet(elementId, angle, animate); },
    straightenConfigure(elementId, options) { psConfigure(elementId, options); },
    disposeStraighten(elementId) { psDispose(elementId); },
    /* ===== PhotoStraighten (#604) — end ===== */

};

/* ===== LiquidGauge (#608) =====================================================
 * A usage meter filled with liquid. One rAF loop per gauge drives a damped-spring
 * simulation: the fill level springs toward the target, a separate "slosh" spring
 * (an antisymmetric first-mode standing wave) is kicked whenever the target moves
 * and rings out, plus continuous ripples and a few rising bubbles. Everything is
 * drawn on a canvas; the foreground text layer is clipped to the liquid with a
 * polygon so the label stays readable on both sides of the moving surface.
 * The loop only runs while the gauge is on screen, the tab is visible and the
 * user has not asked for reduced motion (then one flat frame is painted).
 * Appended as its own block, do not interleave with other components. */
const liquidGauges = new Map(); // elementId -> state

function liquidReadColors(g) {
    const cs = getComputedStyle(g.el);
    g.liquid = cs.color;
    g.bubble = g.fg ? getComputedStyle(g.fg).color : cs.color;
}

function liquidFrame(g, dt, now) {
    const w = g.w, h = g.h;
    if (w < 2 || h < 2) return;
    const reduced = g.reduced;

    if (reduced) {
        g.fill = g.target; g.vel = 0; g.tilt = 0; g.tiltVel = 0; g.bubbles.length = 0;
    } else {
        // Level spring (slightly underdamped: a small overshoot reads as liquid).
        const a = 70 * (g.target - g.fill) - 10 * g.vel;
        g.vel += a * dt; g.fill += g.vel * dt;
        // Slosh spring, lightly damped so it rings several times.
        const ta = -38 * g.tilt - 2.1 * g.tiltVel;
        g.tiltVel += ta * dt; g.tilt += g.tiltVel * dt;
        g.phase += dt;
    }
    const fill = Math.min(1, Math.max(0, g.fill));
    const edge = Math.min(1, fill * 7, (1 - fill) * 7); // calm the ripples near empty/full
    const energy = reduced ? 0 : Math.min(1, Math.abs(g.tiltVel) * 0.5 + Math.abs(g.vel) * 0.8);
    const rippleAmp = reduced ? 0 : h * (0.012 + 0.03 * energy) * edge;
    const slosh = Math.max(-0.2, Math.min(0.2, g.tilt)) * h * edge;
    const base = h * (1 - fill);

    const surface = (x, shift) => {
        const u = x / w;
        let y = base + slosh * (u * 2 - 1);
        if (!reduced) {
            y += rippleAmp * Math.sin(u * Math.PI * 2 * 1.3 + g.phase * 2.1 + shift)
               + rippleAmp * 0.45 * Math.sin(u * Math.PI * 2 * 2.7 - g.phase * 3.2 + shift * 1.7);
        }
        return Math.min(h, Math.max(0, y));
    };

    const ctx = g.ctx;
    ctx.setTransform(g.dpr, 0, 0, g.dpr, 0, 0);
    ctx.clearRect(0, 0, w, h);
    if (fill > 0.001) {
        const steps = Math.max(12, Math.min(48, Math.round(w / 8)));
        const trace = (shift) => {
            ctx.beginPath();
            ctx.moveTo(0, h);
            for (let i = 0; i <= steps; i++) { const x = (i / steps) * w; ctx.lineTo(x, surface(x, shift)); }
            ctx.lineTo(w, h);
            ctx.closePath();
        };
        ctx.fillStyle = g.liquid;
        if (!reduced) { ctx.globalAlpha = 0.4; trace(1.9); ctx.fill(); }
        ctx.globalAlpha = reduced ? 0.9 : 0.85; trace(0); ctx.fill();

        // Bubbles rise inside the liquid and pop at the surface.
        if (!reduced) {
            if (g.bubbles.length < 7 && fill > 0.1 && now - g.lastBubble > 650 + Math.random() * 900) {
                g.lastBubble = now;
                g.bubbles.push({ x: w * (0.12 + Math.random() * 0.76), y: h - 2, r: 1.5 + Math.random() * 2.5 * g.scale,
                                 v: 14 + Math.random() * 26, ph: Math.random() * 6.28 });
            }
            ctx.fillStyle = g.bubble;
            ctx.globalAlpha = 0.4;
            for (let i = g.bubbles.length - 1; i >= 0; i--) {
                const b = g.bubbles[i];
                b.y -= b.v * dt; b.x += Math.sin(g.phase * 2 + b.ph) * 6 * dt;
                if (b.y < surface(b.x, 0) + b.r) { g.bubbles.splice(i, 1); continue; }
                ctx.beginPath(); ctx.arc(b.x, b.y, b.r, 0, 6.2832); ctx.fill();
            }
        }
        ctx.globalAlpha = 1;
    }

    if (g.fg) {
        // Clip the light text layer to the front wave so it shows only over the liquid.
        let poly = 'polygon(0px ' + h.toFixed(1) + 'px';
        const steps = 24;
        for (let i = 0; i <= steps; i++) { const x = (i / steps) * w; poly += ',' + x.toFixed(1) + 'px ' + surface(x, 0).toFixed(1) + 'px'; }
        poly += ',' + w.toFixed(1) + 'px ' + h.toFixed(1) + 'px)';
        if (fill <= 0.001) poly = 'polygon(0 0,0 0,0 0)';
        if (poly !== g.lastClip) { g.fg.style.clipPath = poly; g.lastClip = poly; }
    }
}

function liquidStart(g) {
    if (g.raf || g.reduced || !g.onScreen || document.hidden) return;
    g.last = 0;
    const loop = (now) => {
        g.raf = 0;
        if (!liquidGauges.has(g.id) || g.reduced || !g.onScreen || document.hidden) return;
        const dt = g.last ? Math.min(0.05, (now - g.last) / 1000) : 0.016;
        g.last = now;
        if (now - g.colorAt > 1500) { liquidReadColors(g); g.colorAt = now; }
        liquidFrame(g, dt, now);
        g.raf = requestAnimationFrame(loop);
    };
    g.raf = requestAnimationFrame(loop);
}

function liquidStop(g) { if (g.raf) { cancelAnimationFrame(g.raf); g.raf = 0; } }

function liquidPaintOnce(g) {
    liquidReadColors(g);
    liquidFrame(g, 0.016, performance.now());
}

function liquidResize(g) {
    const w = g.el.clientWidth, h = g.el.clientHeight;
    const dpr = Math.min(2, window.devicePixelRatio || 1);
    g.w = w; g.h = h; g.dpr = dpr;
    g.scale = Math.max(0.6, Math.min(2, Math.min(w, h) / 160));
    g.canvas.width = Math.max(1, Math.round(w * dpr));
    g.canvas.height = Math.max(1, Math.round(h * dpr));
    g.lastClip = null;
    liquidPaintOnce(g);
}

function liquidApply(g, o) {
    const next = Math.min(1, Math.max(0, (Number(o.value) || 0) / 100));
    g.readOnly = !!o.readOnly;
    if (g.dragging) return; // the pointer owns the level while dragging; a late echo must not bounce it back
    if (g.initialised && Math.abs(next - g.target) > 1e-6 && !g.reduced) {
        // Kick the slosh: rising liquid swings one way, draining the other.
        g.tiltVel += Math.max(-0.5, Math.min(0.5, next - g.target)) * 1.5;
    }
    g.target = next;
    if (!g.initialised) { g.fill = next; g.initialised = true; }
    liquidReadColors(g);
    if (g.reduced || !g.raf) liquidPaintOnce(g);
    liquidStart(g);
}

Object.assign(motion, {
    liquidGauge(elementId, dotNetRef, options) {
        const el = document.getElementById(elementId);
        if (!el) return;
        motion.disposeLiquidGauge(elementId);
        const canvas = el.querySelector('[data-slot="liquid-gauge-canvas"]');
        if (!canvas) return;
        const g = {
            id: elementId, el, canvas, ctx: canvas.getContext('2d'),
            fg: el.querySelector('[data-slot="liquid-gauge-fg"]'), ref: dotNetRef,
            w: 0, h: 0, dpr: 1, scale: 1, fill: 0, vel: 0, target: 0, tilt: 0, tiltVel: 0, phase: 0,
            bubbles: [], lastBubble: 0, raf: 0, last: 0, colorAt: 0, onScreen: true, reduced: prefersReducedMotion(),
            dragging: false, initialised: false, readOnly: false, lastClip: null,
            liquid: '#000', bubble: '#fff', sent: -1, inflight: false, pending: null, cleanups: [],
        };
        liquidGauges.set(elementId, g);
        const on = (t, ev, fn, opt) => { t.addEventListener(ev, fn, opt); g.cleanups.push(() => t.removeEventListener(ev, fn, opt)); };

        const ro = new ResizeObserver(() => liquidResize(g));
        ro.observe(el); g.cleanups.push(() => ro.disconnect());
        const io = new IntersectionObserver((es) => {
            g.onScreen = es[es.length - 1].isIntersecting;
            if (g.onScreen) liquidStart(g); else liquidStop(g);
        });
        io.observe(el); g.cleanups.push(() => io.disconnect());
        on(document, 'visibilitychange', () => { if (document.hidden) liquidStop(g); else liquidStart(g); });
        if (typeof window.matchMedia === 'function') {
            const mq = window.matchMedia('(prefers-reduced-motion: reduce)');
            on(mq, 'change', () => { g.reduced = mq.matches; liquidStop(g); liquidPaintOnce(g); liquidStart(g); });
        }
        // Theme switches (class / style / data-theme on html or body) re-read the computed colours.
        const mo = new MutationObserver(() => { liquidReadColors(g); if (!g.raf) liquidPaintOnce(g); });
        mo.observe(document.documentElement, { attributes: true, attributeFilter: ['class', 'style', 'data-theme'] });
        if (document.body) mo.observe(document.body, { attributes: true, attributeFilter: ['class', 'style', 'data-theme'] });
        g.cleanups.push(() => mo.disconnect());

        // Drag: vertical position maps straight to the fill. The pointer drives the simulation locally;
        // the .NET side is told with latest-wins coalescing so a slow circuit never queues a backlog.
        const send = (value) => {
            if (!g.ref) return;
            if (g.inflight) { g.pending = value; return; }
            if (value === g.sent) return;
            g.sent = value; g.inflight = true;
            g.ref.invokeMethodAsync('OnGaugePointer', value)
                .catch(() => {})
                .finally(() => { g.inflight = false; if (g.pending !== null) { const p = g.pending; g.pending = null; send(p); } });
        };
        const fromPointer = (e) => {
            const r = g.el.getBoundingClientRect();
            const f = 1 - (e.clientY - r.top) / Math.max(1, r.height);
            return Math.round(Math.min(1, Math.max(0, f)) * 100);
        };
        const move = (e) => {
            if (!g.dragging) return;
            const v = fromPointer(e);
            if (Math.abs(v / 100 - g.target) > 1e-6) {
                if (!g.reduced) g.tiltVel += Math.max(-0.5, Math.min(0.5, v / 100 - g.target)) * 1.5;
                g.target = v / 100;
                if (g.reduced || !g.raf) liquidPaintOnce(g);
                send(v);
            }
        };
        const up = (e) => {
            if (!g.dragging) return;
            const v = fromPointer(e);
            g.dragging = false;
            try { g.el.releasePointerCapture(e.pointerId); } catch (_) {}
            if (e.type === 'pointerup') { g.target = v / 100; send(v); }
        };
        on(el, 'pointerdown', (e) => {
            if (g.readOnly || (e.pointerType === 'mouse' && e.button !== 0)) return;
            g.dragging = true; g.sent = -1;
            try { el.setPointerCapture(e.pointerId); } catch (_) {}
            el.focus({ preventScroll: true });
            move(e);
        });
        on(el, 'pointermove', move);
        on(el, 'pointerup', up);
        on(el, 'pointercancel', up);

        liquidResize(g);
        liquidApply(g, options || {});
    },

    liquidGaugeUpdate(elementId, options) {
        const g = liquidGauges.get(elementId);
        if (g) liquidApply(g, options || {});
    },

    disposeLiquidGauge(elementId) {
        const g = liquidGauges.get(elementId);
        if (!g) return;
        liquidStop(g);
        for (const c of g.cleanups) { try { c(); } catch (_) {} }
        g.ref = null;
        liquidGauges.delete(elementId);
    },
});
/* ===== end LiquidGauge (#608) ===== */

/* ======================================================================== *
 * MarkingMenu (#607) — radial (pie) menu: press-and-hold, expert flick,    *
 * right-click and keyboard (Shift+F10 / ContextMenu).                      *
 * Gesture + sector geometry live here; Blazor only hears open/select.      *
 * Sector i is centred at i * 360/n degrees, clockwise from 12 o'clock.     *
 * ======================================================================== */
const markingMenus = new Map(); // elementId -> { dispose }

motion.markingMenu = function (elementId, dotNetRef, options) {
    const el = document.getElementById(elementId);
    if (!el) return;
    const prev = markingMenus.get(elementId);
    if (prev) prev.dispose();

    const ring = el.querySelector('[data-slot="marking-menu-ring"]');
    const trail = el.querySelector('[data-slot="marking-menu-trail"]');
    if (!ring) return;

    const holdDelay = (options && options.holdDelay) || 250;
    const outer = (options && options.outerRadius) || 136;
    // Radius of the whole ring including the outer submenu band (== outer when no item has children).
    const reach = (options && options.reachRadius) || outer;
    const dead = (options && options.deadRadius) || 34;
    // On a small screen the ring is scaled down to fit; distances to its centre are divided by this before comparing radii.
    let fit = 1;
    const flickDistance = (options && options.flickDistance) || 48;
    const tolerance = (options && options.moveTolerance) || 6;
    const ARM = 4;      // px of travel before the highlight follows the pointer
    const MARGIN = 8;   // keep the ring this far inside the viewport

    // state: 'idle' | 'pending' | 'flick' | 'open'; mode (when open): 'hold' | 'sticky' | 'key'
    let state = 'idle';
    let mode = null;
    let pointerId = null;
    let origin = { x: 0, y: 0 };
    let centre = { x: 0, y: 0 };
    let armed = false;
    let active = -1;
    let subParent = -1;   // root sector whose submenu ring is shown (-1 = none)
    let subActive = -1;   // highlighted child of subParent
    let inSub = false;    // keyboard focus is inside the submenu (Enter descended)
    let timer = 0;
    let ghostTimer = 0;
    let savedUserSelect = '';

    const items = () => Array.from(ring.querySelectorAll('[data-mm-item]'));
    const subItems = (p) => Array.from(ring.querySelectorAll('[data-mm-sub-item][data-mm-parent="' + p + '"]'));
    const hasKids = (i) => { const it = items()[i]; return !!it && it.dataset.hasChildren === 'true'; };
    const isSubDisabled = (p, j) => { const it = subItems(p)[j]; return !it || it.dataset.disabled === 'true'; };
    const count = () => items().length;
    const isDisabled = (i) => { const it = items()[i]; return !it || it.dataset.disabled === 'true'; };
    const notify = (method, ...args) => {
        try { dotNetRef.invokeMethodAsync(method, ...args).catch(() => { /* circuit gone */ }); } catch { /* disposed ref */ }
    };

    function sectorAt(dx, dy, total) {
        const n = total === undefined ? count() : total;
        if (n === 0) return -1;
        let ang = Math.atan2(dx, -dy) * 180 / Math.PI;   // 0 = up, clockwise
        if (ang < 0) ang += 360;
        const step = 360 / n;
        return Math.floor((ang + step / 2) / step) % n;
    }

    function setActive(idx) {
        if (idx === active) return;
        active = idx;
        ring.querySelectorAll('[data-mm-index]').forEach((node) => {
            if (Number(node.dataset.mmIndex) === idx) node.setAttribute('data-active', 'true');
            else node.removeAttribute('data-active');
        });
        showSub(idx >= 0 && hasKids(idx) ? idx : -1);
        syncDescendant();
    }

    function syncDescendant() {
        let node = null;
        if (subParent >= 0 && subActive >= 0) node = subItems(subParent)[subActive];
        else if (active >= 0) node = items()[active];
        if (node) el.setAttribute('aria-activedescendant', node.id);
        else el.removeAttribute('aria-activedescendant');
    }

    // Show (or hide, p = -1) the outer submenu ring that belongs to root sector p.
    function showSub(p) {
        if (p === subParent) return;
        subParent = p;
        inSub = false;
        ring.querySelectorAll('[data-mm-sub-group]').forEach((g) => {
            if (Number(g.dataset.mmParent) === p) g.setAttribute('data-open', 'true');
            else g.removeAttribute('data-open');
        });
        items().forEach((it, i) => {
            if (it.dataset.hasChildren === 'true') it.setAttribute('aria-expanded', i === p ? 'true' : 'false');
        });
        subActive = -1;
        markSub();
    }

    function markSub() {
        ring.querySelectorAll('[data-mm-sub-index]').forEach((node) => {
            const on = subParent >= 0 && Number(node.dataset.mmParent) === subParent
                && Number(node.dataset.mmSubIndex) === subActive;
            if (on) node.setAttribute('data-active', 'true'); else node.removeAttribute('data-active');
        });
    }

    function setSubActive(j) {
        if (j === subActive) return;
        subActive = j;
        markSub();
        syncDescendant();
    }

    function clampCentre(x, y) {
        const vw = document.documentElement.clientWidth || window.innerWidth;
        const vh = document.documentElement.clientHeight || window.innerHeight;
        const r = reach * fit + MARGIN;
        const cx = vw <= 2 * r ? vw / 2 : Math.min(Math.max(x, r), vw - r);
        const cy = vh <= 2 * r ? vh / 2 : Math.min(Math.max(y, r), vh - r);
        return { x: cx, y: cy };
    }

    function measureFit() {
        const vw = document.documentElement.clientWidth || window.innerWidth;
        const vh = document.documentElement.clientHeight || window.innerHeight;
        fit = Math.min(1, Math.max(0.5, (Math.min(vw, vh) - 2 * MARGIN) / (2 * reach)));
        if (fit < 1) ring.style.setProperty('--lumeo-marking-menu-fit', fit.toFixed(4));
        else ring.style.removeProperty('--lumeo-marking-menu-fit');
    }

    function placeRing(x, y, stateName) {
        measureFit();
        centre = clampCentre(x, y);
        ring.style.left = (centre.x - reach) + 'px';
        ring.style.top = (centre.y - reach) + 'px';
        ring.dataset.state = stateName;
    }

    function hideTrail() {
        if (trail) { trail.removeAttribute('data-visible'); trail.removeAttribute('data-ready'); }
    }

    function showTrail(x0, y0, x1, y1, ready) {
        if (!trail) return;
        const dx = x1 - x0, dy = y1 - y0;
        trail.style.left = x0 + 'px';
        trail.style.top = y0 + 'px';
        trail.style.width = Math.hypot(dx, dy) + 'px';
        trail.style.transform = 'rotate(' + Math.atan2(dy, dx) + 'rad)';
        trail.setAttribute('data-visible', 'true');
        if (ready) trail.setAttribute('data-ready', 'true'); else trail.removeAttribute('data-ready');
    }

    // Swallow the click that follows the pointerup of a hold/flick gesture so the surface's own
    // children don't also fire.
    function suppressNextClick() {
        const h = (ev) => { ev.stopPropagation(); ev.preventDefault(); };
        el.addEventListener('click', h, true);
        setTimeout(() => el.removeEventListener('click', h, true), 60);
    }

    function endSessionListeners() {
        window.removeEventListener('pointermove', onMove);
        window.removeEventListener('pointermove', onStickyMove);
        window.removeEventListener('pointerup', onUp);
        window.removeEventListener('pointercancel', onCancel);
        window.removeEventListener('keydown', onWindowKey, true);
        window.removeEventListener('pointerdown', onWindowDown, true);
        window.removeEventListener('blur', onBlur);
    }

    function closeMenu(silent) {
        const wasOpen = state === 'open';
        clearTimeout(timer);
        timer = 0;
        clearTimeout(ghostTimer);
        hideTrail();
        endSessionListeners();
        if (state !== 'idle') {
            el.style.userSelect = savedUserSelect;
            el.style.webkitUserSelect = savedUserSelect;
        }
        pointerId = null;
        setActive(-1);
        inSub = false;
        delete ring.dataset.state;
        el.setAttribute('aria-expanded', 'false');
        state = 'idle';
        mode = null;
        armed = false;
        if (wasOpen && !silent) notify('OnMenuOpenChanged', false);
    }

    function select(idx) {
        const ok = idx >= 0 && !isDisabled(idx);
        closeMenu(false);
        if (ok) notify('OnItemSelected', idx);
    }

    function selectSub(p, j) {
        const ok = p >= 0 && j >= 0 && !isSubDisabled(p, j);
        closeMenu(false);
        if (ok) notify('OnSubItemSelected', p, j);
    }

    // Finish what the pointer/keyboard currently points at. A sector that only opens a submenu is not
    // itself selectable: releasing on it just dismisses the menu.
    function finish() {
        if (subActive >= 0) selectSub(subParent, subActive);
        else if (active >= 0 && hasKids(active)) closeMenu(false);
        else select(active);
    }

    function ghost(idx, x, y, sub) {
        // Brief confirmation of a blind flick: show the ring with the chosen sector lit, then fade away.
        placeRing(x, y, 'ghost');
        setActive(idx);
        if (sub !== undefined && sub >= 0) setSubActive(sub);
        clearTimeout(ghostTimer);
        ghostTimer = setTimeout(() => {
            delete ring.dataset.state;
            setActive(-1);
        }, prefersReducedMotion() ? 120 : 260);
    }

    function openMenu(x, y, openMode) {
        if (count() === 0) return;
        clearTimeout(ghostTimer);
        if (state === 'idle') {
            savedUserSelect = el.style.userSelect;
            el.style.userSelect = 'none';
            el.style.webkitUserSelect = 'none';
        }
        state = 'open';
        mode = openMode;
        origin = { x, y };
        armed = openMode === 'key';
        placeRing(x, y, 'open');
        setActive(-1);
        el.setAttribute('aria-expanded', 'true');
        notify('OnMenuOpenChanged', true);
        window.addEventListener('keydown', onWindowKey, true);
        window.addEventListener('blur', onBlur);
        if (openMode !== 'hold') window.addEventListener('pointerdown', onWindowDown, true);
        if (openMode === 'sticky') window.addEventListener('pointermove', onStickyMove);
    }

    function track(x, y) {
        const dx = x - centre.x, dy = y - centre.y;
        if (!armed) {
            if (Math.hypot(x - origin.x, y - origin.y) < ARM) return;
            armed = true;
        }
        const dist = Math.hypot(dx, dy) / fit;
        if (dist < dead) { setActive(-1); return; }
        if (dist > outer && subParent >= 0) {
            // Out in the submenu band: pick the child by angle; the parent sector stays highlighted.
            const j = sectorAt(dx, dy, subItems(subParent).length);
            setSubActive(isSubDisabled(subParent, j) ? -1 : j);
            return;
        }
        const idx = sectorAt(dx, dy);
        setSubActive(-1);   // back inside the root ring: a child touched on the way no longer counts
        setActive(isDisabled(idx) ? -1 : idx);
    }

    // ---- pointer ----------------------------------------------------------
    function onDown(e) {
        if (state !== 'idle' || !e.isPrimary || e.button !== 0 || count() === 0) return;
        state = 'pending';
        pointerId = e.pointerId;
        origin = { x: e.clientX, y: e.clientY };
        savedUserSelect = el.style.userSelect;
        el.style.userSelect = 'none';
        el.style.webkitUserSelect = 'none';
        window.addEventListener('pointermove', onMove);
        window.addEventListener('pointerup', onUp);
        window.addEventListener('pointercancel', onCancel);
        timer = setTimeout(() => {
            if (state !== 'pending') return;
            openMenu(origin.x, origin.y, 'hold');
        }, holdDelay);
    }

    function onMove(e) {
        if (e.pointerId !== pointerId) return;
        if (state === 'pending') {
            if (Math.hypot(e.clientX - origin.x, e.clientY - origin.y) <= tolerance) return;
            clearTimeout(timer);
            state = 'flick';
        }
        if (state === 'flick') {
            const d = Math.hypot(e.clientX - origin.x, e.clientY - origin.y);
            showTrail(origin.x, origin.y, e.clientX, e.clientY, d >= flickDistance);
        } else if (state === 'open' && mode === 'hold') {
            track(e.clientX, e.clientY);
        }
    }

    function onStickyMove(e) {
        if (state === 'open' && mode === 'sticky') track(e.clientX, e.clientY);
    }

    function onUp(e) {
        if (e.pointerId !== pointerId) return;
        if (state === 'pending') { closeMenu(true); return; }       // plain click: let it through
        if (state === 'flick') {
            const dx = e.clientX - origin.x, dy = e.clientY - origin.y;
            const dist = Math.hypot(dx, dy);
            const idx = dist >= flickDistance ? sectorAt(dx, dy) : -1;
            const ok = idx >= 0 && !isDisabled(idx);
            const ox = origin.x, oy = origin.y;
            suppressNextClick();
            if (ok && hasKids(idx)) {
                if (dist > outer) {
                    // Flicked clean through to the submenu band: choose the child by angle.
                    const j = sectorAt(dx, dy, subItems(idx).length);
                    closeMenu(true);
                    if (!isSubDisabled(idx, j)) {
                        ghost(idx, ox, oy, j);
                        notify('OnSubItemSelected', idx, j);
                    }
                } else {
                    // Stopped on a sector that only opens a submenu: keep the ring open to choose from.
                    closeMenu(true);
                    openMenu(ox, oy, 'sticky');
                    armed = true;
                    setActive(idx);
                }
                return;
            }
            closeMenu(true);
            if (ok) {
                ghost(idx, ox, oy);
                notify('OnItemSelected', idx);
            }
            return;
        }
        if (state === 'open' && mode === 'hold') {
            suppressNextClick();
            if (armed) finish(); else select(-1);
        }
    }

    function onCancel(e) {
        if (e.pointerId !== pointerId) return;
        closeMenu(false);
    }

    function onBlur() { if (state === 'open') closeMenu(false); }

    // A press while the ring is open in sticky/key mode: choose the sector under it, or dismiss.
    function onWindowDown(e) {
        if (state !== 'open' || mode === 'hold') return;
        e.preventDefault();
        e.stopPropagation();
        const dx = e.clientX - centre.x, dy = e.clientY - centre.y;
        const d = Math.hypot(dx, dy) / fit;
        if (e.button === 0 && d > outer && d <= reach && subParent >= 0) {
            const j = sectorAt(dx, dy, subItems(subParent).length);
            if (!isSubDisabled(subParent, j)) { selectSub(subParent, j); return; }
        } else if (e.button === 0 && d >= dead && d <= outer) {
            const idx = sectorAt(dx, dy);
            if (!isDisabled(idx)) {
                if (hasKids(idx)) { armed = true; setActive(idx); return; }   // open its submenu, stay open
                select(idx);
                return;
            }
        }
        closeMenu(false);
    }

    function onContextMenu(e) {
        if (count() === 0) return;
        e.preventDefault();
        if (state === 'open') return;
        // Keyboard-triggered contextmenu events carry no coordinates (0,0): centre on the surface instead.
        if (e.clientX === 0 && e.clientY === 0 && e.button === 0) { openAtSurface(); return; }
        closeMenu(true);
        openMenu(e.clientX, e.clientY, 'sticky');
    }

    // ---- keyboard ---------------------------------------------------------
    function openAtSurface() {
        closeMenu(true);
        const r = el.getBoundingClientRect();
        openMenu(r.left + r.width / 2, r.top + r.height / 2, 'key');
    }

    function step(dir) {
        const n = count();
        let i = active;
        for (let k = 0; k < n; k++) {
            i = i < 0 ? (dir > 0 ? 0 : n - 1) : (i + dir + n) % n;
            if (!isDisabled(i)) { setActive(i); return; }
        }
    }

    function stepSub(dir) {
        const n = subItems(subParent).length;
        let j = subActive;
        for (let k = 0; k < n; k++) {
            j = j < 0 ? (dir > 0 ? 0 : n - 1) : (j + dir + n) % n;
            if (!isSubDisabled(subParent, j)) { setSubActive(j); return; }
        }
    }

    function edgeSub(last) {
        const n = subItems(subParent).length;
        for (let k = 0; k < n; k++) {
            const j = last ? n - 1 - k : k;
            if (!isSubDisabled(subParent, j)) { setSubActive(j); return; }
        }
    }

    // Leave the submenu (keyboard): the parent stays highlighted, focus returns to the root ring.
    function leaveSub() {
        inSub = false;
        setSubActive(-1);
    }

    function edge(last) {
        const n = count();
        for (let k = 0; k < n; k++) {
            const i = last ? n - 1 - k : k;
            if (!isDisabled(i)) { setActive(i); return; }
        }
    }

    function onKey(e) {
        if (state !== 'idle') return;
        if ((e.key === 'F10' && e.shiftKey) || e.key === 'ContextMenu') {
            if (count() === 0) return;
            e.preventDefault();
            openAtSurface();
        }
    }

    function onWindowKey(e) {
        if (state !== 'open') return;
        const nav = mode !== 'hold';
        switch (e.key) {
            case 'Escape':
                e.preventDefault(); e.stopPropagation();
                if (inSub) leaveSub(); else closeMenu(false);
                break;
            case 'Backspace':
                if (nav && inSub) { e.preventDefault(); e.stopPropagation(); leaveSub(); }
                break;
            case 'Tab': closeMenu(false); break;
            case 'ArrowRight': case 'ArrowDown': if (nav) { e.preventDefault(); armed = true; if (inSub) stepSub(1); else step(1); } break;
            case 'ArrowLeft': case 'ArrowUp': if (nav) { e.preventDefault(); armed = true; if (inSub) stepSub(-1); else step(-1); } break;
            case 'Home': if (nav) { e.preventDefault(); armed = true; if (inSub) edgeSub(false); else edge(false); } break;
            case 'End': if (nav) { e.preventDefault(); armed = true; if (inSub) edgeSub(true); else edge(true); } break;
            case 'Enter': case ' ':
                if (!nav) break;
                e.preventDefault(); e.stopPropagation();
                if (inSub) { if (subActive >= 0) selectSub(subParent, subActive); }
                else if (active >= 0 && hasKids(active)) {
                    // Entering a sector with children descends into its submenu.
                    inSub = true;
                    edgeSub(false);
                    if (subActive < 0) inSub = false;
                }
                else select(active);
                break;
        }
    }

    el.addEventListener('pointerdown', onDown);
    el.addEventListener('contextmenu', onContextMenu);
    el.addEventListener('keydown', onKey);

    markingMenus.set(elementId, {
        dispose() {
            el.removeEventListener('pointerdown', onDown);
            el.removeEventListener('contextmenu', onContextMenu);
            el.removeEventListener('keydown', onKey);
            closeMenu(true);
        }
    });
};

motion.disposeMarkingMenu = function (elementId) {
    const ref = markingMenus.get(elementId);
    if (ref) { ref.dispose(); markingMenus.delete(elementId); }
};

/* ===================================================== *
 * PageFlip (#609) -- drag / tap / keyboard page turning *
 * ----------------------------------------------------- *
 * The Blazor side renders the leaves; this block owns   *
 * every gesture, the per-frame transforms and the fold  *
 * shading. Blazor only hears about the SETTLED state    *
 * (OnSettled) and about the single/spread layout flip   *
 * (OnLayoutChange). No Blazor render happens per frame. *
 * ===================================================== */
const pageFlips = new Map(); // elementId -> { dispose() }

const pfClamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const pfEaseOut = (t) => 1 - Math.pow(1 - t, 3);
const pfEaseInOut = (t) => (t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2);

/* Turn angle (degrees, 0..180) for completion u in 0..1. A pure corner-follow (acos) has an infinite
 * slope at u=0, so it is blended 50/50 with a linear sweep for a calmer pick-up. */
function pfAngle(u) {
    const follow = Math.acos(1 - 2 * u) * 180 / Math.PI;
    return 0.5 * follow + 0.5 * 180 * u;
}

const pfInteractive = 'a[href],button,input,select,textarea,summary,label,[contenteditable="true"],[role="button"],[data-pageflip-ignore]';

motion.pageFlip = function (elementId, dotNetRef) {
    const el = document.getElementById(elementId);
    if (!el) return;
    motion.disposePageFlip(elementId);

    const shift = el.querySelector('.lumeo-pageflip-shift');
    const book = el.querySelector('.lumeo-pageflip-book');
    const cast = el.querySelector('.lumeo-pageflip-cast');
    if (!shift || !book || !cast) return;

    let anim = null;           // running turn animation: { finish() }
    let drag = null;           // pointer gesture in progress
    let suppressClick = false;
    let disposed = false;
    let fadeAnim = null;

    const num = (v) => parseInt(v || '0', 10) || 0;
    const rtl = () => getComputedStyle(el).direction === 'rtl';
    const single = () => el.dataset.single === 'true';
    const turned = () => num(el.dataset.turned);
    const maxTurned = () => num(el.dataset.max);
    const leafCount = () => num(el.dataset.leaves);
    const leafAt = (i) => book.querySelector(':scope > .lumeo-pageflip-leaf[data-leaf="' + i + '"]');

    const notify = (name, arg) => {
        if (disposed) return Promise.resolve();
        return dotNetRef.invokeMethodAsync(name, arg).catch(() => { });
    };

    /* ---- shift: keeps a lone cover / lone last page centred in the box ---- */
    function shiftPct(f, isRtl) {
        if (single()) return 0;
        let p = -25 * pfClamp(1 - f, 0, 1);
        if (el.dataset.even === 'true') p += 25 * pfClamp(f - (maxTurned() - 1), 0, 1);
        return isRtl ? -p : p;
    }

    function edgeFor(t) {
        if (single()) return 'mid';
        if (t === 0) return 'start';
        if (el.dataset.even === 'true' && t >= maxTurned()) return 'end';
        return 'mid';
    }

    /* ---- one frame: the turning leaf is `u` of the way through its turn ---- */
    function renderTurn(t, u) {
        const isRtl = rtl();
        const theta = t.fwd ? pfAngle(u) : 180 - pfAngle(u);
        const rad = theta * Math.PI / 180;
        const sin = Math.sin(rad);
        t.leaf.style.transform = 'rotateY(' + ((isRtl ? 1 : -1) * theta) + 'deg)';
        t.leaf.style.setProperty('--pf-a', sin.toFixed(3));

        const f = t.fwd ? t.from + u : t.from - u;
        shift.style.transform = 'translateX(' + shiftPct(f, isRtl).toFixed(2) + '%)';

        // Shadow cast by the lifted flap onto the page beneath it.
        const bw = book.getBoundingClientRect().width;
        const isSingle = single();
        const pageW = isSingle ? bw : bw / 2;
        const cos = Math.cos(rad);
        const reach = pageW * Math.abs(cos) + pageW * 0.14 * sin;
        let left, dir;
        if (isSingle) {
            // the flap pivots on the page's own inline-start edge and only shades while it is over the page
            if (cos <= 0) { cast.style.opacity = '0'; return; }
            left = 0; dir = 'to right';
        } else if (cos >= 0) {
            left = bw / 2; dir = 'to right';
        } else {
            left = bw / 2 - reach; dir = 'to left';
        }
        const width = Math.min(reach, pageW);
        if (isRtl) { left = bw - left - width; dir = dir === 'to right' ? 'to left' : 'to right'; }
        cast.style.left = left.toFixed(1) + 'px';
        cast.style.width = width.toFixed(1) + 'px';
        cast.style.setProperty('--pf-cast-dir', dir);
        cast.style.opacity = (sin * 0.9).toFixed(3);
    }

    function clearTurnStyles(t) {
        if (t && t.leaf) {
            t.leaf.style.removeProperty('transform');
            t.leaf.style.removeProperty('--pf-a');
            delete t.leaf.dataset.turning;
        }
        shift.style.removeProperty('transform');
        cast.style.opacity = '0';
        delete el.dataset.active;
    }

    /* Writes the settled state straight onto the DOM so the frame after the animation is already right;
     * the Blazor render that follows OnSettled paints identical values. */
    function applyState(t) {
        el.dataset.turned = String(t);
        el.dataset.dir = rtl() ? 'rtl' : 'ltr';
        for (const leaf of book.querySelectorAll(':scope > .lumeo-pageflip-leaf')) {
            leaf.dataset.turned = num(leaf.dataset.leaf) < t ? 'true' : 'false';
        }
        shift.dataset.edge = edgeFor(t);
    }

    function startTurn(fwd) {
        const t0 = turned();
        if (fwd ? t0 >= maxTurned() : t0 <= 0) return null;
        const idx = fwd ? t0 : t0 - 1;
        const leaf = leafAt(idx);
        if (!leaf) return null;
        // The page revealed beneath must already be attached (Blazor attaches neighbours after a settle).
        const under = fwd ? idx + 1 : idx - 1;
        if (under >= 0 && under < leafCount() && !leafAt(under)) return null;
        el.dataset.dir = rtl() ? 'rtl' : 'ltr';
        el.dataset.active = 'true';
        leaf.dataset.turning = 'true';
        return { fwd, from: t0, to: fwd ? t0 + 1 : t0 - 1, leaf };
    }

    function settle(t, complete) {
        const target = complete ? t.to : t.from;
        clearTurnStyles(t);
        applyState(target);
        if (complete) notify('OnSettled', target);
    }

    function animateTurn(t, u0, u1, duration, ease) {
        const start = performance.now();
        let raf = 0;
        let done = false;
        const finish = () => {
            if (done) return;
            done = true;
            cancelAnimationFrame(raf);
            anim = null;
            settle(t, u1 >= 0.5);
        };
        anim = { finish };
        const frame = (now) => {
            if (done) return;
            const k = duration <= 0 ? 1 : pfClamp((now - start) / duration, 0, 1);
            renderTurn(t, u0 + (u1 - u0) * ease(k));
            if (k >= 1) finish();
            else raf = requestAnimationFrame(frame);
        };
        raf = requestAnimationFrame(frame);
    }

    /* A new gesture arrives while an animation is still running: land it immediately, then proceed. */
    function landRunning() {
        if (anim) anim.finish();
    }

    /* ---- instant change with a short fade (reduced motion, Home/End) ---- */
    async function jump(target) {
        landRunning();
        const t = pfClamp(target, 0, maxTurned());
        if (t === turned()) return;
        book.style.opacity = '0.25';
        await notify('OnSettled', t);
        await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
        if (disposed) return;
        applyState(t);
        if (fadeAnim) fadeAnim.cancel();
        book.style.opacity = '';
        if (typeof book.animate === 'function') {
            fadeAnim = book.animate([{ opacity: 0.25 }, { opacity: 1 }], { duration: 180, easing: 'ease-out' });
        }
    }

    function turnStep(fwd) {
        landRunning();
        if (prefersReducedMotion()) {
            jump(turned() + (fwd ? 1 : -1));
            return;
        }
        const t = startTurn(fwd);
        if (!t) return;
        renderTurn(t, 0);
        animateTurn(t, 0, 1, 640, pfEaseInOut);
    }

    /* ---- keyboard ---- */
    function onKeyDown(e) {
        if (e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey) return;
        if (e.target !== el) return; // keys inside focusable page content belong to that content
        const isRtl = rtl();
        let handled = true;
        switch (e.key) {
            case 'ArrowRight': turnStep(!isRtl); break;
            case 'ArrowLeft': turnStep(isRtl); break;
            case 'Home': jump(0); break;
            case 'End': jump(maxTurned()); break;
            default: handled = false;
        }
        if (handled) e.preventDefault();
    }

    /* ---- pointer: tap and drag ---- */
    function onPointerDown(e) {
        if (e.button !== undefined && e.button !== 0) return;
        if (e.isPrimary === false) return;
        if (e.target.closest && e.target.closest(pfInteractive)) return;
        landRunning();
        const rect = el.getBoundingClientRect();
        const isRtl = rtl();
        // Work in LTR coordinates: mirror x for RTL so every formula below reads left-to-right.
        const lx = (x) => (isRtl ? rect.left + rect.right - x : x);
        drag = {
            id: e.pointerId,
            rect, lx,
            x0: lx(e.clientX), y0: e.clientY,
            samples: [{ t: performance.now(), x: lx(e.clientX) }],
            started: false, turn: null, T: 1, u: 0,
            mode: single() ? 'single' : 'spread',
        };
    }

    function beginDrag(dx) {
        const d = drag;
        const mid = (d.rect.left + d.rect.right) / 2;
        let fwd;
        if (d.mode === 'spread') {
            // The page under the pointer decides: right page turns forward, left page back.
            fwd = d.x0 > mid;
            if (fwd !== (dx < 0)) return false; // must travel toward the spine
        } else {
            fwd = dx < 0;
        }
        const t = startTurn(fwd);
        if (!t) return false;
        d.turn = t;
        const W = d.mode === 'spread' ? d.rect.width / 2 : d.rect.width;
        // Distance the pointer has to travel for a full turn: from where it grabbed to the far edge.
        d.T = Math.max(fwd ? d.x0 - d.rect.left : d.rect.right - d.x0, W * 0.6);
        d.started = true;
        try { el.setPointerCapture(d.id); } catch (_) { /* pointer already gone */ }
        return true;
    }

    function onPointerMove(e) {
        const d = drag;
        if (!d || e.pointerId !== d.id) return;
        const x = d.lx(e.clientX);
        const dx = x - d.x0;
        if (!d.started) {
            const dy = e.clientY - d.y0;
            if (Math.abs(dx) < 6 || Math.abs(dx) < Math.abs(dy)) return;
            if (prefersReducedMotion()) return; // swipes are resolved on release instead
            if (!beginDrag(dx)) return;
        }
        const travelled = d.turn.fwd ? d.x0 - x : x - d.x0;
        d.u = pfClamp(travelled / d.T, 0, 1);
        const now = performance.now();
        d.samples.push({ t: now, x });
        while (d.samples.length > 2 && now - d.samples[0].t > 120) d.samples.shift();
        renderTurn(d.turn, d.u);
        e.preventDefault();
    }

    function endDrag(e, cancelled) {
        const d = drag;
        if (!d || e.pointerId !== d.id) return;
        drag = null;
        try { el.releasePointerCapture(d.id); } catch (_) { /* already released */ }
        const x = d.lx(e.clientX);

        if (d.started) {
            suppressClick = true;
            setTimeout(() => { suppressClick = false; }, 0);
            const first = d.samples[0];
            const last = d.samples[d.samples.length - 1];
            let v = (last.x - first.x) / Math.max(last.t - first.t, 1); // px/ms in LTR coordinates
            if (d.turn.fwd) v = -v;                                    // positive = toward completion
            let complete = d.u > 0.5;
            if (v > 0.5) complete = true;
            else if (v < -0.5) complete = false;
            if (cancelled) complete = false;
            const target = complete ? 1 : 0;
            animateTurn(d.turn, d.u, target, 120 + 380 * Math.abs(target - d.u), pfEaseOut);
            return;
        }

        if (cancelled) return;
        const dx = x - d.x0;
        const dy = e.clientY - d.y0;
        if (prefersReducedMotion() && Math.abs(dx) >= 40 && Math.abs(dx) > Math.abs(dy)) {
            // reduced motion: a swipe turns the page instantly
            suppressClick = true;
            setTimeout(() => { suppressClick = false; }, 0);
            jump(turned() + (dx < 0 ? 1 : -1));
            return;
        }
        if (Math.abs(dx) > 6 || Math.abs(dy) > 6) return; // a drag that went nowhere is not a tap
        // tap: inline-end half turns forward, inline-start half back
        turnStep(d.x0 > (d.rect.left + d.rect.right) / 2);
    }

    const onPointerUp = (e) => endDrag(e, false);
    const onPointerCancel = (e) => endDrag(e, true);
    const onClickCapture = (e) => {
        if (suppressClick) { e.stopPropagation(); e.preventDefault(); }
    };

    /* ---- single page / spread layout switch ---- */
    const ro = typeof ResizeObserver === 'function' ? new ResizeObserver(() => {
        if (disposed) return;
        const below = num(el.dataset.singleBelow);
        const w = el.getBoundingClientRect().width;
        const wantSingle = below > 0 && w > 0 && w < below;
        el.dataset.dir = rtl() ? 'rtl' : 'ltr';
        if (wantSingle !== single()) {
            landRunning();
            notify('OnLayoutChange', wantSingle);
        }
    }) : null;
    if (ro) ro.observe(el);
    el.dataset.dir = rtl() ? 'rtl' : 'ltr';

    el.addEventListener('keydown', onKeyDown);
    el.addEventListener('pointerdown', onPointerDown);
    el.addEventListener('pointermove', onPointerMove);
    el.addEventListener('pointerup', onPointerUp);
    el.addEventListener('pointercancel', onPointerCancel);
    el.addEventListener('click', onClickCapture, true);

    pageFlips.set(elementId, {
        dispose() {
            disposed = true;
            if (anim) anim.finish();
            if (ro) ro.disconnect();
            el.removeEventListener('keydown', onKeyDown);
            el.removeEventListener('pointerdown', onPointerDown);
            el.removeEventListener('pointermove', onPointerMove);
            el.removeEventListener('pointerup', onPointerUp);
            el.removeEventListener('pointercancel', onPointerCancel);
            el.removeEventListener('click', onClickCapture, true);
            if (fadeAnim) fadeAnim.cancel();
        },
    });
};

motion.disposePageFlip = function (elementId) {
    const rec = pageFlips.get(elementId);
    if (!rec) return;
    pageFlips.delete(elementId);
    rec.dispose();
};

/* ===== PhotoStraighten (#604) — begin =====
 * Drag / flick ruler. JS owns the live angle: it writes the photo transform, the ruler
 * translation, the readout and aria-value* straight to the DOM, so Blazor never re-renders per
 * frame. Updates are reported to .NET at most once per animation frame, and never while a
 * previous report is still in flight (latest value wins), so a Server circuit is not flooded.
 * Cover scale: s = cos|t| + max(a, 1/a) * sin|t| (see PhotoStraighten.CoverScale in C#). */
const psStates = new Map();
const PS_SNAP_DRAG = 0.35;     // degrees: dead zone around 0 while dragging
const PS_SNAP_REST = 0.6;      // degrees: coasting that ends this close to 0 glides to 0
const PS_FRICTION = 4.5;       // 1/s exponential velocity decay
const PS_STOP_V = 0.004;       // deg/ms below which momentum ends

function psCover(angle, aspect) {
    const a = aspect > 0 && isFinite(aspect) ? aspect : 1;
    const t = Math.min(Math.abs(angle), 90) * Math.PI / 180;
    return Math.cos(t) + Math.max(a, 1 / a) * Math.sin(t);
}

function psFmt(v) {
    let r = Math.round(v * 10) / 10;
    if (r === 0) r = 0;
    return r;
}

function psApply(st) {
    const v = st.angle;
    st.img.style.transform = `rotate(${Math.round(v * 1e4) / 1e4}deg) scale(${Math.round(psCover(v, st.aspect) * 1e5) / 1e5})`;
    st.track.style.transform = `translateX(${(-v * st.ppd).toFixed(3)}px)`;
    const r = psFmt(v);
    if (st.readout) st.readout.textContent = (r > 0 ? '+' : '') + r.toFixed(1) + '°';
    st.ruler.setAttribute('aria-valuenow', String(Math.round(v * 100) / 100));
    st.ruler.setAttribute('aria-valuetext', `${r} ${Math.abs(r) === 1 ? 'degree' : 'degrees'}`);
}

function psClamp(st, v) { return Math.max(st.min, Math.min(st.max, v)); }

/* Report to .NET: coalesced to one call per frame and one in flight. */
function psReport(st, commit) {
    if (commit) st.commitPending = true;
    if (st.frame || st.disposed) return;
    st.frame = requestAnimationFrame(() => {
        st.frame = 0;
        psFlush(st);
    });
}
function psFlush(st) {
    if (st.disposed || st.inflight) return;
    const commit = st.commitPending;
    if (!commit && st.reported === st.angle) return;
    st.commitPending = false;
    st.reported = st.angle;
    st.inflight = true;
    Promise.resolve(st.ref.invokeMethodAsync('OnStraightenAngle', st.angle, commit))
        .catch(() => { })
        .then(() => {
            st.inflight = false;
            if (!st.disposed && (st.commitPending || st.reported !== st.angle)) psReport(st, false);
        });
}

function psStopMotion(st) {
    if (st.raf) { cancelAnimationFrame(st.raf); st.raf = 0; }
    st.vel = 0;
}

/* Eased glide to a target (rest snap). Reports to .NET. Reduced motion: direct set. */
function psGlide(st, target) {
    psStopMotion(st);
    target = psClamp(st, target);
    if (prefersReducedMotion() || Math.abs(target - st.angle) < 0.005) {
        st.angle = target;
        psApply(st);
        psReport(st, true);
        psSettle(st);
        return;
    }
    const from = st.angle, t0 = performance.now(), dur = Math.min(320, 120 + Math.abs(target - from) * 14);
    const step = (now) => {
        const p = Math.min(1, (now - t0) / dur);
        st.angle = from + (target - from) * (1 - Math.pow(1 - p, 3));
        psApply(st);
        if (p < 1) { psReport(st, false); st.raf = requestAnimationFrame(step); }
        else { st.raf = 0; st.angle = target; psApply(st); psReport(st, true); psSettle(st); }
    };
    st.raf = requestAnimationFrame(step);
}

function psSettle(st) { st.root.classList.remove('lumeo-ps-active'); }

function psCoast(st) {
    if (prefersReducedMotion() || Math.abs(st.vel) < PS_STOP_V) { psRest(st); return; }
    let last = performance.now();
    const step = (now) => {
        const dt = Math.min(48, now - last); last = now;
        st.angle += st.vel * dt;
        st.vel *= Math.exp(-PS_FRICTION * dt / 1000);
        if (st.angle <= st.min || st.angle >= st.max) { st.angle = psClamp(st, st.angle); st.vel = 0; }
        psApply(st);
        psReport(st, false);
        if (Math.abs(st.vel) >= PS_STOP_V) { st.raf = requestAnimationFrame(step); }
        else { st.raf = 0; psRest(st); }
    };
    st.raf = requestAnimationFrame(step);
}

function psRest(st) {
    if (st.min <= 0 && st.max >= 0 && Math.abs(st.angle) < PS_SNAP_REST && st.angle !== 0) { psGlide(st, 0); return; }
    psApply(st);
    psReport(st, true);
    psSettle(st);
}

function psConfigure0(st, o) {
    if (!o) return;
    if (typeof o.min === 'number') st.min = o.min;
    if (typeof o.max === 'number') st.max = o.max;
    if (typeof o.aspect === 'number' && o.aspect > 0) st.aspect = o.aspect;
    if (typeof o.pxPerDeg === 'number' && o.pxPerDeg > 0) st.ppd = o.pxPerDeg;
}

function psInit(elementId, dotNetRef, options) {
    psDispose(elementId);
    const root = document.getElementById(elementId);
    if (!root) return;
    const img = root.querySelector('[data-ps-img]');
    const ruler = root.querySelector('[data-ps-ruler]');
    const track = root.querySelector('[data-ps-track]');
    if (!img || !ruler || !track) return;
    const st = {
        root, img, ruler, track, readout: root.querySelector('[data-ps-readout]'), ref: dotNetRef,
        angle: 0, min: -45, max: 45, aspect: 4 / 3, ppd: 12,
        raf: 0, frame: 0, vel: 0, inflight: false, commitPending: false, reported: NaN, disposed: false,
        pointerId: null, startX: 0, startAngle: 0, raw: 0, samples: [],
    };
    psConfigure0(st, options);
    st.angle = psClamp(st, +(options && options.angle) || 0);
    st.reported = st.angle;
    psApply(st);

    const onDown = (e) => {
        if (e.pointerType === 'mouse' && e.button !== 0) return;
        psStopMotion(st);
        st.pointerId = e.pointerId;
        st.startX = e.clientX;
        st.startAngle = st.angle;
        st.raw = st.angle;
        st.samples = [{ t: performance.now(), a: st.angle }];
        try { ruler.setPointerCapture(e.pointerId); } catch (_) { }
        root.classList.add('lumeo-ps-active');
        ruler.classList.add('lumeo-ps-dragging');
        ruler.focus({ preventScroll: true });
        e.preventDefault();
    };
    const onMove = (e) => {
        if (e.pointerId !== st.pointerId) return;
        // The ruler follows the finger: dragging it right reads a smaller value.
        st.raw = psClamp(st, st.startAngle - (e.clientX - st.startX) / st.ppd);
        st.angle = st.min <= 0 && st.max >= 0 && Math.abs(st.raw) < PS_SNAP_DRAG ? 0 : st.raw;
        const now = performance.now();
        st.samples.push({ t: now, a: st.raw });
        while (st.samples.length > 2 && now - st.samples[0].t > 100) st.samples.shift();
        psApply(st);
        psReport(st, false);
    };
    const onUp = (e) => {
        if (e.pointerId !== st.pointerId) return;
        st.pointerId = null;
        ruler.classList.remove('lumeo-ps-dragging');
        try { ruler.releasePointerCapture(e.pointerId); } catch (_) { }
        const s = st.samples, n = s.length;
        let v = 0;
        if (e.type === 'pointerup' && n >= 2) {
            const dt = s[n - 1].t - s[0].t;
            // A pause before release means no flick.
            if (dt >= 30 && performance.now() - s[n - 1].t < 80) v = (s[n - 1].a - s[0].a) / dt;
        }
        st.vel = Math.max(-0.12, Math.min(0.12, v));
        psCoast(st);
    };
    ruler.addEventListener('pointerdown', onDown);
    ruler.addEventListener('pointermove', onMove);
    ruler.addEventListener('pointerup', onUp);
    ruler.addEventListener('pointercancel', onUp);
    st.cleanup = () => {
        ruler.removeEventListener('pointerdown', onDown);
        ruler.removeEventListener('pointermove', onMove);
        ruler.removeEventListener('pointerup', onUp);
        ruler.removeEventListener('pointercancel', onUp);
    };
    psStates.set(elementId, st);
}

function psConfigure(elementId, options) {
    const st = psStates.get(elementId);
    if (!st) return;
    psConfigure0(st, options);
    if (options && typeof options.angle === 'number') st.angle = options.angle;
    st.angle = psClamp(st, st.angle);
    psApply(st);
}

/* Silent: .NET already knows this value, so nothing is reported back. */
function psSet(elementId, angle, animate) {
    const st = psStates.get(elementId);
    if (!st) return;
    const target = psClamp(st, angle);
    st.reported = target;
    psStopMotion(st);
    if (!animate || prefersReducedMotion() || Math.abs(target - st.angle) < 0.005) {
        st.angle = target;
        psApply(st);
        return;
    }
    const from = st.angle, t0 = performance.now(), dur = Math.min(320, 120 + Math.abs(target - from) * 14);
    st.root.classList.add('lumeo-ps-active');
    const step = (now) => {
        const p = Math.min(1, (now - t0) / dur);
        st.angle = from + (target - from) * (1 - Math.pow(1 - p, 3));
        psApply(st);
        if (p < 1) st.raf = requestAnimationFrame(step);
        else { st.raf = 0; st.angle = target; psApply(st); psSettle(st); }
    };
    st.raf = requestAnimationFrame(step);
}

function psDispose(elementId) {
    const st = psStates.get(elementId);
    if (!st) return;
    st.disposed = true;
    psStopMotion(st);
    if (st.frame) cancelAnimationFrame(st.frame);
    if (st.cleanup) st.cleanup();
    psStates.delete(elementId);
}
/* ===== PhotoStraighten (#604) — end ===== */
