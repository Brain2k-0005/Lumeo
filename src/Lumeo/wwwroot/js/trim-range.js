// trim-range.js: pointer dragging and preview playback for the TrimRange component.
//
// Blazor renders the markup and owns the values. Everything that has to be smooth lives here:
// grip and selection dragging (pointer capture, mouse and touch), the live time read-outs, the
// playhead, and a single <audio> element that plays only the selected part. While a drag runs,
// the script writes straight to the DOM and reports to .NET at most every REPORT_MS, so no
// Blazor render happens per frame. The root element carries the configuration as data-*
// attributes (data-duration, data-start, data-end, data-step, data-min, data-move, ...); they are
// read on demand, so a parameter change needs no extra call.

const REPORT_MS = 60;
const DRAG_THRESHOLD = 3;
const states = new WeakMap();

const num = (v, d = 0) => {
    const n = parseFloat(v);
    return Number.isFinite(n) ? n : d;
};
const round6 = (v) => Math.round(v * 1e6) / 1e6;

function cfg(root) {
    const d = root.dataset;
    return {
        duration: num(d.duration),
        start: num(d.start),
        end: num(d.end),
        step: num(d.step, 0.1) || 0.1,
        min: num(d.min),
        decimals: Math.max(0, Math.min(3, num(d.decimals))),
        move: d.move === 'true',
        disabled: d.disabled === 'true',
        source: d.source || '',
        labelPlay: d.labelPlay || '',
        labelPause: d.labelPause || ''
    };
}

export function formatTime(seconds, decimals = 0) {
    if (!Number.isFinite(seconds) || seconds < 0) seconds = 0;
    const f = Math.pow(10, decimals);
    const scaled = Math.floor(seconds * f + 1e-6);
    const whole = Math.floor(scaled / f);
    const frac = scaled - whole * f;
    const h = Math.floor(whole / 3600);
    const m = Math.floor((whole % 3600) / 60);
    const s = whole % 60;
    const two = (n) => String(n).padStart(2, '0');
    let out = h > 0 ? `${h}:${two(m)}:${two(s)}` : `${m}:${two(s)}`;
    if (decimals > 0) out += '.' + String(frac).padStart(decimals, '0');
    return out;
}

const quantize = (v, step) => round6(Math.round(v / step) * step);

function pct(t, dur) {
    return dur > 0 ? Math.min(100, Math.max(0, (t / dur) * 100)) : 0;
}

// Writes a start/end pair into the DOM without a Blazor render.
function paint(root, s, e) {
    const c = cfg(root);
    root.dataset.start = String(s);
    root.dataset.end = String(e);
    root.style.setProperty('--lumeo-trim-s', pct(s, c.duration) + '%');
    root.style.setProperty('--lumeo-trim-e', pct(e, c.duration) + '%');
    const set = (name, t) => {
        const el = root.querySelector(`[data-trim-time="${name}"]`);
        if (el) el.textContent = formatTime(t, c.decimals);
    };
    set('start', s);
    set('length', e - s);
    set('end', e);
    const gs = root.querySelector('[data-trim-grip="start"]');
    const ge = root.querySelector('[data-trim-grip="end"]');
    if (gs) {
        gs.setAttribute('aria-valuemax', String(round6(Math.max(0, e - c.min))));
        gs.setAttribute('aria-valuenow', String(s));
        gs.setAttribute('aria-valuetext', formatTime(s, c.decimals));
    }
    if (ge) {
        ge.setAttribute('aria-valuemin', String(round6(Math.min(c.duration, s + c.min))));
        ge.setAttribute('aria-valuenow', String(e));
        ge.setAttribute('aria-valuetext', formatTime(e, c.decimals));
    }
}

function clampPair(s, e, c) {
    s = Math.min(Math.max(s, 0), c.duration);
    e = Math.min(Math.max(e, 0), c.duration);
    if (e - s < c.min) {
        e = s + c.min;
        if (e > c.duration) {
            e = c.duration;
            s = c.duration - c.min;
        }
    }
    return [round6(s), round6(e)];
}

export function init(root, dotnet) {
    dispose(root);
    const st = {
        root,
        dotnet,
        drag: null,
        audio: null,
        playing: false,
        cue: null,
        raf: 0,
        endTimer: 0,
        visible: true,
        io: null,
        lastReport: 0,
        reportTimer: 0,
        pending: null,
        listeners: []
    };
    states.set(root, st);

    const on = (target, type, fn, opts) => {
        target.addEventListener(type, fn, opts);
        st.listeners.push(() => target.removeEventListener(type, fn, opts));
    };

    on(root, 'pointerdown', (ev) => onPointerDown(st, ev));
    on(root, 'keydown', (ev) => onKeyDown(st, ev));
    on(root, 'click', (ev) => {
        const btn = ev.target.closest && ev.target.closest('[data-trim-play]');
        if (btn && root.contains(btn)) togglePlay(st);
    });

    if (typeof IntersectionObserver === 'function') {
        st.io = new IntersectionObserver((entries) => {
            st.visible = entries.some((en) => en.isIntersecting);
            if (st.visible && st.playing) frame(st);
        });
        st.io.observe(root);
    }
}

export function dispose(root) {
    const st = states.get(root);
    if (!st) return;
    states.delete(root);
    st.listeners.forEach((off) => off());
    if (st.io) st.io.disconnect();
    if (st.reportTimer) clearTimeout(st.reportTimer);
    stopAudio(st, false);
    if (st.audio) {
        try { st.audio.removeAttribute('src'); st.audio.load(); } catch { /* ignore */ }
        st.audio = null;
    }
    st.dotnet = null;
}

// ----------------------------------------------------------------------------- dragging

function laneOf(root) {
    return root.querySelector('[data-trim-lane]');
}

function timeAt(st, clientX, rect) {
    const c = cfg(st.root);
    if (rect.width <= 0) return 0;
    return ((clientX - rect.left) / rect.width) * c.duration;
}

function onPointerDown(st, ev) {
    const root = st.root;
    if (ev.pointerType === 'mouse' && ev.button !== 0) return;
    const c = cfg(root);
    if (c.disabled || c.duration <= 0) return;
    const lane = laneOf(root);
    if (!lane || !lane.contains(ev.target)) return;
    if (ev.target.closest('[data-trim-play]')) return;

    const grip = ev.target.closest('[data-trim-grip]');
    const inSelection = !grip && ev.target.closest('[data-trim-selection]');
    const rect = lane.getBoundingClientRect();
    const t0 = timeAt(st, ev.clientX, rect);

    let mode = null;
    if (grip) mode = grip.dataset.trimGrip;          // 'start' | 'end'
    else if (c.move && inSelection) mode = 'move';

    st.drag = {
        mode,                      // null: cue only
        pointerId: ev.pointerId,
        target: ev.target,
        rect,
        t0,
        x0: ev.clientX,
        s0: c.start,
        e0: c.end,
        engaged: mode === 'start' || mode === 'end',
        s: c.start,
        e: c.end
    };
    try { ev.target.setPointerCapture(ev.pointerId); } catch { /* ignore */ }
    const el = ev.target;
    const move = (m) => onPointerMove(st, m);
    const up = (u) => onPointerUp(st, u, move, up, el);
    el.addEventListener('pointermove', move);
    el.addEventListener('pointerup', up);
    el.addEventListener('pointercancel', up);
    el.addEventListener('lostpointercapture', up);
    st.drag.cleanup = () => {
        el.removeEventListener('pointermove', move);
        el.removeEventListener('pointerup', up);
        el.removeEventListener('pointercancel', up);
        el.removeEventListener('lostpointercapture', up);
    };
    if (st.drag.engaged) st.root.setAttribute('data-dragging', 'true');
}

function onPointerMove(st, ev) {
    const d = st.drag;
    if (!d || ev.pointerId !== d.pointerId) return;
    const c = cfg(st.root);
    if (!d.engaged) {
        if (!d.mode || Math.abs(ev.clientX - d.x0) < DRAG_THRESHOLD) return;
        d.engaged = true;
        st.root.setAttribute('data-dragging', 'true');
    }
    const delta = timeAt(st, ev.clientX, d.rect) - d.t0;
    let s = d.s0;
    let e = d.e0;
    if (d.mode === 'start') {
        s = Math.min(Math.max(quantize(d.s0 + delta, c.step), 0), d.e0 - c.min);
    } else if (d.mode === 'end') {
        e = Math.max(Math.min(quantize(d.e0 + delta, c.step), c.duration), d.s0 + c.min);
    } else if (d.mode === 'move') {
        const len = d.e0 - d.s0;
        s = Math.min(Math.max(quantize(d.s0 + delta, c.step), 0), Math.max(0, c.duration - len));
        e = s + len;
    }
    [s, e] = clampPair(s, e, c);
    d.s = s;
    d.e = e;
    paint(st.root, s, e);
    report(st, d.mode, s, e);
}

function onPointerUp(st, ev, move, up, el) {
    const d = st.drag;
    if (!d) return;
    if (ev.pointerId !== undefined && ev.pointerId !== d.pointerId) return;
    st.drag = null;
    d.cleanup && d.cleanup();
    try { el.releasePointerCapture(d.pointerId); } catch { /* ignore */ }
    st.root.removeAttribute('data-dragging');
    if (st.reportTimer) {
        clearTimeout(st.reportTimer);
        st.reportTimer = 0;
    }
    st.pending = null;

    if (d.engaged) {
        send(st, 'OnCommitFromJs', d.mode, d.s, d.e);
        return;
    }
    // No drag happened: a click inside the clip cues the playhead there.
    if (ev.type === 'pointerup') {
        const c = cfg(st.root);
        const t = Math.min(Math.max(timeAt(st, ev.clientX, d.rect), c.start), c.end);
        cueAt(st, quantize(t, Math.min(c.step, 0.01)));
    }
}

function report(st, mode, s, e) {
    const now = performance.now();
    st.pending = [mode, s, e];
    const wait = REPORT_MS - (now - st.lastReport);
    if (wait <= 0) {
        flush(st);
    } else if (!st.reportTimer) {
        st.reportTimer = setTimeout(() => flush(st), wait);
    }
}

function flush(st) {
    if (st.reportTimer) {
        clearTimeout(st.reportTimer);
        st.reportTimer = 0;
    }
    if (!st.pending) return;
    const [mode, s, e] = st.pending;
    st.pending = null;
    st.lastReport = performance.now();
    send(st, 'OnDragFromJs', mode, s, e);
}

function send(st, method, mode, s, e) {
    if (!st.dotnet) return;
    try {
        const p = st.dotnet.invokeMethodAsync(method, mode, s, e);
        if (p && p.catch) p.catch(() => { /* component gone */ });
    } catch { /* component gone */ }
}

// ----------------------------------------------------------------------------- keyboard

const GRIP_KEYS = new Set(['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'PageUp', 'PageDown', 'Home', 'End']);

// Blazor handles the key; this only stops the page from scrolling under the arrow keys,
// and implements the keys of the play button, which cues a point inside the selection.
function onKeyDown(st, ev) {
    const root = st.root;
    const c = cfg(root);
    if (ev.target.closest('[data-trim-grip]')) {
        if (!c.disabled && GRIP_KEYS.has(ev.key)) ev.preventDefault();
        return;
    }
    if (ev.target.closest('[data-trim-play]') && !c.disabled) {
        const nudge = Math.max(c.step, 0.5);
        if (ev.key === 'ArrowLeft' || ev.key === 'ArrowRight') {
            ev.preventDefault();
            const from = st.cue ?? (st.audio ? st.audio.currentTime : c.start);
            const next = from + (ev.key === 'ArrowRight' ? nudge : -nudge);
            cueAt(st, Math.min(Math.max(next, c.start), c.end));
        } else if (ev.key === 'Home') {
            ev.preventDefault();
            cueAt(st, c.start);
        }
    }
}

// ----------------------------------------------------------------------------- playback

function playhead(st) {
    return st.root.querySelector('[data-trim-playhead]');
}

function showPlayhead(st, t) {
    const el = playhead(st);
    if (!el) return;
    const c = cfg(st.root);
    if (t == null || t < c.start - 1e-6 || t > c.end + 1e-6) {
        el.hidden = true;
        return;
    }
    el.hidden = false;
    el.style.left = pct(t, c.duration) + '%';
}

function ensureAudio(st) {
    const c = cfg(st.root);
    if (!c.source) return null;
    if (!st.audio || st.audio.dataset.src !== c.source) {
        if (st.audio) {
            try { st.audio.pause(); } catch { /* ignore */ }
        }
        const a = new Audio();
        a.preload = 'metadata';
        a.dataset.src = c.source;
        a.src = c.source;
        st.audio = a;
    }
    return st.audio;
}

function setButton(st) {
    const btn = st.root.querySelector('[data-trim-play]');
    if (!btn) return;
    const c = cfg(st.root);
    btn.setAttribute('aria-pressed', st.playing ? 'true' : 'false');
    btn.setAttribute('aria-label', st.playing ? c.labelPause : c.labelPlay);
    if (st.playing) st.root.setAttribute('data-playing', 'true');
    else st.root.removeAttribute('data-playing');
}

function cueAt(st, t) {
    const c = cfg(st.root);
    if (c.disabled) return;
    st.cue = Math.min(Math.max(t, c.start), c.end);
    if (st.playing && st.audio) {
        st.audio.currentTime = st.cue;
        scheduleEnd(st);
    }
    showPlayhead(st, st.cue);
}

function scheduleEnd(st) {
    clearTimeout(st.endTimer);
    if (!st.playing || !st.audio) return;
    const c = cfg(st.root);
    const rate = st.audio.playbackRate || 1;
    const ms = Math.max(0, (c.end - st.audio.currentTime) / rate) * 1000 + 15;
    st.endTimer = setTimeout(() => finish(st), ms);
}

function frame(st) {
    cancelAnimationFrame(st.raf);
    st.raf = 0;
    if (!st.playing || !st.audio) return;
    const c = cfg(st.root);
    const t = st.audio.currentTime;
    if (t >= c.end - 0.005) {
        finish(st);
        return;
    }
    if (st.visible) showPlayhead(st, t);
    st.raf = requestAnimationFrame(() => frame(st));
}

function finish(st) {
    const c = cfg(st.root);
    stopAudio(st, true);
    st.cue = null;
    showPlayhead(st, null);
    if (st.audio) {
        try { st.audio.currentTime = c.start; } catch { /* ignore */ }
    }
}

function stopAudio(st, update) {
    clearTimeout(st.endTimer);
    cancelAnimationFrame(st.raf);
    st.endTimer = 0;
    st.raf = 0;
    const wasPlaying = st.playing;
    st.playing = false;
    if (st.audio && wasPlaying) {
        try { st.audio.pause(); } catch { /* ignore */ }
    }
    if (update) setButton(st);
}

async function togglePlay(st) {
    const c = cfg(st.root);
    if (c.disabled) return;
    if (st.playing) {
        // Pause keeps the playhead as the cue point.
        st.cue = st.audio ? st.audio.currentTime : st.cue;
        stopAudio(st, true);
        showPlayhead(st, st.cue);
        return;
    }
    const a = ensureAudio(st);
    if (!a) return;
    let from = st.cue ?? c.start;
    if (from < c.start || from >= c.end - 0.02) from = c.start;
    try {
        a.currentTime = from;
        st.playing = true;
        setButton(st);
        await a.play();
    } catch {
        // Autoplay refused or the file failed to load: fall back to the idle state.
        st.playing = false;
        setButton(st);
        return;
    }
    if (!st.playing) return;
    scheduleEnd(st);
    frame(st);
}
