import { useEffect, useRef } from 'react';

type Draw = (context: CanvasRenderingContext2D, width: number, height: number) => void;

/** Canvases that are far from the screen, and how to draw them once they come near. */
const away = new WeakMap<Element, (() => void) | null>();

let nearness: IntersectionObserver | null = null;

/** One for all of them. A chart that is scrolled to is drawn before it is seen. */
const watcher = (): IntersectionObserver =>
  (nearness ??= new IntersectionObserver(
    (entries) => {
      for (const { target, isIntersecting } of entries) {
        const draw = away.get(target);
        if (!isIntersecting) {
          away.set(target, draw ?? null);
        } else {
          away.delete(target);
          draw?.();
        }
      }
    },
    // The page scrolls on a phone, and what is in it elsewhere.
    { rootMargin: '200px', scrollMargin: '200px' },
  ));

function paint(element: HTMLCanvasElement, draw: Draw): void {
  if (away.has(element)) {
    away.set(element, () => paint(element, draw));
    return;
  }

  const { clientWidth: width, clientHeight: height } = element;
  const context = element.getContext('2d');
  if (context === null || width === 0) {
    return;
  }

  // Not everywhere yet, and then a zoomed chart is only less sharp.
  const zoom = (element as { currentCSSZoom?: number }).currentCSSZoom ?? 1;
  const scale = window.devicePixelRatio * zoom;
  const [across, down] = [Math.round(width * scale), Math.round(height * scale)];
  if (element.width === across && element.height === down) {
    context.reset();
  } else {
    element.width = across;
    element.height = down;
  }
  context.scale(scale, scale);
  draw(context, width, height);
}

/**
 * Draws a canvas again whenever `draw` or its size changes, and only while it can be seen. Keep `draw` the same
 * between renders.
 */
export function useCanvas(draw: Draw) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const latest = useRef(draw);

  useEffect(() => {
    latest.current = draw;
    paint(canvas.current!, draw);
  }, [draw]);

  useEffect(() => {
    const element = canvas.current!;
    const again = () => paint(element, latest.current);
    const observer = new ResizeObserver(again);
    observer.observe(element);
    watcher().observe(element);
    const forget = onOtherLook(again);
    // The labels are drawn, so they cannot change font by themselves.
    void document.fonts?.ready.then(again);

    return () => {
      observer.disconnect();
      watcher().unobserve(element);
      away.delete(element);
      forget();
    };
  }, []);

  return canvas;
}

/** Tells of a screen with other pixels, of somebody zooming in, and of a contrast theme. */
function onOtherLook(tell: () => void): () => void {
  const end = new AbortController();
  const listen = () => {
    matchMedia(`(resolution: ${window.devicePixelRatio}dppx)`).addEventListener(
      'change',
      () => {
        tell();
        listen();
      },
      { once: true, signal: end.signal },
    );
  };
  listen();
  matchMedia('(forced-colors: active)').addEventListener('change', tell, { signal: end.signal });

  return () => end.abort();
}

/** Draws a canvas again in every frame for which there is a new version. Keep both the same between renders. */
export function useMovingCanvas(draw: Draw, version: () => number) {
  const canvas = useCanvas(draw);

  useEffect(() => {
    let seen = version();
    const next = () => {
      const now = version();
      if (now !== seen) {
        seen = now;
        paint(canvas.current!, draw);
      }
      frame = requestAnimationFrame(next);
    };
    let frame = requestAnimationFrame(next);

    return () => cancelAnimationFrame(frame);
  }, [canvas, draw, version]);

  return canvas;
}

/** Reads the stylesheet's colours where the canvas is. */
export const colours = (canvas: HTMLCanvasElement) => {
  const style = getComputedStyle(canvas);
  return (name: string) => style.getPropertyValue(name).trim();
};

/** The font of the page, in the size that the stylesheet gives the canvas. */
export function canvasFont(canvas: HTMLCanvasElement): string {
  const { fontSize, fontFamily } = getComputedStyle(canvas);
  return `${fontSize} ${fontFamily}`;
}

/** Where to centre a text, so that all of it is on the canvas. */
export function keepInside(
  g: CanvasRenderingContext2D,
  words: string,
  x: number,
  width: number,
): number {
  const half = g.measureText(words).width / 2;
  return Math.max(half, Math.min(width - half, x));
}
