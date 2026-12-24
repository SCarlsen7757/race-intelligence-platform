/**
 * What a lap is made of, one entry per sample, in the order the samples were taken.
 *
 * Include a few samples from the laps before and after. The lap counter and the wrap of the fraction
 * seldom change in the same sample, and both sides of the line are needed to place the crossing.
 */
export interface LapSamples {
  /** Seconds on the simulator's clock, at the moment the car was at `fraction`. */
  readonly time: ArrayLike<number>;
  /** How far round the lap, 0 to 1. */
  readonly fraction: ArrayLike<number | null>;
}

/** When the car reached each point of one lap. */
export interface LapCurve {
  /** Strictly increasing. */
  readonly fraction: Float64Array;
  /** Seconds since the start line, for the same points. */
  readonly elapsed: Float64Array;
  /** Where each point is in the samples it came from, so a channel can be read at the same place. */
  readonly sample: Int32Array;
  /** Whether the moment on the start line is known, so that `elapsed` counts from there. */
  readonly started: boolean;
  /** Line to line, or null when either crossing is unknown. */
  readonly duration: number | null;
  /** Points further apart in time than this have nothing known between them. */
  readonly maxGapSeconds: number;
}

/** Further apart in time than this, and what happened between two samples of telemetry is unknown. */
export const MAX_GAP_SECONDS = 0.25;

/** A drop in the fraction larger than this is the start line, not a car rolling backwards. */
const WRAP = 0.5;

/** The time at which a car, going over the line between two samples, was on it. */
function crossing(
  samples: LapSamples,
  before: number,
  after: number,
  maxGapSeconds: number,
): number | null {
  const gap = samples.time[after]! - samples.time[before]!;
  const toLine = 1 - samples.fraction[before]!;
  const distance = toLine + samples.fraction[after]!;

  if (!(gap >= 0 && gap <= maxGapSeconds && distance <= WRAP)) {
    return null;
  }

  return distance === 0 ? samples.time[after]! : samples.time[before]! + (gap * toLine) / distance;
}

/** The part of a lap between two crossings that covers the most of it: [first, last]. */
export function longestRun(fraction: ArrayLike<number | null>): [number, number] | null {
  let best: [number, number] | null = null;
  let bestCoverage = 0;
  let start = -1;
  let last = -1;

  const close = (): void => {
    if (start >= 0) {
      const coverage = fraction[last]! - fraction[start]!;
      if (coverage > bestCoverage) {
        bestCoverage = coverage;
        best = [start, last];
      }
    }
  };

  for (let i = 0; i < fraction.length; i++) {
    const at = fraction[i];
    if (at === null || at === undefined || Number.isNaN(at)) {
      continue;
    }

    if (start < 0 || fraction[last]! - at > WRAP) {
      close();
      start = i;
    }

    last = i;
  }

  close();

  return best;
}

/**
 * Turns samples into the time at which the car first reached each point of the lap.
 *
 * Only the first sample at each position is used, because a simulator that updates the position less
 * often than it is read repeats the old one. Samples that arrive out of order are left out.
 */
export function lapCurve(samples: LapSamples, maxGapSeconds = MAX_GAP_SECONDS): LapCurve | null {
  const run = longestRun(samples.fraction);
  if (run === null) {
    return null;
  }

  const [first, last] = run;
  const { time, fraction } = samples;
  const kept: number[] = [];
  for (let i = first; i <= last; i++) {
    const at = fraction[i];
    if (at === null || at === undefined || Number.isNaN(at)) {
      continue;
    }

    const previous = kept[kept.length - 1];
    if (previous === undefined || (time[i]! > time[previous]! && at > fraction[previous]!)) {
      kept.push(i);
    }
  }

  // The first sample at the last position before the line, as everywhere else on the lap.
  let before = first - 1;
  while (before > 0 && fraction[before - 1] === fraction[before]) {
    before--;
  }

  const start = before < 0 ? null : crossing(samples, before, kept[0]!, maxGapSeconds);
  const finish =
    last + 1 >= fraction.length
      ? null
      : crossing(samples, kept[kept.length - 1]!, last + 1, maxGapSeconds);

  // Without a crossing the lap still has a shape. It starts where the first sample is, which is only
  // right when that is on the line, so the duration stays unknown.
  const origin = start ?? time[kept[0]!]!;

  return {
    fraction: Float64Array.from(kept, (i) => fraction[i]!),
    elapsed: Float64Array.from(kept, (i) => time[i]! - origin),
    sample: Int32Array.from(kept),
    started: start !== null,
    duration: start === null || finish === null ? null : finish - start,
    maxGapSeconds,
  };
}

/** The last point at or before a fraction, or -1. */
function indexAt(curve: LapCurve, fraction: number): number {
  let low = 0;
  let high = curve.fraction.length - 1;
  while (low <= high) {
    const middle = (low + high) >> 1;
    if (curve.fraction[middle]! <= fraction) {
      low = middle + 1;
    } else {
      high = middle - 1;
    }
  }

  return high;
}

/**
 * Reads `values`, one per point of the curve, at any point of the lap. NaN where nothing is known.
 *
 * `step` keeps the last value instead of drawing a line to the next, for a gear or a switch.
 */
export function valueAt(
  curve: LapCurve,
  values: ArrayLike<number>,
  fraction: number,
  step = false,
): number {
  const i = indexAt(curve, fraction);
  if (i >= 0 && curve.fraction[i] === fraction) {
    return values[i]!;
  }

  if (i < 0 || i >= curve.fraction.length - 1) {
    return Number.NaN;
  }

  if (curve.elapsed[i + 1]! - curve.elapsed[i]! > curve.maxGapSeconds) {
    return Number.NaN;
  }

  if (step) {
    return values[i]!;
  }

  const share = (fraction - curve.fraction[i]!) / (curve.fraction[i + 1]! - curve.fraction[i]!);

  return values[i]! + share * (values[i + 1]! - values[i]!);
}

/** Where each place of a grid is between the points of a curve. */
export interface GridPlaces {
  /** The last point at or before the place, or -1 where nothing is known. */
  readonly point: Int32Array;
  /** How far on from there to the next point, from 0 up to 1. */
  readonly share: Float64Array;
}

/**
 * Finds all of a grid at once, so that every channel of the lap can be read without searching again.
 *
 * Places outside `from` and `to` are read there instead. The grid has to go upwards.
 */
export function placesOn(
  curve: LapCurve,
  grid: Float64Array,
  from = -Infinity,
  to = Infinity,
): GridPlaces {
  const { fraction, elapsed, maxGapSeconds } = curve;
  const end = fraction.length - 1;
  const point = new Int32Array(grid.length);
  const share = new Float64Array(grid.length);

  let i = -1;
  for (let place = 0; place < grid.length; place++) {
    const at = Math.min(Math.max(grid[place]!, from), to);
    while (i < end && fraction[i + 1]! <= at) {
      i++;
    }

    if (i >= 0 && fraction[i] === at) {
      point[place] = i;
    } else if (i < 0 || i === end || elapsed[i + 1]! - elapsed[i]! > maxGapSeconds) {
      point[place] = -1;
    } else {
      point[place] = i;
      share[place] = (at - fraction[i]!) / (fraction[i + 1]! - fraction[i]!);
    }
  }

  return { point, share };
}

/**
 * Reads `values`, one per sample that the curve was made from, at those places. The same as
 * {@link valueAt} for each of them.
 */
export function readPlaces(
  { point, share }: GridPlaces,
  { sample }: LapCurve,
  values: ArrayLike<number>,
  step: boolean,
): Float32Array {
  const read = new Float32Array(point.length);
  for (let place = 0; place < read.length; place++) {
    const at = point[place]!;
    if (at < 0) {
      read[place] = Number.NaN;
      continue;
    }

    const value = values[sample[at]!]!;
    // On the point itself, the next one may be unknown.
    read[place] =
      step || share[place] === 0
        ? value
        : value + share[place]! * (values[sample[at + 1]!]! - value);
  }

  return read;
}

/** Seconds since the start line at any point of the lap. Exact at the line itself, when it is known. */
export function elapsedAt(curve: LapCurve, fraction: number): number {
  // Between the line and the nearest sample, the line is the other end.
  if (curve.started) {
    const first = curve.fraction[0]!;
    if (fraction <= 0) {
      return 0;
    }

    if (fraction < first) {
      return (curve.elapsed[0]! * fraction) / first;
    }
  }

  if (curve.duration !== null) {
    if (fraction >= 1) {
      return curve.duration;
    }

    const end = curve.fraction.length - 1;
    const last = curve.fraction[end]!;
    if (fraction > last) {
      const share = (fraction - last) / (1 - last);
      return curve.elapsed[end]! + share * (curve.duration - curve.elapsed[end]!);
    }
  }

  return valueAt(curve, curve.elapsed, fraction);
}

/** Evenly spaced points round a lap, both ends included. */
export function lapGrid(points: number): Float64Array {
  return Float64Array.from({ length: points }, (_, i) => i / (points - 1));
}
