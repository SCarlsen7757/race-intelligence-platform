import { ticks } from '../compare/scale';
import { canvasFont } from '../compare/useCanvas';

export interface LapLine {
  readonly name: string;
  /** The chosen driver, drawn on top of the others and stronger. */
  readonly chosen: boolean;
  /** Stands out from a crowd, but less than the chosen one. */
  readonly near?: boolean;
  readonly points: readonly { readonly lap: number; readonly value: number }[];
  /** The laps with a stop. */
  readonly stops: readonly number[];
  /** Out of the race. Its line ends, and so it has no name at the end of the chart. */
  readonly out: boolean;
}

export interface LapLines {
  readonly lines: readonly LapLine[];
  readonly laps: readonly [from: number, to: number];
  /** The top of the chart first, whichever of them is the higher. */
  readonly range: readonly [top: number, bottom: number];
  readonly levels: readonly number[];
  readonly label: (value: number) => string;
  /** The same for somebody who cannot see where in the chart it is. */
  readonly words?: (value: number) => string;
  /** So many that they stay in the background. */
  readonly crowd?: boolean;
}

const NAMES_WIDTH = 48;
const LAPS_HEIGHT = 18;
const PADDING = 9;
const NAME_HEIGHT = 14;
const MARK = 6;

/** One line for each car, lap by lap, with its name where it ends. */
export function drawLapLines(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  { lines, laps, range, levels, label, crowd = false }: LapLines,
): void {
  const [from, to] = laps;
  const [top, bottom] = range;
  const right = width - NAMES_WIDTH;
  const floor = height - LAPS_HEIGHT;
  const x = (lap: number) => ((lap - from) / Math.max(1, to - from)) * (right - 4);
  const y = (value: number) => PADDING + ((value - top) / (bottom - top)) * (floor - 2 * PADDING);
  // What matters the most last, so that it is on top.
  const weight = ({ chosen, near = false }: LapLine) => (chosen ? 2 : near ? 1 : 0);
  const ordered = [...lines].sort((a, b) => weight(a) - weight(b));

  g.save();
  g.beginPath();
  g.rect(0, 0, right, floor);
  g.clip();
  g.strokeStyle = colour('--grid');
  for (const level of levels) {
    const at = Math.round(y(level)) + 0.5;
    g.beginPath();
    g.moveTo(0, at);
    g.lineTo(right, at);
    g.stroke();
  }

  g.lineJoin = 'round';
  for (const { points, stops, chosen, near = false } of ordered) {
    const ink = colour(chosen ? '--ink' : crowd && !near ? '--rule' : '--reference');
    g.strokeStyle = ink;
    g.fillStyle = ink;
    g.lineWidth = chosen ? 2.4 : 1.4;
    g.beginPath();
    points.forEach(({ lap, value }, i) => {
      if (points[i - 1]?.lap === lap - 1) {
        g.lineTo(x(lap), y(value));
      } else {
        g.moveTo(x(lap), y(value));
      }
    });
    g.stroke();

    for (const [i, { lap, value }] of points.entries()) {
      const joined = points[i - 1]?.lap === lap - 1 || points[i + 1]?.lap === lap + 1;
      const alone = !joined || (chosen && !crowd);
      if (alone || stops.includes(lap)) {
        const size = stops.includes(lap) ? MARK + 1 : 4;
        g.fillRect(x(lap) - size / 2, y(value) - size / 2, size, size);
      }
    }
  }
  g.restore();

  g.font = canvasFont(g.canvas);
  g.textBaseline = 'middle';
  g.fillStyle = colour('--muted');
  g.strokeStyle = colour('--ground');
  g.lineWidth = 3;
  const text = (words: string, left: number, at: number) => {
    g.strokeText(words, left, at);
    g.fillText(words, left, at);
  };
  for (const level of levels) {
    text(label(level), 3, y(level));
  }
  for (const lap of ticks(from, to, Math.max(1, ((to - from) / right) * 40))) {
    if (x(lap) > 34) {
      text(String(lap), Math.min(x(lap) - 4, right - 14), height - 7);
    }
  }
  text('Lap', 3, height - 7);

  // The chosen one gets its place first, and then those that there is room for.
  const taken: number[] = [];
  for (const { name, chosen, out, points } of ordered.toReversed()) {
    const last = points.at(-1);
    if (last === undefined || (out && !chosen)) {
      continue;
    }

    const at = y(Math.min(Math.max(last.value, Math.min(top, bottom)), Math.max(top, bottom)));
    if (taken.every((other) => Math.abs(other - at) >= NAME_HEIGHT)) {
      taken.push(at);
      g.fillStyle = colour(chosen ? '--ink' : '--muted');
      g.fillText(name, right + 6, at);
    }
  }
}
