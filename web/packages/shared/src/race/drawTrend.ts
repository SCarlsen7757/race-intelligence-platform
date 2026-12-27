import { ticks } from '../compare/scale';
import { canvasFont } from '../compare/useCanvas';

export interface TrendLine {
  /** Where each value is, in laps. */
  readonly laps: ArrayLike<number>;
  /** NaN leaves a hole. */
  readonly values: ArrayLike<number>;
  /** How many there are, when the lists are longer. */
  readonly count?: number;
}

/** A value over the laps. */
export interface TrendDrawing {
  readonly line: TrendLine;
  /** Single values, behind the line. */
  readonly dots?: TrendLine;
  /** Drawn as an area behind the line, from the first to the second. */
  readonly spread?: readonly [TrendLine, TrendLine];
  readonly view: readonly [from: number, to: number];
  readonly range: readonly [low: number, high: number];
  /** Where the value should be. */
  readonly band?: readonly [low: number, high: number] | null;
  /** The laps on which there was a stop. */
  readonly stops?: readonly number[];
  /** The lap that the numbers are about. */
  readonly chosen?: number;
  /** Where it goes if nothing changes. */
  readonly expected?: { readonly lap: number; readonly value: number } | null;
  /** How a level is written on the scale. */
  readonly label?: (value: number) => string;
  /** Whether the laps are written below it. */
  readonly named?: boolean;
}

const PADDING = 4;
const LAPS_HEIGHT = 16;
const DOT = 4;
const MARK_HEIGHT = 3;
const LABEL_HEIGHT = 30;
/** Any lower, and there is only room for the line itself. */
const SCALE_FROM = 48;

export function drawTrend(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  {
    line,
    dots,
    spread,
    view,
    range,
    band,
    stops,
    chosen,
    expected,
    label = String,
    named = false,
  }: TrendDrawing,
): void {
  const [from, to] = view;
  const [low, high] = range;
  const bottom = height - (named ? LAPS_HEIGHT : 0);
  const x = (lap: number) => ((lap - from) / (to - from)) * width;
  const y = (value: number) =>
    PADDING + (1 - (value - low) / (high - low)) * (bottom - 2 * PADDING);
  const length = ({ values, count }: TrendLine) => count ?? values.length;

  if (band != null) {
    g.fillStyle = colour('--surface');
    const [top, end] = [y(Math.min(high, band[1])), y(Math.max(low, band[0]))];
    g.fillRect(0, top, width, Math.max(0, end - top));
    // The fill alone is hardly there, and not at all in a contrast theme.
    g.fillStyle = colour('--grid');
    g.fillRect(0, top, width, 1);
    g.fillRect(0, end - 1, width, 1);
  }

  g.strokeStyle = colour('--grid');
  const levels =
    bottom < SCALE_FROM
      ? []
      : ticks(low, high, (high - low) / Math.max(1.2, bottom / LABEL_HEIGHT));
  for (const level of levels) {
    const at = Math.round(y(level)) + 0.5;
    g.beginPath();
    g.moveTo(0, at);
    g.lineTo(width, at);
    g.stroke();
  }

  g.strokeStyle = colour('--ink');
  for (const stop of stops ?? []) {
    const at = Math.round(x(stop)) + 0.5;
    g.beginPath();
    g.moveTo(at, 0);
    g.lineTo(at, bottom);
    g.stroke();
  }

  if (spread !== undefined) {
    const [one, other] = spread;
    g.fillStyle = colour('--rule');
    // Between each two samples by itself, so that a hole in either of them is one here too.
    for (let i = 1; i < length(one); i++) {
      const corners = [one.values[i - 1]!, one.values[i]!, other.values[i]!, other.values[i - 1]!];
      if (corners.some(Number.isNaN)) {
        continue;
      }

      const [left, right] = [x(one.laps[i - 1]!), x(one.laps[i]!) + 0.5];
      g.beginPath();
      g.moveTo(left, y(corners[0]!));
      g.lineTo(right, y(corners[1]!));
      g.lineTo(right, y(corners[2]!));
      g.lineTo(left, y(corners[3]!));
      g.fill();
    }
  }

  if (dots !== undefined) {
    g.fillStyle = colour('--muted');
    for (let i = 0; i < length(dots); i++) {
      if (!Number.isNaN(dots.values[i]!)) {
        g.fillRect(x(dots.laps[i]!) - DOT / 2, y(dots.values[i]!) - DOT / 2, DOT, DOT);
      }
    }
  }

  g.strokeStyle = colour('--ink');
  g.lineWidth = 1.8;
  g.lineJoin = 'round';
  g.beginPath();
  let last = -1;
  for (let i = 0; i < length(line); i++) {
    const value = line.values[i]!;
    if (Number.isNaN(value)) {
      last = -1;
    } else if (last < 0) {
      g.moveTo(x(line.laps[i]!), y(value));
      last = i;
    } else {
      g.lineTo(x(line.laps[i]!), y(value));
      last = i;
    }
  }
  g.stroke();

  if (expected != null && last >= 0) {
    g.setLineDash([5, 3]);
    g.beginPath();
    g.moveTo(x(line.laps[last]!), y(line.values[last]!));
    g.lineTo(x(expected.lap), y(expected.value));
    g.stroke();
    g.setLineDash([]);
  }

  if (chosen !== undefined) {
    g.fillStyle = colour('--ink');
    const [left, right] = [Math.max(0, x(chosen)), Math.min(width, x(chosen + 1))];
    g.fillRect(left, bottom - MARK_HEIGHT, Math.max(MARK_HEIGHT, right - left), MARK_HEIGHT);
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
    text(label(level), 3, Math.min(bottom - 7, Math.max(7, y(level) - 7)));
  }

  if (named) {
    g.textAlign = 'center';
    for (const lap of ticks(from, to, Math.max(1, ((to - from) / width) * 40))) {
      if (x(lap) > 34 && x(lap) < width - 8) {
        text(String(lap), x(lap), height - 6);
      }
    }
    g.textAlign = 'left';
    text('Lap', 3, height - 6);
  }
}
