// Lumeo ReceiptPrinter: feeds the paper out of the slot line by line, lets it be torn off by a drag, a flick,
// a click or the keyboard, and lays out a clean copy of the receipt for the browser's print dialog.
// The markup of the receipt comes from Blazor (and is complete in the DOM from the start); this module only
// moves the paper. All per-frame work stays in requestAnimationFrame, nothing goes through a Blazor render
// per frame, and the loop pauses while the printer is off screen or the tab is hidden.

const instances = new Map();

const FEED_PX_PER_SECOND = 230;     // at speed 1
const LINE_PAUSE_SECONDS = 0.05;    // the print head stops between lines (at speed 1)
const TAIL = 6;                     // px of paper that stay inside the slot when a receipt is finished
const TEAR_DISTANCE = 34;           // px of upward pull that tears the paper
const FLICK_SPEED = 0.8;            // px per ms
const FALL_GRAVITY = 1700;
const FALL_SECONDS = 0.95;
const FADE_MS = 260;
const INTRO_MS = 750;

const reduced = () => typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
const PRINT_VARS = [
  '--lumeo-receipt-printer-paper', '--lumeo-receipt-printer-ink',
  '--lumeo-receipt-printer-print-paper', '--lumeo-receipt-printer-print-ink',
];

// ---------------------------------------------------------------- lifecycle

export function init(el, opts, ref) {
  dispose(el);
  const inst = {
    el, ref, o: opts, win: null, paper: null, sheet: null,
    phase: 'idle', y: 0, total: 0, segs: [], feed: null, fall: null, fade: null, pull: null,
    raf: 0, last: 0, visible: false, started: false, disposed: false,
    timers: new Set(), cleanups: [], sheetEl: null,
  };
  instances.set(el, inst);
  query(inst);

  const io = new IntersectionObserver((entries) => {
    inst.visible = entries.some((e) => e.isIntersecting);
    if (inst.visible) {
      if (!inst.started) begin(inst);
      else schedule(inst);
    }
  });
  io.observe(el);
  inst.cleanups.push(() => io.disconnect());

  const onVis = () => { if (!document.hidden) schedule(inst); };
  document.addEventListener('visibilitychange', onVis);
  inst.cleanups.push(() => document.removeEventListener('visibilitychange', onVis));
}

export function configure(el, opts) {
  const inst = instances.get(el);
  if (!inst) return;
  const hadPaper = inst.paper;
  inst.o = opts;
  query(inst);
  if (inst.paper !== hadPaper) {
    // The paper element was replaced (content appeared or went away): start over.
    stopAll(inst);
    inst.started = false;
    if (inst.visible) begin(inst);
    return;
  }
  measure(inst);
  if (inst.phase === 'ready') { inst.y = inst.total; applyPaper(inst); }
  if (inst.phase === 'ready' && inst.o.autoplay) armHold(inst);
}

export function print(el) {
  const inst = instances.get(el);
  if (!inst || !inst.o.hasContent) return;
  query(inst);
  if (inst.phase === 'ready' || inst.phase === 'pull') { tearNow(inst, () => feed(inst)); return; }
  stopAll(inst);
  feed(inst);
}

export function tear(el) {
  const inst = instances.get(el);
  if (!inst || inst.phase !== 'ready') return;
  tearNow(inst, () => afterTear(inst));
}

export function dispose(el) {
  const inst = instances.get(el);
  if (!inst) return;
  stopAll(inst);
  inst.disposed = true;
  for (const c of inst.cleanups) { try { c(); } catch { /* ignore */ } }
  try {
    if (inst.paper) { inst.paper.style.transform = ''; inst.paper.style.visibility = ''; inst.paper.style.opacity = ''; }
    if (inst.win) inst.win.style.height = '';
    el.removeAttribute('data-phase');
  } catch { /* ignore */ }
  instances.delete(el);
}

function stopAll(inst) {
  if (inst.raf) { cancelAnimationFrame(inst.raf); inst.raf = 0; }
  for (const t of inst.timers) clearTimeout(t);
  inst.timers.clear();
  inst.feed = null; inst.fall = null; inst.fade = null; inst.pull = null;
  inst.last = 0;
}

function later(inst, ms, fn) {
  const t = setTimeout(() => { inst.timers.delete(t); if (!inst.disposed) fn(); }, ms);
  inst.timers.add(t);
}

// ---------------------------------------------------------------- DOM

function query(inst) {
  const { el } = inst;
  inst.win = el.querySelector('.lumeo-rp-window');
  const paper = el.querySelector('.lumeo-rp-paper');
  const sheet = el.querySelector('.lumeo-rp-sheet');
  if (paper !== inst.paper) {
    // detach old listeners bound to a previous paper element
    for (const c of inst.paperCleanups || []) { try { c(); } catch { /* ignore */ } }
    inst.paperCleanups = [];
    inst.paper = paper;
    inst.sheet = sheet;
    if (paper) bindPaper(inst);
  } else {
    inst.sheet = sheet;
  }
  measure(inst);
}

function measure(inst) {
  const { sheet, win } = inst;
  if (!sheet || !win) { inst.total = 0; inst.segs = []; return; }
  const h = sheet.offsetHeight;
  inst.total = Math.max(0, h - TAIL);
  win.style.height = `${Math.max(0, h - TAIL + 14)}px`;
  const lines = sheet.querySelectorAll('.lumeo-rp-line');
  const segs = [];
  let prev = 0;
  lines.forEach((ln) => {
    const end = Math.min(inst.total, ln.offsetTop + ln.offsetHeight);
    if (end > prev) { segs.push({ from: prev, to: end }); prev = end; }
  });
  if (prev < inst.total) segs.push({ from: prev, to: inst.total });
  if (!segs.length && inst.total > 0) segs.push({ from: 0, to: inst.total });
  inst.segs = segs;
}

function applyPaper(inst) {
  if (!inst.paper) return;
  const lean = inst.total > 0 ? Math.min(1, inst.y / Math.max(80, inst.total)) : 0;
  const rot = inst.o.curl * 8 * lean;
  const t = inst.fall
    ? `translate(${inst.fall.x}px, ${-inst.y + inst.fall.y}px) rotate(${inst.fall.rot}rad)`
    : inst.pull
      ? `translate(${inst.pull.x}px, ${-inst.y - inst.pull.dy}px) rotate(${inst.pull.rot}rad)`
      : `translateY(${-inst.y}px) rotateX(${reduced() ? 0 : rot.toFixed(2)}deg)`;
  inst.paper.style.transform = t;
}

function setPhase(inst, phase) {
  inst.phase = phase;
  inst.el.setAttribute('data-phase', phase);
}

// ---------------------------------------------------------------- the timeline

function begin(inst) {
  inst.started = true;
  if (!inst.o.hasContent || !inst.paper) { setPhase(inst, 'empty'); return; }
  if (inst.o.intro && !reduced()) {
    setPhase(inst, 'intro');
    later(inst, INTRO_MS, () => feed(inst));
  } else {
    feed(inst);
  }
}

function schedule(inst) {
  if (inst.raf || inst.disposed) return;
  inst.raf = requestAnimationFrame((t) => tick(inst, t));
}

function feed(inst) {
  if (!inst.paper || !inst.o.hasContent) return;
  query(inst);
  inst.paper.style.visibility = '';
  inst.paper.style.opacity = '';
  inst.fall = null; inst.fade = null; inst.pull = null;
  inst.y = 0;
  applyPaper(inst);
  if (reduced() || inst.total <= 0) {
    inst.y = inst.total;
    setPhase(inst, 'ready');
    applyPaper(inst);
    printed(inst);
    return;
  }
  const speed = inst.o.speed;
  let t = 0;
  const steps = inst.segs.map((s) => {
    const dur = (s.to - s.from) / (FEED_PX_PER_SECOND * speed);
    const step = { from: s.from, to: s.to, t0: t, t1: t + dur };
    t += dur + LINE_PAUSE_SECONDS / speed;
    return step;
  });
  inst.feed = { steps, t: 0, end: t };
  setPhase(inst, 'feed');
  inst.last = 0;
  schedule(inst);
}

function printed(inst) {
  try { inst.ref?.invokeMethodAsync('NotifyPrinted').catch(() => { }); } catch { /* disposed */ }
  if (inst.o.autoplay) armHold(inst);
}

function armHold(inst) {
  for (const t of inst.timers) clearTimeout(t);
  inst.timers.clear();
  const wait = () => {
    if (inst.phase !== 'ready') return;
    if (!inst.visible || document.hidden || inst.pull) { later(inst, 500, wait); return; }
    tearNow(inst, () => afterTear(inst));
  };
  later(inst, inst.o.hold, wait);
}

function afterTear(inst) {
  if (!inst.o.autoplay) return;
  later(inst, 500, async () => {
    if (inst.phase !== 'torn') return;
    if (!inst.visible || document.hidden) { later(inst, 500, () => afterTear(inst)); return; }
    try { await inst.ref.invokeMethodAsync('RequestNext'); } catch { return; }
    if (inst.disposed) return;
    feed(inst);
  });
}

function tearNow(inst, done) {
  if (!inst.paper || (inst.phase !== 'ready' && inst.phase !== 'pull')) { return; }
  for (const t of inst.timers) clearTimeout(t);
  inst.timers.clear();
  const dir = Math.random() < 0.5 ? -1 : 1;
  if (reduced()) {
    inst.fade = { t0: performance.now(), done };
    inst.pull = null;
    setPhase(inst, 'fade');
  } else {
    const dy = inst.pull ? inst.pull.dy : 0;
    inst.fall = {
      t: 0, x: inst.pull ? inst.pull.x : 0, y: -dy, rot: inst.pull ? inst.pull.rot : 0,
      vx: dir * 70, vy: -300, w: dir * 1.5, done,
    };
    inst.pull = null;
    setPhase(inst, 'tear');
  }
  inst.last = 0;
  schedule(inst);
}

function finishTear(inst, done) {
  inst.fall = null; inst.fade = null; inst.pull = null;
  if (inst.paper) { inst.paper.style.visibility = 'hidden'; inst.paper.style.transform = ''; }
  setPhase(inst, 'torn');
  try { inst.ref?.invokeMethodAsync('NotifyTorn').catch(() => { }); } catch { /* disposed */ }
  done?.();
}

function tick(inst, now) {
  inst.raf = 0;
  if (inst.disposed) return;
  if (!inst.visible || document.hidden) { inst.last = 0; return; }       // resumes from the observer / visibilitychange
  const dt = inst.last ? Math.min(0.05, (now - inst.last) / 1000) : 1 / 60;
  inst.last = now;
  let again = false;

  if (inst.phase === 'feed' && inst.feed) {
    const f = inst.feed;
    f.t += dt;
    let y = 0;
    for (const s of f.steps) {
      if (f.t >= s.t1) y = s.to;
      else if (f.t >= s.t0) { y = s.from + (s.to - s.from) * ((f.t - s.t0) / Math.max(1e-6, s.t1 - s.t0)); break; }
      else { y = s.from; break; }
    }
    inst.y = Math.round(y * 2) / 2;
    applyPaper(inst);
    if (f.t >= f.end) {
      inst.y = inst.total;
      inst.feed = null;
      setPhase(inst, 'ready');
      applyPaper(inst);
      printed(inst);
    } else again = true;
  } else if (inst.phase === 'tear' && inst.fall) {
    const f = inst.fall;
    f.t += dt;
    f.vy += FALL_GRAVITY * dt;
    f.x += f.vx * dt;
    f.y += f.vy * dt;
    f.rot += f.w * dt;
    inst.paper.style.opacity = String(clamp(1 - (f.t - FALL_SECONDS * 0.5) / (FALL_SECONDS * 0.5), 0, 1));
    applyPaper(inst);
    if (f.t >= FALL_SECONDS) finishTear(inst, f.done); else again = true;
  } else if (inst.phase === 'fade' && inst.fade) {
    const t = clamp((now - inst.fade.t0) / FADE_MS, 0, 1);
    inst.paper.style.opacity = String(1 - t);
    if (t >= 1) finishTear(inst, inst.fade.done); else again = true;
  }
  if (again) schedule(inst);
}

// ---------------------------------------------------------------- tearing by hand

function bindPaper(inst) {
  const { paper } = inst;
  let drag = null;
  const onDown = (e) => {
    if (!inst.o.tearable || inst.phase !== 'ready' || inst.disposed) return;
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    drag = { id: e.pointerId, x0: e.clientX, y0: e.clientY, t0: performance.now(), samples: [[performance.now(), e.clientY]], moved: false };
    try { paper.setPointerCapture(e.pointerId); } catch { /* not capturable */ }
    inst.pull = { dy: 0, x: 0, rot: 0 };
    setPhase(inst, 'pull');
    e.preventDefault();
  };
  const onMove = (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    const dy = Math.max(0, drag.y0 - e.clientY);
    const dx = e.clientX - drag.x0;
    if (Math.abs(dx) > 4 || dy > 4) drag.moved = true;
    const now = performance.now();
    drag.samples.push([now, e.clientY]);
    while (drag.samples.length > 2 && now - drag.samples[0][0] > 90) drag.samples.shift();
    // The pull is eased a little, and the paper twists towards the side it is pulled to.
    inst.pull = { dy: dy * 0.9, x: dx * 0.25, rot: clamp(dx * 0.0016, -0.18, 0.18) };
    applyPaper(inst);
    if (dy >= TEAR_DISTANCE) { const d = drag; drag = null; release(d, true); }
  };
  const onUp = (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    const d = drag; drag = null;
    const s = d.samples;
    const dt = s.length > 1 ? s[s.length - 1][0] - s[0][0] : 0;
    const v = dt > 0 ? (s[0][1] - s[s.length - 1][1]) / dt : 0;       // px per ms, positive = upwards
    const dy = inst.pull ? inst.pull.dy : 0;
    const click = !d.moved && performance.now() - d.t0 < 450;
    release(d, click || (v >= FLICK_SPEED && dy > 6));
  };
  const release = (d, doTear) => {
    try { paper.releasePointerCapture(d.id); } catch { /* already released */ }
    if (inst.phase !== 'pull') return;
    if (doTear) { tearNow(inst, () => afterTear(inst)); return; }
    // Back into the slot with a short spring.
    inst.pull = null;
    paper.style.transition = 'transform 220ms cubic-bezier(.3,1.5,.5,1)';
    applyPaper(inst);
    setPhase(inst, 'ready');
    later(inst, 240, () => { paper.style.transition = ''; });
    if (inst.o.autoplay) armHold(inst);
  };
  const onKey = (e) => { if (e.key === ' ' || e.key === 'Enter') { /* the native button handles activation */ } };

  paper.addEventListener('pointerdown', onDown);
  paper.addEventListener('pointermove', onMove);
  paper.addEventListener('pointerup', onUp);
  paper.addEventListener('pointercancel', onUp);
  paper.addEventListener('keydown', onKey);
  inst.paperCleanups.push(() => {
    paper.removeEventListener('pointerdown', onDown);
    paper.removeEventListener('pointermove', onMove);
    paper.removeEventListener('pointerup', onUp);
    paper.removeEventListener('pointercancel', onUp);
    paper.removeEventListener('keydown', onKey);
  });
}

// ---------------------------------------------------------------- printing on paper

// Lays out a clean copy of the receipt in its own element at the end of <body>, hides everything else with the
// print stylesheet, opens the print dialog and removes the copy again afterwards. No popup window is involved.
export function printDocument(el) {
  const inst = instances.get(el);
  const sheet = (inst && inst.sheet) || el.querySelector('.lumeo-rp-sheet');
  if (!sheet) return false;
  const root = preparePrint(el, sheet);
  const cleanup = () => {
    window.removeEventListener('afterprint', cleanup);
    root.remove();
    document.documentElement.classList.remove('lumeo-rp-printing');
  };
  window.addEventListener('afterprint', cleanup);
  // Layout first, so the copy has its size when the dialog (and the PDF rendering) takes the snapshot.
  requestAnimationFrame(() => { window.print(); });
  return true;
}

export function preparePrint(el, sheet) {
  const src = sheet || el.querySelector('.lumeo-rp-sheet');
  document.querySelectorAll('.lumeo-rp-print-root').forEach((n) => n.remove());
  const root = document.createElement('div');
  root.className = 'lumeo-rp-print-root';
  const cs = getComputedStyle(el);
  for (const v of PRINT_VARS) {
    const val = cs.getPropertyValue(v);
    if (val) root.style.setProperty(v, val);
  }
  const copy = src.cloneNode(true);
  copy.removeAttribute('aria-label');
  const w = parseFloat(getComputedStyle(src).width);
  if (w) copy.style.width = `${w}px`;
  root.appendChild(copy);
  document.body.appendChild(root);
  document.documentElement.classList.add('lumeo-rp-printing');
  return root;
}
