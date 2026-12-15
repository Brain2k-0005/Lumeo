using Microsoft.JSInterop;

namespace Lumeo.Services;

/// <summary>
/// Provides JS interop helpers for Lumeo components (click-outside, focus traps,
/// floating positioning, swipe gestures, scroll utilities, etc.).
/// Inject this interface in consumers to enable mocking in tests.
/// </summary>
public interface IComponentInteropService : IAsyncDisposable, IDisposable
{
    // Click Outside
    ValueTask RegisterClickOutside(string elementId, string? triggerElementId, Func<Task> handler);
    ValueTask UnregisterClickOutside(string elementId);

    // Focus / Scroll Lock
    ValueTask FocusElement(string elementId);
    ValueTask FocusMenuItemByIndex(string containerId, int index);
    ValueTask<int> GetMenuItemCount(string containerId);

    /// <summary>
    /// Returns the <c>id</c> attributes of the descendants of <paramref name="containerId"/>
    /// matching <paramref name="selector"/>, in live DOM order (document order). Compound
    /// widgets whose children self-register (RadioGroup / ToggleGroup / Segmented / Stepper /
    /// Splitter, …) consult this at NAVIGATION time so roving / arrow-key / neighbour order
    /// tracks the real DOM even after a keyed reorder MOVES reused child instances without
    /// re-rendering them (so the C# mount-order registry has gone stale). Callers MUST treat
    /// an empty result as "DOM order unavailable" and fall back to their own registry order,
    /// so prerender / JS-unavailable / non-configured-test-double paths keep working. Default
    /// implementation returns an empty array so existing implementers / test doubles keep
    /// compiling and behave exactly as before (registry-order fallback).
    /// </summary>
    ValueTask<string[]> GetOrderedDescendantIds(string containerId, string selector)
        => ValueTask.FromResult(System.Array.Empty<string>());

    /// <summary>
    /// Type-to-focus (Radix menu typeahead). Focuses the first enabled menu item
    /// in <paramref name="containerId"/> whose text content starts with
    /// <paramref name="query"/> (case-insensitive), searching after
    /// <paramref name="currentIndex"/> first then wrapping, and returns its index
    /// (or <c>-1</c> when nothing matches). Shared by DropdownMenu / Menubar /
    /// MegaMenu via the <see cref="MenuTypeahead"/> buffer helper. Default
    /// implementation returns <c>-1</c> so existing implementers / test doubles
    /// keep compiling.
    /// </summary>
    ValueTask<int> FocusMenuItemByTypeahead(string containerId, string query, int currentIndex) =>
        ValueTask.FromResult(-1);
    ValueTask LockScroll();
    ValueTask UnlockScroll();
    /// <summary>Toggles a class on <c>document.documentElement</c>. Useful for
    /// global modes (e.g. hiding floating chrome while a DataGrid is fullscreen).</summary>
    ValueTask SetHtmlClass(string className, bool active);
    /// <summary>vaul-style background scaling (#346, <c>Drawer.ScaleBackground</c>).
    /// Toggles <c>data-lumeo-drawer-scaled</c> on the CONSUMER'S own
    /// <c>[data-lumeo-drawer-wrapper]</c> element (not rendered by Lumeo — it
    /// lives outside any overlay's DOM, typically the app's page root), which
    /// lumeo.css uses to scale/round/translate it via a CSS transition while a
    /// bottom Drawer with ScaleBackground is open. A no-op if no such element
    /// exists. Default implementation is a no-op so existing implementers /
    /// test doubles keep compiling.</summary>
    ValueTask SetDrawerBackgroundScaled(bool active) => ValueTask.CompletedTask;
    /// <summary>Engages a Tab-cycling focus trap on the element, saves the
    /// previously focused element (the trigger) and moves focus into the trap.
    /// <paramref name="initialFocusSelector"/> optionally names the element
    /// (resolved within the trap) to focus first — e.g. AlertDialog targets its
    /// least destructive action via <c>[data-lumeo-initial-focus]</c>; when
    /// null/unmatched, the first focusable element receives focus.</summary>
    ValueTask SetupFocusTrap(string elementId, string? initialFocusSelector = null);
    /// <summary>Releases the trap and returns focus to the element that was
    /// focused when <see cref="SetupFocusTrap"/> ran, if it is still in the
    /// document.</summary>
    ValueTask RemoveFocusTrap(string elementId);

    /// <summary>Saves the currently-focused element keyed by <paramref name="key"/>
    /// so <see cref="RestoreFocus"/> can hand focus back later. Unlike
    /// <see cref="SetupFocusTrap"/> this installs NO Tab trap — use it for non-modal
    /// surfaces (menus, listbox popovers) that move focus inward on open but must let
    /// Tab close them per the WAI-ARIA pattern.</summary>
    ValueTask SaveFocus(string key) => ValueTask.CompletedTask;
    /// <summary>Returns focus to the element saved by <see cref="SaveFocus"/> under
    /// the same key, if it is still in the document (WCAG 2.4.3).</summary>
    // Additive — default no-op so external/test implementations of IComponentInteropService keep
    // compiling; ComponentInteropService overrides both with the real JS focus save/restore.
    ValueTask RestoreFocus(string key) => ValueTask.CompletedTask;

    /// <summary>Registers a native animationend listener that filters strictly on
    /// the slide-in animation name and, on completion, sets the element's inline
    /// <c>transform: none</c>. Bypasses Blazor's event roundtrip so the cleanup
    /// runs synchronously from the browser's animation pipeline. Used by Sheet,
    /// Drawer and any future slide-in overlay to defeat the
    /// <c>animation-fill-mode: both</c> identity-matrix transform trap that
    /// would otherwise establish a containing block for fixed-positioned
    /// descendants (Select / DatePicker / Combobox popovers).</summary>
    ValueTask AttachOverlaySlideEnd(string elementId);

    /// <summary>
    /// Radix-Presence-style overlay EXIT: clears the open-time containing-block
    /// guard (the inline <c>animation:none</c>/<c>transform:none</c> that
    /// <see cref="AttachOverlaySlideEnd"/> stamped) so the panel's
    /// <c>animate-slide-out-*</c>/<c>animate-zoom-out</c> class can actually run,
    /// then invokes <c>OnExitAnimationEnd</c> on <paramref name="dotNetRef"/> once
    /// the panel's own exit animation finishes. Lets the overlay content drop
    /// backdrop + panel together on the REAL animation end instead of a blind
    /// timer (which slips late under main-thread load). The component keeps its
    /// timer strictly as a fallback. Default no-op so test doubles / prerender
    /// fall back to that timer.
    /// </summary>
    ValueTask AttachOverlayExitEnd<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, DotNetObjectReference<T> dotNetRef) where T : class
        => ValueTask.CompletedTask;

    // ColorPicker SV Drag
    ValueTask RegisterSvDrag(string elementId, Func<double, double, Task> handler);
    ValueTask UnregisterSvDrag(string elementId);

    // Pinch Zoom (two-finger gesture) — handler receives the scale delta per move event
    ValueTask RegisterPinchZoom(string elementId, Func<double, Task> handler);
    ValueTask UnregisterPinchZoom(string elementId);

    // Viewport
    ValueTask<ViewportSize> GetViewportSize();

    // Viewport listener — backs IResponsiveService (2.1.3). The returned
    // ViewportSize is the initial snapshot; subsequent changes are pushed
    // back to the registered ResponsiveService via [JSInvokable]
    // OnViewportChange. Returns null when no JS module is available (e.g.
    // bUnit loose-mode in tests) — callers must handle the null and keep
    // their default zero-state.
    ValueTask<ViewportSize?> RegisterViewportListener(Microsoft.JSInterop.DotNetObjectReference<ResponsiveService> dotnetRef);
    ValueTask UnregisterViewportListener();

    // Floating Position. Returns the side the content box ACTUALLY resolved to: a collision flip can move
    // a preferred-Top box below its trigger (etc.), so a directional-arrow consumer (Tooltip) reads this to
    // keep the arrow on the edge facing the trigger. Equals the requested side when no flip occurs.
    //
    // Returns an EMPTY STRING when the content or the reference element is not in the DOM. Nothing is
    // placed and any previous placement for this content is torn down, so a caller that records
    // "applied" placement state must not record it on an empty result - it has to try again on a later
    // render, which is when a conditionally rendered reference appears (PR #428). A caller that only
    // reads the side for a directional arrow can treat empty as "leave the arrow where it is".
    ValueTask<string> PositionFixed(string contentId, string referenceId, string align = "start", bool matchWidth = false, string side = "bottom");
    /// <summary>
    /// 3.12.x — extended overload with an explicit trigger→content gap in pixels
    /// (Tooltip <c>Offset</c>). The default implementation ignores the offset and
    /// falls back to the 5-arg overload (JS hardcoded 4px) so existing
    /// implementations keep compiling unchanged. Returns the resolved side (see above).
    /// </summary>
    ValueTask<string> PositionFixed(string contentId, string referenceId, string align, bool matchWidth, string side, int offset) =>
        PositionFixed(contentId, referenceId, align, matchWidth, side);

    /// <summary>Positions with a trigger gap (<paramref name="offset"/>, Radix's sideOffset) and a
    /// shift along the alignment axis (<paramref name="alignOffset"/>, Radix's alignOffset).
    /// Additive DIM: a legacy implementation ignores the align offset.</summary>
    ValueTask<string> PositionFixed(string contentId, string referenceId, string align, bool matchWidth, string side, int offset, int alignOffset) =>
        PositionFixed(contentId, referenceId, align, matchWidth, side, offset);
    /// <summary>
    /// round-14 — extended overload that ALSO reports LIVE collision flips: the synchronous return only
    /// covers the initial placement, but a later scroll/resize reposition can flip the box to a different
    /// side while the tooltip stays open, and a directional-arrow consumer needs to follow that too
    /// (Codex P2). <paramref name="onSideChanged"/> is invoked with the newly-resolved side whenever a
    /// LATER reposition changes it (never for the initial placement — that's the synchronous return).
    /// The default implementation ignores the callback and behaves like the 6-arg overload — only
    /// <c>ComponentInteropService</c> overrides this with real live notification; test doubles don't run
    /// real JS, so there is nothing to notify.
    /// </summary>
    ValueTask<string> PositionFixed(string contentId, string referenceId, string align, bool matchWidth, string side, int offset, Func<string, Task>? onSideChanged) =>
        PositionFixed(contentId, referenceId, align, matchWidth, side, offset);

    /// <summary>The live-side-change overload with an align offset. Additive DIM.</summary>
    ValueTask<string> PositionFixed(string contentId, string referenceId, string align, bool matchWidth, string side, int offset, int alignOffset, Func<string, Task>? onSideChanged) =>
        PositionFixed(contentId, referenceId, align, matchWidth, side, offset, onSideChanged);
    ValueTask UnpositionFixed(string contentId);

    /// <summary>
    /// Positions a fixed-position element at the viewport point (<paramref name="x"/>,
    /// <paramref name="y"/>) and clamps it inside the viewport (flipping up/left of the
    /// point if it would overflow). Used by ContextMenu, which opens at raw click
    /// coordinates with no anchor element. Default implementation is a no-op so
    /// existing implementers (and test doubles) keep compiling.
    /// </summary>
    ValueTask PositionAtPoint(string contentId, double x, double y) => ValueTask.CompletedTask;

    // Toolbar roving focus (Radix Toolbar keyboard model). Default no-ops so
    // existing implementers/test doubles keep compiling.

    /// <summary>Initialise a single-tab-stop roving tabindex over the toolbar's items.</summary>
    ValueTask InitToolbarRoving(string toolbarId) => ValueTask.CompletedTask;
    /// <summary>Move focus <paramref name="delta"/> items from the focused toolbar item (clamped, no wrap).</summary>
    ValueTask MoveToolbarFocus(string toolbarId, int delta) => ValueTask.CompletedTask;
    /// <summary>Focus the first (<paramref name="last"/>=false) or last toolbar item.</summary>
    ValueTask FocusToolbarEdge(string toolbarId, bool last) => ValueTask.CompletedTask;
    ValueTask<ElementRect?> GetElementRect(string elementId);
    ValueTask<double> GetElementDimension(string elementId, string dimension);
    ValueTask<double> GetScrollTop(string elementId);

    /// <summary>
    /// Attaches a non-passive touchmove guard so PullToRefresh can claim a
    /// downward drag at scrollTop 0 instead of the browser consuming it as
    /// native overscroll. No-op off touch devices. See <c>registerPullToRefresh</c>.
    /// </summary>
    ValueTask RegisterPullToRefresh(string elementId);
    ValueTask UnregisterPullToRefresh(string elementId);

    // Wheel pickers (DateWheelPicker / TimeWheelPicker) — read/write scrollTop on
    // an ElementReference. Used to detect the centre-aligned snap target and to
    // initially scroll each column to the active value on first render.
    ValueTask<double> WheelScrollTop(Microsoft.AspNetCore.Components.ElementReference element);
    ValueTask WheelScrollTo(Microsoft.AspNetCore.Components.ElementReference element, double top);

    // Pointer Capture (used by Splitter dividers)
    ValueTask SetPointerCaptureOnElement(string elementId, long pointerId);
    ValueTask ReleasePointerCaptureOnElement(string elementId, long pointerId);

    // Drawer Swipe
    ValueTask RegisterDrawerSwipe(string elementId, string direction, Func<Task> handler);
    ValueTask RegisterDrawerSwipe(string elementId, Func<Task> handler);
    /// <summary>
    /// 3.0.1 — extended overload that accepts swipe-to-close thresholds. Both
    /// parameters are optional; passing <c>null</c> falls back to the JS
    /// hardcoded defaults so existing callers keep working unchanged. Mirrors
    /// the <see cref="LumeoGestureOptions"/> bag.
    /// </summary>
    /// <param name="activationPx">Pixels of finger travel before the sheet starts following.</param>
    /// <param name="firePx">Pull-distance above which release triggers a dismiss.</param>
    ValueTask RegisterDrawerSwipe(string elementId, string direction, Func<Task> handler, int? activationPx, int? firePx) =>
        RegisterDrawerSwipe(elementId, direction, handler);
    /// <summary>
    /// 3.19 — adds <paramref name="velocity"/> (px/ms): a flick faster than this
    /// in the dismiss direction closes the drawer even below <paramref name="firePx"/>.
    /// Default impl ignores it so non-overriding implementations keep working.
    /// </summary>
    ValueTask RegisterDrawerSwipe(string elementId, string direction, Func<Task> handler, int? activationPx, int? firePx, double? velocity) =>
        RegisterDrawerSwipe(elementId, direction, handler, activationPx, firePx);
    ValueTask UnregisterDrawerSwipe(string elementId);
    /// <summary>
    /// Field report #464 (finding 3) — the panel's live drag offset (px, along
    /// the dismiss axis) at the moment the last swipe on <paramref name="elementId"/>
    /// actually dismissed it. Call right after a swipe-triggered close (the
    /// <c>Func&lt;Task&gt;</c> handler passed to <see cref="RegisterDrawerSwipe(string,string,Func{Task},int?,int?)"/>
    /// has no parameters of its own) to seed the exit animation's start point —
    /// e.g. Sheet writes it to the <c>--lumeo-sheet-exit-from</c> CSS custom
    /// property the <c>slide-out-to-*</c> keyframes read — instead of the exit
    /// always starting from the fully-open position. Returns 0 (the keyframes'
    /// own default) for a non-swipe close, or when nothing was ever recorded for
    /// this id. Default implementation returns 0 so a custom
    /// <see cref="IComponentInteropService"/> implementation that doesn't
    /// override this keeps the historical always-from-0 behaviour.
    /// </summary>
    ValueTask<double> GetSwipeReleaseOffset(string elementId) => ValueTask.FromResult(0.0);

    // Drawer Snap Points (3.19) — vaul-style fractional resting heights.
    /// <summary>
    /// Registers a snap-point gesture: the drawer rests at one of
    /// <paramref name="snapPoints"/> (fractions 0&lt;f≤1), drags between them, and
    /// dismisses when flicked/dragged below the lowest. <paramref name="snapHandler"/>
    /// fires with the new index on each settle; <paramref name="dismissHandler"/>
    /// fires on close. Default impl falls back to plain swipe-dismiss.
    /// </summary>
    ValueTask RegisterDrawerSnap(string elementId, string direction, Func<Task<bool>> dismissHandler, Func<int, Task> snapHandler, IReadOnlyList<double> snapPoints, int activeIndex, bool dismissible, int? activationPx, int? firePx, double? velocity) =>
        RegisterDrawerSwipe(elementId, direction, () => dismissHandler(), activationPx, firePx);
    /// <summary>Programmatically move a snap-point drawer to <paramref name="index"/>.</summary>
    ValueTask SetDrawerSnap(string elementId, int index) => ValueTask.CompletedTask;
    ValueTask UnregisterDrawerSnap(string elementId) => UnregisterDrawerSwipe(elementId);

    // Tab Swipe — horizontal swipe switches between TabsContent panels
    ValueTask RegisterTabSwipe(string elementId, bool wrap, Func<string, Task> handler);
    /// <summary>
    /// 3.0.1 — extended overload that accepts horizontal swipe and vertical
    /// dead-zone thresholds. Passing <c>null</c> falls back to the JS
    /// hardcoded defaults so existing callers keep working unchanged.
    /// </summary>
    ValueTask RegisterTabSwipe(string elementId, bool wrap, Func<string, Task> handler, int? swipeThresholdPx, int? verticalDeadZonePx) =>
        RegisterTabSwipe(elementId, wrap, handler);
    ValueTask UnregisterTabSwipe(string elementId);

    // Sortable Touch (HTML5 Drag API doesn't fire on touch — separate touch path)
    ValueTask RegisterSortableTouch(string containerId, Func<int, int, Task> handler);
    ValueTask UnregisterSortableTouch(string containerId);

    // Carousel Swipe
    ValueTask RegisterCarouselSwipe(string elementId, string orientation, Func<string, Task> swipeHandler, Func<double, double, int, Task> scrollHandler);
    /// <summary>3.0.1 — overload with explicit swipe / vertical dead-zone thresholds (Carousel).</summary>
    ValueTask RegisterCarouselSwipe(string elementId, string orientation, Func<string, Task> swipeHandler, Func<double, double, int, Task> scrollHandler, int? swipeThresholdPx, int? verticalDeadZonePx) =>
        RegisterCarouselSwipe(elementId, orientation, swipeHandler, scrollHandler);
    ValueTask UnregisterCarouselSwipe(string elementId);
    ValueTask CarouselScrollTo(string elementId, int index, string behavior = "smooth");

    // Horizontal Swipe (Calendar month navigation)
    ValueTask RegisterHorizontalSwipe(string elementId, Func<string, Task> handler);
    /// <summary>3.0.1 — overload with explicit swipe / vertical dead-zone thresholds (Calendar).</summary>
    ValueTask RegisterHorizontalSwipe(string elementId, Func<string, Task> handler, int? swipeThresholdPx, int? verticalDeadZonePx) =>
        RegisterHorizontalSwipe(elementId, handler);
    ValueTask UnregisterHorizontalSwipe(string elementId);

    // Gallery Swipe (ImageGallery fullscreen prev/next, rc.52)
    ValueTask RegisterGallerySwipe(string elementId, Func<string, Task> handler);
    /// <summary>3.0.1 — overload with explicit swipe / vertical dead-zone thresholds (ImageGallery).</summary>
    ValueTask RegisterGallerySwipe(string elementId, Func<string, Task> handler, int? swipeThresholdPx, int? verticalDeadZonePx) =>
        RegisterGallerySwipe(elementId, handler);
    ValueTask UnregisterGallerySwipe(string elementId);

    // Resizable Handle
    ValueTask RegisterResizeHandle(string elementId, string direction, Func<double, Task> resizeHandler, Func<Task> resizeEndHandler);
    ValueTask UnregisterResizeHandle(string elementId);

    // Scrollspy
    ValueTask RegisterScrollspy(string containerId, int offset, bool smooth, Func<string?, Task> handler);
    ValueTask UnregisterScrollspy(string containerId);
    ValueTask ScrollspyScrollTo(string containerId, string sectionId, bool smooth);
    /// <summary>
    /// Click-scroll overload that honours the Scrollspy <c>Offset</c> (#246) so a
    /// programmatic jump lands at the same scroll position the observer treats
    /// as "active" (e.g. clearing a sticky header). The default implementation
    /// ignores the offset and forwards to the 3-arg overload so existing
    /// implementers / test doubles keep compiling unchanged.
    /// </summary>
    ValueTask ScrollspyScrollTo(string containerId, string sectionId, bool smooth, int offset) =>
        ScrollspyScrollTo(containerId, sectionId, smooth);

    // Tabs overflow scroll arrows (#239) — observes the scrollable tablist and
    // reports (canScrollStart, canScrollEnd) on scroll/resize so the list can
    // show/hide its overflow chevrons; TabsScrollBy nudges the list by a chunk.
    // Default no-ops so existing implementers / test doubles keep compiling.
    ValueTask RegisterTabsOverflow(string listId, Func<bool, bool, Task> handler) => ValueTask.CompletedTask;
    ValueTask UnregisterTabsOverflow(string listId) => ValueTask.CompletedTask;
    /// <summary>Scrolls the tablist by <paramref name="delta"/> px (smooth).
    /// Horizontal scrolls scrollLeft; vertical scrolls scrollTop.</summary>
    ValueTask TabsScrollBy(string listId, double delta, bool horizontal) => ValueTask.CompletedTask;

    // Toast Swipe
    ValueTask RegisterToastSwipe(string elementId, string toastId, Func<string, Task> handler);
    ValueTask UnregisterToastSwipe(string toastId, string elementId);

    // Auto Resize
    ValueTask SetupAutoResize(string elementId, int maxRows);
    ValueTask UnregisterAutoResize(string elementId);

    /// <summary>
    /// Observes <paramref name="elementId"/>'s own client width (a ResizeObserver) and
    /// writes it onto that same element as the CSS custom property
    /// <c>--lumeo-grid-viewport-w</c> (e.g. <c>"860px"</c>), entirely in JS — no .NET
    /// round-trip per resize. Used by <c>Lumeo.DataGrid</c>'s <c>DataGrid</c> on its
    /// horizontal scroll wrapper so the expanded row-detail panel (its
    /// <c>DetailStickyToViewport</c> parameter) can size itself to the wrapper's VISIBLE
    /// width via a plain <c>calc(var(--lumeo-grid-viewport-w, 100%) - ...)</c> CSS rule,
    /// instead of the table's full (possibly horizontally-scrolled) content width.
    /// </summary>
    // Default no-op bodies (rather than abstract) so the many small test-double
    // implementers of this interface throughout the test suite don't all need updating
    // for a method most of them never exercise — same rationale as TabsScrollBy above.
    ValueTask RegisterViewportWidth(string elementId) => ValueTask.CompletedTask;
    /// <summary>Stops the observer started by <see cref="RegisterViewportWidth"/>.</summary>
    ValueTask UnregisterViewportWidth(string elementId) => ValueTask.CompletedTask;

    /// <summary>
    /// Observes <paramref name="elementId"/>'s own client width (a ResizeObserver, same shape as
    /// <see cref="RegisterViewportWidth"/>) and reports it back to .NET via
    /// <paramref name="dotNetRef"/>'s <c>OnFitContainerWidthChanged(double)</c> on first paint and
    /// every resize thereafter. Backs <c>Lumeo.DataGrid</c>'s
    /// <c>DataGridColumnSizing.FitWithMinimum</c>, which needs the measured width IN .NET to
    /// recompute each column's negotiated pixel width (<c>DataGridColumnFit.Compute</c>) —
    /// unlike <see cref="RegisterViewportWidth"/>, a JS-only CSS-var write is not enough here.
    /// Generic in the .NET reference type so this core interop interface stays decoupled from the
    /// UI component. Default no-op so existing implementers / test doubles keep compiling (they
    /// can drive the callback directly instead of via real JS).
    /// </summary>
    ValueTask RegisterColumnFitObserver<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, Microsoft.JSInterop.DotNetObjectReference<T> dotNetRef) where T : class
        => ValueTask.CompletedTask;
    /// <summary>Stops the observer started by <see cref="RegisterColumnFitObserver{T}"/>.</summary>
    ValueTask UnregisterColumnFitObserver(string elementId) => ValueTask.CompletedTask;

    // OTP Paste
    ValueTask RegisterOtpPaste(string baseId, int length, Func<string, Task> handler);
    ValueTask UnregisterOtpPaste(string baseId, int length);

    // Selective keydown preventDefault — suppresses the browser default for
    // the listed keys only, synchronously in the native event dispatch.
    // Use instead of @onkeydown:preventDefault when some keys (e.g. Tab)
    // must keep their default, or when the suppression must not lag one
    // event behind a render-time bool (Splitter, Carousel, PromptInput).
    ValueTask RegisterPreventDefaultKeys(string elementId, IReadOnlyList<PreventDefaultKeyRule> rules);
    ValueTask UnregisterPreventDefaultKeys(string elementId);

    // DataGrid Column Resize — JS previews the drag directly in the DOM and invokes
    // commitHandler once with the final width on mouseup.
    ValueTask RegisterColumnResize(string handleId, double minWidth, double? maxWidth, Func<double, Task> commitHandler);
    /// <summary>
    /// Pointer-based overload that also reports whether the final width came from a
    /// double-click auto-fit-to-content rather than a drag (<paramref name="commitHandler"/>'s
    /// bool). Round-9 #4: the original 4-parameter member above stays the abstract
    /// contract byte-for-byte (a prior round widened ITS delegate type in place, which
    /// broke every external implementer / test double the moment they updated). This is
    /// an ADDITIVE default interface member instead — the default body delegates to the
    /// 4-parameter member with autoFit always <c>false</c> (a legacy handler has no way
    /// to distinguish the two), so existing implementers keep compiling unchanged.
    /// <see cref="Lumeo.Services.ComponentInteropService"/> overrides this overload
    /// directly to report the real autoFit flag.
    /// </summary>
    ValueTask RegisterColumnResize(string handleId, double minWidth, double? maxWidth, Func<double, bool, Task> commitHandler) =>
        RegisterColumnResize(handleId, minWidth, maxWidth, w => commitHandler(w, false));
    ValueTask UnregisterColumnResize(string handleId);
    /// <summary>Keyboard resize: nudges the column width by <paramref name="delta"/> px
    /// (JS clamps to min/max and re-commits through the registered handler). Additive
    /// DIM — no-op default so existing implementers / test doubles keep compiling;
    /// DataGrid's own keyboard resize simply has no effect against a legacy double.</summary>
    ValueTask NudgeColumnResize(string handleId, double delta) => ValueTask.CompletedTask;

    /// <summary>Fits a resizable column to its content, exactly as a double-click on its resize
    /// handle does (the width commits through the registered handler). Returns false when no
    /// resize handle is registered for <paramref name="handleId"/>. Additive DIM.</summary>
    ValueTask<bool> AutoFitColumn(string handleId) => ValueTask.FromResult(false);

    /// <summary>Measures a DataGrid column's natural content width (header + the currently
    /// rendered body cells — under virtualization, just the rendered window) by column id,
    /// looked up directly in the DOM rather than through a resize-handle registration. Backs
    /// <c>DataGrid.AutoSizeColumnAsync</c>/<c>AutoSizeAllColumnsAsync</c> (issue #519). Returns
    /// 0 when the column can't be measured (unknown id, grid not mounted, off-browser test
    /// host). Additive DIM.</summary>
    ValueTask<double> MeasureColumnContentWidth(string gridId, string columnId) => ValueTask.FromResult(0.0);

    /// <summary>Hides the native scrollbar on <paramref name="viewportId"/> (DataGrid's own
    /// scroll container) and draws JS-driven overlay thumbs (both axes, position:fixed,
    /// synced to scroll/resize, draggable) on top — reserving no layout space. See
    /// <c>DataGrid.OverlayScrollbar</c> (issue #517). Additive DIM.</summary>
    ValueTask RegisterOverlayScrollbar(string viewportId) => ValueTask.CompletedTask;

    /// <summary>Tears down the overlay scrollbar registered by <see cref="RegisterOverlayScrollbar"/>.
    /// Additive DIM.</summary>
    ValueTask UnregisterOverlayScrollbar(string viewportId) => ValueTask.CompletedTask;

    /// <summary>Mirrors the body viewport's horizontal scroll onto the header wrapper and pads the
    /// header by the body's own native scrollbar gutter, for DataGrid's split header/body layout
    /// (<c>DataGrid.ScrollbarBelowHeader</c>) — the native vertical scrollbar then starts below the
    /// header instead of running alongside it. Additive DIM.</summary>
    ValueTask RegisterScrollbarBelowHeader(string viewportId, string headerWrapperId) => ValueTask.CompletedTask;

    /// <summary>Tears down the mirror registered by <see cref="RegisterScrollbarBelowHeader"/>.
    /// Additive DIM.</summary>
    ValueTask UnregisterScrollbarBelowHeader(string viewportId) => ValueTask.CompletedTask;

    /// <summary>Writes the grid's live sticky-header height as the <c>--lumeo-grid-header-offset</c>
    /// CSS custom property on its scroll container — the classic single-table layout's default
    /// "no scrollbar next to the header" fix (paired with the <c>lumeo-dg-native-header-band</c>
    /// CSS class): a continuous header-coloured band across the scrollbar gutter, and — in
    /// Chromium/Safari — the scrollbar thumb's own travel range starting below the header.
    /// Additive DIM.</summary>
    ValueTask RegisterGridHeaderOffset(string viewportId) => ValueTask.CompletedTask;

    /// <summary>Tears down the observer registered by <see cref="RegisterGridHeaderOffset"/>.
    /// Additive DIM.</summary>
    ValueTask UnregisterGridHeaderOffset(string viewportId) => ValueTask.CompletedTask;

    /// <summary>Registers pointer drag of Filters rows and groups within an advanced-builder panel.
    /// The panel's <c>[JSInvokable] OnFilterDrop(nodeId, parentId, index, copy)</c> receives each
    /// drop; Escape cancels a drag. Default no-op.</summary>
    ValueTask RegisterFilterDrag<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference panel, DotNetObjectReference<T> dotNetRef) where T : class => ValueTask.CompletedTask;

    /// <summary>Tears down the drag registered by <see cref="RegisterFilterDrag{T}"/>. Default no-op.</summary>
    ValueTask UnregisterFilterDrag(Microsoft.AspNetCore.Components.ElementReference panel) => ValueTask.CompletedTask;

    // DataGrid Column Reorder (pointer-based touch/pen) — one delegated listener per
    // grid; commitHandler(sourceColumnId, targetColumnId) fires once on release.
    // Additive DIMs (round-9 #4) — no-op default so existing implementers / test
    // doubles keep compiling; DataGrid's pointer reorder simply won't register
    // against a legacy double.
    ValueTask RegisterColumnReorder(string gridId, Func<string, string, Task> commitHandler) => ValueTask.CompletedTask;
    ValueTask UnregisterColumnReorder(string gridId) => ValueTask.CompletedTask;

    // DataGrid Column Reorder FLIP — capture column rects before reorder,
    // animate from old → new positions after Blazor's re-render.
    ValueTask CaptureColumnRects(string gridId);
    ValueTask AnimateColumnReorder(string gridId, int durationMs);

    /// <summary>Snaps every header/body cell back to identity WITHOUT capturing —
    /// the no-animation counterpart to <see cref="CaptureColumnRects"/> for a
    /// delayed reorder commit that gets REJECTED (columns changed during the
    /// settle window), so the transforms JS left in place never get an accept-path
    /// capture to clear them (round-8 #4). Additive DIM (round-9 #4) — no-op default
    /// so existing implementers / test doubles keep compiling.</summary>
    ValueTask ClearColumnReorderTransforms(string gridId) => ValueTask.CompletedTask;

    // DataGrid Row Reorder (pointer-based mouse/touch/pen, handle-only) — one
    // delegated listener per grid; commitHandler(sourceRowKey, targetRowKey)
    // fires once on release, keyed by stable row identity (not the plain DOM
    // index JS measured at drag start) so a mutation during the post-drop
    // settle delay can't move the wrong row. Only ever registered for flat,
    // non-virtualized grids. Additive DIMs (round-9 #4) — no-op default so
    // existing implementers / test doubles keep compiling.
    ValueTask RegisterRowReorder(string gridId, Func<string, string, Task> commitHandler) => ValueTask.CompletedTask;
    ValueTask UnregisterRowReorder(string gridId) => ValueTask.CompletedTask;

    // DataGrid Row Reorder FLIP — capture row rects (keyed by stable row
    // identity) before reorder, animate from old → new positions after
    // Blazor's re-render. Additive DIMs (round-9 #4) — no-op default so
    // existing implementers / test doubles keep compiling.
    ValueTask CaptureRowRects(string gridId) => ValueTask.CompletedTask;
    ValueTask AnimateRowReorder(string gridId, int durationMs) => ValueTask.CompletedTask;

    /// <summary>Snaps every row (and any expanded detail sibling) back to identity
    /// WITHOUT capturing — the no-animation counterpart to <see cref="CaptureRowRects"/>
    /// for a delayed reorder commit that gets REJECTED (backing rows changed during
    /// the settle window), so the transforms JS left in place never get an
    /// accept-path capture to clear them (round-8 #2). Additive DIM (round-9 #4) —
    /// no-op default so existing implementers / test doubles keep compiling.</summary>
    ValueTask ClearRowReorderTransforms(string gridId) => ValueTask.CompletedTask;

    // Tour
    ValueTask<ElementRect?> GetElementRectBySelector(string selector);
    /// <summary>Instantly scrolls the first element matching <paramref name="selector"/>
    /// into the viewport (block: center). Call BEFORE LockScroll — a locked body
    /// can't be scrolled, programmatically or otherwise.</summary>
    ValueTask ScrollSelectorIntoView(string selector);

    /// <summary>Scrolls the element with id <paramref name="elementId"/> into view
    /// within its nearest scroll container. Used by keyboard-navigated lists
    /// (e.g. the Command palette active item) to keep the highlighted row
    /// visible. <paramref name="block"/> maps to <c>scrollIntoView</c>'s block
    /// option ("nearest" by default so already-visible rows don't jump). Default
    /// implementation is a no-op so existing implementers / test doubles keep
    /// compiling.</summary>
    ValueTask ScrollIntoView(string elementId, string block = "nearest") => ValueTask.CompletedTask;

    // Affix
    ValueTask RegisterAffix(string elementId, int offsetTop, int? offsetBottom, string? target, Func<bool, Task> handler);
    ValueTask UnregisterAffix(string elementId);

    // Mention / Textarea Caret
    ValueTask<ComponentInteropService.TextareaCaretInfo> GetTextareaCaretPosition(string elementId);

    // InputMask caret (selectionStart of a text <input>) — read/restore so masked
    // edits insert/delete at the caret instead of jumping to the end.
    ValueTask<int> GetInputCaret(string elementId) => ValueTask.FromResult(0);
    ValueTask SetInputCaret(string elementId, int position) => ValueTask.CompletedTask;

    // InputMask value (the live el.value of a text <input>) — force-writes the
    // masked display straight to the DOM. Needed when a re-masked value equals
    // the PREVIOUS render's value (e.g. an invalid char was rejected): Blazor's
    // diff then emits no patch, so the browser keeps showing the rejected char
    // unless we push the value ourselves (#41).
    ValueTask SetInputValue(string elementId, string value) => ValueTask.CompletedTask;

    // Range Slider: synchronous client-side clamp so the two native thumbs can never cross
    // (even while a server round-trip is in flight) and the fill bar tracks them live.
    ValueTask RegisterRangeSlider(string startId, string endId, string barId) => ValueTask.CompletedTask;
    ValueTask UnregisterRangeSlider(string startId) => ValueTask.CompletedTask;

    // Tabs (active indicator measurement for animated underline)
    ValueTask<ComponentInteropService.TabMeasurement?> TabsMeasure(string elementId);

    // BackToTop
    ValueTask RegisterBackToTop(string id, int threshold, Func<bool, Task> handler);
    ValueTask UnregisterBackToTop(string id);
    ValueTask ScrollToTop();

    // BackToTop with an optional container Target selector (#98). Default-implemented
    // so existing IComponentInteropService implementations keep compiling: they fall
    // back to the window-scoped overloads, ignoring the container target. The concrete
    // ComponentInteropService overrides these to thread the selector to JS.
    ValueTask RegisterBackToTop(string id, int threshold, Func<bool, Task> handler, string? target)
        => RegisterBackToTop(id, threshold, handler);
    ValueTask ScrollToTop(string? target) => ScrollToTop();

    // File Download
    ValueTask DownloadFile(string fileName, string contentBase64, string mimeType = "application/octet-stream");

    // Clipboard
    ValueTask CopyToClipboard(string text);

    // Press feedback (ripple click effect on Button, Card, Chip, BottomNavItem, ToggleGroupItem)
    ValueTask RippleAttachAsync(Microsoft.AspNetCore.Components.ElementReference element);
    ValueTask RippleDetachAsync(Microsoft.AspNetCore.Components.ElementReference element);

    /// <summary>
    /// Clears the <c>value</c> of a native <c>&lt;input type="file"&gt;</c> so that
    /// re-picking the SAME file fires the <c>change</c> event again. The browser
    /// suppresses <c>change</c> when the chosen path is identical to the input's
    /// current value, so UploadTrigger (a pure pick-trigger with no accumulating
    /// list to mask it) must reset the element after each pick. Default impl is a
    /// no-op so existing implementers / test doubles keep compiling unchanged (#70).
    /// </summary>
    ValueTask ResetFileInput(Microsoft.AspNetCore.Components.ElementReference element) => ValueTask.CompletedTask;

    /// <summary>
    /// Core-side <c>prefers-reduced-motion: reduce</c> query (mirrors the
    /// Lumeo.Motion helper) for core components that animate via Blazor/JS and
    /// can't be fully neutralised by a CSS <c>@media</c> block alone. Default
    /// returns <c>false</c> (motion allowed) so existing implementers/test
    /// doubles keep compiling unchanged.
    /// </summary>
    ValueTask<bool> PrefersReducedMotion() => ValueTask.FromResult(false);

    /// <summary>
    /// True when the currently-focused element is in the browser's <c>:focus-visible</c>
    /// state (keyboard/programmatic focus) rather than a plain <c>:focus</c> a mouse click
    /// also leaves behind. <see cref="Tooltip"/> uses this to gate opening on
    /// <c>focusin</c> so a clicked-then-abandoned trigger doesn't stay open forever — a
    /// native button keeps DOM focus after a mouse click with nothing to clear it, but
    /// <c>:focus-visible</c> is false for that case in supporting browsers. Default
    /// returns <c>true</c> (old behaviour: always open on focus) so existing
    /// implementers/test doubles — which have no real DOM to query — keep compiling and
    /// behaving unchanged.
    /// </summary>
    ValueTask<bool> IsActiveElementFocusVisible() => ValueTask.FromResult(true);

    /// <summary>
    /// Resolves a pointer's viewport coordinates (<paramref name="clientX"/>,
    /// <paramref name="clientY"/>) into coordinates relative to the element
    /// identified by <paramref name="hostElementId"/>. Used by TouchRipple so a
    /// ripple is centred on the click point even when the pointer lands on a
    /// nested child (where <c>OffsetX/OffsetY</c> would be relative to the
    /// child, not the ripple host). Default returns (0,0) for test doubles.
    /// </summary>
    ValueTask<RipplePoint> TouchRippleCoords(string hostElementId, double clientX, double clientY)
        => ValueTask.FromResult(new RipplePoint(0, 0));

    // HTMLMediaElement helpers (AudioPlayer, 3.1.0). Pass-through to play()/pause()
    // and a couple of property setters so Lumeo components never touch IJSRuntime
    // directly. play() rejects when autoplay is blocked — the JS side swallows
    // that, callers should rely on the element's "pause" event to reflect state.
    ValueTask PlayMedia(Microsoft.AspNetCore.Components.ElementReference element);
    ValueTask PauseMedia(Microsoft.AspNetCore.Components.ElementReference element);
    ValueTask SetMediaVolume(Microsoft.AspNetCore.Components.ElementReference element, double volume, bool muted);
    ValueTask SeekMedia(Microsoft.AspNetCore.Components.ElementReference element, double seconds);
    /// <summary>Sets the media element's <c>playbackRate</c> (clamped 0.25–4×).</summary>
    ValueTask SetPlaybackRate(Microsoft.AspNetCore.Components.ElementReference element, double rate) => ValueTask.CompletedTask;
    /// <summary>
    /// Reads the live <c>duration</c> and <c>currentTime</c> off an
    /// HTMLMediaElement. Required because Blazor's media event args don't
    /// expose these — they're properties of the element itself.
    /// </summary>
    ValueTask<MediaState> GetMediaState(Microsoft.AspNetCore.Components.ElementReference element);

    // Haptic feedback — best-effort, no-op on browsers without Vibration API (iOS Safari).
    ValueTask Vibrate(int milliseconds);

    // LocalStorage
    ValueTask SaveToLocalStorage(string key, string value);
    ValueTask<string?> LoadFromLocalStorage(string key);
    ValueTask RemoveFromLocalStorage(string key);

    // Motion primitives

    /// <summary>
    /// Queries the browser's <c>prefers-reduced-motion: reduce</c> media query
    /// via the Lumeo.Motion JS module. Lets a component branch in C# (skip a
    /// burst, snap to the end value) before scheduling any JS-driven animation
    /// that a CSS <c>@media</c> block can't reach. The default implementation
    /// returns <c>false</c> (motion allowed) so existing implementers and test
    /// doubles keep compiling and behave exactly as before.
    /// </summary>
    ValueTask<bool> MotionPrefersReducedMotion() => ValueTask.FromResult(false);

    /// <param name="separator">Thousands group separator (locale-aware; supplied by NumberTicker).</param>
    /// <param name="decimalSeparator">Decimal separator (locale-aware). Defaults to "." for back-compat.</param>
    ValueTask MotionTickNumber(string elementId, double from, double to, int durationMs, int decimals, string separator = ",", string decimalSeparator = ".");
    ValueTask MotionDisposeTicker(string elementId);
    ValueTask MotionRevealText(string elementId, int staggerMs, double threshold);
    ValueTask MotionBlurFade(string elementId, int delayMs, bool once, bool forceHidden = false);
    ValueTask MotionDisposeObserver(string elementId);

    // Motion: AnimatedBeam
    ValueTask MotionAnimatedBeam(string elementId, string fromId, string toId, object options);
    ValueTask MotionDisposeAnimatedBeam(string elementId);

    // Motion: Dock
    ValueTask MotionDock(string elementId, object options);
    ValueTask MotionDisposeDock(string elementId);

    // Motion: Confetti
    ValueTask MotionConfettiInit(string elementId);
    ValueTask MotionConfettiFire(string elementId, object options);
    ValueTask MotionDisposeConfetti(string elementId);

    // Motion: SpoilerText. Additive DIMs — no-op default so existing
    // IComponentInteropService implementers / test doubles keep compiling.
    /// <summary>Syncs the SpoilerText particle cover to <paramref name="revealed"/>. <paramref name="x"/>/<paramref name="y"/>
    /// are the viewport coordinates the particles scatter away from (null = middle of the text).</summary>
    ValueTask MotionSpoiler(string elementId, bool revealed, double? x = null, double? y = null) => ValueTask.CompletedTask;
    /// <summary>Stops the SpoilerText particle loop and releases its observers.</summary>
    ValueTask MotionDisposeSpoiler(string elementId) => ValueTask.CompletedTask;

    // Motion: HoldButton
    /// <summary>
    /// Attaches the press-and-hold gesture to a HoldButton: pointer/keyboard hold, the
    /// early-release drain and the completion timer all run in the Lumeo.Motion JS module
    /// (no Blazor round-trip per frame); only the completed hold is reported back through
    /// <paramref name="dotNetRef"/>'s <c>NotifyHoldComplete()</c>. Calling it again for the same
    /// element updates the options in place. Default no-op so existing implementers and test
    /// doubles keep compiling.
    /// </summary>
    ValueTask MotionHoldButton<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference element, Microsoft.JSInterop.DotNetObjectReference<T> dotNetRef, object options) where T : class
        => ValueTask.CompletedTask;
    /// <summary>Returns a HoldButton that stayed complete (<c>ResetAfter</c> of 0) to its idle state. Default no-op.</summary>
    ValueTask MotionResetHoldButton(Microsoft.AspNetCore.Components.ElementReference element) => ValueTask.CompletedTask;
    /// <summary>Detaches the gesture registered by <see cref="MotionHoldButton{T}"/>. Default no-op.</summary>
    ValueTask MotionDisposeHoldButton(Microsoft.AspNetCore.Components.ElementReference element) => ValueTask.CompletedTask;

    // Motion: SlideToConfirm
    /// <summary>
    /// Wires the pointer-driven drag of a <c>SlideToConfirm</c> track entirely in JS (drag,
    /// flick detection, spring-back, label fade). JS calls back <c>OnSlideConfirmed</c> on
    /// <paramref name="dotNetRef"/> exactly once per confirmed slide. Default no-op so existing
    /// implementers and test doubles keep compiling.
    /// </summary>
    ValueTask MotionSlideToConfirm<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, Microsoft.JSInterop.DotNetObjectReference<T> dotNetRef) where T : class
        => ValueTask.CompletedTask;
    /// <summary>Removes the listeners registered by <see cref="MotionSlideToConfirm{T}"/>. Default no-op.</summary>
    ValueTask MotionDisposeSlideToConfirm(string elementId) => ValueTask.CompletedTask;

    // Motion: MorphPopover
    /// <summary>FLIP-tweens a MorphPopover's surface (size, radius) and label to the given phase
    /// (<c>closed</c> | <c>open</c> | <c>sent</c>). Default no-op so existing implementers keep compiling.</summary>
    ValueTask MotionMorphPopover(string rootId, string phase) => ValueTask.CompletedTask;
    /// <summary>Cancels in-flight morph animations and forgets the cached geometry. Default no-op.</summary>
    ValueTask MotionDisposeMorphPopover(string rootId) => ValueTask.CompletedTask;

    // --- Motion: LiquidGauge (#608) ---
    /// <summary>Starts (or restarts) the LiquidGauge wave simulation on <paramref name="elementId"/>.
    /// <paramref name="dotNetRef"/> receives <c>OnGaugePointer(double)</c> while the user drags.
    /// Default no-op so existing implementers keep compiling.</summary>
    ValueTask MotionLiquidGauge<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, Microsoft.JSInterop.DotNetObjectReference<T> dotNetRef, object options) where T : class
        => ValueTask.CompletedTask;
    /// <summary>Pushes a new value / read-only flag to a running LiquidGauge. Default no-op.</summary>
    ValueTask MotionLiquidGaugeUpdate(string elementId, object options) => ValueTask.CompletedTask;
    /// <summary>Stops the LiquidGauge loop and removes its listeners. Default no-op.</summary>
    ValueTask MotionDisposeLiquidGauge(string elementId) => ValueTask.CompletedTask;
    // --- end Motion: LiquidGauge ---

    // AI primitives
    ValueTask AiAutosize(string elementId, int maxPx);
    ValueTask AiObserveAutoScroll(string elementId);
    ValueTask AiDisposeAutoScroll(string elementId);
    ValueTask AiScrollToBottom(string elementId);

    /// <summary>
    /// Observes a message list's scroll position and reports (via
    /// <paramref name="dotNetRef"/>'s <c>OnScrollAwayChanged(bool)</c>) whether it is
    /// scrolled away from the bottom, driving the visibility of AgentMessageList's
    /// floating scroll-to-latest button. Generic in the .NET reference type so this
    /// core interop interface stays decoupled from the UI component. Default no-op so
    /// existing implementers / test doubles keep compiling (they can drive the callback
    /// directly instead of via real JS).
    /// </summary>
    ValueTask AiObserveScrollButton<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, Microsoft.JSInterop.DotNetObjectReference<T> dotNetRef) where T : class
        => ValueTask.CompletedTask;
    /// <summary>Tears down the scroll-button observer registered by
    /// <see cref="AiObserveScrollButton{T}"/>. Default no-op.</summary>
    ValueTask AiDisposeScrollButton(string elementId) => ValueTask.CompletedTask;

    // Gantt (Frappe Gantt wrapper)
    /// <summary>Legacy gantt-v2 interop.</summary>
    /// <remarks>Used only by the deprecated Gantt component; removed in 6.0.</remarks>
    Task<string> GanttInitAsync(Microsoft.AspNetCore.Components.ElementReference el, object dotNetRef, object options);
    /// <summary>Legacy gantt-v2 interop.</summary>
    /// <remarks>Used only by the deprecated Gantt component; removed in 6.0.</remarks>
    Task GanttSetTasksAsync(string id, IEnumerable<object> tasks);
    /// <summary>Legacy gantt-v2 interop.</summary>
    /// <remarks>Used only by the deprecated Gantt component; removed in 6.0.</remarks>
    Task GanttChangeViewModeAsync(string id, string mode);
    /// <summary>Legacy gantt-v2 interop.</summary>
    /// <remarks>Used only by the deprecated Gantt component; removed in 6.0.</remarks>
    Task GanttDestroyAsync(string id);

    /// <summary>
    /// Pushes a partial options bag (any of readonly / todayHighlight / barHeight /
    /// columnWidth — and optionally tasks / viewMode) to a LIVE Gantt instance and
    /// re-renders it (gantt.refresh). The init-only options were previously captured
    /// once at GanttInitAsync, so flipping Readonly / TodayHighlight / BarHeight /
    /// ColumnWidth after init was silently ignored (battle-test wave 1 #2). Default
    /// implementation is a no-op so existing implementers / test doubles keep
    /// compiling and the non-Gantt paths are unaffected.
    /// </summary>
    /// <remarks>Used only by the deprecated Gantt component; removed in 6.0.</remarks>
    Task GanttRefreshAsync(string id, object options) => Task.CompletedTask;

    /// <summary>
    /// Centers <paramref name="targetX"/> (a pixel offset within the timeline's own
    /// scrollable content) in <paramref name="el"/>'s viewport — GanttV3's own tiny
    /// scroll slice (gantt-v3.js), used to mirror v2's init-time
    /// center-on-today behavior (gantt-v2.js's <c>tryScroll</c>) so the initial
    /// viewport shows task data instead of the empty padding columns
    /// <c>GanttChart.ComputeInitialRange</c> adds before the first task. Default no-op so
    /// existing implementers / test doubles keep compiling.
    /// </summary>
    Task GanttV3ScrollToXAsync(Microsoft.AspNetCore.Components.ElementReference el, double targetX) => Task.CompletedTask;

    /// <summary>
    /// Browser-local "today" as an ISO <c>"yyyy-MM-dd"</c> string (Codex round 2,
    /// P2 #9) — v2 parity: v2 derives "today" via the BROWSER's <c>new Date()</c>
    /// (gantt-v2.js), while <c>GanttChart</c>/<c>GanttTimeline</c> previously used C#'s
    /// <c>DateTime.Today</c>, which on Blazor Server is the SERVER's local date,
    /// not the visiting browser's. Called once from <c>GanttChart</c>'s first
    /// post-render (never during prerendering, where JS interop would throw —
    /// see <c>GanttChart.OnAfterRenderAsync</c>'s remarks). Returns <c>null</c> when
    /// JS interop isn't available (a non-Gantt implementer, prerendering, or a
    /// torn-down circuit), in which case the caller keeps its server-side
    /// <see cref="System.DateTime.Today"/> fallback. This is additive surface on
    /// an interface that otherwise stays UI-framework-agnostic — recorded in
    /// PublicAPI alongside the rest of GanttV3's Additive set, joining the same
    /// "narrow, Gantt-specific, default no-op DIM" precedent as
    /// <see cref="GanttV3ScrollToXAsync"/> rather than a general-purpose
    /// "get the client's locale/timezone" API (out of scope — no other consumer
    /// has asked for one). Default no-op DIM so existing implementers/test
    /// doubles keep compiling.
    /// </summary>
    Task<string?> GanttV3GetLocalDateAsync() => Task.FromResult<string?>(null);

    /// <summary>
    /// Browser-local "now" as an ISO-ish <c>"yyyy-MM-ddTHH:mm:ss"</c> string
    /// (design spec Phase 3, T2 — <c>NowIndicator</c>'s precise current-TIME
    /// line in sub-day view modes). Extends the SAME <c>GanttV3Get*</c> browser-
    /// clock interop family <see cref="GanttV3GetLocalDateAsync"/> already
    /// established (same module, same "browser clock, not the SERVER's" reason
    /// — Blazor Server's C# <c>DateTime.Now</c> is the server's own clock) rather
    /// than a second, parallel channel: <see cref="GanttV3GetLocalDateAsync"/>
    /// itself is UNCHANGED (still date-only, still what GanttChart's Today logic
    /// reads) — this is a NEW sibling for the one caller (<c>NowIndicator</c>)
    /// that genuinely needs sub-day precision, not a replacement. Returns
    /// <c>null</c> under the exact same conditions <see cref="GanttV3GetLocalDateAsync"/>
    /// does (JS interop unavailable — prerendering, a torn-down circuit).
    /// DO-NOT-PROMOTE: joins the rest of the GanttV3 Unshipped surface — see
    /// <see cref="GanttV3GetLocalDateAsync"/>'s own DO-NOT-PROMOTE precedent
    /// (tracked in the campaign ledger/memory, not inline here) — stays
    /// Unshipped until the Phase-4 GanttV3-&gt;Gantt rename. Default no-op DIM
    /// so existing implementers/test doubles keep compiling.
    /// </summary>
    Task<string?> GanttV3GetLocalDateTimeAsync() => Task.FromResult<string?>(null);

    /// <summary>
    /// Registers a one-way horizontal-scroll mirror from <paramref name="canvasEl"/>
    /// (the row-canvas's own scrollable element) onto <paramref name="headerInnerEl"/>
    /// (a <c>transform: translateX(...)</c> target) — Codex round 2, P1 #3's sticky-
    /// header fix. The header can no longer physically BE the same scrolling
    /// element as the row canvas (see <c>GanttTimeline.razor</c>'s remarks for why:
    /// <c>position: sticky</c> must resolve against GanttChart's shared OUTER vertical
    /// scroller, which requires NO intervening scroll-container-establishing
    /// ancestor between the header and it), so this keeps the two horizontally
    /// column-aligned instead. Idempotent for the same <paramref name="canvasEl"/> —
    /// calling again updates nothing (a fresh <paramref name="headerInnerEl"/> would
    /// require an unregister first; <c>GanttTimeline</c> only ever registers once,
    /// on mount). Default no-op DIM so existing implementers/test doubles keep
    /// compiling.
    /// </summary>
    Task GanttV3RegisterHeaderScrollSyncAsync(Microsoft.AspNetCore.Components.ElementReference canvasEl, Microsoft.AspNetCore.Components.ElementReference headerInnerEl) => Task.CompletedTask;

    /// <summary>Tears down the scroll mirror registered by <see cref="GanttV3RegisterHeaderScrollSyncAsync"/>. Default no-op.</summary>
    Task GanttV3UnregisterHeaderScrollSyncAsync(Microsoft.AspNetCore.Components.ElementReference canvasEl) => Task.CompletedTask;

    /// <summary>
    /// Registers a rAF-throttled vertical-scroll listener on <paramref name="scrollEl"/>
    /// (Codex round 4, P2 #3) — reports <c>(scrollTop, clientHeight)</c> back via
    /// <paramref name="dotNetRef"/>'s <c>OnGanttV3VerticalScroll</c> JSInvokable
    /// method, so <c>GanttArrowLayer</c> can cull dependency arrows whose rows
    /// are scrolled out of view (the row canvas's own bars/tree already
    /// virtualize via <c>&lt;Virtualize&gt;</c>; the SVG arrow overlay
    /// previously did not). Independent of <see cref="GanttV3RegisterHeaderScrollSyncAsync"/> —
    /// that one is skipped entirely in GanttChart's shared-pane mode (see
    /// <c>GanttTimeline.razor</c>'s own remarks), precisely the mode where
    /// arrow virtualization matters most. Default no-op DIM so existing
    /// implementers/test doubles keep compiling.
    /// </summary>
    Task GanttV3RegisterVerticalScrollTrackingAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference scrollEl, DotNetObjectReference<T> dotNetRef) where T : class => Task.CompletedTask;

    /// <summary>Tears down the listener registered by <see cref="GanttV3RegisterVerticalScrollTrackingAsync{T}"/>. Default no-op.</summary>
    Task GanttV3UnregisterVerticalScrollTrackingAsync(Microsoft.AspNetCore.Components.ElementReference scrollEl) => Task.CompletedTask;

    /// <summary>
    /// Reads <paramref name="el"/>'s CURRENT logical horizontal scroll center
    /// (Codex round 5, P2 #5) — in the SAME "logical" coordinate space (0 =
    /// the scrollable content's own physical-left origin, RTL-normalized)
    /// that <see cref="GanttV3ScrollToXAsync"/>'s own targetX already uses.
    /// <c>GanttChart</c> uses this to capture what the user ACTUALLY has
    /// centered on screen before a view-mode switch recomputes the visible
    /// range, instead of assuming the outgoing range's own midpoint (a proxy
    /// that silently diverges the moment a user pans manually). Returns null
    /// when the element can't be measured (not yet laid out, or JS interop
    /// unavailable) so the caller can fall back to that proxy. Default no-op
    /// DIM so existing implementers/test doubles keep compiling.
    /// </summary>
    /// <param name="direction">Optional explicit <c>"ltr"</c>/<c>"rtl"</c> override,
    /// forwarded to the JS-side RTL
    /// normalization instead of letting it read the element's OWN live
    /// <c>getComputedStyle(...).direction</c> — needed for a ThemeService-driven
    /// direction flip, whose own DOM mutation can already have landed by the
    /// time this capture runs, well before Blazor's async lifecycle would
    /// otherwise repaint it. Null (the default) keeps the prior live-DOM-read
    /// behavior for every other caller.</param>
    Task<double?> GanttV3GetScrollCenterXAsync(Microsoft.AspNetCore.Components.ElementReference el, string? direction = null) => Task.FromResult<double?>(null);

    /// <summary>
    /// True while ANY GanttV3 pointer gesture (bar move/resize/progress drag OR
    /// drag-create on an empty track — gantt-v3.js's <c>activeBarDrags</c>/
    /// <c>activeCreateDrags</c> WeakSets) is currently in flight, on ANY GanttV3
    /// chart on the page (design spec Phase 3, T9 — infinite scroll's own
    /// gesture-suppression gate, decision 3: "suppress extension while a drag is
    /// in flight"). A plain module-level pull, deliberately NOT scoped to one
    /// scroll-host element the way <see cref="GanttV3RegisterDragAsync{T}"/>'s own
    /// registrations are: gantt-v3.js's <c>activeBarDrags</c>/<c>activeCreateDrags</c>
    /// are ALREADY module-level/page-global (concurrent drags on different bars
    /// are explicitly permitted — see that file's own remarks), so this mirrors
    /// their existing scope rather than introducing a NARROWER one just for this
    /// one signal; the only cost of that choice is a purely conservative one (an
    /// unrelated chart's drag can defer another chart's extension by a frame),
    /// never an incorrect commit.
    ///
    /// Queried at two points: <c>GanttTimeline</c>'s own gate before ever asking
    /// <c>GanttChart</c> to extend <c>VisibleRange</c>, and <c>GanttChart</c>'s own
    /// re-check immediately before it actually commits a leading-edge extension
    /// — closing the narrow race where a gesture starts DURING the one await
    /// (<c>GanttV3GetScrollCenterXAsync</c>'s own live-scroll-center read) that
    /// sits between those two points. Default no-op DIM (returns <c>false</c> —
    /// "no drag in flight", the same fail-toward-proceeding choice
    /// <c>GanttV3GetScrollCenterXAsync</c>'s own null-fallback makes) so existing
    /// implementers/test doubles keep compiling.
    /// </summary>
    Task<bool> GanttV3HasActiveDragAsync() => Task.FromResult(false);

    /// <summary>
    /// Registers GanttV3's pointer drag engine (design spec Phase 2, T1 — gantt-v3.js's
    /// <c>ganttV3.registerDrag</c>) on <paramref name="el"/> — the SAME scroll-host
    /// element <see cref="GanttV3ScrollToXAsync"/> targets. A single delegated
    /// <c>pointerdown</c> listener handles move/resize-left/resize-right for every
    /// <c>[data-task-id]</c> bar underneath, so re-registering after a Virtualize
    /// recycle is never needed. Calling this again for an already-registered
    /// <paramref name="el"/> updates the stored <paramref name="dotNetRef"/>/
    /// <paramref name="options"/> in place (idempotent) rather than attaching a
    /// second listener — <c>GanttTimeline</c> relies on this to re-push
    /// <c>columnWidth</c>/<c>pixelsPerDay</c> whenever the view mode or a
    /// <c>ColumnWidth</c> override changes, without an explicit unregister first.
    /// <c>GanttTimeline.Readonly</c> gates the CALL SITE, not this method — a
    /// readonly timeline never calls this at all, so there is no listener to gate
    /// internally. Generic in the .NET reference type (mirrors
    /// <see cref="AttachOverlayExitEnd{T}"/>/<see cref="AiObserveScrollButton{T}"/>)
    /// so this core interop interface stays decoupled from the GanttTimeline UI
    /// component. Default no-op DIM so existing implementers/test doubles keep
    /// compiling; <see cref="Lumeo.Services.ComponentInteropService"/> overrides
    /// both with the real registration.
    /// </summary>
    Task GanttV3RegisterDragAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference el, DotNetObjectReference<T> dotNetRef, object options) where T : class
        => Task.CompletedTask;

    /// <summary>Tears down the drag engine registered by <see cref="GanttV3RegisterDragAsync{T}"/> — removes the delegated listener and releases any drag in flight. Default no-op.</summary>
    Task GanttV3UnregisterDragAsync(Microsoft.AspNetCore.Components.ElementReference el) => Task.CompletedTask;

    /// <summary>
    /// Registers GanttV3's tree/timeline splitter drag (design spec Phase 3, T5 —
    /// gantt-v3.js's <c>ganttV3.registerSplitterDrag</c>) — a SEPARATE registration
    /// channel from <see cref="GanttV3RegisterDragAsync{T}"/> (a dedicated handle
    /// element, not a delegated listener over recycled bars), reusing the SAME
    /// conventions (pointer capture, a per-gesture options snapshot, pointer-id
    /// isolation, cancel-in-flight-on-unregister). <paramref name="handleEl"/> is
    /// the divider the user drags; <paramref name="paneEl"/> is the tree pane
    /// element whose width/--lumeo-gantt-tree-name-width custom property the live
    /// drag mutates directly (no Blazor round-trip mid-gesture). Calling this
    /// again for an already-registered <paramref name="handleEl"/> updates the
    /// stored <paramref name="dotNetRef"/>/<paramref name="options"/>/<paramref
    /// name="paneEl"/> in place (idempotent), mirroring
    /// <see cref="GanttV3RegisterDragAsync{T}"/>'s own re-registration contract.
    /// Default no-op DIM so existing implementers/test doubles keep compiling;
    /// <see cref="Lumeo.Services.ComponentInteropService"/> overrides both with
    /// the real registration.
    /// </summary>
    Task GanttV3RegisterSplitterDragAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference handleEl, Microsoft.AspNetCore.Components.ElementReference paneEl, DotNetObjectReference<T> dotNetRef, object options) where T : class
        => Task.CompletedTask;

    /// <summary>Tears down the splitter drag registered by <see cref="GanttV3RegisterSplitterDragAsync{T}"/> — removes the pointerdown listener and cancels (never commits) any drag in flight. Default no-op.</summary>
    Task GanttV3UnregisterSplitterDragAsync(Microsoft.AspNetCore.Components.ElementReference handleEl) => Task.CompletedTask;

    /// <summary>
    /// Force-applies <paramref name="totalWidth"/>/<paramref name="nameWidth"/>
    /// directly onto <paramref name="paneEl"/>'s inline <c>width</c> style and
    /// its <c>--lumeo-gantt-tree-name-width</c> custom property (design spec
    /// Phase 3, T5). Needed because the live splitter drag
    /// (<see cref="GanttV3RegisterSplitterDragAsync{T}"/>'s own
    /// <c>onPointerMove</c>) mutates the REAL pane element's inline width
    /// directly during the gesture, entirely outside Blazor's own render
    /// tracking. If a controlled <c>TreePaneWidth</c> caller vetoes the
    /// resulting <c>CommitSplitterWidth</c> request (keeps its own value
    /// unchanged), the NEXT render's computed style string is IDENTICAL to
    /// the last one Blazor actually applied — Blazor's diff sees no change
    /// and never re-touches the DOM, leaving the rejected, JS-mutated width
    /// in place indefinitely. <c>GanttTree.CommitSplitterWidth</c> calls this
    /// UNCONDITIONALLY right after its own round trip resolves (accepted or
    /// vetoed) to force the DOM back in sync with whatever the resolved,
    /// authoritative width actually is — the same "always re-push, don't
    /// rely on Blazor's diff" pattern already established for v2 Gantt's own
    /// controlled-veto rollback (<c>gantt.setTasks</c> — see
    /// <c>GanttControlledRollbackTests</c>). Idempotent/harmless when the
    /// commit WAS accepted (Blazor's own render already applied the
    /// identical values). Default no-op DIM so existing implementers/test
    /// doubles keep compiling; <see cref="Lumeo.Services.ComponentInteropService"/>
    /// overrides it with the real DOM write.
    /// </summary>
    Task GanttV3ResetSplitterWidthAsync(Microsoft.AspNetCore.Components.ElementReference paneEl, double totalWidth, double nameWidth) => Task.CompletedTask;

    /// <summary>
    /// Registers GanttV3's tree-row reorder drag (design spec Phase 3, T6 —
    /// gantt-v3.js's <c>ganttV3.registerRowReorderDrag</c>) — a THIRD registration
    /// channel alongside <see cref="GanttV3RegisterDragAsync{T}"/>/<see
    /// cref="GanttV3RegisterSplitterDragAsync{T}"/>, reusing the SAME conventions
    /// (delegated <c>pointerdown</c> on <paramref name="paneEl"/>, filtered to
    /// <c>[data-row-reorder-grip]</c>; pointer capture; a per-gesture snapshot;
    /// pointer-id isolation; cancel-in-flight-on-unregister). Unlike the other two
    /// channels, there is no options bag to push: bucket/index identity for every
    /// candidate drop row is read directly off that row's own
    /// <c>data-reorder-bucket</c>/<c>data-reorder-index</c> DOM attributes (always
    /// fresh — <c>GanttTree</c> re-renders them every pass), so re-registering
    /// after a Virtualize recycle or a data change is never needed; calling this
    /// again for an already-registered <paramref name="paneEl"/> simply updates
    /// the stored <paramref name="dotNetRef"/> in place (idempotent). Default
    /// no-op DIM so existing implementers/test doubles keep compiling; <see
    /// cref="Lumeo.Services.ComponentInteropService"/> overrides both with the
    /// real registration.
    /// </summary>
    Task GanttV3RegisterRowReorderDragAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference paneEl, DotNetObjectReference<T> dotNetRef) where T : class
        => Task.CompletedTask;

    /// <summary>Tears down the row-reorder drag registered by <see cref="GanttV3RegisterRowReorderDragAsync{T}"/> — removes the delegated pointerdown listener and cancels (never commits) any drag in flight. Default no-op.</summary>
    Task GanttV3UnregisterRowReorderDragAsync(Microsoft.AspNetCore.Components.ElementReference paneEl) => Task.CompletedTask;

    /// <summary>
    /// Registers GanttV3's bar context-menu channel (design spec Phase 3, T8 —
    /// gantt-v3.js's <c>ganttV3.registerBarContextMenu</c>) — a FOURTH registration
    /// channel alongside <see cref="GanttV3RegisterDragAsync{T}"/>/<see
    /// cref="GanttV3RegisterSplitterDragAsync{T}"/>/<see cref="GanttV3RegisterRowReorderDragAsync{T}"/>,
    /// deliberately independent of <c>GanttTimeline.Readonly</c> (a context menu is a
    /// VIEW action, not an edit — see that component's own remarks). A single
    /// delegated native <c>contextmenu</c> listener on <paramref name="el"/> (the same
    /// scroll-host element <see cref="GanttV3RegisterDragAsync{T}"/> targets) resolves
    /// which <c>[data-task-id]</c> bar (if any) was right-clicked, defers to any
    /// currently-in-flight drag on that same bar (swallowed, no menu — see the JS
    /// implementation's own remarks for the drag-isolation contract), and otherwise
    /// invokes the caller's <c>NotifyBarContextMenu</c> JSInvokable with the resolved
    /// task id and pointer coordinates. Calling this again for an already-registered
    /// <paramref name="el"/> updates the stored <paramref name="dotNetRef"/> in place
    /// (idempotent), mirroring every other registration channel above. Default no-op
    /// DIM so existing implementers/test doubles keep compiling; <see
    /// cref="Lumeo.Services.ComponentInteropService"/> overrides both with the real
    /// registration.
    /// </summary>
    Task GanttV3RegisterBarContextMenuAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference el, DotNetObjectReference<T> dotNetRef) where T : class
        => Task.CompletedTask;

    /// <summary>Tears down the bar context-menu channel registered by <see cref="GanttV3RegisterBarContextMenuAsync{T}"/> — removes the delegated <c>contextmenu</c> listener. Default no-op.</summary>
    Task GanttV3UnregisterBarContextMenuAsync(Microsoft.AspNetCore.Components.ElementReference el) => Task.CompletedTask;

    /// <summary>
    /// Registers GanttV3's wheel-zoom channel (<c>GanttTimeline.WheelZoom</c> —
    /// gantt-v3.js's <c>ganttV3.registerWheelZoom</c>) — a SIXTH registration
    /// channel alongside <see cref="GanttV3RegisterDragAsync{T}"/>/<see
    /// cref="GanttV3RegisterSplitterDragAsync{T}"/>/<see
    /// cref="GanttV3RegisterRowReorderDragAsync{T}"/>/<see
    /// cref="GanttV3RegisterBarContextMenuAsync{T}"/>. A single delegated native
    /// <c>wheel</c> listener on <paramref name="el"/> that does nothing at all for a
    /// bare wheel (no ctrl/meta key — see the JS implementation's own remarks) and,
    /// for a Ctrl/Cmd+wheel, decides ENTIRELY synchronously (from <paramref
    /// name="options"/>'s pushed zoom-level list/current mode) whether to
    /// <c>preventDefault</c> and invoke the caller's <c>CommitWheelZoom</c>
    /// JSInvokable, or leave the event alone so the browser's own page-zoom runs at
    /// an exhausted zoom limit. Calling this again for an already-registered
    /// <paramref name="el"/> updates the stored <paramref name="dotNetRef"/>/<paramref
    /// name="options"/> in place (idempotent), mirroring every other registration
    /// channel above. Default no-op DIM so existing implementers/test doubles keep
    /// compiling; <see cref="Lumeo.Services.ComponentInteropService"/> overrides both
    /// with the real registration.
    /// </summary>
    Task GanttV3RegisterWheelZoomAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference el, DotNetObjectReference<T> dotNetRef, object options) where T : class
        => Task.CompletedTask;

    /// <summary>Tears down the wheel-zoom channel registered by <see cref="GanttV3RegisterWheelZoomAsync{T}"/> — removes the delegated <c>wheel</c> listener. Default no-op.</summary>
    Task GanttV3UnregisterWheelZoomAsync(Microsoft.AspNetCore.Components.ElementReference el) => Task.CompletedTask;

    /// <summary>
    /// Sets DOM focus on the bar for <paramref name="taskId"/> within
    /// <paramref name="containerEl"/> — the DOM-side half of arrow-key
    /// navigation's roving tabindex (<c>GanttTimeline.MoveBarFocusAsync</c>).
    /// Resolves the target via a scoped <c>[data-task-id]</c> query (the same
    /// attribute <see cref="GanttV3RegisterDragAsync{T}"/>'s own hit-testing
    /// already relies on), not a global id lookup — a bar's own internal id
    /// (<c>GanttBar.razor</c>'s <c>_barId</c>) is a per-component-instance
    /// random value, not derivable from a task id. A plain
    /// <c>element.focus()</c> call, which auto-scrolls an in-DOM-but-clipped
    /// target into view natively. No-op when <paramref name="containerEl"/>
    /// is unset or the task isn't currently rendered. Default no-op DIM so
    /// existing implementers/test doubles keep compiling.
    /// </summary>
    Task GanttV3FocusBarAsync(Microsoft.AspNetCore.Components.ElementReference containerEl, string taskId) => Task.CompletedTask;

    /// <summary>
    /// Companion to <see cref="GanttV3ScrollToXAsync"/> — places <paramref
    /// name="targetX"/> (the same timeline-origin-relative pixel space) at
    /// <paramref name="offsetPx"/> pixels from <paramref name="el"/>'s own
    /// viewport left edge, instead of <see cref="GanttV3ScrollToXAsync"/>'s
    /// hardcoded viewport-CENTER placement. The one caller is wheel-zoom's
    /// own pointer-anchored recenter (<c>GanttTimeline.ScrollTargetOffsetOverride</c>)
    /// — every other recenter in GanttV3 genuinely wants the target centered,
    /// so this is a NEW, separate write path rather than a
    /// <see cref="GanttV3ScrollToXAsync"/> overload, keeping that method's own
    /// existing behavior/E2E assertions untouched. Default no-op DIM so
    /// existing implementers/test doubles keep compiling.
    /// </summary>
    Task GanttV3ScrollToOffsetAsync(Microsoft.AspNetCore.Components.ElementReference el, double targetX, double offsetPx) => Task.CompletedTask;

    // --- Lumeo.Flow — FlowCanvas node/flow engine (flow.js) ---
    // Its own module, loaded lazily on the first FlowCanvas like every other satellite engine.
    // Pan, pointer-anchored wheel zoom, node drag and measurement all run in JS; .NET is told
    // once per commit (drop) and at most once per animation frame for the viewport.

    /// <summary>
    /// Registers the FlowCanvas engine (flow.js <c>flow.registerCanvas</c>) on <paramref name="paneEl"/>
    /// — the canvas' <c>[data-slot="flow-pane"]</c> element. One delegated pointer/wheel/keyboard
    /// listener set covers every node underneath, a ResizeObserver measures nodes, and a
    /// MutationObserver applies the <c>data-flow-viewport</c> stamp .NET renders for every
    /// .NET-originated viewport change. Calling this again for an already-registered
    /// <paramref name="paneEl"/> swaps the stored <paramref name="dotNetRef"/>/<paramref name="options"/>
    /// in place (idempotent, no second listener set). Generic in the .NET reference type so this core
    /// interface stays decoupled from the satellite component. Default no-op DIM so existing
    /// implementers/test doubles keep compiling.
    /// </summary>
    Task FlowRegisterCanvasAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference paneEl, DotNetObjectReference<T> dotNetRef, object options) where T : class
        => Task.CompletedTask;

    /// <summary>Tears down the engine registered by <see cref="FlowRegisterCanvasAsync{T}"/> — removes every listener and observer and cancels (never commits) a gesture in flight. Default no-op.</summary>
    Task FlowUnregisterCanvasAsync(Microsoft.AspNetCore.Components.ElementReference paneEl) => Task.CompletedTask;

    /// <summary>Pushes a new options bag (zoom limits, snapping, drag/pan/zoom switches) to a registered canvas. A gesture already in flight keeps the snapshot it started with. Default no-op.</summary>
    Task FlowUpdateOptionsAsync(Microsoft.AspNetCore.Components.ElementReference paneEl, object options) => Task.CompletedTask;

    /// <summary>
    /// Fits every rendered node into the pane, measuring the nodes from the DOM (flow.js
    /// <c>flow.fitView</c>) — used when .NET does not know every node's size yet. The engine applies the
    /// viewport itself and reports it back like any other viewport change. Default no-op.
    /// </summary>
    Task FlowFitViewAsync(Microsoft.AspNetCore.Components.ElementReference paneEl, double padding, double minZoom, double maxZoom) => Task.CompletedTask;

    /// <summary>
    /// LU-08: like <see cref="FlowFitViewAsync(Microsoft.AspNetCore.Components.ElementReference, double, double, double)"/>,
    /// but when the DOM-measured fit would need a zoom below <paramref name="minZoom"/>, centres on
    /// the node <paramref name="anchorNodeId"/> at <paramref name="minZoom"/> instead of the whole
    /// (still-clamped) bounds. A new overload rather than a new parameter on the existing member, so
    /// nothing implementing the interface before this had to change. Default no-op.
    /// </summary>
    Task FlowFitViewAsync(Microsoft.AspNetCore.Components.ElementReference paneEl, double padding, double minZoom, double maxZoom, string? anchorNodeId) => Task.CompletedTask;

    /// <summary>
    /// LU-19: like <see cref="FlowFitViewAsync(Microsoft.AspNetCore.Components.ElementReference, double, double, double, string?)"/>,
    /// with <paramref name="anchorAlign"/> (<c>"start"</c>/<c>"end"</c>/<c>"center"</c>, lower-cased —
    /// flow.js's own vocabulary, matching <c>connectionMode</c>'s <c>"loose"</c>/<c>"strict"</c>)
    /// forwarded to the engine's anchor placement. Another new overload for the same reason as the
    /// one above. Default no-op.
    /// </summary>
    Task FlowFitViewAsync(Microsoft.AspNetCore.Components.ElementReference paneEl, double padding, double minZoom, double maxZoom, string? anchorNodeId, string? anchorAlign) => Task.CompletedTask;

    /// <summary>The engine's live viewport as <c>[x, y, zoom]</c>, or null when the engine is unavailable. Default null.</summary>
    Task<double[]?> FlowGetViewportAsync(Microsoft.AspNetCore.Components.ElementReference paneEl) => Task.FromResult<double[]?>(null);

    /// <summary>
    /// LU-07: the pane's LIVE measured size (a fresh <c>clientWidth</c>/<c>clientHeight</c> read,
    /// forcing layout), not whatever the ResizeObserver's own debounced report happened to have
    /// delivered by the time this is called — used by <c>FlowCanvas.FitViewAsync</c> right after a
    /// container resize, where that report can still be in flight. <c>[width, height]</c>, or
    /// <c>null</c> when the engine is unavailable. Default null.
    /// </summary>
    Task<double[]?> FlowGetPaneSizeAsync(Microsoft.AspNetCore.Components.ElementReference paneEl) => Task.FromResult<double[]?>(null);

    /// <summary>
    /// Whether <c>document.activeElement</c>, scoped to this pane, is an editable field (input,
    /// textarea, select, contenteditable) or inside a <c>data-flow-nodrag</c> region — what
    /// <c>FlowCanvas</c>'s own keydown handlers (undo/redo, delete, arrow-nudge) check before
    /// acting, since <c>KeyboardEventArgs</c> carries no target of its own. Default false (assume
    /// not editable, so the shortcuts keep working without a registered engine).
    /// </summary>
    Task<bool> FlowIsFocusedElementEditableAsync(Microsoft.AspNetCore.Components.ElementReference paneEl) => Task.FromResult(false);

    /// <summary>
    /// Phase 4 best-effort raster export: rasterizes every <c>[data-flow-node]</c> element under
    /// <paramref name="paneEl"/> (computed styles inlined, drawn through an SVG <c>&lt;foreignObject&gt;</c>
    /// onto a <c>&lt;canvas&gt;</c>) at <paramref name="scale"/>× and returns a <c>data:image/png</c>
    /// URL, or <c>null</c> on any failure (no registered canvas, no nodes, a tainted canvas from a
    /// cross-origin image/font in a node template) — never throws. Default null.
    /// </summary>
    Task<string?> FlowExportPngAsync(Microsoft.AspNetCore.Components.ElementReference paneEl, double scale) => Task.FromResult<string?>(null);

    // --- Scheduler first-party view engine (wave 1b) ---
    // Own module (scheduler-views.js): drag, resize, drag-create and the now-indicator
    // for the Scheduler's Blazor-rendered views.
    // surface loaded lazily like every other Scheduler/Gantt module here.

    /// <summary>
    /// The browser's calendar date as <c>yyyy-MM-dd</c>, from the Scheduler's OWN asset so a
    /// standalone install (no Lumeo.Gantt) can still resolve it. Null when interop is
    /// unavailable — prerender, a torn-down circuit, a custom no-op service.
    /// </summary>
    Task<string?> SchedulerViewsGetLocalDateAsync() => Task.FromResult<string?>(null);

    /// <summary>
    /// Registers the Month view's whole-day ghost-drag engine (spec §3.1/§3.4) on
    /// <paramref name="el"/> (the grid's <c>role="grid"</c> host). Delegated
    /// <c>pointerdown</c> on any <c>[data-event-instance]</c> chip underneath; drop
    /// targets are <c>[data-cell-date]</c> day cells. Idempotent re-registration
    /// (mirrors <see cref="GanttV3RegisterDragAsync{T}"/>'s own remarks) — calling
    /// again for an already-registered <paramref name="el"/> swaps the stored
    /// <paramref name="dotNetRef"/>/<paramref name="options"/> in place. Default no-op
    /// DIM so existing implementers/test doubles keep compiling.
    /// </summary>
    Task SchedulerViewsRegisterMonthDragAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference el, DotNetObjectReference<T> dotNetRef, object options) where T : class
        => Task.CompletedTask;

    /// <summary>Tears down the drag engine registered by <see cref="SchedulerViewsRegisterMonthDragAsync{T}"/>. Default no-op.</summary>
    Task SchedulerViewsUnregisterMonthDragAsync(Microsoft.AspNetCore.Components.ElementReference el) => Task.CompletedTask;

    /// <summary>
    /// Registers the Week/Day time-grid's move/edge-resize/drag-to-create ghost-drag
    /// engine (spec §3.1/§3.4) on <paramref name="el"/> (the grid's <c>role="grid"</c>
    /// host, containing per-day <c>[data-daycol]</c> columns). Idempotent
    /// re-registration, same contract as <see cref="SchedulerViewsRegisterMonthDragAsync{T}"/>.
    /// Default no-op DIM so existing implementers/test doubles keep compiling.
    /// </summary>
    Task SchedulerViewsRegisterTimeGridDragAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(Microsoft.AspNetCore.Components.ElementReference el, DotNetObjectReference<T> dotNetRef, object options) where T : class
        => Task.CompletedTask;

    /// <summary>Tears down the drag engine registered by <see cref="SchedulerViewsRegisterTimeGridDragAsync{T}"/>. Default no-op.</summary>
    Task SchedulerViewsUnregisterTimeGridDragAsync(Microsoft.AspNetCore.Components.ElementReference el) => Task.CompletedTask;

    /// <summary>
    /// Registers the browser-local now-indicator line on a single day-column element
    /// (spec §2.2 — positioned and refreshed ENTIRELY client-side via <c>new Date()</c>
    /// and a JS-internal <c>setInterval</c>; never round-tripped through .NET as a
    /// <see cref="System.DateTime"/>, and never drives a Blazor re-render per tick).
    /// Takes no <c>DotNetObjectReference</c> — this path never calls back into .NET.
    /// Call once per visible day column; <paramref name="options"/> carries the day's
    /// own ISO date so JS can decide, from the BROWSER's own clock, whether this
    /// particular column is "today" (and therefore whether to show its line at all).
    /// Default no-op DIM so existing implementers/test doubles keep compiling.
    /// </summary>
    Task SchedulerViewsRegisterNowIndicatorAsync(Microsoft.AspNetCore.Components.ElementReference el, object options) => Task.CompletedTask;

    /// <summary>Tears down the now-indicator registered by <see cref="SchedulerViewsRegisterNowIndicatorAsync"/> — clears its interval and removes the line element. Default no-op.</summary>
    Task SchedulerViewsUnregisterNowIndicatorAsync(Microsoft.AspNetCore.Components.ElementReference el) => Task.CompletedTask;

    // Toolbar overflow observer — registers a ResizeObserver on the toolbar
    // element and invokes the handler with (fittingCount, totalCount) whenever
    // the number of items that fit before the "..." overflow trigger changes.
    ValueTask RegisterToolbarOverflow(string elementId, Func<int, int, Task> handler);
    ValueTask UnregisterToolbarOverflow(string elementId);

    // Row-fit observer (SelectionBar Overflow="Menu"): invokes the handler with the ids of
    // the hideable children (data-fit-id) of a single-row container that do not fit, in DOM
    // order. Default no-ops keep existing implementations compiling.
    ValueTask RegisterFitObserver(string elementId, Func<string[], Task> handler) => ValueTask.CompletedTask;
    ValueTask UnregisterFitObserver(string elementId) => ValueTask.CompletedTask;

    // Anchored top-layer popover (SlashMenu Anchor): shows the element with this id as a
    // manual popover (top layer) and positions it against the anchor element.
    ValueTask ShowAnchoredPopover(string contentId, Microsoft.AspNetCore.Components.ElementReference anchor, string align, string side, int offset) => ValueTask.CompletedTask;
    ValueTask HideAnchoredPopover(string contentId) => ValueTask.CompletedTask;

    // Scrolls an element into view only as far as needed (active listbox option).
    ValueTask ScrollIntoViewNearest(string elementId) => ValueTask.CompletedTask;

    // Rich Text Editor (TipTap wrapper)
    ValueTask<string> RichTextInitAsync<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(
        Microsoft.AspNetCore.Components.ElementReference elementRef,
        DotNetObjectReference<T> dotNetRef,
        object options) where T : class;
    ValueTask RichTextSetContentAsync(string id, string? html);
    ValueTask RichTextCommandAsync(string id, string name, params object?[]? args);
    ValueTask<Interop.RichTextActiveState?> RichTextGetActiveAsync(string id);
    ValueTask RichTextSetDisabledAsync(string id, bool disabled);
    ValueTask RichTextDestroyAsync(string id);
    ValueTask<string?> RichTextPromptLinkAsync(string? initial);
    // Additive — default no-op so existing IComponentInteropService implementations / test fakes don't
    // need to change. ComponentInteropService overrides it with the real setAttribute interop.
    ValueTask RichTextSetAriaAttributesAsync(string id, bool ariaInvalid, string? ariaDescribedBy) => ValueTask.CompletedTask;

    // SignaturePad — canvas-based handwritten signature capture (3.1.0).
    // Ships its own tiny JS module (signature-pad.js) loaded lazily on first
    // use so apps that never render a SignaturePad don't pay the import cost.
    // Generic in the .NET object-reference type so this core interop interface stays decoupled from
    // the SignaturePad UI component (T is inferred from the call site as SignaturePad). This keeps
    // the service layer free of UI-component references so it can be vendored standalone.
    ValueTask SignaturePadInit<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, object options, DotNetObjectReference<T> dotNetRef) where T : class;
    ValueTask SignaturePadClear(string elementId);
    ValueTask<string?> SignaturePadDataUrl(string elementId, string mimeType);
    ValueTask SignaturePadSetStrokeStyle(string elementId, string color, double width);
    ValueTask SignaturePadSetDisabled(string elementId, bool disabled);
    ValueTask SignaturePadLoadDataUrl(string elementId, string? dataUrl);
    ValueTask SignaturePadDestroy(string elementId);

    // ---- MarkingMenu (#607) ----
    /// <summary>
    /// Wires the radial marking-menu gesture (press-and-hold, flick, right-click, Shift+F10) on the surface
    /// element and reports <c>OnItemSelected(int)</c> / <c>OnMenuOpenChanged(bool)</c> back to
    /// <paramref name="dotNetRef"/>. Default no-op so existing test doubles keep compiling.
    /// </summary>
    ValueTask MotionMarkingMenu<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, Microsoft.JSInterop.DotNetObjectReference<T> dotNetRef, object options) where T : class
        => ValueTask.CompletedTask;
    /// <summary>Tears down the gesture wiring registered by <see cref="MotionMarkingMenu{T}"/>. Default no-op.</summary>
    ValueTask MotionDisposeMarkingMenu(string elementId) => ValueTask.CompletedTask;

    // ---- PageFlip (Lumeo.Motion) ------------------------------------------------------------
    /// <summary>Attaches the PageFlip drag / tap / keyboard / animation engine to the book element. The
    /// component's <c>[JSInvokable] OnSettled(turned)</c> and <c>OnLayoutChange(single)</c> receive the
    /// settled state. Additive DIM, default no-op.</summary>
    ValueTask MotionPageFlip<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, DotNetObjectReference<T> dotNetRef) where T : class => ValueTask.CompletedTask;

    /// <summary>Detaches the engine attached by <see cref="MotionPageFlip{T}"/>. Additive DIM, default no-op.</summary>
    ValueTask MotionDisposePageFlip(string elementId) => ValueTask.CompletedTask;
    // ---- Motion: PhotoStraighten (#604) ----
    /// <summary>Wires the PhotoStraighten ruler (pointer drag, momentum, rAF rendering). <paramref name="dotNetRef"/> receives <c>OnStraightenAngle(double, bool)</c>. Default no-op for test doubles.</summary>
    ValueTask MotionStraightenInit<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicMethods)] T>(string elementId, Microsoft.JSInterop.DotNetObjectReference<T> dotNetRef, object options) where T : class
        => ValueTask.CompletedTask;
    /// <summary>Moves the PhotoStraighten dial to <paramref name="angle"/> (eased unless reduced motion / <paramref name="animate"/> is false) without calling back.</summary>
    ValueTask MotionStraightenSet(string elementId, double angle, bool animate) => ValueTask.CompletedTask;
    /// <summary>Pushes changed min / max / aspect to a live PhotoStraighten.</summary>
    ValueTask MotionStraightenConfigure(string elementId, object options) => ValueTask.CompletedTask;
    /// <summary>Removes the PhotoStraighten listeners and cancels any momentum.</summary>
    ValueTask MotionDisposeStraighten(string elementId) => ValueTask.CompletedTask;
}
