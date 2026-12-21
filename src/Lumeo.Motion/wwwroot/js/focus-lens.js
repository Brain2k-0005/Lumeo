// FocusLens: a movable magnifier over an image.
//
// The lens is a canvas inside a clipped box. When the image is readable (same origin, or served with
// CORS) the canvas is filled pixel by pixel through a radial warp so the picture bends near the rim;
// when it is not, the canvas is filled with a plain scaled drawImage (still a magnifier, no bend).
// Pointer, touch and keyboard all update a normalised target point (0..1 over the image); an
// requestAnimationFrame loop eases the lens to it and stops as soon as it arrives, so there is no work
// while the lens is idle and no Blazor round trip per frame.

const states = new WeakMap();

const MAX_SOURCE_SIDE = 1600;
const MIN_ZOOM = 1.2;
const MAX_ZOOM = 8;

const reducedMotion = () =>
    typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;

const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

function notify(s, method, ...args) {
    if (!s.dotnet) return;
    try {
        const p = s.dotnet.invokeMethodAsync(method, ...args);
        if (p && p.catch) p.catch(() => { });
    } catch { /* the circuit is gone */ }
}

function readSource(s) {
    const img = s.img;
    s.source = null;
    s.tainted = false;
    if (!img.complete || !img.naturalWidth) return;
    const scale = Math.min(1, MAX_SOURCE_SIDE / Math.max(img.naturalWidth, img.naturalHeight));
    const w = Math.max(1, Math.round(img.naturalWidth * scale));
    const h = Math.max(1, Math.round(img.naturalHeight * scale));
    try {
        const off = document.createElement('canvas');
        off.width = w;
        off.height = h;
        const octx = off.getContext('2d', { willReadFrequently: true });
        octx.drawImage(img, 0, 0, w, h);
        s.source = octx.getImageData(0, 0, w, h);
    } catch {
        // Cross-origin without CORS: the canvas is tainted. Fall back to the undistorted lens.
        s.tainted = true;
    }
}

function lensDiameter(s) {
    const rect = s.img.getBoundingClientRect();
    return Math.max(24, Math.min(s.opts.lensSize, rect.width, rect.height));
}

function layout(s) {
    const d = lensDiameter(s);
    const dpr = d > 300 ? 1 : Math.min(2, window.devicePixelRatio || 1);
    const px = Math.max(1, Math.round(d * dpr));
    s.diameter = d;
    if (s.canvas.width !== px || s.canvas.height !== px) {
        s.canvas.width = px;
        s.canvas.height = px;
        s.frame = null;
    }
    s.glass.style.width = d + 'px';
    s.glass.style.height = d + 'px';
}

function draw(s) {
    const img = s.img;
    const rect = img.getBoundingClientRect();
    if (!rect.width || !rect.height || !img.naturalWidth) return;
    const ctx = s.ctx;
    const W = s.canvas.width;
    const H = s.canvas.height;
    const zoom = s.opts.zoom;
    const cxPx = s.x * rect.width;
    const cyPx = s.y * rect.height;
    const radius = s.diameter / 2;

    s.glass.style.transform =
        'translate3d(' + (cxPx - radius).toFixed(2) + 'px,' + (cyPx - radius).toFixed(2) + 'px,0)';

    if (s.source) {
        const src = s.source;
        if (!s.frame || s.frame.width !== W) s.frame = ctx.createImageData(W, H);
        const out = s.frame.data;
        const sd = src.data;
        const sw = src.width;
        const sh = src.height;
        const kx = sw / rect.width;
        const ky = sh / rect.height;
        const bend = s.opts.rimBend * (zoom - 1);
        const half = W / 2;
        let o = 0;
        for (let y = 0; y < H; y++) {
            const ny = (y + 0.5 - half) / half;
            for (let x = 0; x < W; x++, o += 4) {
                const nx = (x + 0.5 - half) / half;
                const r = Math.min(1, Math.hypot(nx, ny));
                const f = (1 + bend * r * r * r) / zoom;
                let u = (cxPx + nx * radius * f) * kx - 0.5;
                let v = (cyPx + ny * radius * f) * ky - 0.5;
                u = clamp(u, 0, sw - 1);
                v = clamp(v, 0, sh - 1);
                const u0 = u | 0;
                const v0 = v | 0;
                const u1 = Math.min(sw - 1, u0 + 1);
                const v1 = Math.min(sh - 1, v0 + 1);
                const fu = u - u0;
                const fv = v - v0;
                const i00 = (v0 * sw + u0) * 4;
                const i10 = (v0 * sw + u1) * 4;
                const i01 = (v1 * sw + u0) * 4;
                const i11 = (v1 * sw + u1) * 4;
                const w00 = (1 - fu) * (1 - fv);
                const w10 = fu * (1 - fv);
                const w01 = (1 - fu) * fv;
                const w11 = fu * fv;
                out[o] = sd[i00] * w00 + sd[i10] * w10 + sd[i01] * w01 + sd[i11] * w11;
                out[o + 1] = sd[i00 + 1] * w00 + sd[i10 + 1] * w10 + sd[i01 + 1] * w01 + sd[i11 + 1] * w11;
                out[o + 2] = sd[i00 + 2] * w00 + sd[i10 + 2] * w10 + sd[i01 + 2] * w01 + sd[i11 + 2] * w11;
                out[o + 3] = 255;
            }
        }
        ctx.putImageData(s.frame, 0, 0);
    } else {
        const nw = img.naturalWidth;
        const nh = img.naturalHeight;
        const kx = nw / rect.width;
        const ky = nh / rect.height;
        const span = s.diameter / zoom;
        ctx.clearRect(0, 0, W, H);
        try {
            ctx.drawImage(img,
                (cxPx - span / 2) * kx, (cyPx - span / 2) * ky, span * kx, span * ky,
                0, 0, W, H);
        } catch { /* image not decodable yet */ }
    }
}

function setVisible(s, visible) {
    if (s.visible === visible) return;
    s.visible = visible;
    s.glass.dataset.visible = visible ? 'true' : 'false';
    if (visible) schedule(s);
}

function schedule(s) {
    if (s.raf) return;
    s.raf = requestAnimationFrame(() => tick(s));
}

function tick(s) {
    s.raf = 0;
    if (s.disposed) return;
    const ease = reducedMotion() ? 0 : clamp(s.opts.softness, 0, 0.9);
    const dx = s.tx - s.x;
    const dy = s.ty - s.y;
    if (ease === 0 || (Math.abs(dx) < 0.0005 && Math.abs(dy) < 0.0005)) {
        s.x = s.tx;
        s.y = s.ty;
    } else {
        // Frame-rate independent: the share of the remaining distance covered each 16 ms frame is (1 - ease).
        const now = performance.now();
        const dt = Math.min(64, now - (s.last || now - 16));
        s.last = now;
        const k = 1 - Math.pow(ease, dt / 16);
        s.x += dx * k;
        s.y += dy * k;
    }
    if (s.visible || s.glass.dataset.visible === 'true') draw(s);
    if (s.x !== s.tx || s.y !== s.ty) schedule(s);
    else s.last = 0;
}

function pointTo(s, clientX, clientY) {
    const rect = s.img.getBoundingClientRect();
    if (!rect.width || !rect.height) return;
    s.tx = clamp((clientX - rect.left) / rect.width, 0, 1);
    s.ty = clamp((clientY - rect.top) / rect.height, 0, 1);
    schedule(s);
}

function placeNow(s) {
    s.x = s.tx;
    s.y = s.ty;
    draw(s);
}

export function init(root, img, glass, canvas, opts, dotnet) {
    dispose(root);
    const s = {
        root, img, glass, canvas, dotnet,
        ctx: canvas.getContext('2d'),
        opts: Object.assign({ zoom: 2, lensSize: 140, rimBend: 0.4, softness: 0.18, showOnHover: true, disabled: false }, opts),
        x: 0.5, y: 0.5, tx: 0.5, ty: 0.5,
        visible: false, dismissed: false, raf: 0, last: 0, frame: null,
        source: null, tainted: false, diameter: 140, disposed: false,
        pointerId: null, cleanup: []
    };
    s.opts.zoom = clamp(s.opts.zoom, MIN_ZOOM, MAX_ZOOM);
    states.set(root, s);

    const on = (target, type, fn, o) => {
        target.addEventListener(type, fn, o);
        s.cleanup.push(() => target.removeEventListener(type, fn, o));
    };

    const prepare = () => {
        if (s.disposed) return;
        readSource(s);
        layout(s);
        if (s.visible) { draw(s); }
    };

    if (img.complete && img.naturalWidth) prepare();
    on(img, 'load', prepare);   // also after a later change of Src
    layout(s);

    if (typeof ResizeObserver === 'function') {
        const ro = new ResizeObserver(() => { layout(s); if (s.visible) draw(s); });
        ro.observe(root);
        s.cleanup.push(() => ro.disconnect());
    }

    const hoverMode = () => s.opts.showOnHover;
    const canShow = () => !s.opts.disabled && !s.dismissed;

    on(root, 'pointerenter', (e) => {
        if (s.opts.disabled || e.pointerType === 'touch') return;
        s.dismissed = false;
        pointTo(s, e.clientX, e.clientY);
        placeNow(s);
        if (hoverMode()) setVisible(s, true);
    });
    on(root, 'pointermove', (e) => {
        if (s.opts.disabled) return;
        if (e.pointerType !== 'touch' || s.pointerId === e.pointerId) {
            s.dismissed = false;
            pointTo(s, e.clientX, e.clientY);
            if (!s.visible && canShow() && (hoverMode() ? e.pointerType !== 'touch' : true)) {
                placeNow(s);
                setVisible(s, true);
            }
        }
    });
    on(root, 'pointerleave', (e) => {
        if (e.pointerType === 'touch') return;
        if (hoverMode() && !s.keyboardActive) setVisible(s, false);
        notify(s, 'OnLensPosition', s.tx, s.ty);
    });
    on(root, 'pointerdown', (e) => {
        if (s.opts.disabled) return;
        if (e.pointerType === 'mouse' && e.button !== 0) return;
        s.dismissed = false;
        s.keyboardActive = false;
        if (e.pointerType === 'touch' || e.pointerType === 'pen') {
            s.pointerId = e.pointerId;
            try { root.setPointerCapture(e.pointerId); } catch { /* not capturable */ }
            pointTo(s, e.clientX, e.clientY);
            placeNow(s);
            setVisible(s, true);
        }
    });
    const release = (e) => {
        if (s.pointerId !== e.pointerId) return;
        s.pointerId = null;
        try { root.releasePointerCapture(e.pointerId); } catch { /* already released */ }
        notify(s, 'OnLensPosition', s.tx, s.ty);
        if (hoverMode() && !s.keyboardActive) setVisible(s, false);
    };
    on(root, 'pointerup', release);
    on(root, 'pointercancel', release);

    on(root, 'focus', () => {
        if (s.opts.disabled) return;
        let keyboard = false;
        try { keyboard = root.matches(':focus-visible'); } catch { keyboard = false; }
        if (!keyboard) return;
        s.keyboardActive = true;
        s.dismissed = false;
        placeNow(s);
        setVisible(s, true);
    });
    on(root, 'blur', () => {
        s.keyboardActive = false;
        if (hoverMode()) setVisible(s, false);
    });

    on(root, 'keydown', (e) => {
        if (s.opts.disabled || e.altKey || e.ctrlKey || e.metaKey) return;
        const step = e.shiftKey ? 0.1 : 0.025;
        let handled = true;
        switch (e.key) {
            case 'ArrowLeft': s.tx = clamp(s.tx - step, 0, 1); break;
            case 'ArrowRight': s.tx = clamp(s.tx + step, 0, 1); break;
            case 'ArrowUp': s.ty = clamp(s.ty - step, 0, 1); break;
            case 'ArrowDown': s.ty = clamp(s.ty + step, 0, 1); break;
            case 'Home': s.tx = 0.5; s.ty = 0.5; break;
            case '+': case '=': case '-': case '_': {
                const dir = (e.key === '+' || e.key === '=') ? 1 : -1;
                const next = clamp(Math.round((s.opts.zoom + dir * 0.25) * 100) / 100, MIN_ZOOM, MAX_ZOOM);
                s.opts.zoom = next;
                notify(s, 'OnLensZoom', next);
                break;
            }
            case 'Escape':
                if (s.visible) {
                    s.dismissed = true;
                    s.keyboardActive = false;
                    setVisible(s, false);
                    notify(s, 'OnLensHidden');
                    e.preventDefault();
                }
                return;
            default: handled = false;
        }
        if (!handled) return;
        e.preventDefault();
        s.keyboardActive = true;
        s.dismissed = false;
        if (!s.visible) { placeNow(s); setVisible(s, true); }
        else { schedule(s); draw(s); }
        if (e.key.startsWith('Arrow') || e.key === 'Home') notify(s, 'OnLensPosition', s.tx, s.ty);
    });

    if (!hoverMode() && !s.opts.disabled) {
        placeNow(s);
        setVisible(s, true);
    }
    return true;
}

export function update(root, opts) {
    const s = states.get(root);
    if (!s) return;
    const wasHover = s.opts.showOnHover;
    Object.assign(s.opts, opts);
    s.opts.zoom = clamp(s.opts.zoom, MIN_ZOOM, MAX_ZOOM);
    layout(s);
    if (s.opts.disabled) setVisible(s, false);
    else if (!s.opts.showOnHover && !s.dismissed) setVisible(s, true);
    else if (wasHover !== s.opts.showOnHover && s.opts.showOnHover && !s.keyboardActive && s.pointerId === null) setVisible(s, false);
    if (s.visible) { s.frame = null; draw(s); }
}

export function dispose(root) {
    const s = states.get(root);
    if (!s) return;
    s.disposed = true;
    if (s.raf) cancelAnimationFrame(s.raf);
    s.cleanup.forEach(fn => fn());
    s.frame = null;
    s.source = null;
    states.delete(root);
}
