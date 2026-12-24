import type { LapTrace, RecordedLap, RecordedLaps, SimLaps } from '../compare/simLaps';
import type { Track } from '../compare/track';
import { MAX_GAP_SECONDS } from '../lap/lapCurve';

/** How far back it goes. */
export const RECENT_SECONDS = 10;

/** The lap counter and the place start again at the line, but never more samples apart than this. */
const NEAR_LINE = 8;

export interface RecentSeries {
  readonly values: Float64Array;
  /** What the lap before had at the same places on the track, and not at the same moments. */
  readonly reference: Float64Array;
}

/** The last seconds of driving. All lists are as long as `time`. */
export interface Recent {
  /** Seconds from now, so never above zero. */
  readonly time: readonly number[];
  /** Whether the lap before is known anywhere in it, also if it has nothing in the series that is shown. */
  readonly compared: boolean;
  /**
   * One of the series of {@link LapTrace.values}. Each is worked out when it is first asked for, because
   * this is read with every frame and a chart shows only a few of them.
   */
  readonly of: (name: string) => RecentSeries | undefined;
}

const HOLE = -1;

/** Reads a lap between two of its places. */
function valueAt(values: ArrayLike<number>, place: number, step: boolean): number {
  const before = Math.floor(place);
  const value = values[before] ?? Number.NaN;
  const share = place - before;

  return step || share === 0 ? value : value + share * ((values[before + 1] ?? NaN) - value);
}

/**
 * Which lap each sample was driven on, by its place.
 *
 * The counter alone would put the first samples after the line on the lap that has just ended.
 */
function lapOf(counter: readonly number[], place: ArrayLike<number | null>): (i: number) => number {
  const last = counter.length - 1;
  let line = last;
  while (line > 0 && !(place[line - 1]! - place[line]! > 0.5)) {
    line--;
  }

  if (line === 0) {
    return () => counter[last]!;
  }

  const before = counter[Math.max(0, line - NEAR_LINE)]!;
  const after = last - line >= NEAR_LINE ? counter[last]! : before + 1;

  return (i) => (i < line ? before : after);
}

/** The last seconds, each part against the lap before the one it was driven on. */
export function recent(
  sim: SimLaps,
  track: Track,
  { recent: samples, completed }: RecordedLaps,
  traceOf: (lap: RecordedLap) => LapTrace | null,
): Recent | null {
  const count = samples.time.length;
  if (count === 0) {
    return null;
  }

  const { lines, steps, fraction } = sim.read(samples.channels, count);
  const now = samples.time[count - 1]!;
  const lap = lapOf(samples.lapNumber, fraction);
  const references = new Map(
    completed.map((recorded) => [recorded.lap.lapNumber, traceOf(recorded)]),
  );

  const time: number[] = [];
  /** The sample at each moment, and where on which lap to find what to compare it with. */
  const sampleAt: number[] = [];
  const placeAt: number[] = [];
  const lapAt: (LapTrace | null | undefined)[] = [];
  for (let i = 0; i < count; i++) {
    const at = samples.time[i]! - now;
    const last = time.at(-1);
    if (last !== undefined && at - last > MAX_GAP_SECONDS) {
      // Nothing is known here, and a line across it would say otherwise.
      time.push(last);
      sampleAt.push(HOLE);
      placeAt.push(Number.NaN);
      lapAt.push(undefined);
    }

    time.push(at);
    sampleAt.push(i);
    placeAt.push((fraction[i] ?? Number.NaN) * track.end);
    lapAt.push(references.get(lap(i) - 1));
  }

  const read = (name: string): RecentSeries | undefined => {
    const step = !(name in lines);
    const series = lines[name] ?? steps[name];
    if (series === undefined) {
      return undefined;
    }

    const values = new Float64Array(time.length).fill(Number.NaN);
    const reference = new Float64Array(time.length).fill(Number.NaN);
    for (let at = 0; at < sampleAt.length; at++) {
      const i = sampleAt[at]!;
      if (i !== HOLE) {
        values[at] = series[i]!;
      }

      const other = lapAt[at]?.values[name];
      if (other !== undefined) {
        reference[at] = valueAt(other, placeAt[at]!, step);
      }
    }

    return { values, reference };
  };

  const known = new Map<string, RecentSeries | undefined>();
  return {
    time,
    compared: placeAt.some((place, at) => {
      const elapsed = lapAt[at]?.elapsed;
      return elapsed !== undefined && !Number.isNaN(valueAt(elapsed, place, false));
    }),
    of(name) {
      if (!known.has(name)) {
        known.set(name, read(name));
      }

      return known.get(name);
    },
  };
}
