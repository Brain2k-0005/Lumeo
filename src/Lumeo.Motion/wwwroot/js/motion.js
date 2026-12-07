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

    /* ===== PhotoStraighten (#604) — begin ===== */
    straightenInit(elementId, dotNetRef, options) { psInit(elementId, dotNetRef, options); },
    straightenSet(elementId, angle, animate) { psSet(elementId, angle, animate); },
    straightenConfigure(elementId, options) { psConfigure(elementId, options); },
    disposeStraighten(elementId) { psDispose(elementId); },
    /* ===== PhotoStraighten (#604) — end ===== */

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
