import { useCallback, type MouseEvent } from 'react';
import { colours, useCanvas } from '../compare/useCanvas';
import { drawTrend, type TrendDrawing } from './drawTrend';

/**
 * A value over the laps. Keep the drawing the same until there is something new in it.
 *
 * `onLap` is told which lap is clicked on. There has to be another way to choose one too, for those
 * without a mouse.
 */
export function TrendCanvas({
  drawing,
  onLap,
}: {
  drawing: TrendDrawing;
  onLap?: ((lap: number) => void) | undefined;
}) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawTrend(g, width, height, colours(g.canvas), drawing),
      [drawing],
    ),
  );
  const choose = ({ clientX, currentTarget }: MouseEvent) => {
    const { left, width } = currentTarget.getBoundingClientRect();
    const [from, to] = drawing.view;
    onLap?.(Math.floor(from + ((clientX - left) / width) * (to - from)));
  };

  return (
    <canvas
      ref={canvas}
      className="trend"
      aria-hidden="true"
      data-choose={onLap !== undefined}
      onClick={onLap && choose}
    />
  );
}
