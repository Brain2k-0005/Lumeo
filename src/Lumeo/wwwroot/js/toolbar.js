// toolbar.js — ResizeObserver helper for Toolbar overflow-collapse.
// Observes a toolbar container element and notifies a .NET DotNetObjectReference
// each time the available width changes so the Blazor component can recompute
// how many items fit before overflowing into the "⋯" dropdown.

const _overflowObservers = new Map(); // elementId → { observer, dotnetRef, callbackName, lastFitting }

/**
 * Observe a toolbar element. On every resize, measure child widths, compute
 * how many fit before the overflow trigger, and invoke the .NET callback with
 * (fittingCount, totalCount). This is what Toolbar.razor's [JSInvokable]
 * `OnOverflowMeasured` expects.
 *
 * Up to rc.41 the only exported observe-fn was the legacy `observeToolbarWidth`
 * which fired raw widths and expected the .NET side to do the math — but
 * Toolbar.razor was already calling `observeToolbarOverflow` (this function),
 * so the entire overflow feature was failing silently at runtime with "function
 * does not exist". Fixed in rc.42.
 *
 * @param {string} elementId  id of the toolbar container
 * @param {object} dotnetRef  DotNetObjectReference<Toolbar>
 * @param {string} callbackName  invoke method name (e.g. "OnOverflowMeasured")
 */
export function observeToolbarOverflow(elementId, dotnetRef, callbackName) {
    disposeToolbarOverflow(elementId);

    const el = document.getElementById(elementId);
    if (!el) return;

    const compute = () => {
        const state = _overflowObservers.get(elementId);
        if (!state) return;

        const containerWidth = el.getBoundingClientRect().width;
        // If the overflow trigger is present, reserve its width so chips don't
        // collide with it. The trigger is tagged `data-toolbar-overflow-trigger`.
        const trigger = el.querySelector('[data-toolbar-overflow-trigger]');
        const triggerWidth = trigger ? trigger.getBoundingClientRect().width : 0;
        const available = containerWidth - triggerWidth - 4; // 4px buffer for gap-1

        const children = Array.from(el.children).filter(c => !c.hasAttribute('data-toolbar-overflow-trigger'));
        const total = children.length;

        let used = 0;
        let fitting = total;
        for (let i = 0; i < total; i++) {
            const w = children[i].getBoundingClientRect().width + 4; // include gap-1
            if (used + w > available) {
                fitting = i;
                break;
            }
            used += w;
        }

        if (fitting !== state.lastFitting) {
            state.lastFitting = fitting;
            // 3.0: invoked via ComponentInteropService which routes by elementId,
            // so pass the elementId as the first arg. The legacy (pre-3.0) call
            // path passed only (fitting, total) — the service now sits between
            // JS and the component and dispatches via _toolbarOverflowHandlers.
            dotnetRef.invokeMethodAsync(callbackName, elementId, fitting, total).catch(() => {});
        }
    };

    const observer = new ResizeObserver(() => compute());
    observer.observe(el);

    _overflowObservers.set(elementId, { observer, dotnetRef, callbackName, lastFitting: -1 });
    // First measurement so the component doesn't wait for a resize event.
    compute();
}

/**
 * Stop observing and clean up. Safe to call with an unknown elementId.
 * @param {string} elementId
 */
export function disposeToolbarOverflow(elementId) {
    const state = _overflowObservers.get(elementId);
    if (state) {
        state.observer.disconnect();
        _overflowObservers.delete(elementId);
    }
}

// ── Legacy API (raw-width observer). Kept for backward compat with any
//    external code that imports observeToolbarWidth / measureToolbarChildren
//    directly. Toolbar.razor itself uses the observeToolbarOverflow path above.
const _observers = new Map(); // elementId → ResizeObserver

/**
 * Start observing `elementId` for width changes.
 * @param {string} elementId
 * @param {object} dotnetRef  DotNetObjectReference<Toolbar> with [JSInvokable] OnWidthChanged
 */
export function observeToolbarWidth(elementId, dotnetRef) {
    // Disconnect any previous observer for the same id
    disposeToolbarObserver(elementId);

    const el = document.getElementById(elementId);
    if (!el) return;

    const observer = new ResizeObserver(entries => {
        for (const entry of entries) {
            const width = entry.contentRect.width;
            dotnetRef.invokeMethodAsync('OnWidthChanged', width).catch(() => {});
        }
    });

    observer.observe(el);
    _observers.set(elementId, observer);

    // Fire immediately with the current width so the component doesn't have
    // to wait for a resize event to do its first layout pass.
    const rect = el.getBoundingClientRect();
    dotnetRef.invokeMethodAsync('OnWidthChanged', rect.width).catch(() => {});
}

/**
 * Measure the natural (unconstrained) width of each direct child of the toolbar.
 * Returns an array of pixel widths in DOM order.
 * @param {string} elementId
 * @returns {number[]}
 */
export function measureToolbarChildren(elementId) {
    const el = document.getElementById(elementId);
    if (!el) return [];

    // Children that are NOT the overflow button (we tag it with data-overflow-btn)
    const children = Array.from(el.children).filter(c => !c.hasAttribute('data-overflow-btn'));
    return children.map(c => {
        const rect = c.getBoundingClientRect();
        // Include gap (4px gap-1 = 0.25rem). Tailwind gap-1 = 4px.
        return rect.width + 4;
    });
}

/**
 * Stop observing the element and clean up.
 * @param {string} elementId
 */
export function disposeToolbarObserver(elementId) {
    const observer = _observers.get(elementId);
    if (observer) {
        observer.disconnect();
        _observers.delete(elementId);
    }
}

// ── Row-fit observer (SelectionBar Overflow="Menu") ─────────────────────────
// Measures a single-row container whose direct children are either "hideable"
// (carry data-fit-id) or fixed (everything else). When not everything fits, the
// hideable children that do not fit — and every hideable after the first one that
// does not — are reported to .NET by id so the component can move them into a
// "More" menu. Children are measured at their natural width: the component keeps
// hidden ones in the flow (visibility:hidden, clipped by the container) so the
// measurement stays valid and the row can grow back when space returns.
const _fitObservers = new Map(); // elementId → { resize, mutation, last }

export function observeFit(elementId, dotnetRef, callbackName) {
    disposeFit(elementId);
    const el = document.getElementById(elementId);
    if (!el) return;

    const compute = () => {
        const state = _fitObservers.get(elementId);
        if (!state) return;
        const cs = getComputedStyle(el);
        const gap = parseFloat(cs.columnGap) || 0;
        const more = el.parentElement ? el.parentElement.querySelector('[data-fit-more]') : null;
        const moreW = more ? more.getBoundingClientRect().width : 36;
        // Space the row has when the More button is NOT shown.
        const full = el.clientWidth + (more ? moreW + gap : 0);
        const kids = Array.from(el.children);
        const widths = kids.map(k => k.getBoundingClientRect().width);
        const total = widths.reduce((a, w) => a + w, 0) + gap * Math.max(0, kids.length - 1);

        const hidden = [];
        if (total > full + 0.5) {
            const avail = full - moreW - gap;
            let used = 0, overflowed = false;
            kids.forEach((k, i) => {
                const id = k.getAttribute('data-fit-id');
                const w = widths[i] + (i > 0 ? gap : 0);
                if (!id) { used += w; return; }
                if (!overflowed && used + w <= avail) { used += w; return; }
                overflowed = true;
                hidden.push(id);
            });
        }
        const key = hidden.join('|');
        if (key !== state.last) {
            state.last = key;
            dotnetRef.invokeMethodAsync(callbackName, elementId, hidden).catch(() => {});
        }
    };

    const resize = new ResizeObserver(() => compute());
    resize.observe(el);
    if (el.parentElement) resize.observe(el.parentElement);
    const mutation = new MutationObserver(() => compute());
    mutation.observe(el, { childList: true, subtree: true, characterData: true });
    _fitObservers.set(elementId, { resize, mutation, last: null });
    compute();
}

export function disposeFit(elementId) {
    const state = _fitObservers.get(elementId);
    if (state) {
        state.resize.disconnect();
        state.mutation.disconnect();
        _fitObservers.delete(elementId);
    }
}
