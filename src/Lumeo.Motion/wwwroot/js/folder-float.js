// FolderFloat: the "zero-gravity world" for the notes that float out of a folder.
//
// Blazor renders the folder and pills; the rise and fall of the pills while the folder opens and closes is a
// CSS transition. Once the pills have landed this module takes over their transforms and runs a tiny 2D
// physics loop (requestAnimationFrame, no Blazor round trips): drifting currents, wall bounces, box-to-box
// collisions, and dragging/throwing of single pills. The loop runs only while the folder is open, on screen and
// the tab is visible. Reduced motion never starts it.

const states = new WeakMap();

const MAX_BODIES = 40;
const STEP = 1 / 60;
const DRAG = 0.9;       // linear damping per second
const MAX_SPEED = 900;  // px/s
const TOSS_WINDOW = 90; // ms of pointer history used for the throw velocity

const reduceQuery = typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : null;
const reduced = () => !!(reduceQuery && reduceQuery.matches);
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

function notify(s, method, ...args) {
  if (!s.dotnet) return;
  try {
    const p = s.dotnet.invokeMethodAsync(method, ...args);
    if (p && p.catch) p.catch(() => { });
  } catch { /* the circuit is gone */ }
}

const transformOf = (x, y, r) => `translate(${x.toFixed(2)}px, ${y.toFixed(2)}px) translate(-50%, -50%) rotate(${r.toFixed(2)}deg)`;

function buildBodies(s) {
  const pills = Array.from(s.cloud.querySelectorAll('.lumeo-ff-pill')).slice(0, MAX_BODIES);
  let top = Infinity;
  s.bodies = pills.map((el, i) => {
    const w = parseFloat(el.dataset.w) || 80;
    const h = parseFloat(el.dataset.h) || 34;
    const x = parseFloat(el.dataset.x) || 0;
    const y = -(parseFloat(el.dataset.y) || 0);
    top = Math.min(top, y - h / 2);
    return {
      el, x, y, w, h, hw: w / 2, hh: h / 2, vx: 0, vy: 0, r: parseFloat(el.dataset.r) || 0,
      base: parseFloat(el.dataset.r) || 0, p1: (i * 2.399) % 6.283, p2: (i * 1.713 + 1) % 6.283,
      f1: 0.55 + (i % 5) * 0.11, f2: 0.31 + (i % 3) * 0.13, drag: false,
    };
  });
  const o = s.opts;
  s.bounds = {
    left: -o.spread, right: o.spread,
    top: (isFinite(top) ? top : -80) - 36,
    bottom: -Math.max(6, o.lift * 0.5),
  };
}

function step(s, dt) {
  const bodies = s.bodies;
  const b = s.bounds;
  const drift = s.opts.drift;
  s.time += dt;
  const t = s.time;
  const damp = Math.exp(-DRAG * dt);
  for (const o of bodies) {
    if (o.drag) continue;
    if (drift > 0) {
      const ax = (Math.sin(t * o.f1 + o.p1) + Math.sin(t * o.f2 * 1.7 + o.p2)) * 0.5 * drift * 70;
      const ay = (Math.cos(t * o.f2 + o.p2) + Math.sin(t * o.f1 * 1.3 + o.p1)) * 0.5 * drift * 70;
      o.vx += ax * dt;
      o.vy += ay * dt;
    }
    o.vx *= damp;
    o.vy *= damp;
    const sp = Math.hypot(o.vx, o.vy);
    if (sp > MAX_SPEED) { o.vx = (o.vx / sp) * MAX_SPEED; o.vy = (o.vy / sp) * MAX_SPEED; }
    o.x += o.vx * dt;
    o.y += o.vy * dt;
  }
  // walls
  for (const o of bodies) {
    if (o.x - o.hw < b.left) { o.x = b.left + o.hw; o.vx = Math.abs(o.vx) * 0.7; }
    if (o.x + o.hw > b.right) { o.x = b.right - o.hw; o.vx = -Math.abs(o.vx) * 0.7; }
    if (o.y - o.hh < b.top) { o.y = b.top + o.hh; o.vy = Math.abs(o.vy) * 0.7; }
    if (o.y + o.hh > b.bottom) { o.y = b.bottom - o.hh; o.vy = -Math.abs(o.vy) * 0.7; }
  }
  // pill-to-pill collisions (axis-aligned boxes, separated along the shallower overlap)
  for (let i = 0; i < bodies.length; i++) {
    const a = bodies[i];
    for (let j = i + 1; j < bodies.length; j++) {
      const c = bodies[j];
      const dx = c.x - a.x;
      const dy = c.y - a.y;
      const ox = a.hw + c.hw - Math.abs(dx);
      if (ox <= 0) continue;
      const oy = a.hh + c.hh - Math.abs(dy);
      if (oy <= 0) continue;
      const wa = a.drag ? 0 : 1;
      const wc = c.drag ? 0 : 1;
      const wsum = wa + wc;
      if (wsum === 0) continue;
      if (ox < oy) {
        const dir = dx >= 0 ? 1 : -1;
        a.x -= dir * ox * (wa / wsum);
        c.x += dir * ox * (wc / wsum);
        const rel = (c.vx - a.vx) * dir;
        if (rel < 0) {
          const imp = -rel * 1.55;
          if (wa) a.vx -= dir * imp * (wa / wsum) * 1;
          if (wc) c.vx += dir * imp * (wc / wsum) * 1;
        }
      } else {
        const dir = dy >= 0 ? 1 : -1;
        a.y -= dir * oy * (wa / wsum);
        c.y += dir * oy * (wc / wsum);
        const rel = (c.vy - a.vy) * dir;
        if (rel < 0) {
          const imp = -rel * 1.55;
          if (wa) a.vy -= dir * imp * (wa / wsum);
          if (wc) c.vy += dir * imp * (wc / wsum);
        }
      }
    }
  }
}

function render(s) {
  const tilt = s.opts.tilt;
  for (const o of s.bodies) {
    const lean = clamp(o.vx * 0.05, -tilt, tilt);
    o.r = o.base * 0.6 + lean;
    o.el.style.transform = transformOf(o.x, o.y, o.r);
  }
}

function frame(s, ts) {
  s.raf = 0;
  if (!s.live) return;
  if (!s.last) s.last = ts;
  const dt = Math.min(0.05, (ts - s.last) / 1000);
  s.last = ts;
  s.acc += dt;
  let n = 0;
  while (s.acc >= STEP && n < 4) { step(s, STEP); s.acc -= STEP; n++; }
  render(s);
  s.raf = requestAnimationFrame(t => frame(s, t));
}

function wantsLive(s) {
  return s.open && s.landed && s.opts.physics && !reduced() && s.visible && !document.hidden && s.bodies.length > 0;
}

function reconcile(s) {
  const want = wantsLive(s);
  if (want && !s.live) {
    s.live = true;
    s.last = 0;
    s.acc = 0;
    s.stage.setAttribute('data-live', 'true');
    render(s);
    s.raf = requestAnimationFrame(t => frame(s, t));
  } else if (!want && s.live) {
    s.live = false;
    if (s.raf) { cancelAnimationFrame(s.raf); s.raf = 0; }
    // Keep the bodies where they are while merely paused (off screen or hidden tab); a close hands them back to CSS.
    if (!s.open) release(s);
  }
}

function release(s) {
  s.stage.removeAttribute('data-live');
  for (const o of s.bodies) { o.el.style.transform = ''; o.vx = o.vy = 0; o.drag = false; }
  s.drag = null;
}

function land(s) {
  if (s.landTimer) { clearTimeout(s.landTimer); s.landTimer = 0; }
  s.landed = false;
  if (!s.open) return;
  const n = Math.min(MAX_BODIES, s.cloud.querySelectorAll('.lumeo-ff-pill').length);
  const o = s.opts;
  const delay = reduced() ? 0 : o.openDuration + Math.max(0, n - 1) * o.stagger + 30;
  s.landTimer = setTimeout(() => {
    s.landTimer = 0;
    if (!s.open) return;
    buildBodies(s);
    s.landed = true;
    reconcile(s);
  }, delay);
}

// ---------------------------------------------------------------- pointer drag

function stagePoint(s, e) {
  const r = s.stage.getBoundingClientRect();
  return { x: e.clientX - (r.left + r.width / 2), y: e.clientY - r.top };
}

function onPointerDown(s, e) {
  if (!s.live || e.button > 0) return;
  const el = e.target.closest && e.target.closest('.lumeo-ff-pill');
  if (!el || !s.cloud.contains(el)) return;
  const body = s.bodies.find(b => b.el === el);
  if (!body) return;
  const p = stagePoint(s, e);
  s.drag = { body, id: e.pointerId, ox: body.x - p.x, oy: body.y - p.y, sx: e.clientX, sy: e.clientY, moved: false, hist: [{ t: performance.now(), x: body.x, y: body.y }] };
  body.drag = true;
  body.vx = body.vy = 0;
  try { el.setPointerCapture(e.pointerId); } catch { /* not capturable */ }
}

function onPointerMove(s, e) {
  const d = s.drag;
  if (!d || e.pointerId !== d.id) return;
  if (!d.moved && Math.hypot(e.clientX - d.sx, e.clientY - d.sy) > 4) { d.moved = true; d.body.el.setAttribute('data-dragging', 'true'); }
  if (!d.moved) return;
  const p = stagePoint(s, e);
  const b = s.bounds;
  const o = d.body;
  o.x = clamp(p.x + d.ox, b.left + o.hw, b.right - o.hw);
  o.y = clamp(p.y + d.oy, b.top + o.hh, b.bottom - o.hh);
  const now = performance.now();
  d.hist.push({ t: now, x: o.x, y: o.y });
  while (d.hist.length > 2 && now - d.hist[0].t > TOSS_WINDOW * 2) d.hist.shift();
  if (!s.raf && s.live) render(s);
}

function endDrag(s, e, cancelled) {
  const d = s.drag;
  if (!d || (e && e.pointerId !== d.id)) return;
  const o = d.body;
  o.drag = false;
  o.el.removeAttribute('data-dragging');
  try { o.el.releasePointerCapture(d.id); } catch { /* already released */ }
  if (d.moved) {
    s.suppressClick = true;
    setTimeout(() => { s.suppressClick = false; }, 0);
    if (!cancelled) {
      const now = performance.now();
      const ref = d.hist.find(h => now - h.t <= TOSS_WINDOW) || d.hist[0];
      const dtm = Math.max(16, now - ref.t) / 1000;
      o.vx = clamp((o.x - ref.x) / dtm, -MAX_SPEED, MAX_SPEED);
      o.vy = clamp((o.y - ref.y) / dtm, -MAX_SPEED, MAX_SPEED);
    }
  }
  s.drag = null;
}

// ---------------------------------------------------------------- keyboard / outside press

const NAV_KEYS = new Set(['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Home', 'End']);

function onKeyDown(s, e) {
  // Arrow keys inside the cloud must not scroll the page; the component handles the focus move itself.
  if (NAV_KEYS.has(e.key) && e.target.closest && e.target.closest('.lumeo-ff-pill')) e.preventDefault();
}

function onOutside(s, e) {
  if (!s.open || s.opts.trigger !== 'click') return;
  if (s.stage.contains(e.target)) return;
  notify(s, 'OnOutsidePress');
}

// ---------------------------------------------------------------- public API

export function init(stage, cloud, opts, dotnet) {
  dispose(stage);
  const s = {
    stage, cloud, opts: normalise(opts), dotnet, open: false, landed: false, live: false, visible: true,
    bodies: [], bounds: { left: -100, right: 100, top: -100, bottom: -10 }, raf: 0, last: 0, acc: 0, time: Math.random() * 100,
    drag: null, suppressClick: false, landTimer: 0, cleanup: [],
  };
  states.set(stage, s);
  const on = (target, type, fn, opt) => { target.addEventListener(type, fn, opt); s.cleanup.push(() => target.removeEventListener(type, fn, opt)); };

  on(cloud, 'pointerdown', e => onPointerDown(s, e));
  on(cloud, 'pointermove', e => onPointerMove(s, e));
  on(cloud, 'pointerup', e => endDrag(s, e, false));
  on(cloud, 'pointercancel', e => endDrag(s, e, true));
  on(cloud, 'click', e => { if (s.suppressClick) { e.preventDefault(); e.stopPropagation(); } }, true);
  on(stage, 'keydown', e => onKeyDown(s, e));
  on(document, 'pointerdown', e => onOutside(s, e), true);
  on(document, 'visibilitychange', () => reconcile(s));
  if (reduceQuery && reduceQuery.addEventListener) on(reduceQuery, 'change', () => reconcile(s));

  if (typeof IntersectionObserver === 'function') {
    s.io = new IntersectionObserver(entries => {
      for (const en of entries) s.visible = en.isIntersecting;
      reconcile(s);
    });
    s.io.observe(stage);
  }
}

function normalise(o) {
  return {
    physics: !!o.physics,
    drift: clamp(+o.drift || 0, 0, 5),
    spread: Math.max(40, +o.spread || 180),
    lift: Math.max(0, +o.lift || 0),
    tilt: Math.max(0, +o.tilt || 0),
    openDuration: Math.max(0, +o.openDuration || 0),
    stagger: Math.max(0, +o.stagger || 0),
    trigger: o.trigger === 'click' ? 'click' : 'hover',
  };
}

export function update(stage, opts) {
  const s = states.get(stage);
  if (!s) return;
  s.opts = normalise(opts);
  if (s.landed) { buildBodiesKeep(s); if (s.live) render(s); }
  reconcile(s);
}

// Re-read sizes after an option change without teleporting the pills.
function buildBodiesKeep(s) {
  const old = new Map(s.bodies.map(b => [b.el, b]));
  buildBodies(s);
  for (const b of s.bodies) {
    const prev = old.get(b.el);
    if (prev) { b.x = prev.x; b.y = prev.y; b.vx = prev.vx; b.vy = prev.vy; b.drag = prev.drag; }
  }
}

export function setOpen(stage, open) {
  const s = states.get(stage);
  if (!s) return;
  open = !!open;
  if (s.open === open) return;
  s.open = open;
  if (open) {
    land(s);
  } else {
    if (s.landTimer) { clearTimeout(s.landTimer); s.landTimer = 0; }
    s.landed = false;
    if (s.live) { s.live = false; if (s.raf) { cancelAnimationFrame(s.raf); s.raf = 0; } }
    release(s);
  }
}

export function dispose(stage) {
  const s = states.get(stage);
  if (!s) return;
  if (s.raf) cancelAnimationFrame(s.raf);
  if (s.landTimer) clearTimeout(s.landTimer);
  if (s.io) s.io.disconnect();
  for (const fn of s.cleanup) { try { fn(); } catch { /* ignore */ } }
  s.dotnet = null;
  states.delete(stage);
}
