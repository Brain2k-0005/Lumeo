// Keycaps: drives the press state of keys rendered by Blazor. A key is "down" while it carries data-down; the spring itself is a
// CSS transition, so nothing here runs per frame and nothing goes through a Blazor render. The automatic sequence is a cancellable
// async loop that waits while the keys are off screen, hovered or the tab is hidden.

const states = new WeakMap();
const reduceQuery = typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : null;
const reduced = () => !!(reduceQuery && reduceQuery.matches);

const SYMBOLS = {
  '↵': 'enter', '⏎': 'enter', '⇧': 'shift', '⌫': 'backspace', '⌦': 'delete', '⌘': 'meta', '⌃': 'control', '⌥': 'alt',
  '⇥': 'tab', '␣': ' ', '⎋': 'escape', 'esc': 'escape', 'ctrl': 'control', 'cmd': 'meta', 'option': 'alt', 'return': 'enter',
  'space': ' ', '⇪': 'capslock', '←': 'arrowleft', '→': 'arrowright', '↑': 'arrowup', '↓': 'arrowdown',
};

let audio = null;
let audioWanted = false;
let unlocked = false;
function unlockAudio() {
  if (unlocked) return;
  unlocked = true;
  window.removeEventListener('pointerdown', unlockAudio, true);
  window.removeEventListener('keydown', unlockAudio, true);
  if (audioWanted) ensureAudio();
}
window.addEventListener('pointerdown', unlockAudio, true);
window.addEventListener('keydown', unlockAudio, true);

function ensureAudio() {
  if (audio) return audio;
  const Ctx = window.AudioContext || window.webkitAudioContext;
  if (!Ctx) return null;
  try { audio = new Ctx(); } catch { audio = null; }
  return audio;
}

function click() {
  if (!unlocked) return;
  const ctx = ensureAudio();
  if (!ctx) return;
  if (ctx.state === 'suspended') ctx.resume().catch(() => { });
  const len = Math.floor(ctx.sampleRate * 0.035);
  const buf = ctx.createBuffer(1, len, ctx.sampleRate);
  const d = buf.getChannelData(0);
  for (let i = 0; i < len; i++) d[i] = (Math.random() * 2 - 1) * Math.pow(1 - i / len, 3);
  const src = ctx.createBufferSource();
  src.buffer = buf;
  const f = ctx.createBiquadFilter();
  f.type = 'bandpass';
  f.frequency.value = 1800 + Math.random() * 600;
  f.Q.value = 0.9;
  const g = ctx.createGain();
  g.gain.value = 0.12;
  src.connect(f); f.connect(g); g.connect(ctx.destination);
  src.start();
}

function sleep(st, ms, my) {
  return new Promise(resolve => setTimeout(resolve, Math.max(0, ms)));
}

const active = st => st.visible && !st.hover && !document.hidden && !st.dead;

async function waitActive(st, my) {
  while (my === st.run && !active(st)) await new Promise(r => setTimeout(r, 120));
  return my === st.run;
}

function down(st, i, byUser) {
  const k = st.keys[i];
  if (!k || k.hasAttribute('data-down')) return;
  k.setAttribute('data-down', '');
  if (st.sound) click();
  if (byUser && st.report && st.dotnet) st.dotnet.invokeMethodAsync('NotifyPress', i).catch(() => { });
}

function up(st, i) {
  const k = st.keys[i];
  if (k) k.removeAttribute('data-down');
}

function releaseAll(st) { st.keys.forEach((_, i) => up(st, i)); }

function setOutput(st, text) { if (st.out) st.out.textContent = text; }

async function sequence(st, my) {
  const n = st.keys.length;
  const speed = st.speed;
  const hold = 90 / speed;
  setOutput(st, '');
  if (st.mode === 'wave') {
    for (let i = 0; i < n; i++) {
      if (!(await waitActive(st, my))) return false;
      down(st, i, false);
      setTimeout(() => up(st, i), 170 / speed);
      await sleep(st, 70 / speed, my);
    }
    await sleep(st, 260 / speed, my);
  } else if (st.mode === 'combo') {
    for (let i = 0; i < n - 1; i++) {
      if (!(await waitActive(st, my))) return false;
      down(st, i, false);
      await sleep(st, 300 / speed, my);
    }
    if (!(await waitActive(st, my))) return false;
    down(st, n - 1, false);
    await sleep(st, 260 / speed, my);
    releaseAll(st);
    await sleep(st, 200 / speed, my);
  } else {
    let typed = '';
    for (let i = 0; i < n; i++) {
      if (!(await waitActive(st, my))) return false;
      down(st, i, false);
      const label = st.labels[i] ?? '';
      if (label.length === 1 || label === ' ') { typed += label.length === 1 ? label : ' '; setOutput(st, typed); }
      await sleep(st, hold, my);
      up(st, i);
      await sleep(st, Math.max(40, 150 / speed), my);
    }
  }
  return my === st.run;
}

async function loopRun(st) {
  const my = ++st.run;
  while (my === st.run && !st.dead && st.keys.length > 0) {
    if (!(await sequence(st, my))) return;
    if (!st.loop) { st.playing = false; return; }
    await sleep(st, st.loopDelay, my);
  }
}

function startPlaying(st) {
  st.playing = true;
  releaseAll(st);
  loopRun(st);
}

function stopPlaying(st) {
  st.playing = false;
  st.run++;
  releaseAll(st);
}

function keyMatches(k, e) {
  const raw = (k.getAttribute('data-match') ?? '').toLowerCase();
  const label = (k.textContent ?? '').trim().toLowerCase();
  const want = raw.length > 0 ? raw : (SYMBOLS[label] ?? label);
  const ev = (e.key ?? '').toLowerCase();
  if (!want) return false;
  return want === ev || (SYMBOLS[want] ?? want) === ev;
}

function collect(st) {
  st.keys = Array.from(st.el.querySelectorAll('.lumeo-kc-key'));
  st.out = st.el.querySelector('.lumeo-kc-output');
}

function apply(st, o) {
  st.mode = o.mode; st.speed = o.speed; st.loopDelay = o.loopDelay; st.autoplayOpt = o.autoplay; st.loop = o.loop;
  st.keyboard = o.keyboard; st.sound = o.sound; st.intro = o.intro; st.report = o.report; st.labels = o.labels;
  if (st.sound) { audioWanted = true; if (unlocked) ensureAudio(); }
}

function runIntro(st) {
  if (st.introDone) return;
  st.introDone = true;
  if (!st.el.hasAttribute('data-pre')) return;
  st.el.removeAttribute('data-pre');
  st.el.setAttribute('data-intro', '');
  const last = st.keys.length * 45 + 600;
  setTimeout(() => st.el.removeAttribute('data-intro'), last);
}

export function init(el, o, dotnet) {
  dispose(el);
  const st = {
    el, dotnet, keys: [], out: null, run: 0, playing: false, visible: true, hover: false, focus: false, dead: false, introDone: false,
    mode: 'type', speed: 1, loopDelay: 1400, autoplayOpt: true, loop: true, keyboard: true, sound: false, intro: true, report: false, labels: [],
    io: null, held: new Map(), cleanup: [],
  };
  states.set(el, st);
  apply(st, o);
  collect(st);
  if (st.intro && !reduced()) el.setAttribute('data-pre', '');

  const on = (target, type, fn, opts) => { target.addEventListener(type, fn, opts); st.cleanup.push(() => target.removeEventListener(type, fn, opts)); };
  on(el, 'pointerenter', () => { st.hover = true; });
  on(el, 'pointerleave', () => { st.hover = false; });
  on(el, 'focusin', () => { st.focus = true; });
  on(el, 'focusout', () => { st.focus = false; });
  on(el, 'pointerdown', e => {
    const k = e.target.closest?.('.lumeo-kc-key');
    if (!k || !el.contains(k)) return;
    const i = st.keys.indexOf(k);
    if (i < 0) return;
    st.held.set(e.pointerId, i);
    down(st, i, true);
  });
  const release = e => {
    const i = st.held.get(e.pointerId);
    if (i === undefined) return;
    st.held.delete(e.pointerId);
    up(st, i);
  };
  on(window, 'pointerup', release);
  on(window, 'pointercancel', release);
  const kbd = e => {
    if (!st.keyboard || e.repeat || e.ctrlKey || e.metaKey || e.altKey) return;
    if (!(st.hover || st.focus)) return;
    const i = st.keys.findIndex(k => keyMatches(k, e));
    if (i < 0) return;
    if (e.key === ' ' && st.focus) e.preventDefault();
    down(st, i, true);
  };
  on(window, 'keydown', kbd);
  on(window, 'keyup', e => {
    const i = st.keys.findIndex(k => keyMatches(k, e));
    if (i >= 0 && st.keys[i].hasAttribute('data-down') && ![...st.held.values()].includes(i)) up(st, i);
  });
  on(document, 'visibilitychange', () => { });

  const begin = () => {
    runIntro(st);
    if (st.autoplayOpt && !st.playing) startPlaying(st);
  };
  if (typeof IntersectionObserver === 'function') {
    st.visible = false;
    st.io = new IntersectionObserver(entries => {
      const e = entries[entries.length - 1];
      st.visible = !!e.isIntersecting;
      if (st.visible && !st.begun) { st.begun = true; begin(); }
    }, { threshold: 0.15 });
    st.io.observe(el);
  } else {
    st.begun = true;
    begin();
  }
}

export function configure(el, o) {
  const st = states.get(el);
  if (!st) return;
  const prevAuto = st.autoplayOpt;
  const prevMode = st.mode;
  const prevLabels = st.labels.join('\u0001');
  apply(st, o);
  collect(st);
  if (!st.begun) return;
  if (!st.autoplayOpt && st.playing) stopPlaying(st);
  else if (st.autoplayOpt && (!prevAuto || !st.playing || prevMode !== st.mode || prevLabels !== st.labels.join('\u0001'))) startPlaying(st);
}

export function press(el, index) {
  const st = states.get(el);
  if (!st || index < 0 || index >= st.keys.length) return;
  down(st, index, false);
  setTimeout(() => up(st, index), 140);
}

export function play(el) {
  const st = states.get(el);
  if (!st) return;
  st.begun = true;
  runIntro(st);
  startPlaying(st);
}

export function pause(el) {
  const st = states.get(el);
  if (st) stopPlaying(st);
}

export function dispose(el) {
  const st = states.get(el);
  if (!st) return;
  st.dead = true;
  st.run++;
  if (st.io) st.io.disconnect();
  for (const fn of st.cleanup) fn();
  releaseAll(st);
  states.delete(el);
}
