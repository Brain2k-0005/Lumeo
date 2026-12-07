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

        const step = (now) => {
            if (start < 0) start = now;
            const t = Math.min(1, (now - start) / dur);
            // easeOutCubic — snappy, settles nicely
            const eased = 1 - Math.pow(1 - t, 3);
            const current = from + delta * eased;
            el.textContent = formatNumber(current, dec, sep, decSep);
            if (t < 1) {
                const id = requestAnimationFrame(step);
                motionTickers.set(elementId, id);
            } else {
                el.textContent = formatNumber(to, dec, sep, decSep);
                motionTickers.delete(elementId);
            }
        };
        const id = requestAnimationFrame(step);
        motionTickers.set(elementId, id);
    },

    disposeTicker(elementId) {
        const id = motionTickers.get(elementId);
        if (id) cancelAnimationFrame(id);
        motionTickers.delete(elementId);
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

};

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
    const dead = (options && options.deadRadius) || 34;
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
    let timer = 0;
    let ghostTimer = 0;
    let savedUserSelect = '';

    const items = () => Array.from(ring.querySelectorAll('[role="menuitem"]'));
    const count = () => items().length;
    const isDisabled = (i) => { const it = items()[i]; return !it || it.dataset.disabled === 'true'; };
    const notify = (method, arg) => {
        try { dotNetRef.invokeMethodAsync(method, arg).catch(() => { /* circuit gone */ }); } catch { /* disposed ref */ }
    };

    function sectorAt(dx, dy) {
        const n = count();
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
        if (idx >= 0) {
            const it = items()[idx];
            if (it) el.setAttribute('aria-activedescendant', it.id);
        } else {
            el.removeAttribute('aria-activedescendant');
        }
    }

    function clampCentre(x, y) {
        const vw = document.documentElement.clientWidth || window.innerWidth;
        const vh = document.documentElement.clientHeight || window.innerHeight;
        const r = outer + MARGIN;
        const cx = vw <= 2 * r ? vw / 2 : Math.min(Math.max(x, r), vw - r);
        const cy = vh <= 2 * r ? vh / 2 : Math.min(Math.max(y, r), vh - r);
        return { x: cx, y: cy };
    }

    function placeRing(x, y, stateName) {
        centre = clampCentre(x, y);
        ring.style.left = (centre.x - outer) + 'px';
        ring.style.top = (centre.y - outer) + 'px';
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

    function ghost(idx, x, y) {
        // Brief confirmation of a blind flick: show the ring with the chosen sector lit, then fade away.
        placeRing(x, y, 'ghost');
        setActive(idx);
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
        if (Math.hypot(dx, dy) < dead) { setActive(-1); return; }
        const idx = sectorAt(dx, dy);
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
            const idx = Math.hypot(dx, dy) >= flickDistance ? sectorAt(dx, dy) : -1;
            const ok = idx >= 0 && !isDisabled(idx);
            const ox = origin.x, oy = origin.y;
            suppressNextClick();
            closeMenu(true);
            if (ok) {
                ghost(idx, ox, oy);
                notify('OnItemSelected', idx);
            }
            return;
        }
        if (state === 'open' && mode === 'hold') {
            suppressNextClick();
            select(armed ? active : -1);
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
        const d = Math.hypot(dx, dy);
        if (e.button === 0 && d >= dead && d <= outer) {
            const idx = sectorAt(dx, dy);
            if (!isDisabled(idx)) { select(idx); return; }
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
            case 'Escape': e.preventDefault(); e.stopPropagation(); closeMenu(false); break;
            case 'Tab': closeMenu(false); break;
            case 'ArrowRight': case 'ArrowDown': if (nav) { e.preventDefault(); armed = true; step(1); } break;
            case 'ArrowLeft': case 'ArrowUp': if (nav) { e.preventDefault(); armed = true; step(-1); } break;
            case 'Home': if (nav) { e.preventDefault(); armed = true; edge(false); } break;
            case 'End': if (nav) { e.preventDefault(); armed = true; edge(true); } break;
            case 'Enter': case ' ':
                if (nav) { e.preventDefault(); e.stopPropagation(); select(active); }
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
