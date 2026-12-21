// PatternLock: pointer drawing for the pad. A stroke is reported to C# as start / dot / end messages (hit-tested here, with pointer capture
// so mouse, pen and touch behave the same); C# owns the path, the skipped-dot rule and the verdict. The line that trails the pointer
// is drawn here, easing towards the pointer, so it never costs a Blazor render. Keyboard input is handled in C#; this module only
// stops the browser acting on the keys the pad uses (scrolling, button activation), moves focus when asked, and tells C# when focus
// leaves the pad.

const states = new WeakMap();
const VIEW = 300;
const reduceQuery = typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : null;
const reduced = () => !!(reduceQuery && reduceQuery.matches);
const KEYS = new Set(['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home', 'End', 'Enter', ' ', 'Backspace', 'Escape']);

const centre = (index, size) => {
  const cell = VIEW / size;
  return { x: (index % size + .5) * cell, y: (Math.floor(index / size) + .5) * cell };
};

function toView(st, clientX, clientY) {
  const r = st.pad.getBoundingClientRect();
  const w = r.width || 1, h = r.height || 1;
  return { x: (clientX - r.left) / w * VIEW, y: (clientY - r.top) / h * VIEW };
}

function hitTest(st, x, y) {
  const cell = VIEW / st.size;
  const col = Math.floor(x / cell), row = Math.floor(y / cell);
  if (col < 0 || row < 0 || col >= st.size || row >= st.size) return -1;
  const index = row * st.size + col;
  const c = centre(index, st.size);
  return Math.hypot(x - c.x, y - c.y) <= cell * 0.34 ? index : -1;
}

function frame(st) {
  st.raf = 0;
  if (!st.trail || st.last < 0 || !st.target) return;
  const from = centre(st.last, st.size);
  const k = reduced() ? 1 : 0.35;
  st.tip.x += (st.target.x - st.tip.x) * k;
  st.tip.y += (st.target.y - st.tip.y) * k;
  st.trail.setAttribute('x1', from.x.toFixed(1));
  st.trail.setAttribute('y1', from.y.toFixed(1));
  st.trail.setAttribute('x2', st.tip.x.toFixed(1));
  st.trail.setAttribute('y2', st.tip.y.toFixed(1));
  st.trail.style.opacity = '1';
  if (Math.hypot(st.target.x - st.tip.x, st.target.y - st.tip.y) > 0.4) st.raf = requestAnimationFrame(() => frame(st));
}

function hideTrail(st) {
  st.last = -1;
  st.target = null;
  if (st.raf) { cancelAnimationFrame(st.raf); st.raf = 0; }
  if (st.trail) st.trail.style.opacity = '0';
}

export function init(el, opts, dotnetRef) {
  dispose(el);
  const pad = el.querySelector('[data-part="pad"]');
  if (!pad) return;
  const st = {
    el, pad, dotnetRef, size: opts.size || 3,
    trail: el.querySelector('[data-part="trail"]'),
    pointerId: null, visited: new Set(), last: -1, target: null, tip: { x: 0, y: 0 }, raf: 0,
  };
  states.set(el, st);
  const notify = (phase, dot) => dotnetRef.invokeMethodAsync('NotifyPointer', phase, dot).catch(() => { });

  st.onDown = (e) => {
    if (st.pointerId !== null) return;
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    if (el.hasAttribute('data-disabled')) return;
    st.pointerId = e.pointerId;
    try { pad.setPointerCapture(e.pointerId); } catch { /* not capturable */ }
    st.visited = new Set();
    hideTrail(st);
    notify('start', -1);
    const p = toView(st, e.clientX, e.clientY);
    const hit = hitTest(st, p.x, p.y);
    if (hit >= 0) { st.visited.add(hit); st.last = hit; st.tip = centre(hit, st.size); st.target = p; notify('dot', hit); }
    e.preventDefault();
  };
  st.onMove = (e) => {
    if (e.pointerId !== st.pointerId) return;
    const p = toView(st, e.clientX, e.clientY);
    const hit = hitTest(st, p.x, p.y);
    if (hit >= 0 && !st.visited.has(hit)) {
      st.visited.add(hit);
      if (st.last < 0) st.tip = centre(hit, st.size);
      st.last = hit;
      notify('dot', hit);
    }
    st.target = p;
    if (st.last >= 0 && !st.raf) st.raf = requestAnimationFrame(() => frame(st));
  };
  st.onUp = (e) => {
    if (e.pointerId !== st.pointerId) return;
    st.pointerId = null;
    try { pad.releasePointerCapture(e.pointerId); } catch { /* already released */ }
    hideTrail(st);
    notify(e.type === 'pointercancel' ? 'start' : 'end', -1);
  };
  st.onKey = (e) => {
    if (!e.target.closest || !e.target.closest('.lumeo-pl-dot')) return;
    if (KEYS.has(e.key) && !e.altKey && !e.ctrlKey && !e.metaKey) e.preventDefault();
  };
  st.onOut = (e) => {
    if (e.relatedTarget && el.contains(e.relatedTarget)) return;
    dotnetRef.invokeMethodAsync('NotifyBlur').catch(() => { });
  };
  pad.addEventListener('pointerdown', st.onDown);
  pad.addEventListener('pointermove', st.onMove);
  pad.addEventListener('pointerup', st.onUp);
  pad.addEventListener('pointercancel', st.onUp);
  el.addEventListener('keydown', st.onKey);
  el.addEventListener('focusout', st.onOut);
}

export function configure(el, opts) {
  const st = states.get(el);
  if (st) st.size = opts.size || st.size;
}

export function focusDot(el, index) {
  const b = el.querySelector('.lumeo-pl-dot[data-index="' + index + '"]');
  if (b) b.focus({ preventScroll: false });
}

export function dispose(el) {
  const st = states.get(el);
  if (!st) return;
  if (st.raf) cancelAnimationFrame(st.raf);
  st.pad.removeEventListener('pointerdown', st.onDown);
  st.pad.removeEventListener('pointermove', st.onMove);
  st.pad.removeEventListener('pointerup', st.onUp);
  st.pad.removeEventListener('pointercancel', st.onUp);
  el.removeEventListener('keydown', st.onKey);
  el.removeEventListener('focusout', st.onOut);
  states.delete(el);
}
