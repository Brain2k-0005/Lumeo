// ClickStack keyboard bridge. The stack itself moves with CSS transitions; this module only exists because
// Blazor cannot call preventDefault conditionally: Space and the arrow keys must not scroll the page while
// Tab has to keep working. Handled keys are forwarded to the component's HandleKey method.
const KEYS = new Set(['Enter', ' ', 'ArrowRight', 'ArrowDown', 'ArrowLeft', 'ArrowUp', 'Home', 'End']);
const wired = new WeakMap();

export function init(el, dotnet) {
    if (!el || wired.has(el)) return;
    const onKeyDown = (e) => {
        if (e.target !== el || e.altKey || e.ctrlKey || e.metaKey || !KEYS.has(e.key)) return;
        e.preventDefault();
        if (e.repeat && (e.key === 'Enter' || e.key === ' ')) return;
        dotnet.invokeMethodAsync('HandleKey', e.key, e.shiftKey).catch(() => { });
    };
    el.addEventListener('keydown', onKeyDown);
    wired.set(el, onKeyDown);
}

export function dispose(el) {
    const handler = el && wired.get(el);
    if (!handler) return;
    el.removeEventListener('keydown', handler);
    wired.delete(el);
}
