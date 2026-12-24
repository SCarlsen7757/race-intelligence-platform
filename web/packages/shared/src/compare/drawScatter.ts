import type { Line, Points } from './relation';
import { scaleTicks } from './scale';
import { canvasFont, keepInside } from './useCanvas';

export interface ScatterDrawing {
  readonly points: Points;
  readonly lap: Line;
  readonly reference: Line | null;
  readonly x: readonly [number, number];
  readonly y: readonly [number, number];
  /** One unit is as long in both directions. */
  readonly even: boolean;
}

const VALUES_HEIGHT = 16;
const LABEL_WIDTH = 46;
const LABEL_HEIGHT = 34;
const DOT = 2;
/** How long a place without any beside it is drawn. */
const ALONE = 13;

/** Every sample of the lap as a dot, with a line for the lap and a dashed one for the reference. */
export function drawScatter(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  { points, lap, reference, even, ...ends }: ScatterDrawing,
): void {
  const bottom = height - VALUES_HEIGHT;
  if (bottom <= 0) {
    return;
  }

  const [across, up] = even ? evenly(ends.x, ends.y, width / bottom) : [ends.x, ends.y];
  const x = (value: number) => ((value - across[0]) / (across[1] - across[0])) * width;
  const y = (value: number) => bottom - ((value - up[0]) / (up[1] - up[0])) * bottom;
  const straight = (fromX: number, fromY: number, toX: number, toY: number) => {
    g.beginPath();
    g.moveTo(fromX, fromY);
    g.lineTo(toX, toY);
    g.stroke();
  };
  const columns = scaleTicks(...across, ((across[1] - across[0]) / width) * LABEL_WIDTH);
  const levels = scaleTicks(...up, ((up[1] - up[0]) / bottom) * LABEL_HEIGHT);

  for (const value of columns) {
    g.strokeStyle = colour(value === 0 ? '--rule' : '--grid');
    const at = Math.round(x(value)) + 0.5;
    straight(at, 0, at, bottom);
  }
  for (const value of levels) {
    g.strokeStyle = colour(value === 0 ? '--rule' : '--grid');
    const at = Math.round(y(value)) + 0.5;
    straight(0, at, width, at);
  }

  g.fillStyle = colour('--muted');
  g.globalAlpha = 0.45;
  // What is outside the scale is on its edge, and not left out.
  const within = (at: number, size: number) => Math.min(size - DOT, Math.max(0, at - DOT / 2));
  points.x.forEach((value, i) => {
    g.fillRect(within(x(value), width), within(y(points.y[i]!), bottom), DOT, DOT);
  });
  g.globalAlpha = 1;

  const stroke = (line: Line, name: string, thickness: number, dash: number[] = []) => {
    g.strokeStyle = colour(name);
    g.lineWidth = thickness;
    g.setLineDash(dash);
    g.beginPath();
    const isKnown = (i: number) => line[i] !== undefined && !Number.isNaN(line[i][0]);
    line.forEach(([alongX, alongY], i) => {
      const [left, top] = [x(alongX), y(alongY)];
      if (!isKnown(i)) {
        return;
      }
      if (isKnown(i - 1)) {
        g.lineTo(left, top);
      } else if (isKnown(i + 1)) {
        g.moveTo(left, top);
      } else {
        // Alone it would be a line without any length.
        g.moveTo(left - ALONE / 2, top);
        g.lineTo(left + ALONE / 2, top);
      }
    });
    g.stroke();
    g.setLineDash([]);
  };
  g.save();
  g.beginPath();
  g.rect(0, 0, width, bottom);
  g.clip();
  g.lineJoin = 'round';
  // Dark behind both, so that they can be seen among the dots.
  stroke(lap, '--ground', 6);
  if (reference !== null) {
    stroke(reference, '--ground', 6);
    stroke(reference, '--reference', 2, [5, 3]);
  }
  stroke(lap, '--ink', 2);
  g.restore();

  g.font = canvasFont(g.canvas);
  g.textBaseline = 'middle';
  g.fillStyle = colour('--muted');
  g.strokeStyle = colour('--ground');
  g.lineWidth = 3;
  const text = (value: number, left: number, top: number) => {
    const words = String(value).replace('-', '\u2212');
    g.strokeText(words, left, top);
    g.fillText(words, left, top);
  };
  // Below their lines. Where only one has room for that, the lowest is above its line.
  const hasRoom = (value: number) => y(value) + 14 < bottom;
  const isFull = levels.filter(hasRoom).length > 1;
  for (const value of levels) {
    if (hasRoom(value)) {
      text(value, 3, y(value) + 8);
    } else if (!isFull) {
      text(value, 3, y(value) - 8);
    }
  }
  g.textAlign = 'center';
  for (const value of columns) {
    text(value, keepInside(g, String(value), x(value), width), height - 6);
  }
  g.textAlign = 'left';
}

/** Makes one of the axes longer, so that a circle is round. */
function evenly(
  x: readonly [number, number],
  y: readonly [number, number],
  shape: number,
): readonly [readonly [number, number], readonly [number, number]] {
  const [spanX, spanY] = [x[1] - x[0], y[1] - y[0]];
  const longer = ([from, to]: readonly [number, number], span: number) => {
    const more = (span - (to - from)) / 2;
    return [from - more, to + more] as const;
  };

  return spanX / spanY < shape ? [longer(x, spanY * shape), y] : [x, longer(y, spanX / shape)];
}
