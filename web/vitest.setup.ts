/** The `matchMedia` of jsdom does not look at `innerWidth`, which is what a test sets to have a phone. */
if (typeof window !== 'undefined') {
  window.matchMedia = (query: string) => ({
    matches: window.innerWidth < 16 * Number(/^\(width < ([\d.]+)em\)$/.exec(query)?.[1] ?? 0),
    media: query,
    onchange: null,
    addListener: () => {},
    removeListener: () => {},
    addEventListener: () => {},
    removeEventListener: () => {},
    dispatchEvent: () => false,
  });
}

/**
 * jsdom ships no canvas implementation, so `getContext` logs a "Not implemented" error and returns
 * null. The charts are canvas, so without a stub every test of one drowns its output in that message.
 *
 * A recording no-op rather than a real rasteriser: nothing under test asserts on pixels, only that
 * the paint loops run and stop. `measureText` is the one call that must return something, because
 * the labels are placed by it.
 */
if (typeof HTMLCanvasElement !== 'undefined') {
  const noop = () => undefined;
  const stub = function getContext(this: HTMLCanvasElement) {
    const context: Record<string, unknown> = { canvas: this };
    return new Proxy(context, {
      get: (target, property) =>
        property in target
          ? target[property as string]
          : property === 'measureText'
            ? () => ({ width: 0 })
            : noop,
    });
  };

  // Missing in jsdom too. Only what the drawings here call.
  globalThis.Path2D ??= class {
    moveTo() {}
    lineTo() {}
    closePath() {}
  } as unknown as typeof Path2D;

  HTMLCanvasElement.prototype.getContext =
    stub as unknown as typeof HTMLCanvasElement.prototype.getContext;
}

/**
 * jsdom implements no `ResizeObserver`, and every chart observes its own container so it re-fits
 * when a panel reflows without the window changing. Left alone, constructing one throws and takes
 * the whole component down at mount.
 *
 * A stub that never fires rather than a real implementation: jsdom lays nothing out, so every
 * element is zero by zero and there is no resize to observe. What the tests need is for the
 * observer to exist and for `disconnect` to be callable on teardown.
 */
if (typeof globalThis.ResizeObserver !== 'function') {
  globalThis.ResizeObserver = class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
}

/** Not in jsdom either. It never says anything, so for a test every chart can be seen. */
if (typeof globalThis.IntersectionObserver !== 'function') {
  globalThis.IntersectionObserver = class {
    observe() {}
    unobserve() {}
    disconnect() {}
  } as unknown as typeof IntersectionObserver;
}

/**
 * jsdom implements no `scrollTo` either, and the router's scroll restoration calls it on every
 * navigation. Left alone it logs a "Not implemented" error per test, which buries real ones.
 */
window.scrollTo = () => {};

/**
 * jsdom does not run animation frames, so the paint loops that draw the live charts would never
 * fire and would also never stop — leaving a pending callback that keeps the test process alive.
 * Scheduling them as timers makes them observable and cancellable.
 */
if (typeof globalThis.requestAnimationFrame !== 'function') {
  globalThis.requestAnimationFrame = (callback: FrameRequestCallback) =>
    setTimeout(() => callback(performance.now()), 16) as unknown as number;
  globalThis.cancelAnimationFrame = (handle: number) =>
    clearTimeout(handle as unknown as NodeJS.Timeout);
}
