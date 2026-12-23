import { useEffect, useRef } from 'react';

/** Draws a canvas again whenever `draw` or its size changes. Keep `draw` the same between renders. */
export function useCanvas(
  draw: (context: CanvasRenderingContext2D, width: number, height: number) => void,
) {
  const canvas = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    const element = canvas.current!;
    const paint = () => {
      const { clientWidth: width, clientHeight: height } = element;
      const context = element.getContext('2d');
      if (context === null || width === 0) {
        return;
      }

      const scale = window.devicePixelRatio;
      element.width = Math.round(width * scale);
      element.height = Math.round(height * scale);
      context.scale(scale, scale);
      draw(context, width, height);
    };

    // Also reports the size it starts with.
    const observer = new ResizeObserver(paint);
    observer.observe(element);
    // The labels are measured and drawn, so they cannot change font by themselves.
    void document.fonts?.ready.then(paint);

    return () => observer.disconnect();
  }, [draw]);

  return canvas;
}

/** Reads the stylesheet's colours where the canvas is. */
export const colours = (canvas: HTMLCanvasElement) => {
  const style = getComputedStyle(canvas);
  return (name: string) => style.getPropertyValue(name).trim();
};
