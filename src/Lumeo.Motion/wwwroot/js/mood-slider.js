// MoodSlider: pointer dragging for the slider and the face geometry for the drag.
//
// While the thumb is dragged this module moves the face itself: it carries the same keyframe tables and formulas as MoodFace.cs
// (keep the two in step), so the face follows the pointer at the display's frame rate without a Blazor render per move. C# is told
// the value at most every 70 ms and once on release; while dragging it does not re-render, so nothing fights the DOM edits here.
// Keyboard changes and parameter changes are rendered by Blazor from the C# formulas.

const states = new WeakMap();

const track = (t, stops) => {
  if (t <= stops[0][0]) return stops[0][1];
  for (let i = 1; i < stops.length; i++) {
    if (t <= stops[i][0]) {
      const a = stops[i - 1], b = stops[i];
      return a[1] + (b[1] - a[1]) * ((t - a[0]) / (b[0] - a[0]));
    }
  }
  return stops[stops.length - 1][1];
};

// C# rounds half away from zero and prints at most one decimal.
const n = (v) => {
  let r = Math.sign(v) * Math.round(Math.abs(v) * 10) / 10;
  if (r === 0) r = 0;
  return String(r);
};

const EYE_Y = 90, EYE_HALF = 11;
const EYE_UP = [[0, 4], [.25, 7], [.5, 10], [.75, 9], [1, 8]];
const EYE_LOW = [[0, 4], [.25, 7], [.5, 10], [.75, 6], [1, 1]];
const LID_COVER = [[0, .5], [.2, .32], [.4, .08], [.5, 0], [1, 0]];
const LID_SLANT = [[0, 7], [.2, 3], [.4, 0], [1, 0]];
const BROW_OUTER = [[0, 70], [.25, 69], [.5, 66], [1, 56]];
const BROW_INNER = [[0, 76], [.25, 61], [.5, 64], [1, 55]];
const BROW_ARCH = [[0, 0], [.5, -1], [1, -7]];
const M_HALF = [[0, 24], [.25, 22], [.5, 22], [.75, 30], [1, 40]];
const M_CORNER = [[0, 146], [.25, 142], [.5, 130], [.75, 122], [1, 114]];
const M_UPPER = [[0, 112], [.25, 128], [.5, 130], [.75, 132], [1, 134]];
const M_LOWER = [[0, 112], [.25, 128], [.5, 130], [.75, 152], [1, 186]];
const CHEEK_OP = [[0, 0], [.55, 0], [.75, .35], [1, .8]];
const CHEEK_R = [[0, 7], [.55, 8], [1, 14]];

const eye = (cx, t) => {
  const up = track(t, EYE_UP), low = track(t, EYE_LOW);
  return `M${n(cx - EYE_HALF)} ${n(EYE_Y)}Q${n(cx)} ${n(EYE_Y - up * 2)} ${n(cx + EYE_HALF)} ${n(EYE_Y)}Q${n(cx)} ${n(EYE_Y + low * 2)} ${n(cx - EYE_HALF)} ${n(EYE_Y)}Z`;
};

const lid = (cx, t, inner) => {
  const up = track(t, EYE_UP), low = track(t, EYE_LOW);
  const cover = track(t, LID_COVER), slant = track(t, LID_SLANT);
  const edge = EYE_Y - up + cover * (up + low);
  const outerY = edge - slant * .5, innerY = edge + slant;
  const xo = cx - inner * (EYE_HALF + 2), xi = cx + inner * (EYE_HALF + 2);
  const top = EYE_Y - 22;
  return `M${n(xo)} ${n(top)}L${n(xi)} ${n(top)}L${n(xi)} ${n(innerY)}L${n(xo)} ${n(outerY)}Z`;
};

const brow = (ox, ix, t) => {
  const oy = track(t, BROW_OUTER), iy = track(t, BROW_INNER);
  const my = (oy + iy) / 2 + track(t, BROW_ARCH);
  return `M${n(ox)} ${n(oy)}Q${n((ox + ix) / 2)} ${n(my)} ${n(ix)} ${n(iy)}`;
};

const mouth = (t) => {
  const half = track(t, M_HALF), corner = track(t, M_CORNER), upper = track(t, M_UPPER), lower = track(t, M_LOWER);
  return `M${n(100 - half)} ${n(corner)}Q100 ${n(upper)} ${n(100 + half)} ${n(corner)}Q100 ${n(lower)} ${n(100 - half)} ${n(corner)}Z`;
};

const labelFor = (levels, value) => {
  if (!levels.length) return '';
  let pick = levels[0];
  for (const l of levels) { if (l.from <= value) pick = l; else break; }
  return pick.label;
};

// Changes the text and replays the entrance animation.
function swapText(node, text) {
  if (node.textContent === text) return;
  node.textContent = text;
  node.style.animation = 'none';
  void node.offsetWidth;
  node.style.animation = '';
}

const readLevels = (list) => (list || []).map((l) => ({ from: l.from, label: l.label }));

// The face paths are looked up on every configure: switching Face adds or removes the drawing.
const findParts = (el) => {
  const parts = {};
  el.querySelectorAll('[data-face]').forEach((p) => { parts[p.getAttribute('data-face')] = p; });
  return parts;
};

function paint(st, value) {
  const { el } = st;
  const t = value / 100;
  el.style.setProperty('--lumeo-mood-t', String(Math.round(t * 1000) / 1000));
  const set = (key, d) => { const p = st.parts[key]; if (p) p.setAttribute('d', d); };
  set('eye-l', eye(70, t)); set('eye-r', eye(130, t));
  set('lid-l', lid(70, t, 1)); set('lid-r', lid(130, t, -1));
  set('brow-l', brow(50, 88, t)); set('brow-r', brow(150, 112, t));
  set('mouth', mouth(t));
  const op = String(Math.round(track(t, CHEEK_OP) * 100) / 100);
  const r = Math.round(track(t, CHEEK_R) * 10) / 10;
  for (const k of ['cheek-l', 'cheek-r']) {
    const c = st.parts[k];
    if (c) { c.setAttribute('rx', n(r)); c.setAttribute('ry', n(r * .7)); c.style.opacity = op; }
  }
  const glyph = el.querySelector('[data-part="emoji-glyph"]');
  if (glyph) swapText(glyph, labelFor(st.emojis, value));
  const label = labelFor(st.levels, value);
  const labelEl = el.querySelector('[data-part="label"]');
  if (labelEl) swapText(labelEl, label);
  const valueEl = el.querySelector('[data-part="value"]');
  if (valueEl) valueEl.textContent = value + '/100';
  const thumb = st.thumb;
  thumb.setAttribute('aria-valuenow', String(value));
  thumb.setAttribute('aria-valuetext', label ? st.valueText.replace('{0}', label).replace('{1}', String(value)) : String(value));
}

function valueAt(st, clientX) {
  const rect = st.trackEl.getBoundingClientRect();
  if (rect.width <= 0) return st.value;
  const rtl = getComputedStyle(st.el).direction === 'rtl';
  const ratio = rtl ? (rect.right - clientX) / rect.width : (clientX - rect.left) / rect.width;
  return Math.max(0, Math.min(100, Math.round(ratio * 100)));
}

const HANDLED = new Set(['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'PageUp', 'PageDown', 'Home', 'End']);

export function init(el, opts, dotnetRef) {
  dispose(el);
  const trackEl = el.querySelector('[data-part="track"]');
  const thumb = el.querySelector('[data-part="thumb"]');
  if (!trackEl || !thumb) return;
  const st = {
    el, trackEl, thumb, parts: findParts(el), dotnetRef,
    levels: readLevels(opts.levels),
    emojis: readLevels(opts.emojis),
    valueText: opts.valueText || '{0}, {1}',
    value: Number(thumb.getAttribute('aria-valuenow')) || 0,
    pointerId: null, timer: 0, sent: -1, pending: null,
  };
  states.set(el, st);

  const send = (final) => {
    if (st.timer) { clearTimeout(st.timer); st.timer = 0; }
    st.sent = st.value;
    st.last = performance.now();
    dotnetRef.invokeMethodAsync('NotifyDrag', st.value, !!final).catch(() => { });
  };
  const queue = () => {
    const wait = 70 - (performance.now() - (st.last || 0));
    if (wait <= 0) send(false);
    else if (!st.timer) st.timer = setTimeout(() => { st.timer = 0; send(false); }, wait);
  };
  const move = (e) => {
    if (e.pointerId !== st.pointerId) return;
    const v = valueAt(st, e.clientX);
    if (v === st.value) return;
    st.value = v;
    paint(st, v);
    queue();
  };
  const end = (e) => {
    if (e.pointerId !== st.pointerId) return;
    st.pointerId = null;
    try { trackEl.releasePointerCapture(e.pointerId); } catch { /* already released */ }
    el.removeAttribute('data-dragging');
    send(true);
  };
  st.onDown = (e) => {
    if (e.button !== 0 && e.pointerType === 'mouse') return;
    st.pointerId = e.pointerId;
    try { trackEl.setPointerCapture(e.pointerId); } catch { /* not capturable */ }
    el.setAttribute('data-dragging', '');
    thumb.focus({ preventScroll: true });
    st.value = valueAt(st, e.clientX);
    paint(st, st.value);
    send(false);
    e.preventDefault();
  };
  st.onKey = (e) => {
    if (HANDLED.has(e.key) && !e.altKey && !e.ctrlKey && !e.metaKey) e.preventDefault();
  };
  trackEl.addEventListener('pointerdown', st.onDown);
  trackEl.addEventListener('pointermove', move);
  trackEl.addEventListener('pointerup', end);
  trackEl.addEventListener('pointercancel', end);
  thumb.addEventListener('keydown', st.onKey);
  st.move = move; st.end = end;
}

export function configure(el, opts) {
  const st = states.get(el);
  if (!st) return;
  st.levels = readLevels(opts.levels);
  st.emojis = readLevels(opts.emojis);
  st.parts = findParts(st.el);
  st.valueText = opts.valueText || st.valueText;
}

export function dispose(el) {
  const st = states.get(el);
  if (!st) return;
  if (st.timer) clearTimeout(st.timer);
  st.trackEl.removeEventListener('pointerdown', st.onDown);
  st.trackEl.removeEventListener('pointermove', st.move);
  st.trackEl.removeEventListener('pointerup', st.end);
  st.trackEl.removeEventListener('pointercancel', st.end);
  st.thumb.removeEventListener('keydown', st.onKey);
  states.delete(el);
}
