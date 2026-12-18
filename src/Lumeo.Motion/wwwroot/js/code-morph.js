// CodeMorph: the animation half of the component. Blazor renders every snippet as keyed token spans (a token that survives from one
// snippet to the next keeps its key). Before a change the page calls snapshot() to remember where each key sits; after Blazor has
// rendered the new snippet it calls play(), which slides kept tokens from their old position (FLIP), fades new ones in and shows
// ghost copies of removed ones fading out. Autoplay and fit-to-width live here too. Nothing runs per frame.

const states = new WeakMap();
const reduceQuery = typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : null;
const reduced = () => !!(reduceQuery && reduceQuery.matches);

const q = (el, sel) => el.querySelector(sel);

function active(st) {
  if (!st.visible || document.hidden || st.dead) return false;
  if (st.pauseOnHover && (st.hover || st.focus)) return false;
  return true;
}

function schedule(st) {
  clearTimeout(st.timer);
  st.timer = null;
  st.waiting = false;
  if (!st.playing || st.count < 2 || st.dead) return;
  st.timer = setTimeout(() => tick(st), st.interval);
}

function tick(st) {
  st.timer = null;
  if (st.dead || !st.playing) return;
  if (!active(st)) { st.waiting = true; return; }
  // The next schedule() comes from play() once the new snippet is on screen; at the end of a non-looping run nothing follows.
  st.dotnet.invokeMethodAsync('Advance').catch(() => { });
}

function wake(st) {
  if (st.waiting && active(st)) schedule(st);
}

function fit(st) {
  const el = st.el;
  if (!st.fit) { el.style.removeProperty('--lumeo-code-morph-fit'); return; }
  const body = q(el, '.lumeo-cm-body');
  const code = q(el, '.lumeo-cm-code');
  const ghosts = q(el, '.lumeo-cm-ghosts');
  if (!body || !code || !ghosts) return;
  el.style.setProperty('--lumeo-code-morph-fit', '1');
  const probe = document.createElement('span');
  probe.style.cssText = 'position:absolute;visibility:hidden;width:1ch;height:0;';
  ghosts.appendChild(probe);
  const ch = probe.getBoundingClientRect().width;
  probe.remove();
  const ln = q(el, '.lumeo-cm-ln');
  const gutter = ln ? ln.getBoundingClientRect().width : 0;
  const cs = getComputedStyle(code);
  const pad = (parseFloat(cs.paddingLeft) || 0) + (parseFloat(cs.paddingRight) || 0);
  const need = st.cols * ch + gutter;
  const avail = body.clientWidth - pad;
  let f = need > 0 ? avail / need : 1;
  f = Math.max(0.5, Math.min(1, f));
  el.style.setProperty('--lumeo-code-morph-fit', f.toFixed(3));
}

function apply(st, o) {
  st.autoplayOpt = o.autoplay; st.interval = o.interval; st.loop = o.loop; st.pauseOnHover = o.pauseOnHover;
  st.duration = o.duration; st.fit = o.fit; st.cols = o.cols; st.count = o.count;
}

export function init(el, o, dotnet) {
  dispose(el);
  const st = {
    el, dotnet, snap: null, timer: null, waiting: false, playing: false, hover: false, focus: false, visible: true, dead: false,
    anims: [], cleanup: [], io: null, ro: null, lastWidth: -1,
    autoplayOpt: false, interval: 4200, loop: true, pauseOnHover: true, duration: 800, fit: true, cols: 1, count: 0,
  };
  states.set(el, st);
  apply(st, o);
  st.playing = st.autoplayOpt;
  const on = (target, type, fn) => { target.addEventListener(type, fn); st.cleanup.push(() => target.removeEventListener(type, fn)); };
  on(el, 'pointerenter', () => { st.hover = true; });
  on(el, 'pointerleave', () => { st.hover = false; wake(st); });
  on(el, 'focusin', () => { st.focus = true; });
  on(el, 'focusout', () => { st.focus = false; wake(st); });
  on(document, 'visibilitychange', () => wake(st));
  if (typeof IntersectionObserver === 'function') {
    st.visible = false;
    st.io = new IntersectionObserver(entries => {
      st.visible = !!entries[entries.length - 1].isIntersecting;
      wake(st);
    }, { threshold: 0.1 });
    st.io.observe(el);
  }
  const body = q(el, '.lumeo-cm-body');
  if (body && typeof ResizeObserver === 'function') {
    st.ro = new ResizeObserver(() => {
      const w = body.clientWidth;
      if (Math.abs(w - st.lastWidth) < 0.5) return;
      st.lastWidth = w;
      fit(st);
    });
    st.ro.observe(body);
  }
  fit(st);
  schedule(st);
}

export function configure(el, o) {
  const st = states.get(el);
  if (!st) return;
  const prevAuto = st.autoplayOpt;
  apply(st, o);
  if (st.autoplayOpt !== prevAuto) st.playing = st.autoplayOpt;
  fit(st);
  schedule(st);
}

export function setPlaying(el, on) {
  const st = states.get(el);
  if (!st) return;
  st.playing = !!on;
  schedule(st);
}

export function snapshot(el) {
  const st = states.get(el);
  if (!st) return;
  const body = q(el, '.lumeo-cm-body');
  if (!body) return;
  const br = body.getBoundingClientRect();
  const map = new Map();
  body.querySelectorAll('.lumeo-cm-code .lumeo-cm-t').forEach(t => {
    const r = t.getBoundingClientRect();
    map.set(t.getAttribute('data-k'), { x: r.left - br.left, y: r.top - br.top, node: t.cloneNode(true) });
  });
  st.snap = map;
}

function cancelAnims(st) {
  for (const a of st.anims) { try { a.cancel(); } catch { /* finished */ } }
  st.anims = [];
}

export function play(el, duration) {
  const st = states.get(el);
  if (!st) return;
  const snap = st.snap;
  st.snap = null;
  cancelAnims(st);
  const body = q(el, '.lumeo-cm-body');
  const ghosts = q(el, '.lumeo-cm-ghosts');
  if (ghosts) ghosts.textContent = '';
  fit(st);
  if (body && snap) {
    if (reduced() || duration <= 0) {
      const code = q(el, '.lumeo-cm-code');
      if (code && duration > 0) st.anims.push(code.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 160, easing: 'ease-out' }));
    } else {
      const br = body.getBoundingClientRect();
      const seen = new Set();
      body.querySelectorAll('.lumeo-cm-code .lumeo-cm-t').forEach(t => {
        const k = t.getAttribute('data-k');
        const old = snap.get(k);
        if (old) {
          seen.add(k);
          const r = t.getBoundingClientRect();
          const dx = old.x - (r.left - br.left);
          const dy = old.y - (r.top - br.top);
          if (Math.abs(dx) > 0.5 || Math.abs(dy) > 0.5) {
            st.anims.push(t.animate([{ transform: 'translate(' + dx + 'px,' + dy + 'px)' }, { transform: 'translate(0,0)' }],
              { duration, easing: 'cubic-bezier(.4,0,.2,1)' }));
          }
        } else {
          st.anims.push(t.animate([{ opacity: 0 }, { opacity: 1 }], { duration: duration * 0.55, delay: duration * 0.4, easing: 'ease-out', fill: 'backwards' }));
        }
      });
      if (ghosts) {
        for (const [k, old] of snap) {
          if (seen.has(k)) continue;
          const g = old.node;
          g.removeAttribute('data-k');
          g.classList.add('lumeo-cm-ghost');
          g.style.left = old.x + 'px';
          g.style.top = old.y + 'px';
          ghosts.appendChild(g);
          const a = g.animate([{ opacity: 1 }, { opacity: 0 }], { duration: duration * 0.4, easing: 'ease-in', fill: 'forwards' });
          a.onfinish = () => g.remove();
          st.anims.push(a);
        }
      }
    }
  }
  schedule(st);
}

export function dispose(el) {
  const st = states.get(el);
  if (!st) return;
  st.dead = true;
  clearTimeout(st.timer);
  cancelAnims(st);
  if (st.io) st.io.disconnect();
  if (st.ro) st.ro.disconnect();
  for (const fn of st.cleanup) fn();
  states.delete(el);
}
