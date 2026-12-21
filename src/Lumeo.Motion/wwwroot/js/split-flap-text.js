// SplitFlapText: sequences the flips of a split-flap board. The markup of the tiles' insides is built here
// (Blazor renders only empty tile shells), so a Blazor re-render never touches a turning flap.
// One CSS/WAAPI animation per flap half; nothing runs per frame in JS and nothing goes through a Blazor render.

const states = new WeakMap();
const reduceQuery = typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : null;

function reduced() { return !!(reduceQuery && reduceQuery.matches); }

function buildCell(cell) {
  cell.textContent = '';
  const mk = (cls, withSheen) => {
    const h = document.createElement('span');
    h.className = cls;
    const b = document.createElement('b');
    h.appendChild(b);
    if (withSheen) { const s = document.createElement('i'); s.className = 'lumeo-sf-sheen'; h.appendChild(s); }
    return h;
  };
  const top = mk('lumeo-sf-half lumeo-sf-top');
  const bot = mk('lumeo-sf-half lumeo-sf-bot');
  const ftop = mk('lumeo-sf-half lumeo-sf-flap lumeo-sf-ftop', true);
  const fbot = mk('lumeo-sf-half lumeo-sf-flap lumeo-sf-fbot');
  cell.append(top, bot, ftop, fbot);
  return { el: cell, top: top.firstChild, bot: bot.firstChild, ftop: ftop, fbot: fbot, ftopB: ftop.firstChild, fbotB: fbot.firstChild, sheen: ftop.lastChild, cur: null, token: 0, anims: [] };
}

function glyph(ch) { return ch === ' ' || ch == null ? '' : ch; }

function setStatic(c, ch) {
  const g = glyph(ch);
  c.top.textContent = g;
  c.bot.textContent = g;
  c.cur = ch;
}

function cancelCell(c) {
  c.token++;
  for (const a of c.anims) { try { a.cancel(); } catch { /* already finished */ } }
  c.anims = [];
  c.ftop.style.visibility = 'hidden';
  c.fbot.style.visibility = 'hidden';
}

function animate(c, node, frames, ms, easing) {
  const a = node.animate(frames, { duration: ms, easing, fill: 'forwards' });
  c.anims.push(a);
  return a.finished.catch(() => null);
}

function pathFor(st, from, to) {
  const drum = st.drum;
  const n = drum.length;
  const t = drum.indexOf(to);
  const f = from == null ? -1 : drum.indexOf(from);
  if (t < 0 || f < 0 || n < 2) return [to];
  const steps = (t - f + n) % n;
  if (steps === 0) return [];
  const len = Math.min(steps, st.flips);
  const out = [];
  for (let j = 0; j < len; j++) out.push(drum[(t - len + 1 + j + n * 2) % n]);
  return out;
}

async function flipTo(st, c, target, delay) {
  if (c.cur === target) return;
  cancelCell(c);
  const my = c.token;
  const path = pathFor(st, c.cur, target);
  if (path.length === 0) { setStatic(c, target); return; }
  if (delay > 0) await new Promise(r => setTimeout(r, delay));
  if (c.token !== my || st.dead) return;
  const half = Math.max(10, st.flip / 2);
  const depth = st.depth;
  for (const next of path) {
    if (c.token !== my || st.dead) return;
    const prev = c.cur;
    c.top.textContent = glyph(next);
    c.bot.textContent = glyph(prev);
    c.ftopB.textContent = glyph(prev);
    c.fbotB.textContent = glyph(next);
    c.ftop.style.visibility = 'visible';
    c.fbot.style.visibility = 'hidden';
    c.sheen.style.opacity = '0';
    const shade = 1 - 0.55 * depth;
    const a1 = animate(c, c.ftop, [
      { transform: 'rotateX(0deg)', filter: 'brightness(1)' },
      { transform: 'rotateX(-90deg)', filter: 'brightness(' + shade + ')' },
    ], half, 'ease-in');
    if (st.glare > 0) animate(c, c.sheen, [{ opacity: 0 }, { opacity: st.glare }], half, 'ease-in');
    await a1;
    if (c.token !== my || st.dead) return;
    c.ftop.style.visibility = 'hidden';
    c.fbot.style.visibility = 'visible';
    c.fbotB.textContent = glyph(next);
    const a2 = animate(c, c.fbot, [
      { transform: 'rotateX(90deg)', filter: 'brightness(' + shade + ')' },
      { transform: 'rotateX(0deg)', filter: 'brightness(1)' },
    ], half, 'cubic-bezier(.3,1.5,.6,1)');
    await a2;
    if (c.token !== my || st.dead) return;
    c.bot.textContent = glyph(next);
    c.cur = next;
    c.fbot.style.visibility = 'hidden';
    c.anims = [];
  }
}

function ranks(st) {
  const cols = st.cols, rows = st.rows, total = cols * rows;
  const out = new Array(total);
  if (st.order === 'random') {
    const idx = Array.from({ length: total }, (_, i) => i);
    for (let i = total - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); [idx[i], idx[j]] = [idx[j], idx[i]]; }
    idx.forEach((cell, rank) => { out[cell] = rank / Math.max(1, rows); });
    return out;
  }
  for (let i = 0; i < total; i++) {
    const col = i % cols;
    out[i] = st.order === 'right' ? cols - 1 - col : st.order === 'center' ? Math.abs(col - (cols - 1) / 2) : col;
  }
  return out;
}

function syncCells(st) {
  const els = Array.from(st.el.querySelectorAll('.lumeo-sf-cell'));
  const changed = els.length !== st.cells.length || els.some((e, i) => st.cells[i]?.el !== e);
  if (!changed) return false;
  for (const c of st.cells) cancelCell(c);
  st.cells = els.map(buildCell);
  return true;
}

function showFrame(st, index, animateIt) {
  const frame = st.frames[index] ?? '';
  const total = st.cells.length;
  const rk = ranks(st);
  st.shown = index;
  const doAnimate = animateIt && !reduced();
  for (let i = 0; i < total; i++) {
    const ch = frame[i] ?? ' ';
    const c = st.cells[i];
    if (!doAnimate) { cancelCell(c); setStatic(c, ch); continue; }
    flipTo(st, c, ch, Math.round(rk[i] * st.stagger));
  }
}

function totalTime(st) {
  const maxRank = Math.max(st.cols, 1);
  return maxRank * st.stagger + (st.flips + 1) * st.flip;
}

function active(st) { return st.visible && !document.hidden && !st.dead; }

function schedule(st, wait) {
  clearTimeout(st.timer);
  st.timer = null;
  st.waiting = false;
  if (st.frames.length < 2 || st.dead) return;
  if (!st.loop && st.shown >= st.frames.length - 1) return;
  st.timer = setTimeout(() => tick(st), wait);
}

function tick(st) {
  st.timer = null;
  if (st.dead || st.frames.length < 2) return;
  if (!active(st)) { st.waiting = true; return; }
  let next = st.shown + 1;
  if (next >= st.frames.length) { if (!st.loop) return; next = 0; }
  go(st, next, true);
}

function go(st, index, animateIt) {
  showFrame(st, index, animateIt);
  report(st, index);
  schedule(st, st.interval + (reduced() ? 0 : totalTime(st)));
}

function report(st, index) {
  if (st.dotnet) st.dotnet.invokeMethodAsync('NotifyPhrase', index).catch(() => { });
}

function wake(st) {
  if (st.waiting && active(st)) {
    st.waiting = false;
    schedule(st, 0);
  }
}

function startIntro(st) {
  if (st.started || st.dead) return;
  st.started = true;
  go(st, 0, st.intro);
}

function apply(st, opts) {
  st.cols = opts.cols; st.rows = opts.rows;
  st.interval = opts.interval; st.drum = opts.drum; st.flip = opts.flip; st.stagger = opts.stagger;
  st.flips = opts.flips; st.order = opts.order; st.loop = opts.loop; st.intro = opts.intro;
  st.glare = opts.glare; st.depth = opts.depth;
}

export function init(el, opts, dotnet) {
  dispose(el);
  const st = {
    el, dotnet, cells: [], frames: [], shown: -1, timer: null, waiting: false, visible: true, dead: false, started: false,
    cols: 0, rows: 0, interval: 2400, drum: ' ', flip: 120, stagger: 60, flips: 8, order: 'left', loop: true, intro: true, glare: 0, depth: 0.5,
    io: null, vis: null,
  };
  states.set(el, st);
  apply(st, opts);
  st.frames = opts.frames;
  syncCells(st);
  // Blank board first: every tile starts on the drum's first character when there is a blank (a space), else empty.
  for (const c of st.cells) setStatic(c, st.drum.indexOf(' ') >= 0 ? ' ' : null);
  st.vis = () => wake(st);
  document.addEventListener('visibilitychange', st.vis);
  if (typeof IntersectionObserver === 'function') {
    st.visible = false;
    st.io = new IntersectionObserver(entries => {
      const e = entries[entries.length - 1];
      st.visible = !!e.isIntersecting;
      if (st.visible) { if (!st.started) startIntro(st); else wake(st); }
    }, { threshold: 0.05 });
    st.io.observe(el);
  } else {
    startIntro(st);
  }
}

export function configure(el, opts) {
  const st = states.get(el);
  if (!st) return;
  const framesChanged = JSON.stringify(st.frames) !== JSON.stringify(opts.frames);
  apply(st, opts);
  st.frames = opts.frames;
  const rebuilt = syncCells(st);
  if (st.frames.length === 0) { for (const c of st.cells) { cancelCell(c); setStatic(c, ' '); } clearTimeout(st.timer); return; }
  if (rebuilt) {
    for (const c of st.cells) setStatic(c, ' ');
    st.shown = Math.min(Math.max(st.shown, 0), st.frames.length - 1);
    showFrame(st, st.shown, false);
    if (framesChanged) report(st, st.shown);
    schedule(st, st.interval);
    return;
  }
  if (!st.started) return;
  if (framesChanged) {
    const idx = Math.min(Math.max(st.shown, 0), st.frames.length - 1);
    // A single phrase that changed (Text) flips right away; a list restarts from its first entry.
    go(st, st.frames.length === 1 ? 0 : idx, true);
  } else {
    schedule(st, st.interval);
  }
}

export function dispose(el) {
  const st = states.get(el);
  if (!st) return;
  st.dead = true;
  clearTimeout(st.timer);
  if (st.io) st.io.disconnect();
  if (st.vis) document.removeEventListener('visibilitychange', st.vis);
  for (const c of st.cells) cancelCell(c);
  states.delete(el);
}
