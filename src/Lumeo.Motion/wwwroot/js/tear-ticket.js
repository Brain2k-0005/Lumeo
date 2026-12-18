// Lumeo TearTicket: the tear gesture, the paper physics and the pointer tilt of a perforated ticket.
// The outline of the pieces (holes, notches, jitter) is computed in C# and arrives as CSS clip paths; this
// module only moves things. All per-frame work stays in requestAnimationFrame, nothing goes through a Blazor
// render. Blazor is told once, when the stub has come free and gone.
//
// Model: the stub is a rigid piece hinged at one end of the tear line. Pulling it turns it about the hinge by
// an angle theta. A paper bridge between two holes is stretched by the gap that opens at its position; it
// snaps once the gap passes `stretch` (so bridges far from the hinge give way first). The intact bridges hold
// the stub back by `resistance`. Once theta passes `tearAngle` the rest of the paper gives way and the stub
// drops under gravity. Released earlier, it springs back.

const instances = new Map();

const SVG_NS = 'http://www.w3.org/2000/svg';
const FALL_GRAVITY = 1900;       // px/s^2 in ticket space
const FALL_MAX_SECONDS = 1.15;
const SNAP_RECOIL_MS = 260;
const SCRIPT_MS = 700;
const FADE_MS = 240;
const MAX_THETA = 110 * Math.PI / 180;

const reduced = () => typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
const lerp = (a, b, t) => a + (b - a) * t;
const easeInOut = (t) => (t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2);

function hash(seed, a, b) {
  let x = (Math.imul(seed | 0, 73856093) ^ Math.imul(a, 19349663) ^ Math.imul(b, 83492791)) >>> 0;
  x ^= x >>> 13; x = Math.imul(x, 0x5bd1e995) >>> 0; x ^= x >>> 15;
  return (x & 0xffffff) / 0x1000000;
}

function pt(o, u, v) { return o.vertical ? { x: v, y: u } : { x: u, y: v }; }

// ---------------------------------------------------------------- lifecycle

export function init(el, opts, ref) {
  dispose(el);
  const scaleEl = el.querySelector('.lumeo-tt-scale');
  const tiltEl = el.querySelector('.lumeo-tt-tilt');
  const bodyEl = el.querySelector('.lumeo-tt-body');
  const stubEl = el.querySelector('.lumeo-tt-stub');
  const svg = el.querySelector('.lumeo-tt-bridges');
  if (!scaleEl || !tiltEl || !bodyEl || !stubEl || !svg) return;

  const inst = {
    el, ref, o: opts, scaleEl, tiltEl, bodyEl, stubEl, svg,
    scale: 1, phase: 'idle', theta: 0, omega: 0, thetaT: 0,
    sign: 1, hinge: { x: 0, y: 0 }, bridges: [], broken: [],
    drag: null, script: null, fall: null, fade: null,
    raf: 0, last: 0, disposed: false, visible: true,
    tilt: { x: 0, y: 0, tx: 0, ty: 0, active: false },
    cleanups: [],
  };
  instances.set(el, inst);

  buildBridges(inst);
  applyGeometry(inst);
  fit(inst);
  applyTilt(inst, true);

  const ro = new ResizeObserver(() => fit(inst));
  ro.observe(el);
  inst.cleanups.push(() => ro.disconnect());

  const io = new IntersectionObserver((entries) => {
    inst.visible = entries.some((e) => e.isIntersecting);
    if (inst.visible) schedule(inst);
  });
  io.observe(el);
  inst.cleanups.push(() => io.disconnect());

  const onMove = (e) => pointerMoved(inst, e);
  window.addEventListener('pointermove', onMove, { passive: true });
  inst.cleanups.push(() => window.removeEventListener('pointermove', onMove));

  const onDown = (e) => dragStart(inst, e);
  stubEl.addEventListener('pointerdown', onDown);
  inst.cleanups.push(() => stubEl.removeEventListener('pointerdown', onDown));
  const onDragMove = (e) => dragMove(inst, e);
  const onDragEnd = (e) => dragEnd(inst, e);
  stubEl.addEventListener('pointermove', onDragMove);
  stubEl.addEventListener('pointerup', onDragEnd);
  stubEl.addEventListener('pointercancel', onDragEnd);
  stubEl.addEventListener('lostpointercapture', onDragEnd);
  inst.cleanups.push(() => {
    stubEl.removeEventListener('pointermove', onDragMove);
    stubEl.removeEventListener('pointerup', onDragEnd);
    stubEl.removeEventListener('pointercancel', onDragEnd);
    stubEl.removeEventListener('lostpointercapture', onDragEnd);
  });
  const onKey = (e) => { if (e.key === ' ' || e.key === 'Enter') e.preventDefault(); };
  stubEl.addEventListener('keydown', onKey);
  inst.cleanups.push(() => stubEl.removeEventListener('keydown', onKey));

  if (opts.torn) goneNow(inst);
}

export function configure(el, opts) {
  const inst = instances.get(el);
  if (!inst) return;
  const wasTorn = inst.phase === 'gone';
  const interrupted = inst.phase !== 'idle' && inst.phase !== 'gone';
  inst.o = opts;
  if (interrupted) resetStub(inst, false);
  buildBridges(inst);
  applyGeometry(inst);
  fit(inst);
  applyTilt(inst, true);
  if (wasTorn) goneNow(inst);
}

export function setTorn(el, torn) {
  const inst = instances.get(el);
  if (!inst) return;
  if (torn) {
    if (inst.phase !== 'gone') goneNow(inst);
  } else {
    resetStub(inst, true);
  }
}

export function tear(el) {
  const inst = instances.get(el);
  if (!inst || inst.o.disabled || inst.phase !== 'idle') return;
  if (reduced()) { startFade(inst); return; }
  chooseHinge(inst, 1);
  inst.script = { t0: 0, dur: SCRIPT_MS };
  inst.phase = 'script';
  inst.last = 0;
  schedule(inst);
}

export function dispose(el) {
  const inst = instances.get(el);
  if (!inst) return;
  inst.disposed = true;
  if (inst.raf) cancelAnimationFrame(inst.raf);
  for (const c of inst.cleanups) { try { c(); } catch { /* ignore */ } }
  try {
    inst.stubEl.style.transform = ''; inst.stubEl.style.opacity = ''; inst.stubEl.style.visibility = '';
    inst.tiltEl.style.transform = ''; inst.scaleEl.style.transform = '';
    inst.svg.replaceChildren();
    el.removeAttribute('data-phase');
  } catch { /* ignore */ }
  instances.delete(el);
}

// ---------------------------------------------------------------- geometry / setup

function applyGeometry(inst) {
  const { o, stubEl } = inst;
  inst.bridges = o.bridges.map((b, i) => ({
    v0: b[0], v1: b[1], vm: (b[0] + b[1]) / 2, len: b[1] - b[0],
    k: 0.85 + hash(o.seed, i, 99) * 0.35,
  }));
  inst.broken = inst.bridges.map(() => null);
  stubEl.style.touchAction = 'none';
}

function buildBridges(inst) {
  const { svg, bridges } = inst;
  svg.replaceChildren();
  inst.bridgeEls = [];
  const n = inst.o.bridges.length;
  for (let i = 0; i < n; i++) {
    const paper = document.createElementNS(SVG_NS, 'path');
    paper.setAttribute('class', 'lumeo-tt-bridge');
    const fibres = document.createElementNS(SVG_NS, 'path');
    fibres.setAttribute('class', 'lumeo-tt-fibres');
    svg.append(paper, fibres);
    inst.bridgeEls.push({ paper, fibres });
  }
  svg.style.display = 'none';
}

function fit(inst) {
  const { el, o, scaleEl } = inst;
  const w = el.clientWidth;
  if (!w || !o.width) return;
  inst.scale = clamp(w / o.width, 0.05, 4);
  scaleEl.style.transform = `scale(${inst.scale})`;
}

function chooseHinge(inst, sign) {
  const { o } = inst;
  inst.sign = sign;
  const vHinge = o.vertical ? (sign > 0 ? 0 : o.lineLength) : (sign > 0 ? o.lineLength : 0);
  inst.hinge = pt(o, o.tearU, vHinge);
  inst.hingeV = vHinge;
  inst.stubEl.style.transformOrigin = `${inst.hinge.x - o.stubBox[0]}px ${inst.hinge.y - o.stubBox[1]}px`;
}

function intactFraction(inst) {
  let total = 0, intact = 0;
  inst.bridges.forEach((b, i) => { total += b.len; if (!inst.broken[i]) intact += b.len; });
  return total > 0 ? intact / total : 0;
}

// ---------------------------------------------------------------- stub kinematics

// Where a point of the tear line ends up on the (rotated, moved) stub.
function stubPoint(inst, p) {
  const h = inst.hinge;
  const rot = inst.sign * inst.theta + (inst.fall ? inst.fall.rot : 0);
  const c = Math.cos(rot), s = Math.sin(rot);
  const dx = p.x - h.x, dy = p.y - h.y;
  const tx = inst.fall ? inst.fall.x : 0, ty = inst.fall ? inst.fall.y : 0;
  return { x: h.x + tx + dx * c - dy * s, y: h.y + ty + dx * s + dy * c };
}

function renderStub(inst) {
  const rot = inst.sign * inst.theta + (inst.fall ? inst.fall.rot : 0);
  const tx = inst.fall ? inst.fall.x : 0, ty = inst.fall ? inst.fall.y : 0;
  inst.stubEl.style.transform = (tx || ty || rot) ? `translate(${tx}px, ${ty}px) rotate(${rot}rad)` : '';
}

function renderBridges(inst, now) {
  const { o, bridges, bridgeEls, svg } = inst;
  let any = false;
  const fix = (n) => Math.round(n * 100) / 100;
  for (let i = 0; i < bridges.length; i++) {
    const b = bridges[i];
    const els = bridgeEls[i];
    const intact = !inst.broken[i];
    const snap = inst.broken[i];
    const recoil = snap ? clamp(1 - (now - snap.at) / SNAP_RECOIL_MS, 0, 1) : 0;
    if (!intact && recoil <= 0) { els.paper.removeAttribute('d'); els.fibres.removeAttribute('d'); continue; }
    if (inst.theta < 1e-4 && !inst.fall && intact) { els.paper.removeAttribute('d'); els.fibres.removeAttribute('d'); continue; }
    any = true;
    const b0 = pt(o, o.tearU, b.v0), b1 = pt(o, o.tearU, b.v1);
    const s0 = stubPoint(inst, b0), s1 = stubPoint(inst, b1);
    const mb = { x: (b0.x + b1.x) / 2, y: (b0.y + b1.y) / 2 };
    const ms = { x: (s0.x + s1.x) / 2, y: (s0.y + s1.y) / 2 };
    const gap = Math.hypot(ms.x - mb.x, ms.y - mb.y);
    if (intact) {
      const s = clamp(gap / (o.stretch * b.k), 0, 1);
      const shrink = 1 - 1.15 * s;
      const c = { x: (mb.x + ms.x) / 2, y: (mb.y + ms.y) / 2 };
      const q0 = { x: c.x + ((b0.x + s0.x) / 2 - c.x) * shrink, y: c.y + ((b0.y + s0.y) / 2 - c.y) * shrink };
      const q1 = { x: c.x + ((b1.x + s1.x) / 2 - c.x) * shrink, y: c.y + ((b1.y + s1.y) / 2 - c.y) * shrink };
      els.paper.setAttribute('d',
        `M${fix(b0.x)} ${fix(b0.y)}Q${fix(q0.x)} ${fix(q0.y)} ${fix(s0.x)} ${fix(s0.y)}L${fix(s1.x)} ${fix(s1.y)}Q${fix(q1.x)} ${fix(q1.y)} ${fix(b1.x)} ${fix(b1.y)}Z`);
      // A few fibres inside the bridge, drawn as converging threads that fade in as the paper stretches.
      let fd = '';
      for (const f of [0.22, 0.5, 0.78]) {
        const bf = { x: lerp(b0.x, b1.x, f), y: lerp(b0.y, b1.y, f) };
        const sf = { x: lerp(s0.x, s1.x, f), y: lerp(s0.y, s1.y, f) };
        const mid = { x: (bf.x + sf.x) / 2, y: (bf.y + sf.y) / 2 };
        const cp = { x: lerp(mid.x, c.x, 0.9 * s), y: lerp(mid.y, c.y, 0.9 * s) };
        fd += `M${fix(bf.x)} ${fix(bf.y)}Q${fix(cp.x)} ${fix(cp.y)} ${fix(sf.x)} ${fix(sf.y)}`;
      }
      els.fibres.setAttribute('d', fd);
      els.fibres.style.opacity = String(0.25 + 0.75 * s);
    } else {
      // The two halves of a snapped bridge recoil to their own side.
      const dx = ms.x - mb.x, dy = ms.y - mb.y;
      const len = Math.hypot(dx, dy) || 1;
      const ux = dx / len, uy = dy / len;
      const reach = Math.min(snap.gap, Math.max(len / 2, 2)) * 0.9 * recoil;
      const a = { x: mb.x + ux * reach, y: mb.y + uy * reach };
      const bb = { x: ms.x - ux * reach, y: ms.y - uy * reach };
      els.paper.setAttribute('d',
        `M${fix(b0.x)} ${fix(b0.y)}L${fix(a.x)} ${fix(a.y)}L${fix(b1.x)} ${fix(b1.y)}Z` +
        `M${fix(s0.x)} ${fix(s0.y)}L${fix(bb.x)} ${fix(bb.y)}L${fix(s1.x)} ${fix(s1.y)}Z`);
      els.fibres.removeAttribute('d');
    }
  }
  svg.style.display = any ? '' : 'none';
}

// ---------------------------------------------------------------- the frame loop

function schedule(inst) {
  if (inst.raf || inst.disposed) return;
  inst.raf = requestAnimationFrame((t) => tick(inst, t));
}

function needsFrame(inst, now) {
  if (inst.phase !== 'idle' && inst.phase !== 'gone') return true;
  if (inst.tilt.active) return true;
  return inst.broken.some((b) => b && now - b.at < SNAP_RECOIL_MS);
}

function tick(inst, now) {
  inst.raf = 0;
  if (inst.disposed) return;
  const dt = inst.last ? Math.min(0.05, (now - inst.last) / 1000) : 1 / 60;
  inst.last = now;

  if (inst.visible || inst.phase !== 'idle') {
    stepPhase(inst, now, dt);
    stepTilt(inst, dt);
    renderStub(inst);
    renderBridges(inst, now);
  }
  if (inst.phase === 'idle' || inst.phase === 'gone') { inst.last = 0; }
  if (needsFrame(inst, now)) schedule(inst);
}

function snapBridges(inst, now) {
  const { o } = inst;
  for (let i = 0; i < inst.bridges.length; i++) {
    if (inst.broken[i]) continue;
    const b = inst.bridges[i];
    const mb = pt(o, o.tearU, b.vm);
    const ms = stubPoint(inst, mb);
    const gap = Math.hypot(ms.x - mb.x, ms.y - mb.y);
    if (gap >= o.stretch * b.k) inst.broken[i] = { at: now, gap: o.stretch * b.k };
  }
}

function snapAll(inst, now) {
  for (let i = 0; i < inst.bridges.length; i++) {
    if (!inst.broken[i]) {
      const b = inst.bridges[i];
      const mb = pt(inst.o, inst.o.tearU, b.vm);
      const ms = stubPoint(inst, mb);
      inst.broken[i] = { at: now, gap: Math.max(2, Math.hypot(ms.x - mb.x, ms.y - mb.y)) };
    }
  }
}

function stepPhase(inst, now, dt) {
  const { o } = inst;
  const tearRad = o.tearAngle * Math.PI / 180;
  switch (inst.phase) {
    case 'drag': {
      const frac = intactFraction(inst);
      const goal = clamp(inst.thetaT, 0, MAX_THETA) * (1 - o.resistance * frac);
      const prev = inst.theta;
      inst.theta += (goal - inst.theta) * (1 - Math.exp(-dt / 0.045));
      inst.omega = lerp(inst.omega, dt > 0 ? (inst.theta - prev) / dt : 0, 0.4);
      snapBridges(inst, now);
      if (inst.theta >= tearRad) free(inst, now);
      break;
    }
    case 'script': {
      if (!inst.script.t0) inst.script.t0 = now;
      const t = clamp((now - inst.script.t0) / inst.script.dur, 0, 1);
      const prev = inst.theta;
      inst.theta = easeInOut(t) * tearRad * 1.12;
      inst.omega = dt > 0 ? (inst.theta - prev) / dt : 0;
      snapBridges(inst, now);
      if (inst.theta >= tearRad || t >= 1) free(inst, now);
      break;
    }
    case 'spring': {
      // A lightly underdamped spring back to rest.
      const k = 260, c = 17;
      inst.omega += (-k * inst.theta - c * inst.omega) * dt;
      inst.theta = Math.max(0, inst.theta + inst.omega * dt);
      if (inst.theta === 0 && inst.omega < 0) inst.omega = 0;
      if (Math.abs(inst.theta) < 0.002 && Math.abs(inst.omega) < 0.05) { inst.theta = 0; inst.omega = 0; inst.phase = 'idle'; }
      break;
    }
    case 'fall': {
      const f = inst.fall;
      f.t += dt;
      f.vy += FALL_GRAVITY * dt;
      f.x += f.vx * dt;
      f.y += f.vy * dt;
      f.rot += f.w * dt;
      const fadeStart = FALL_MAX_SECONDS * 0.55;
      inst.stubEl.style.opacity = String(clamp(1 - (f.t - fadeStart) / (FALL_MAX_SECONDS - fadeStart), 0, 1));
      if (f.t >= FALL_MAX_SECONDS || f.y > o.height * 1.4) { goneNow(inst); notifyTorn(inst); }
      break;
    }
    case 'fade': {
      const t = clamp((now - inst.fade.t0) / FADE_MS, 0, 1);
      inst.stubEl.style.opacity = String(1 - t);
      if (t >= 1) { goneNow(inst); notifyTorn(inst); }
      break;
    }
    default: break;
  }
}

function free(inst, now) {
  snapAll(inst, now);
  inst.drag = inst.drag ? { ...inst.drag, released: true } : null;
  if (reduced()) { startFade(inst); return; }
  const o = inst.o;
  const outward = o.vertical ? { x: 0, y: 1 } : { x: 1, y: 0 };
  const w = Math.max(Math.abs(inst.omega), 2.6) * inst.sign;
  inst.fall = {
    t: 0, x: 0, y: 0, rot: 0, w,
    vx: outward.x * 150 + (o.vertical ? 0 : 0), vy: outward.y * 150 - 140,
  };
  inst.phase = 'fall';
}

function startFade(inst) {
  inst.phase = 'fade';
  inst.fade = { t0: performance.now() };
  schedule(inst);
}

function goneNow(inst) {
  inst.phase = 'gone';
  inst.fall = null; inst.script = null; inst.fade = null; inst.drag = null;
  inst.theta = 0; inst.omega = 0;
  inst.stubEl.style.transform = '';
  inst.stubEl.style.opacity = '';
  inst.stubEl.style.visibility = 'hidden';
  inst.svg.style.display = 'none';
  inst.el.setAttribute('data-phase', 'gone');
}

function resetStub(inst, animate) {
  if (inst.raf) { cancelAnimationFrame(inst.raf); inst.raf = 0; }
  inst.phase = 'idle';
  inst.fall = null; inst.script = null; inst.fade = null; inst.drag = null;
  inst.theta = 0; inst.omega = 0; inst.thetaT = 0;
  inst.broken = inst.bridges.map(() => null);
  inst.stubEl.style.transform = '';
  inst.stubEl.style.visibility = '';
  inst.svg.style.display = 'none';
  inst.el.removeAttribute('data-phase');
  if (animate && !reduced()) {
    inst.stubEl.style.transition = 'none';
    inst.stubEl.style.opacity = '0';
    requestAnimationFrame(() => {
      if (inst.disposed) return;
      inst.stubEl.style.transition = `opacity ${FADE_MS + 120}ms ease`;
      inst.stubEl.style.opacity = '1';
      setTimeout(() => { if (!inst.disposed) { inst.stubEl.style.transition = ''; inst.stubEl.style.opacity = ''; } }, FADE_MS + 200);
    });
  } else {
    inst.stubEl.style.opacity = '';
  }
}

function notifyTorn(inst) {
  try { inst.ref?.invokeMethodAsync('NotifyTorn').catch(() => { }); } catch { /* disposed */ }
}

// ---------------------------------------------------------------- the pull

function dragStart(inst, e) {
  if (inst.disposed || inst.o.disabled || inst.phase !== 'idle' && inst.phase !== 'spring') return;
  if (e.pointerType === 'mouse' && e.button !== 0) return;
  if (e.target.closest && e.target.closest('a, button, input, select, textarea, [data-no-tear]')) return;
  const rect = inst.el.getBoundingClientRect();
  if (!rect.width || !rect.height) return;
  const o = inst.o;
  const fx = (e.clientX - rect.left) / rect.width, fy = (e.clientY - rect.top) / rect.height;
  const grabV = o.vertical ? fx * o.lineLength : fy * o.lineLength;
  // The hinge is the end of the tear line farther from where the stub was grabbed.
  const nearStart = grabV < o.lineLength / 2;
  const sign = o.vertical ? (nearStart ? -1 : 1) : (nearStart ? 1 : -1);
  if (inst.phase === 'spring') { inst.theta = Math.max(0, inst.theta); }
  chooseHinge(inst, sign);
  inst.drag = {
    id: e.pointerId, cx: e.clientX, cy: e.clientY,
    g: { x: clamp(fx, 0, 1) * o.width, y: clamp(fy, 0, 1) * o.height },
    released: false,
  };
  inst.thetaT = inst.theta;
  inst.phase = 'drag';
  inst.last = 0;
  try { inst.stubEl.setPointerCapture(e.pointerId); } catch { /* not capturable */ }
  inst.el.setAttribute('data-phase', 'drag');
  e.preventDefault();
  schedule(inst);
}

function dragMove(inst, e) {
  const d = inst.drag;
  if (!d || d.released || inst.phase !== 'drag' || e.pointerId !== d.id) return;
  const rest = (inst.o.rotate || 0) * Math.PI / 180;
  const cdx = (e.clientX - d.cx) / inst.scale, cdy = (e.clientY - d.cy) / inst.scale;
  const c = Math.cos(-rest), s = Math.sin(-rest);
  const dx = cdx * c - cdy * s, dy = cdx * s + cdy * c;
  const h = inst.hinge;
  const a = { x: d.g.x - h.x, y: d.g.y - h.y };
  const b = { x: d.g.x + dx - h.x, y: d.g.y + dy - h.y };
  if (Math.hypot(a.x, a.y) < 1e-3 || Math.hypot(b.x, b.y) < 1e-3) return;
  const ang = Math.atan2(a.x * b.y - a.y * b.x, a.x * b.x + a.y * b.y);
  inst.thetaT = inst.sign * ang;
  schedule(inst);
}

function dragEnd(inst, e) {
  const d = inst.drag;
  if (!d || e.pointerId !== d.id && e.type !== 'lostpointercapture') return;
  if (d.released) { inst.drag = null; return; }
  inst.drag = null;
  try { inst.stubEl.releasePointerCapture(d.id); } catch { /* already released */ }
  if (inst.phase === 'drag') {
    inst.phase = inst.theta > 1e-3 ? 'spring' : 'idle';
    if (inst.phase === 'idle') inst.theta = 0;
    inst.last = 0;
    schedule(inst);
  }
  if (inst.phase !== 'drag') inst.el.removeAttribute('data-phase');
}

// ---------------------------------------------------------------- tilt

function pointerMoved(inst, e) {
  const o = inst.o;
  if (!o.tilt || o.tiltMax <= 0 || reduced() || !inst.visible || e.pointerType === 'touch') return;
  const r = inst.el.getBoundingClientRect();
  if (!r.width) return;
  const cx = r.left + r.width / 2, cy = r.top + r.height / 2;
  const hw = r.width / 2 + o.tiltReach, hh = r.height / 2 + o.tiltReach;
  const nx = (e.clientX - cx) / hw, ny = (e.clientY - cy) / hh;
  const inside = Math.abs(nx) <= 1 && Math.abs(ny) <= 1;
  inst.tilt.tx = inside ? clamp(nx, -1, 1) : 0;
  inst.tilt.ty = inside ? clamp(ny, -1, 1) : 0;
  inst.tilt.active = true;
  schedule(inst);
}

function stepTilt(inst, dt) {
  const t = inst.tilt;
  if (!t.active) return;
  const k = 1 - Math.exp(-dt / 0.09);
  t.x += (t.tx - t.x) * k;
  t.y += (t.ty - t.y) * k;
  if (Math.abs(t.tx - t.x) < 0.002 && Math.abs(t.ty - t.y) < 0.002) { t.x = t.tx; t.y = t.ty; t.active = false; }
  applyTilt(inst, false);
}

function applyTilt(inst, reset) {
  const { o, tiltEl, tilt } = inst;
  if (reset) { tilt.x = tilt.y = tilt.tx = tilt.ty = 0; tilt.active = false; }
  const on = o.tilt && !reduced();
  const rx = on ? -tilt.y * o.tiltMax : 0, ry = on ? tilt.x * o.tiltMax : 0;
  tiltEl.style.transform = `perspective(${o.perspective}px) rotateX(${rx.toFixed(3)}deg) rotateY(${ry.toFixed(3)}deg) rotate(${o.rotate || 0}deg)`;
  tiltEl.style.setProperty('--lumeo-tt-px', `${(-tilt.x * o.parallax).toFixed(2)}px`);
  tiltEl.style.setProperty('--lumeo-tt-py', `${(-tilt.y * o.parallax).toFixed(2)}px`);
}
