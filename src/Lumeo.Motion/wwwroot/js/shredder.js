// Shredder: the drag, feed and strip animation behind the Shredder component.
//
// Blazor renders the rows and owns the data. This module owns the pointer gestures and every pixel of the
// shredding. A row that is fed to the slit is cloned once per strip column (each clone clipped to its column by
// the strip box, no canvas and no libraries), and a single requestAnimationFrame loop per shredding row pulls the
// strips out of the slit, curls them, and lets them fall and fade. Nothing here re-renders Blazor per frame; two
// callbacks leave this module: the row has gone through the rollers, and the order after a drag.

const states = new WeakMap();

const MAX_STRIPS = 64;
const DRAG_THRESHOLD = 4;
const reduceQuery = typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : null;
const reduced = () => !!(reduceQuery && reduceQuery.matches);
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const easeOut = t => 1 - Math.pow(1 - t, 3);

function notify(s, method, ...args) {
  if (!s.dotnet) return;
  try {
    const p = s.dotnet.invokeMethodAsync(method, ...args);
    if (p && p.catch) p.catch(() => { });
  } catch { /* the circuit is gone */ }
}

const rows = s => Array.from(s.list.querySelectorAll(':scope > .lumeo-shr-row'));
const rowByKey = (s, key) => rows(s).find(r => r.dataset.key === String(key)) || null;

function lineY(s) {
  // The slit's centre line, in viewport coordinates.
  const r = s.slit.getBoundingClientRect();
  return r.top + r.height / 2;
}

// Natural (untransformed) box of a row in viewport coordinates.
function naturalRect(row) {
  const prev = row.style.transform;
  const prevT = row.style.transition;
  row.style.transition = 'none';
  row.style.transform = 'none';
  const r = row.getBoundingClientRect();
  row.style.transform = prev;
  row.style.transition = prevT;
  return r;
}

// ---------------------------------------------------------------- FLIP for layout changes

function measure(s) {
  const m = new Map();
  for (const r of rows(s)) {
    const b = naturalRect(r);
    m.set(r.dataset.key, b.top);
  }
  return m;
}

function snapshot(s) { s.rects = measure(s); }

function flip(s) {
  const next = measure(s);
  if (!reduced() && s.rects) {
    for (const r of rows(s)) {
      const was = s.rects.get(r.dataset.key);
      const now = next.get(r.dataset.key);
      if (was === undefined) {
        if (typeof r.animate === 'function') r.animate([{ opacity: 0, transform: 'scale(0.96)' }, { opacity: 1, transform: 'none' }], { duration: 280, easing: 'ease-out' });
        continue;
      }
      const dy = was - now;
      if (Math.abs(dy) > 1 && typeof r.animate === 'function') {
        r.animate([{ transform: `translateY(${dy}px)` }, { transform: 'translateY(0)' }], { duration: 240, easing: 'cubic-bezier(0.2, 0.8, 0.2, 1)' });
      }
    }
  }
  s.rects = next;
}

function onMutations(s) {
  if (s.pendingReorder) {
    // Blazor delivered the reorder: drop the visual placeholders, the rows are already where they should be.
    clearShifts(s, true);
    s.pendingReorder = false;
    if (s.pendingTimer) { clearTimeout(s.pendingTimer); s.pendingTimer = 0; }
    snapshot(s);
    return;
  }
  flip(s);
}

function clearShifts(s, instant) {
  for (const r of rows(s)) {
    if (instant) r.style.transition = 'none';
    r.style.transform = '';
    r.style.zIndex = '';
    r.removeAttribute('data-dragging');
    if (instant) { void r.offsetWidth; r.style.transition = ''; }
  }
}

// ---------------------------------------------------------------- drag

function targetIndexFor(d, centreY) {
  // Number of the other rows whose natural centre lies above the dragged row's centre.
  let n = 0;
  for (const o of d.others) if (o.cy < centreY) n++;
  return n;
}

function shiftOthers(s, d, target) {
  const dh = d.h + d.gap;
  d.others.forEach((o, k) => {
    // `k` is the row's index in the list without the dragged row; the dragged row would sit at `target`.
    let shift = 0;
    if (k >= target && k < d.idx0 + 0 && target < d.idx0) shift = dh;           // moved up past it: it moves down
    if (k < target && k >= d.idx0 && target > d.idx0) shift = -dh;              // moved down past it: it moves up
    o.shift = shift;
    o.el.style.transform = shift ? `translateY(${shift}px)` : '';
  });
}

function slotOffset(d, target) {
  // Offset the dragged row ends at, relative to its natural place, once it lands in slot `target`.
  if (target === d.idx0) return 0;
  let off = 0;
  if (target < d.idx0) {
    for (let k = target; k < d.idx0; k++) off -= d.others[k].h + d.gap;
  } else {
    for (let k = d.idx0; k < target; k++) off += d.others[k].h + d.gap;
  }
  return off;
}

function onPointerDown(s, e) {
  if (s.opts.disabled || (e.pointerType === 'mouse' && e.button !== 0)) return;
  const row = e.target.closest && e.target.closest('.lumeo-shr-row');
  if (!row || row.parentElement !== s.list || row.hasAttribute('data-feeding')) return;
  if (e.target.closest('input, textarea, select, [contenteditable="true"], [data-shredder-nodrag]')) return;
  const list = rows(s);
  const idx0 = list.indexOf(row);
  const nat = naturalRect(row);
  const others = list.filter(r => r !== row).map(el => {
    const b = naturalRect(el);
    return { el, key: el.dataset.key, cy: b.top + b.height / 2, h: b.height, shift: 0 };
  });
  const rootRect = s.root.getBoundingClientRect();
  s.drag = {
    row, id: e.pointerId, sx: e.clientX, sy: e.clientY, tx: 0, ty: 0, active: false, idx0, target: idx0, others,
    h: nat.height, gap: s.opts.gap, nat, rootRect, lastX: e.clientX, tilt: 0,
  };
  try { row.setPointerCapture(e.pointerId); } catch { /* not capturable */ }
}

function onPointerMove(s, e) {
  const d = s.drag;
  if (!d || e.pointerId !== d.id) return;
  if (!d.active) {
    if (Math.hypot(e.clientX - d.sx, e.clientY - d.sy) < DRAG_THRESHOLD) return;
    d.active = true;
    d.row.setAttribute('data-dragging', 'true');
    d.row.style.zIndex = '5';
    d.row.style.transition = 'none';
    for (const o of d.others) o.el.style.transition = 'transform 160ms cubic-bezier(0.2, 0.8, 0.2, 1)';
  }
  e.preventDefault();
  // keep the row inside the machine horizontally and above the bottom
  const rr = d.rootRect;
  let tx = e.clientX - d.sx;
  let ty = e.clientY - d.sy;
  tx = clamp(tx, rr.left - d.nat.left + 2, rr.right - d.nat.right - 2);
  ty = clamp(ty, rr.top - d.nat.top, rr.bottom - d.nat.bottom);
  d.tx = tx; d.ty = ty;
  const vx = e.clientX - d.lastX;
  d.lastX = e.clientX;
  d.tilt = d.tilt * 0.7 + clamp(vx * 0.6, -1, 1) * s.opts.dragTilt * 0.3;
  const cross = d.nat.bottom + ty - lineY(s);
  applyDragTransform(s, d, cross);
  if (cross >= s.opts.bite && s.opts.autoFeed) {
    startFeedFromDrag(s, d, cross);
    return;
  }
  // reorder placeholders (only above the slit)
  const centre = d.nat.top + d.nat.height / 2 + ty;
  const target = cross > 0 ? d.idx0 : targetIndexFor(d, centre);
  if (target !== d.target) { d.target = target; shiftOthers(s, d, target); }
}

function applyDragTransform(s, d, cross) {
  d.row.style.transform = `translate(${d.tx}px, ${d.ty}px) rotate(${d.tilt.toFixed(2)}deg) scale(${s.opts.lift})`;
  d.row.style.clipPath = cross > 0 ? `inset(0 0 ${Math.min(cross, d.nat.height)}px 0)` : '';
}

function releaseDrag(s, d) {
  try { d.row.releasePointerCapture(d.id); } catch { /* already released */ }
  s.drag = null;
}

function onPointerUp(s, e) {
  const d = s.drag;
  if (!d || e.pointerId !== d.id) return;
  if (!d.active) { releaseDrag(s, d); return; }
  s.suppressClick = true;
  setTimeout(() => { s.suppressClick = false; }, 0);
  const cross = d.nat.bottom + d.ty - lineY(s);
  if (cross > 0 && !s.opts.autoFeed) {
    startFeedFromDrag(s, d, cross);
    return;
  }
  releaseDrag(s, d);
  d.row.style.clipPath = '';
  for (const o of d.others) o.el.style.transition = '';
  if (d.target !== d.idx0) {
    // Land in the slot, then hand the new order to Blazor. The placeholders stay until the render arrives.
    const off = slotOffset(d, d.target);
    d.row.style.transition = 'transform 160ms cubic-bezier(0.2, 0.8, 0.2, 1)';
    d.row.style.transform = `translateY(${off}px)`;
    const keys = d.others.map(o => o.key);
    keys.splice(d.target, 0, d.row.dataset.key);
    s.pendingReorder = true;
    s.pendingTimer = setTimeout(() => { if (s.pendingReorder) { s.pendingReorder = false; clearShifts(s, false); } }, 800);
    notify(s, 'OnReorderKeys', keys.map(k => parseInt(k, 10)));
  } else {
    d.row.style.transition = 'transform 180ms cubic-bezier(0.2, 0.8, 0.2, 1)';
    d.row.style.transform = '';
    d.row.removeAttribute('data-dragging');
    setTimeout(() => { d.row.style.zIndex = ''; d.row.style.transition = ''; clearShifts(s, false); }, 200);
  }
}

function onPointerCancel(s, e) {
  const d = s.drag;
  if (!d || e.pointerId !== d.id) return;
  releaseDrag(s, d);
  d.row.style.transition = 'transform 180ms ease';
  d.row.style.clipPath = '';
  d.row.removeAttribute('data-dragging');
  clearShifts(s, false);
  setTimeout(() => { d.row.style.transition = ''; }, 220);
}

// ---------------------------------------------------------------- keyboard

const KEYS = new Set(['ArrowUp', 'ArrowDown', 'Delete', 'Backspace', 'Enter', ' ', 'Escape']);

function onKeyDown(s, e) {
  const row = e.target;
  if (!row || !row.classList || !row.classList.contains('lumeo-shr-row') || row.parentElement !== s.list) return;
  if (!KEYS.has(e.key)) return;
  if (s.opts.disabled) return;
  const grabbed = row.hasAttribute('data-grabbed');
  if (e.key === 'Escape' && !grabbed) return;
  if (e.ctrlKey || e.metaKey) return;
  e.preventDefault();
  if ((e.key === 'ArrowUp' || e.key === 'ArrowDown') && !grabbed && !e.altKey) {
    const list = rows(s);
    const i = list.indexOf(row) + (e.key === 'ArrowDown' ? 1 : -1);
    if (list[i]) list[i].focus();
    return;
  }
  notify(s, 'OnRowKey', parseInt(row.dataset.key, 10), e.key, e.altKey);
}

// ---------------------------------------------------------------- shredding

function buildStrips(s, row, nat, shift) {
  const w = Math.max(1, Math.round(nat.width));
  const h = Math.max(1, Math.round(nat.height));
  const n = clamp(Math.round(w / Math.max(2, s.opts.stripWidth)), 1, MAX_STRIPS);
  const sw = w / n;
  const rootRect = s.root.getBoundingClientRect();
  const lineRel = lineY(s) - rootRect.top;
  const holder = document.createElement('div');
  holder.className = 'lumeo-shr-strips';
  holder.style.left = (nat.left - rootRect.left + (shift || 0)) + 'px';
  holder.style.top = lineRel + 'px';
  holder.style.width = w + 'px';
  holder.style.height = '0px';
  const strips = [];
  for (let i = 0; i < n; i++) {
    const strip = document.createElement('div');
    strip.className = 'lumeo-shr-strip';
    strip.style.left = (i * sw) + 'px';
    strip.style.width = (sw + 0.5) + 'px';
    const inner = document.createElement('div');
    inner.className = 'lumeo-shr-strip-inner';
    inner.style.width = w + 'px';
    inner.style.height = h + 'px';
    inner.style.left = (-i * sw) + 'px';
    const clone = row.cloneNode(true);
    scrub(clone);
    clone.style.width = '100%';
    clone.style.height = '100%';
    clone.style.margin = '0';
    inner.appendChild(clone);
    strip.appendChild(inner);
    holder.appendChild(strip);
    strips.push({ el: strip, inner, i, dir: (i * 7 + 3) % 5 < 2 ? -1 : 1, delay: ((i * 37) % 11) * 28 + Math.random() * 60, dur: 620 + ((i * 53) % 9) * 55 });
  }
  holder.setAttribute('aria-hidden', 'true');
  holder.inert = true;
  s.layer.appendChild(holder);
  return { holder, strips, w, h, sw };
}

function scrub(node) {
  node.removeAttribute('style');
  for (const a of ['data-feeding', 'data-dragging', 'data-grabbed', 'role', 'aria-keyshortcuts', 'aria-label', 'aria-posinset', 'aria-setsize']) node.removeAttribute(a);
  node.removeAttribute('id');
  node.removeAttribute('tabindex');
  node.removeAttribute('name');
  for (const el of node.querySelectorAll('[id]')) el.removeAttribute('id');
  for (const el of node.querySelectorAll('[tabindex]')) el.setAttribute('tabindex', '-1');
  for (const el of node.querySelectorAll('video, audio')) { try { el.pause(); } catch { /* ignore */ } }
}

function startFeedFromDrag(s, d, cross) {
  const row = d.row;
  releaseDrag(s, d);
  for (const o of d.others) { o.el.style.transition = ''; o.el.style.transform = ''; }
  row.style.zIndex = '';
  feed(s, row, { tx: d.tx, ty: d.ty, cross, tilt: d.tilt });
}

export function shred(root, key, silent) {
  const s = states.get(root);
  if (!s) return false;
  const row = rowByKey(s, key);
  if (!row || row.hasAttribute('data-feeding')) return false;
  feed(s, row, { tx: 0, ty: 0, cross: 0, tilt: 0, silent: !!silent });
  return true;
}

function feed(s, row, from) {
  const text = (row.textContent || '').replace(/\s+/g, ' ').trim().slice(0, 80);
  const key = parseInt(row.dataset.key, 10);
  row.setAttribute('data-feeding', 'true');
  notify(s, 'OnShredStarted', key);
  const nat = naturalRect(row);
  const done = () => {
    s.feeding.delete(row);
    notify(s, 'OnRowShredded', key, text);
  };
  if (reduced()) {
    // No strips: the row just fades out where it is.
    row.style.transition = 'opacity 220ms ease';
    row.style.opacity = '0';
    row.style.clipPath = '';
    setTimeout(() => { done(); }, 230);
    return;
  }
  const { holder, strips, h } = buildStrips(s, row, nat, from.tx);
  const o = s.opts;
  const rootRect = s.root.getBoundingClientRect();
  const line = lineY(s);
  const bottomNat = nat.bottom;
  const startTy = from.ty;
  const startTx = from.tx;
  // Distance to travel before the row's leading edge reaches the line (keyboard / auto feeds).
  const travel = Math.max(0, line - (bottomNat + startTy));
  const travelMs = travel > 0 ? clamp(travel / 1.6, 160, 520) : 0;
  const fallH = Math.max(40, rootRect.bottom - line);
  const t0 = performance.now();
  let tDone = 0;
  let notified = false;
  let d0 = Math.max(0, from.cross);
  const boost = 2.2;

  row.style.transition = 'none';
  row.style.zIndex = '4';
  const entry = { cancel: false };
  s.feeding.add(row);

  const tick = now => {
    if (entry.cancel) { holder.remove(); return; }
    const t = now - t0;
    let d;
    let ty = startTy;
    if (travelMs && t < travelMs) {
      const p = easeOut(t / travelMs);
      ty = startTy + travel * p;
      d = 0;
    } else {
      const tf = Math.max(0, (t - travelMs) / 1000);
      const dist = o.feedSpeed * tf + o.feedSpeed * boost * 0.3 * (1 - Math.exp(-tf / 0.3));
      d = Math.min(h, d0 + dist);
      ty = startTy + travel + (d - d0);
    }
    // the real row: slides down and is clipped at the slit
    const tilt = from.tilt * (1 - Math.min(1, t / 160));
    row.style.transform = `translate(${startTx}px, ${ty}px) rotate(${tilt.toFixed(2)}deg)`;
    const hidden = Math.max(0, Math.min(h, (bottomNat + ty) - line));
    row.style.clipPath = hidden > 0 ? `inset(0 0 ${hidden}px 0)` : '';

    // the strips
    const wave = o.curl;
    const tt = t / 1000;
    if (!tDone) {
      holder.style.height = d + 'px';
      for (const st of strips) {
        const amp = wave * Math.min(1, d / Math.max(12, h * 0.6));
        const rz = amp * 5 * Math.sin(st.i * 0.9 + tt * 6);
        const rx = amp * 16 * Math.sin(st.i * 0.55 + tt * 3.4);
        st.el.style.height = d + 'px';
        st.inner.style.top = (d - h) + 'px';
        st.el.style.transform = `rotateZ(${rz.toFixed(2)}deg) rotateX(${rx.toFixed(2)}deg)`;
      }
      if (d >= h) {
        tDone = t;
        for (const st of strips) { st.el.style.height = h + 'px'; st.inner.style.top = '0px'; }
        row.style.visibility = 'hidden';
        if (!notified) { notified = true; done(); }
      }
      requestAnimationFrame(tick);
      return;
    }
    // falling
    let alive = false;
    const ft = t - tDone;
    for (const st of strips) {
      const u = clamp((ft - st.delay) / st.dur, 0, 1);
      if (u < 1) alive = true;
      const y = fallH * Math.pow(u, 1.8);
      const sway = wave * 18 * st.dir * Math.sin(u * 3.1) * u;
      const rz = wave * (6 * Math.sin(st.i * 0.9 + tt * 6) * (1 - u) + st.dir * 70 * u * u);
      const rx = wave * (16 * Math.sin(st.i * 0.55 + tt * 3.4) * (1 - u) + 55 * u);
      st.el.style.transform = `translate(${sway.toFixed(1)}px, ${y.toFixed(1)}px) rotateZ(${rz.toFixed(1)}deg) rotateX(${rx.toFixed(1)}deg)`;
      st.el.style.opacity = String(1 - u * u);
    }
    if (alive) requestAnimationFrame(tick);
    else holder.remove();
  };
  requestAnimationFrame(tick);
  s.cancellers.push(() => { entry.cancel = true; holder.remove(); });
}

// Brings a row back after it was shredded in a mode that keeps its item (loop, loop after delete, auto animate).
export function restore(root, key) {
  const s = states.get(root);
  if (!s) return;
  const row = rowByKey(s, key);
  if (!row) return;
  resetRow(row);
}

function resetRow(row) {
  row.removeAttribute('data-feeding');
  row.style.transition = '';
  row.style.transform = '';
  row.style.clipPath = '';
  row.style.opacity = '';
  row.style.visibility = '';
  row.style.zIndex = '';
}

export function focusRow(root, key) {
  const s = states.get(root);
  if (!s) return;
  const row = rowByKey(s, key);
  if (row) row.focus({ preventScroll: false });
}

// ---------------------------------------------------------------- lifecycle

export function init(root, list, slit, layer, opts, dotnet) {
  dispose(root);
  const s = {
    root, list, slit, layer, opts: normalise(opts), dotnet, drag: null, rects: null, feeding: new Set(), cancellers: [],
    pendingReorder: false, pendingTimer: 0, suppressClick: false, cleanup: [],
  };
  states.set(root, s);
  const on = (target, type, fn, opt) => { target.addEventListener(type, fn, opt); s.cleanup.push(() => target.removeEventListener(type, fn, opt)); };
  on(list, 'pointerdown', e => onPointerDown(s, e));
  on(list, 'pointermove', e => onPointerMove(s, e));
  on(list, 'pointerup', e => onPointerUp(s, e));
  on(list, 'pointercancel', e => onPointerCancel(s, e));
  on(list, 'click', e => { if (s.suppressClick) { e.preventDefault(); e.stopPropagation(); } }, true);
  on(list, 'keydown', e => onKeyDown(s, e));
  on(list, 'dragstart', e => e.preventDefault());
  s.mo = new MutationObserver(() => onMutations(s));
  s.mo.observe(list, { childList: true });
  snapshot(s);
  if (typeof ResizeObserver === 'function') {
    let t = 0;
    s.ro = new ResizeObserver(() => { clearTimeout(t); t = setTimeout(() => { if (states.get(root) === s) snapshot(s); }, 120); });
    s.ro.observe(root);
  }
}

function normalise(o) {
  return {
    gap: Math.max(0, +o.gap || 0),
    feedSpeed: clamp(+o.feedSpeed || 180, 20, 4000),
    bite: Math.max(0, +o.bite || 0),
    autoFeed: !!o.autoFeed,
    stripWidth: clamp(+o.stripWidth || 10, 2, 200),
    curl: clamp(+o.curl || 0, 0, 3),
    dragTilt: clamp(+o.dragTilt || 0, 0, 30),
    lift: clamp(+o.lift || 1, 1, 1.3),
    disabled: !!o.disabled,
  };
}

export function update(root, opts) {
  const s = states.get(root);
  if (s) s.opts = normalise(opts);
}

export function dispose(root) {
  const s = states.get(root);
  if (!s) return;
  for (const c of s.cancellers) { try { c(); } catch { /* ignore */ } }
  if (s.mo) s.mo.disconnect();
  if (s.ro) s.ro.disconnect();
  if (s.pendingTimer) clearTimeout(s.pendingTimer);
  for (const fn of s.cleanup) { try { fn(); } catch { /* ignore */ } }
  s.dotnet = null;
  states.delete(root);
}
