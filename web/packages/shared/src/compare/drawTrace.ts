import { formatSigned } from '../format/format';
import type { Part } from './comparison';
import { extent, scaleTicks } from './scale';
import { canvasFont } from './useCanvas';

export interface TraceDrawing {
  readonly values: ArrayLike<number>;
  readonly reference: ArrayLike<number> | null;
  readonly view: Part;
  /** Where each value is, in the unit of `view`. Without it that is its number in the list. */
  readonly places?: ArrayLike<number>;
  /** Lines from top to bottom, at these places. */
  readonly marks?: readonly number[];
  readonly range: readonly [number, number];
  readonly colour: string;
  readonly step?: boolean;
  readonly fill?: boolean;
  /** Time lost: filled on both sides of zero, with signs on the axis. */
  readonly signed?: boolean;
  readonly aid?: ArrayLike<number> | undefined;
  readonly referenceAid?: ArrayLike<number> | undefined;
}

const PADDING = 4;
const LABEL_HEIGHT = 24;
const AID_ROOM = 9;

/** The scale of a time lost row: only what is in view, but never so little that noise looks large. */
export function deltaRange(delta: ArrayLike<number>, [from, to]: Part): readonly [number, number] {
  const found = extent([delta], from, to) ?? [0, 0];
  const low = Math.min(0, found[0]);
  const high = Math.max(0, found[1]);
  const room = Math.max(0.15, high - low) * 0.12;

  return [low - room, high + room];
}

/** Draws one row: grid, reference, lap and the numbers on its scale. */
export function drawTrace(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  trace: TraceDrawing,
): void {
  const { values, reference, view, range, places } = trace;
  const [low, high] = range;
  const [left, right] = view;
  const [from, to] = places === undefined ? view : [0, places.length - 1];
  const hasAid = trace.aid !== undefined || trace.referenceAid !== undefined;
  const top = PADDING + (hasAid ? AID_ROOM : 0);
  const across = (place: number) => ((place - left) / (right - left)) * width;
  const x = (i: number) => across(places === undefined ? i : places[i]!);
  const y = (value: number) => top + (1 - (value - low) / (high - low)) * (height - PADDING - top);
  const labels = scaleTicks(low, high, (high - low) / Math.max(1.5, height / LABEL_HEIGHT - 0.5));

  /** The line, in pieces where values are missing. */
  const path = (series: ArrayLike<number>, base?: number): Path2D => {
    const line = new Path2D();
    let start = -1;
    const close = (end: number) => {
      if (base !== undefined && start >= 0) {
        line.lineTo(x(end), y(base));
        line.lineTo(x(start), y(base));
        line.closePath();
      }
      start = -1;
    };

    for (let i = from; i <= to; i++) {
      const value = series[i]!;
      if (Number.isNaN(value)) {
        close(i - 1);
      } else if (start < 0) {
        line.moveTo(x(i), y(value));
        start = i;
      } else {
        if (trace.step === true) {
          line.lineTo(x(i), y(series[i - 1]!));
        }
        line.lineTo(x(i), y(value));
      }
    }
    close(to);

    return line;
  };

  g.lineJoin = 'round';
  g.strokeStyle = colour('--grid');
  for (const label of labels) {
    const line = Math.round(y(label)) + 0.5;
    g.beginPath();
    g.moveTo(0, line);
    g.lineTo(width, line);
    g.stroke();
  }
  for (const mark of trace.marks ?? []) {
    const line = Math.round(across(mark)) + 0.5;
    g.beginPath();
    g.moveTo(line, 0);
    g.lineTo(line, height);
    g.stroke();
  }

  if (trace.signed === true) {
    g.globalAlpha = 0.28;
    for (const [name, side] of [
      ['--lost', 1],
      ['--won', -1],
    ] as const) {
      g.fillStyle = colour(name);
      g.fill(
        path(
          Array.from(values, (value) => side * Math.max(0, side * value)),
          0,
        ),
      );
    }
    g.globalAlpha = 1;
  } else if (trace.fill === true) {
    g.globalAlpha = 0.18;
    g.fillStyle = colour(trace.colour);
    g.fill(path(values, 0));
    g.globalAlpha = 1;
  }

  if (reference !== null) {
    g.setLineDash([5, 3]);
    g.strokeStyle = colour('--reference');
    g.lineWidth = 1.4;
    g.stroke(path(reference));
    g.setLineDash([]);
  }

  g.strokeStyle = colour(trace.colour);
  g.lineWidth = 1.8;
  g.stroke(path(values));

  // The lap above, the reference below it and thinner.
  for (const [aid, name, at, thickness] of [
    [trace.aid, trace.colour, 0, 4],
    [trace.referenceAid, '--reference', 6, 2],
  ] as const) {
    g.fillStyle = colour(name);
    for (let i = from; aid !== undefined && i < to; i++) {
      if (aid[i]! > 0) {
        g.fillRect(x(i), at, x(i + 1) - x(i) + 0.5, thickness);
      }
    }
  }

  g.font = canvasFont(g.canvas);
  g.textBaseline = 'middle';
  g.fillStyle = colour('--muted');
  g.strokeStyle = colour('--ground');
  g.lineWidth = 3;
  const decimals = Math.max(
    0,
    ...labels.map((label) => (String(label).split('.')[1] ?? '').length),
  );
  for (const label of labels) {
    const at = Math.min(height - 7, Math.max(7, y(label) - 7));
    const text =
      trace.signed === true && label !== 0
        ? formatSigned(label, decimals)
        : String(label).replace('-', '\u2212');
    g.strokeText(text, 3, at);
    g.fillText(text, 3, at);
  }
}

const BINS = 66;
/** Lost or won in one bin, this many seconds have the full colour. */
const FULL_COLOUR_SECONDS = 0.06;
/** Below this share of the full colour a bin stays empty, so that the eye only goes to what matters. */
const FAINTEST = 0.12;

/** How strongly to show what was lost in each part of the lap, up to 1. Below zero it was won. */
export function lossStrengths(delta: Float64Array): readonly number[] {
  const end = delta.length - 1;
  return Array.from({ length: BINS }, (_, bin) => {
    const seconds =
      delta[Math.round(((bin + 1) / BINS) * end)]! - delta[Math.round((bin / BINS) * end)]!;
    const strength = Math.min(1, Math.abs(seconds) / FULL_COLOUR_SECONDS);

    return strength >= FAINTEST ? Math.sign(seconds) * strength : 0;
  });
}

/** A whole lap in one line: where time was lost, and at half the height where it was won. */
export function drawStrip(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  delta: Float64Array,
): void {
  lossStrengths(delta).forEach((strength, bin) => {
    if (strength !== 0) {
      g.fillStyle = colour(strength > 0 ? '--lost' : '--won');
      g.globalAlpha = Math.abs(strength);
      const top = strength > 0 ? 0 : height / 2;
      g.fillRect((bin / BINS) * width, top, width / BINS + 0.5, height - top);
    }
  });
}
