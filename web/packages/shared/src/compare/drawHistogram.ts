import type { Bins } from './histogram';
import { ticks } from './scale';
import { canvasFont } from './useCanvas';

export interface HistogramDrawing {
  readonly bins: Bins;
  /** The percentage in each bin. Null when there is nothing to show. */
  readonly lap: Float64Array | null;
  readonly reference: Float64Array | null;
  /** The highest percentage on the scale. */
  readonly highest: number;
  /** Values with a line through them. */
  readonly limits?: readonly number[];
}

const VALUES_HEIGHT = 16;
const TOP = 6;
const LABEL_WIDTH = 46;
const LABEL_HEIGHT = 34;

/** How often each value comes: the lap filled, and the reference as a dashed line over it. */
export function drawHistogram(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  { bins, lap, reference, highest, limits = [] }: HistogramDrawing,
): void {
  const bottom = height - VALUES_HEIGHT;
  const end = bins.from + bins.width * bins.count;
  const x = (value: number) => ((value - bins.from) / (end - bins.from)) * width;
  const y = (share: number) => bottom - (share / highest) * (bottom - TOP);
  const straight = (fromX: number, fromY: number, toX: number, toY: number) => {
    g.beginPath();
    g.moveTo(fromX, fromY);
    g.lineTo(toX, toY);
    g.stroke();
  };
  const levels = ticks(0, highest, highest / Math.max(1.2, bottom / LABEL_HEIGHT)).filter(
    (level) => level > 0,
  );

  g.strokeStyle = colour('--grid');
  for (const level of levels) {
    const at = Math.round(y(level)) + 0.5;
    straight(0, at, width, at);
  }

  /** Along the top of the bins, from the ground and back to it. */
  const outline = (shares: Float64Array) => {
    const path = new Path2D();
    path.moveTo(0, bottom);
    shares.forEach((share, i) => {
      path.lineTo((i / bins.count) * width, y(share));
      path.lineTo(((i + 1) / bins.count) * width, y(share));
    });
    path.lineTo(width, bottom);
    return path;
  };

  const line = lap && outline(lap);
  if (line !== null) {
    g.fillStyle = colour('--rule');
    g.fill(line);
  }

  g.lineWidth = 1;
  g.strokeStyle = colour('--ink');
  for (const limit of limits) {
    const at = Math.round(x(limit)) + 0.5;
    straight(at, 0, at, bottom);
  }

  if (reference !== null) {
    const path = outline(reference);
    // Dark behind it, so that it can also be seen where the lap is filled.
    g.strokeStyle = colour('--ground');
    g.lineWidth = 3;
    g.stroke(path);
    g.strokeStyle = colour('--reference');
    g.lineWidth = 1.5;
    g.setLineDash([5, 3]);
    g.stroke(path);
    g.setLineDash([]);
  }

  // Over the reference, which is only to be seen where it is different.
  if (line !== null) {
    g.strokeStyle = colour('--ink');
    g.lineWidth = 1.5;
    g.stroke(line);
  }

  g.font = canvasFont(g.canvas);
  g.textBaseline = 'middle';
  g.fillStyle = colour('--muted');
  g.strokeStyle = colour('--ground');
  g.lineWidth = 3;
  const text = (words: string, left: number, top: number) => {
    g.strokeText(words, left, top);
    g.fillText(words, left, top);
  };
  for (const level of levels) {
    text(`${level} %`, 3, Math.max(7, y(level) + 8));
  }

  g.textAlign = 'center';
  for (const value of ticks(bins.from, end, ((end - bins.from) / width) * LABEL_WIDTH)) {
    const words = String(value).replace('-', '\u2212');
    const half = g.measureText(words).width / 2;
    if (x(value) >= half && x(value) <= width - half) {
      text(words, x(value), height - 6);
    }
  }
  g.textAlign = 'left';
}
