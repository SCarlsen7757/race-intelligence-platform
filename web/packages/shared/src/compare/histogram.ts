import { longestRun } from '../lap/lapCurve';
import type { Part } from './comparison';
import type { LapReading, TraceRow } from './simLaps';
import { roundStep } from './scale';

/** Bins next to each other, all equally wide. */
export interface Bins {
  readonly from: number;
  readonly width: number;
  readonly count: number;
}

const BINS = 60;
/** This share of the values at each end is left out of the axis. One kerb would take most of the room. */
const RARE = 0.0025;
/** As a share of a bin. */
const ROUNDING = 1e-6;

const isKnown = (value: number) => !Number.isNaN(value);

/**
 * Whether a sample is in a part, given as shares of the lap. Null is the whole lap.
 *
 * The lap counter can change a few samples before or after the car is on the line. Those that belong
 * to the lap beside this one are left out, or they would be at the wrong end of it.
 */
export function insideOf(
  { fraction }: Pick<LapReading, 'fraction'>,
  part: Part | null,
): (at: number) => boolean {
  const run = longestRun(fraction);
  if (run === null) {
    return () => part === null;
  }

  const [first, last] = run;
  return (at) =>
    at >= first &&
    at <= last &&
    (part === null || (fraction[at]! >= part[0] && fraction[at]! < part[1]));
}

/** One series of a lap, whether it is drawn as a line or in steps. */
export const seriesOf = (
  reading: Pick<LapReading, 'lines' | 'steps'>,
  key: string,
): ArrayLike<number> => reading.lines[key] ?? reading.steps[key] ?? [];

/** The known values, in order. */
export const inOrder = (values: ArrayLike<number>): Float64Array =>
  Float64Array.from(values).filter(isKnown).sort();

export function middleOf(sorted: Float64Array): number {
  const half = sorted.length >> 1;
  return sorted.length % 2 === 1 ? sorted[half]! : (sorted[half - 1]! + sorted[half]!) / 2;
}

/**
 * The lowest and the highest of all of these together, without this share of the values at each end.
 * Each has to be in order and to have a value.
 */
export const commonEnds = (
  series: readonly Float64Array[],
  rare: number,
): readonly [low: number, high: number] => [
  Math.min(...series.map((sorted) => sorted[Math.floor(sorted.length * rare)]!)),
  Math.max(...series.map((sorted) => sorted[Math.ceil(sorted.length * (1 - rare)) - 1]!)),
];

/** Bins for all of these together, so that they can be compared. Null when there are no values. */
export function binsFor(
  { range, step = false, decimals = 0 }: Pick<TraceRow, 'range' | 'step' | 'decimals'>,
  series: readonly Float64Array[],
): Bins | null {
  const known = series.filter(({ length }) => length > 0);
  if (known.length === 0) {
    return null;
  }

  if (typeof range === 'object') {
    return across(range[0], range[1], decimals);
  }

  const [low, high] = commonEnds(known, RARE);
  if (step) {
    return { from: low - 0.5, width: 1, count: high - low + 1 };
  }

  const furthest = Math.max(Math.abs(low), Math.abs(high));
  return range === 'centred' ? across(-furthest, furthest, decimals) : across(low, high, decimals);
}

/** Bins with round numbers between them. They are never finer than what is worth telling apart. */
function across(low: number, high: number, decimals: number): Bins {
  const width = roundStep(Math.max((high - low) / BINS, 10 ** -decimals / 5));
  const from = Math.floor(low / width + ROUNDING);
  const to = Math.max(from + 1, Math.ceil(high / width - ROUNDING));

  return { from: from * width, width, count: to - from };
}

/** How many percent of the values are in each bin. When these are only some of them, `all` is how many there are. */
export function sharesOf(
  sorted: Float64Array,
  { from, width, count }: Bins,
  all = sorted.length,
): Float64Array {
  const shares = new Float64Array(count);
  for (const value of sorted) {
    const at = (value - from) / width;
    // A value on the edge of a bin can be rounded to either side of it, also at the ends.
    if (at > -ROUNDING && at < count + ROUNDING) {
      const bin = Math.min(count - 1, Math.max(0, Math.floor(at + ROUNDING)));
      shares[bin]! += 100 / all;
    }
  }

  return shares;
}

/** How many percent of the values are below the first limit, between each two, and above the last. */
export function sharesBetween(sorted: Float64Array, limits: readonly number[]): readonly number[] {
  const below = limits.map((limit) => {
    const at = sorted.findIndex((value) => value >= limit);
    return at < 0 ? sorted.length : at;
  });

  return [...below, sorted.length].map(
    (end, i) => ((end - (below[i - 1] ?? 0)) / sorted.length) * 100,
  );
}
