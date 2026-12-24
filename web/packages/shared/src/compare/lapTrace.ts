import { elapsedAt, lapCurve, valueAt, type LapCurve } from '../lap/lapCurve';
import type { StoredLapSamples } from '../history/contracts';
import type { LapColumns, LapTrace, TraceReader } from './simLaps';
import type { Track } from './track';

/** Enough of the laps before and after to see the car cross the line. */
export const EDGE_SAMPLES = 8;

/** The first and last samples of a lap, which its neighbours need. */
export function lapEdges(lap: StoredLapSamples): {
  head: StoredLapSamples;
  tail: StoredLapSamples;
} {
  const cut = (from: number, to: number): StoredLapSamples => ({
    lapNumber: lap.lapNumber,
    sampleCount: to - from,
    channels: Object.fromEntries(
      Object.entries(lap.channels).map(([name, values]) => [name, values.slice(from, to)]),
    ),
  });

  return {
    head: cut(0, Math.min(EDGE_SAMPLES, lap.sampleCount)),
    tail: cut(Math.max(0, lap.sampleCount - EDGE_SAMPLES), lap.sampleCount),
  };
}

/**
 * Whether the car, going on as fast as between two points of the curve, gets from the edge of the
 * recording to the line in so short a time that nothing is missing.
 */
function reachesLine(
  curve: LapCurve,
  [from, to]: readonly [number, number],
  left: number,
): boolean {
  const { fraction, elapsed, maxGapSeconds } = curve;
  const share = fraction[to]! - fraction[from]!;
  return left * (elapsed[to]! - elapsed[from]!) <= maxGapSeconds * share;
}

/**
 * Reads one lap at every place of the track. Null when it has no positions to go by.
 *
 * Without the laps beside it nobody knows when it crossed the line. That is only needed to time it, so
 * a lap that is read for its values alone can be `untimed`, and then has them all the way to the line.
 */
export function lapTrace(
  sim: TraceReader,
  track: Track,
  lap: StoredLapSamples,
  before?: StoredLapSamples,
  after?: StoredLapSamples,
  untimed = false,
): LapTrace | null {
  const parts = [before, lap, after].filter((part) => part !== undefined);
  const columns: LapColumns = Object.fromEntries(
    sim.channels.map((name) => [
      name,
      parts.flatMap((part) => part.channels[name] ?? new Array<null>(part.sampleCount).fill(null)),
    ]),
  );
  const reading = sim.read(
    columns,
    parts.reduce((sum, part) => sum + part.sampleCount, 0),
  );
  const curve = lapCurve(reading);
  if (curve === null) {
    return null;
  }

  const complete = curve.duration !== null;
  const first = curve.fraction[0]!;
  const end = curve.fraction.length - 1;
  const last = curve.fraction[end]!;
  const fromLine = curve.started || (untimed && reachesLine(curve, [0, 1], first));
  const toLine = complete || (untimed && reachesLine(curve, [end - 1, end], 1 - last));
  // The nearest sample to the line is so close that it stands for the line itself.
  const known = (at: number): number => {
    const from = fromLine ? Math.max(at, first) : at;
    return toLine ? Math.min(from, last) : from;
  };
  const read = (series: Readonly<Record<string, ArrayLike<number>>>, step: boolean) =>
    Object.entries(series).map(([name, values]) => {
      const points = Float64Array.from(curve.sample, (sample) => values[sample]!);
      return [
        name,
        Float32Array.from(track.grid, (at) => valueAt(curve, points, known(at), step)),
      ] as const;
    });

  return {
    elapsed: Float64Array.from(track.grid, (at) => elapsedAt(curve, at)),
    started: curve.started,
    complete,
    values: Object.fromEntries([...read(reading.lines, false), ...read(reading.steps, true)]),
    calculated: reading.calculated ?? [],
  };
}

/**
 * Seconds that `lap` is behind `reference` at each place. NaN where either is unknown.
 *
 * A recording can start part-way round the lap, and then nobody knows how far behind the car already
 * was. The difference then counts from the first place both laps have.
 */
export function timeLost(lap: LapTrace, reference: LapTrace): Float64Array {
  const lost = lap.elapsed.map((seconds, at) => seconds - reference.elapsed[at]!);
  if (lap.started && reference.started) {
    return lost;
  }

  const start = lost.find((seconds) => !Number.isNaN(seconds)) ?? 0;

  return lost.map((seconds) => seconds - start);
}
