// StoryPlayer. Progress runs as a CSS animation on the active segment; this module only
//  - reports when that animation (or a video) ends,
//  - holds the story while the pointer is pressed, the tab is hidden or the story is off-screen,
//  - turns a horizontal swipe into next/previous,
//  - keeps arrow keys / Space from scrolling the page,
//  - drives the active video and its progress variable.
// No per-frame work happens in .NET or here.

const states = new WeakMap();

const HOLD_MS = 240;
const SWIPE_PX = 44;
const MOVE_TOLERANCE = 10;

function activeLayer(root) {
  return root.querySelector('.lumeo-story-enter');
}

function activeVideo(root) {
  const layer = activeLayer(root);
  return layer ? layer.querySelector('video') : null;
}

function activeFill(root) {
  return root.querySelector('.lumeo-story-fill[data-state="active"]');
}

function applyPlayState(st) {
  const { root } = st;
  const stopped = st.paused || st.hold || st.away;
  const v = activeVideo(root);
  if (v) {
    v.muted = true;
    v.loop = !st.autoplay;
    if (stopped || st.ended) {
      v.pause();
    } else {
      const p = v.play();
      if (p && p.catch) p.catch(() => {});
    }
  }
}

function setFlag(st, name, on) {
  if (on) st.root.setAttribute('data-' + name, '');
  else st.root.removeAttribute('data-' + name);
}

export function init(root, dotnetRef) {
  if (!root || states.has(root)) return;
  const st = {
    root,
    ref: dotnetRef,
    paused: false,
    hold: false,
    away: false,
    ended: false,
    autoplay: true,
    tick: -1,
    suppressClick: false,
    visible: true,
    disposed: false,
    cleanup: [],
  };
  states.set(root, st);
  const reduced = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;

  const on = (target, type, fn, opts) => {
    target.addEventListener(type, fn, opts);
    st.cleanup.push(() => target.removeEventListener(type, fn, opts));
  };
  const call = (name, ...args) => {
    if (st.disposed) return;
    try {
      const p = st.ref.invokeMethodAsync(name, ...args);
      if (p && p.catch) p.catch(() => {});
    } catch { /* circuit gone */ }
  };

  // ---- visibility: hold while the story is off-screen or the tab is hidden -----
  const updateAway = () => {
    const away = !st.visible || document.hidden;
    if (away === st.away) return;
    st.away = away;
    setFlag(st, 'away', away);
    applyPlayState(st);
  };
  if ('IntersectionObserver' in window) {
    st.visible = false;
    st.away = true;
    setFlag(st, 'away', true);
    const io = new IntersectionObserver((entries) => {
      for (const e of entries) {
        st.visible = e.isIntersecting && e.intersectionRatio >= 0.25;
        if (st.visible && root.getAttribute('data-intro-state') === 'pending') {
          root.setAttribute('data-intro-state', 'run');
        }
      }
      updateAway();
    }, { threshold: [0, 0.25, 0.5, 1] });
    io.observe(root);
    st.cleanup.push(() => io.disconnect());
  }
  on(document, 'visibilitychange', updateAway);

  // ---- intro ----------------------------------------------------------------
  if (root.getAttribute('data-intro') === 'true' && !(reduced && reduced.matches) && 'IntersectionObserver' in window) {
    root.setAttribute('data-intro-state', 'pending');
    on(root, 'animationend', (e) => {
      if (e.target === root && root.getAttribute('data-intro-state') === 'run') root.setAttribute('data-intro-state', 'done');
    });
  }

  // ---- progress end / leave end / video ---------------------------------------
  on(root, 'animationend', (e) => {
    const t = e.target;
    if (!(t instanceof Element)) return;
    if (t.classList.contains('lumeo-story-fill') && t.getAttribute('data-run') === 'true' && e.animationName.indexOf('lumeo-story-fill') >= 0) {
      const layer = activeLayer(root);
      const tick = layer ? parseInt(layer.getAttribute('data-tick') || '0', 10) : 0;
      call('NotifyEnded', tick);
    } else if (t.classList.contains('lumeo-story-leave')) {
      call('NotifyLeft');
    }
  });
  on(root, 'ended', (e) => {
    if (!(e.target instanceof HTMLVideoElement)) return;
    const layer = e.target.closest('.lumeo-story-enter');
    if (!layer || !st.autoplay) return;
    call('NotifyEnded', parseInt(layer.getAttribute('data-tick') || '0', 10));
  }, true);
  on(root, 'timeupdate', (e) => {
    if (!(e.target instanceof HTMLVideoElement)) return;
    const fill = activeFill(root);
    const v = e.target;
    if (fill && v.duration > 0 && isFinite(v.duration)) fill.style.setProperty('--lumeo-story-p', String(Math.min(1, v.currentTime / v.duration)));
  }, true);
  on(root, 'loadedmetadata', (e) => {
    if (e.target instanceof HTMLVideoElement) applyPlayState(st);
  }, true);

  // ---- keys: stop the page from scrolling on arrows / Space -------------------
  const stage = () => root.querySelector('.lumeo-story-stage');
  on(root, 'keydown', (e) => {
    const s = stage();
    if (!s || e.target !== s) return;
    if (e.key === 'ArrowLeft' || e.key === 'ArrowRight' || e.key === ' ') e.preventDefault();
  });

  // ---- pointer: tap is a click on a zone; hold pauses; swipe navigates --------
  on(root, 'click', (e) => {
    if (st.suppressClick) {
      st.suppressClick = false;
      e.stopPropagation();
      e.preventDefault();
    }
  }, true);

  on(root, 'pointerdown', (e) => {
    const s = stage();
    if (!s || !s.contains(e.target) || e.button > 0 || !e.isPrimary) return;
    const startX = e.clientX, startY = e.clientY, startT = performance.now();
    let held = false, moved = false;
    const timer = setTimeout(() => {
      if (moved) return;
      held = true;
      st.hold = true;
      setFlag(st, 'hold', true);
      applyPlayState(st);
    }, HOLD_MS);
    const finish = (ev, cancelled) => {
      clearTimeout(timer);
      window.removeEventListener('pointerup', up, true);
      window.removeEventListener('pointercancel', cancel, true);
      window.removeEventListener('pointermove', move, true);
      let swipe = 0;
      if (!cancelled && ev) {
        const dx = ev.clientX - startX, dy = ev.clientY - startY;
        if (Math.abs(dx) >= SWIPE_PX && Math.abs(dx) > Math.abs(dy) * 1.5 && performance.now() - startT < 900) swipe = dx < 0 ? 1 : -1;
      }
      if (held) {
        st.hold = false;
        setFlag(st, 'hold', false);
        applyPlayState(st);
      }
      if (held || swipe !== 0 || moved) {
        // The browser still fires a click after this gesture: swallow it so the zone does not also navigate.
        st.suppressClick = !cancelled;
        setTimeout(() => { st.suppressClick = false; }, 60);
      }
      if (swipe !== 0) call('NotifyNavigate', swipe);
    };
    const up = (ev) => finish(ev, false);
    const cancel = (ev) => finish(ev, true);
    const move = (ev) => {
      if (Math.abs(ev.clientX - startX) > MOVE_TOLERANCE || Math.abs(ev.clientY - startY) > MOVE_TOLERANCE) moved = true;
    };
    window.addEventListener('pointerup', up, true);
    window.addEventListener('pointercancel', cancel, true);
    window.addEventListener('pointermove', move, true);
  });

  st.cleanup.push(() => { setFlag(st, 'away', false); setFlag(st, 'hold', false); });
}

export function sync(root, opts) {
  const st = states.get(root);
  if (!st) return;
  st.paused = !!opts.paused;
  st.autoplay = !!opts.autoplay;
  st.ended = !!opts.ended;
  st.tick = opts.tick;
  applyPlayState(st);
}

export function dispose(root) {
  const st = states.get(root);
  if (!st) return;
  st.disposed = true;
  for (const fn of st.cleanup) { try { fn(); } catch { /* ignore */ } }
  const v = activeVideo(root);
  if (v) { try { v.pause(); } catch { /* ignore */ } }
  states.delete(root);
}
