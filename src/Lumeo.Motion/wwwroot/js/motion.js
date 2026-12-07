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
