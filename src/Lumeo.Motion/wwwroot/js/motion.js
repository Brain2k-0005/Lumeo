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
