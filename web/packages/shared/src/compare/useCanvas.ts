import { useEffect, useRef } from 'react';

type Draw = (context: CanvasRenderingContext2D, width: number, height: number) => void;

function paint(element: HTMLCanvasElement, draw: Draw): void {
  const { clientWidth: width, clientHeight: height } = element;
  const context = element.getContext('2d');
  if (context === null || width === 0) {
    return;
  }

  // Not everywhere yet, and then a zoomed chart is only less sharp.
  const zoom = (element as { currentCSSZoom?: number }).currentCSSZoom ?? 1;
  const scale = window.devicePixelRatio * zoom;
  element.width = Math.round(width * scale);
  element.height = Math.round(height * scale);
  context.scale(scale, scale);
  draw(context, width, height);
}

/** Draws a canvas again whenever `draw` or its size changes. Keep `draw` the same between renders. */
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
    // The labels are drawn, so they cannot change font by themselves.
    void document.fonts?.ready.then(again);

    return () => observer.disconnect();
  }, []);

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
