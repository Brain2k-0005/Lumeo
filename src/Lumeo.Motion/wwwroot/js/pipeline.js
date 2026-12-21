// Lumeo.Motion Pipeline: reports three facts about the environment to the component, and nothing per frame.
//   visible  - the element is on screen and the tab is shown (the run only plays while this is true)
//   narrow   - the element is narrower than its horizontal layout needs (Direction.Auto flips to vertical)
//   reduced  - prefers-reduced-motion: reduce
// The run itself (steps, edges, timers) lives in the component; edge filling is a CSS transition.

const states = new WeakMap();

export function observe(el, opts, ref) {
    dispose(el);
    const st = {
        ref,
        minWidth: (opts && opts.minWidth) || 0,
        onScreen: false,
        narrow: false,
        reduced: false,
        last: null,
        io: null,
        ro: null,
        mq: null,
        onMq: null,
        onVis: null,
        disposed: false,
    };
    states.set(el, st);

    const measure = () => {
        const w = el.clientWidth;
        st.narrow = st.minWidth > 0 && w > 0 && w < st.minWidth;
    };
    st.measure = measure;
    st.report = () => {
        if (st.disposed) return;
        const visible = st.onScreen && !document.hidden;
        const key = [visible, st.narrow, st.reduced].join();
        if (key === st.last) return;
        st.last = key;
        st.ref.invokeMethodAsync('OnEnvironment', visible, st.narrow, st.reduced).catch(() => { });
    };

    st.mq = window.matchMedia('(prefers-reduced-motion: reduce)');
    st.reduced = st.mq.matches;
    st.onMq = () => { st.reduced = st.mq.matches; st.report(); };
    st.mq.addEventListener('change', st.onMq);

    st.onVis = () => st.report();
    document.addEventListener('visibilitychange', st.onVis);

    measure();
    st.io = new IntersectionObserver((entries) => {
        const e = entries[entries.length - 1];
        st.onScreen = !!(e && e.isIntersecting);
        st.report();
    }, { threshold: 0.1 });
    st.io.observe(el);

    st.ro = new ResizeObserver(() => { measure(); st.report(); });
    st.ro.observe(el);
}

export function configure(el, opts) {
    const st = states.get(el);
    if (!st) return;
    st.minWidth = (opts && opts.minWidth) || 0;
    st.measure();
    st.report();
}

export function dispose(el) {
    const st = states.get(el);
    if (!st) return;
    st.disposed = true;
    try { st.io && st.io.disconnect(); } catch { /* already gone */ }
    try { st.ro && st.ro.disconnect(); } catch { /* already gone */ }
    if (st.mq && st.onMq) st.mq.removeEventListener('change', st.onMq);
    if (st.onVis) document.removeEventListener('visibilitychange', st.onVis);
    states.delete(el);
}
