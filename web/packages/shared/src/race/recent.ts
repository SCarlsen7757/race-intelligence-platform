import type { LapTrace, RecordedLap, RecordedLaps, SimLaps } from '../compare/simLaps';
import type { Track } from '../compare/track';
import { MAX_GAP_SECONDS } from '../lap/lapCurve';

/** How far back it goes. */
export const RECENT_SECONDS = 10;

/** The lap counter and the place start again at the line, but never more samples apart than this. */
const NEAR_LINE = 8;

type Series = Readonly<Record<string, readonly number[]>>;

/** The last seconds of driving. All lists are as long as `time`. */
export interface Recent {
  /** Seconds from now, so never above zero. */
  readonly time: readonly number[];
  readonly values: Series;
  /** What the lap before had at the same places on the track, and not at the same moments. */
  readonly reference: Series;
}

/** Reads a lap between two of its places. */
function valueAt(values: Float32Array, place: number, step: boolean): number {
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
  const series = [
    ...Object.entries(lines).map((entry) => [...entry, false] as const),
    ...Object.entries(steps).map((entry) => [...entry, true] as const),
  ].map(([name, read, step]) => ({
    name,
    read,
    step,
    values: [] as number[],
    reference: [] as number[],
  }));

  for (let i = 0; i < count; i++) {
    const at = samples.time[i]! - now;
    const last = time.at(-1);
    if (last !== undefined && at - last > MAX_GAP_SECONDS) {
      // Nothing is known here, and a line across it would say otherwise.
      time.push(last);
      series.forEach(({ values, reference }) => {
        values.push(Number.NaN);
        reference.push(Number.NaN);
      });
    }

    time.push(at);
    const other = references.get(lap(i) - 1);
    const place = (fraction[i] ?? Number.NaN) * track.end;
    for (const { name, read, step, values, reference } of series) {
      values.push(read[i]!);
      const known = other?.values[name];
      reference.push(known === undefined ? Number.NaN : valueAt(known, place, step));
    }
  }

  return {
    time,
    values: Object.fromEntries(series.map(({ name, values }) => [name, values])),
    reference: Object.fromEntries(series.map(({ name, reference }) => [name, reference])),
  };
}
