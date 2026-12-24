import { useCallback } from 'react';
import { colours, useCanvas } from '../compare/useCanvas';
import { drawTrend, type TrendDrawing } from './drawTrend';

/** A value over the laps. Keep the drawing the same until there is something new in it. */
export function TrendCanvas({ drawing }: { drawing: TrendDrawing }) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawTrend(g, width, height, colours(g.canvas), drawing),
      [drawing],
    ),
  );

  return <canvas ref={canvas} className="trend" aria-hidden="true" />;
}
