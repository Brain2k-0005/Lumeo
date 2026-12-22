// MorphingDock. .NET decides which panel is open; this module measures the dock and sets the
// width, height and corner radius of the shell. A CSS transition (spring easing built in .NET)
// does the animating, so nothing runs per frame here. It also gives the toolbar its roving
// arrow-key navigation and tells .NET when a resize has settled so a leaving panel can go.

const states = new WeakMap();

function reduced() {
  return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
}

function parts(root) {
  return {
    shell: root.querySelector('[data-shell]'),
    panels: root.querySelector('[data-panels]'),
    bar: root.querySelector('[data-bar]'),
  };
}

function buttons(bar) {
  return Array.from(bar.querySelectorAll('.lumeo-mdock-btn:not([disabled])'));
}

function setRoving(bar, current) {
  const list = buttons(bar);
  if (!list.length) return;
  const cur = current && list.includes(current) ? current : (list.find((b) => b.getAttribute('data-active') === 'true') || list[0]);
  for (const b of list) b.setAttribute('tabindex', b === cur ? '0' : '-1');
}

export function init(root, dotnetRef) {
  if (!root || states.has(root)) return;
  const st = {
    root,
    ref: dotnetRef,
    last: null,
    timer: 0,
    ro: null,
    panelH: -1,
    disposed: false,
    cleanup: [],
  };
  states.set(root, st);
  const { bar } = parts(root);
  const on = (target, type, fn, opts) => {
    target.addEventListener(type, fn, opts);
    st.cleanup.push(() => target.removeEventListener(type, fn, opts));
  };

  // Toolbar: Left/Right (mirrored in RTL), Home, End move between the buttons.
  on(bar, 'keydown', (e) => {
    if (e.altKey || e.ctrlKey || e.metaKey) return;
    const list = buttons(bar);
    const i = list.indexOf(document.activeElement);
    if (i < 0) return;
    const rtl = getComputedStyle(bar).direction === 'rtl';
    let next = -1;
    if (e.key === 'ArrowRight') next = rtl ? i - 1 : i + 1;
    else if (e.key === 'ArrowLeft') next = rtl ? i + 1 : i - 1;
    else if (e.key === 'Home') next = 0;
    else if (e.key === 'End') next = list.length - 1;
    else return;
    e.preventDefault();
    next = (next + list.length) % list.length;
    setRoving(bar, list[next]);
    list[next].focus();
  });
  on(bar, 'focusin', (e) => {
    if (e.target instanceof HTMLElement && e.target.classList.contains('lumeo-mdock-btn')) setRoving(bar, e.target);
  });

  // Viewport changes re-fit the open panel without animating.
  const onResize = () => { if (st.last) measureAndApply(st, st.last, false); };
  on(window, 'resize', onResize);
}

function availableWidth(root, position) {
  if (position === 'inline') {
    const p = root.parentElement;
    if (p) {
      const cs = getComputedStyle(p);
      const w = p.clientWidth - (parseFloat(cs.paddingLeft) || 0) - (parseFloat(cs.paddingRight) || 0);
      if (w > 0) return w;
    }
  }
  return Math.max(120, window.innerWidth - 32);
}

// A toolbar wider than the room there is: first tighten the gap, then shrink the buttons, and only then let it scroll.
const MIN_GAP = 4;
const MIN_BUTTON = 28;
function fitBar(root, bar, room) {
  const own = getComputedStyle(root);
  const btn = parseFloat(own.getPropertyValue('--lumeo-mdock-btn')) || 46;
  const gap = parseFloat(own.getPropertyValue('--lumeo-mdock-gap')) || 0;
  const n = bar.querySelectorAll('.lumeo-mdock-btn').length;
  let b = btn, g = gap;
  if (n > 0 && n * b + (n - 1) * g > room) {
    if (n > 1) g = Math.max(Math.min(MIN_GAP, gap), Math.min(gap, (room - n * b) / (n - 1)));
    b = Math.max(Math.min(MIN_BUTTON, btn), Math.min(btn, Math.floor((room - (n - 1) * g) / n)));
  }
  const set = (name, v, base) => { if (v === base) bar.style.removeProperty(name); else bar.style.setProperty(name, v + 'px'); };
  set('--lumeo-mdock-btn', b, btn);
  set('--lumeo-mdock-gap', g, gap);
  const natural = n * b + Math.max(0, n - 1) * g;
  bar.toggleAttribute('data-scroll', natural > room + 0.5);
  // Computed, not measured: the bar is capped at the shell's current width, so measuring it would keep a dock small forever.
  return Math.min(natural, Math.max(0, room));
}

function measureAndApply(st, o, animate) {
  const { root } = st;
  const { shell, panels, bar } = parts(root);
  if (!shell || !panels || !bar) return false;
  const cs = getComputedStyle(shell);
  const pad = parseFloat(cs.paddingLeft) || 0;
  const padV = parseFloat(cs.paddingTop) || 0;
  const radius = parseFloat(getComputedStyle(root).getPropertyValue('--lumeo-mdock-radius')) || 0;
  const maxW = availableWidth(root, o.position);
  const barW = fitBar(root, bar, maxW - pad * 2);
  const barH = bar.offsetHeight;
  const closedW = Math.ceil(barW + pad * 2);
  const closedH = Math.ceil(barH + padV * 2);

  let w = closedW;
  let h = closedH;
  let panel = null;
  if (o.open) {
    panel = panels.querySelector('[data-panel][data-state="active"]');
    if (panel) {
      w = Math.max(closedW, Math.min(o.width, maxW));
      panels.style.width = Math.max(0, w - pad * 2) + 'px';
      if (o.height) panel.style.height = Math.round(o.height) + 'px';
      else panel.style.removeProperty('height');
      const ph = Math.ceil(panel.offsetHeight);
      st.panelH = ph;
      const inner = parseFloat(getComputedStyle(panels).getPropertyValue('--lumeo-mdock-inner-gap')) || 8;
      h = Math.ceil(padV * 2 + ph + inner + barH);
      if (st.ro) st.ro.disconnect();
      if (typeof ResizeObserver !== 'undefined') {
        st.ro = new ResizeObserver(() => {
          if (st.disposed || !st.last) return;
          const cur = Math.ceil(panel.offsetHeight);
          if (Math.abs(cur - st.panelH) >= 1) measureAndApply(st, st.last, true);
        });
        st.ro.observe(panel);
      }
    }
  } else if (st.ro) {
    st.ro.disconnect();
    st.ro = null;
  }

  const open = !!(o.open && panel);
  const r = open ? Math.min(radius, w / 2, h / 2) : Math.min(radius, h / 2);
  const instant = !animate || reduced();
  if (instant) shell.style.transition = 'none';
  shell.style.width = w + 'px';
  shell.style.height = h + 'px';
  shell.style.borderRadius = r + 'px';
  if (instant) {
    void shell.offsetWidth; // flush so the next change animates from here
    shell.style.removeProperty('transition');
  }
  return true;
}

export function layout(root, o) {
  const st = states.get(root);
  if (!st) return false;
  const { bar } = parts(root);
  if (!bar) return false;
  // Buttons of just-registered items are rendered one pass later: ask .NET to send this again.
  if (bar.querySelectorAll('.lumeo-mdock-btn').length !== o.buttons) return false;

  st.last = o;
  setRoving(bar);
  root.removeAttribute('data-settled');
  clearTimeout(st.timer);
  const ok = measureAndApply(st, o, !o.immediate);
  if (!ok) return false;

  const dur = reduced() || o.immediate ? 0 : parseFloat(getComputedStyle(root).getPropertyValue('--lumeo-mdock-dur')) || 0;
  const version = o.version;
  st.timer = setTimeout(() => {
    if (st.disposed) return;
    root.setAttribute('data-settled', '');
    try {
      const p = st.ref.invokeMethodAsync('NotifySettled', version);
      if (p && p.catch) p.catch(() => {});
    } catch { /* circuit gone */ }
  }, dur + 60);

  if (o.focus === 'panel') {
    const panel = root.querySelector('[data-panel][data-state="active"]');
    if (panel) panel.focus({ preventScroll: true });
  } else if (o.focus === 'button' && o.focusButtonId) {
    const b = document.getElementById(o.focusButtonId);
    if (b) { setRoving(bar, b); b.focus({ preventScroll: true }); }
  }
  return true;
}

export function dispose(root) {
  const st = states.get(root);
  if (!st) return;
  st.disposed = true;
  clearTimeout(st.timer);
  if (st.ro) st.ro.disconnect();
  for (const fn of st.cleanup) { try { fn(); } catch { /* ignore */ } }
  states.delete(root);
}
