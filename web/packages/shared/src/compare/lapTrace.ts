import { elapsedAt, lapCurve, placesOn, readPlaces, type LapCurve } from '../lap/lapCurve';
import type { StoredLapSamples } from '../history/contracts';
import type { LapColumns, LapReading, LapTiming, LapTrace, TraceReader } from './simLaps';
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

/** Reads these channels of a lap, and of what is there of those beside it. The curve is null without positions. */
function readLap(
  sim: TraceReader,
  channels: readonly string[],
  parts: readonly StoredLapSamples[],
): { readonly reading: LapReading; readonly curve: LapCurve | null } {
  const columns: LapColumns = Object.fromEntries(
    channels.map((name) => [
      name,
      // Not flatMap, which is many times slower. The lap being driven is read ten times a second.
      new Array<number | boolean | string | null>().concat(
        ...parts.map((part) => part.channels[name] ?? new Array<null>(part.sampleCount).fill(null)),
      ),
    ]),
  );
  const reading = sim.read(
    columns,
    parts.reduce((sum, part) => sum + part.sampleCount, 0),
  );

  return { reading, curve: lapCurve(reading) };
}

const partsOf = (...parts: readonly (StoredLapSamples | undefined)[]) =>
  parts.filter((part) => part !== undefined);

const timingOf = (track: Track, curve: LapCurve): LapTiming => ({
  elapsed: Float64Array.from(track.grid, (at) => elapsedAt(curve, at)),
  started: curve.started,
  complete: curve.duration !== null,
});

/**
 * Times one lap with no more channels than were loaded of it and of those beside it, which can have one that it has no
 * value of. The same as {@link lapTrace} finds with all of them.
 */
export function lapTiming(
  sim: TraceReader,
  track: Track,
  lap: StoredLapSamples,
  before?: StoredLapSamples,
  after?: StoredLapSamples,
): LapTiming | null {
  const parts = partsOf(before, lap, after);
  const channels = new Set(parts.flatMap((part) => Object.keys(part.channels)));
  const { curve } = readLap(sim, [...channels], parts);

  return curve && timingOf(track, curve);
}

export const isSameTiming = (one: LapTiming | null, other: LapTiming | null): boolean =>
  one === null || other === null
    ? one === other
    : one.started === other.started &&
      one.complete === other.complete &&
      one.elapsed.every((seconds, at) => Object.is(seconds, other.elapsed[at]));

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
  const { reading, curve } = readLap(sim, sim.channels, partsOf(before, lap, after));
  if (curve === null) {
    return null;
  }

  const first = curve.fraction[0]!;
  const end = curve.fraction.length - 1;
  const last = curve.fraction[end]!;
  const fromLine = curve.started || (untimed && reachesLine(curve, [0, 1], first));
  const toLine =
    curve.duration !== null || (untimed && reachesLine(curve, [end - 1, end], 1 - last));
  // The nearest sample to the line is so close that it stands for the line itself.
  const places = placesOn(
    curve,
    track.grid,
    fromLine ? first : undefined,
    toLine ? last : undefined,
  );
  const read = (series: Readonly<Record<string, ArrayLike<number>>>, step: boolean) =>
    Object.entries(series).map(
      ([name, values]) => [name, readPlaces(places, curve, values, step)] as const,
    );

  return {
    ...timingOf(track, curve),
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
export function timeLost(lap: LapTiming, reference: LapTiming): Float64Array {
  const lost = lap.elapsed.map((seconds, at) => seconds - reference.elapsed[at]!);
  if (lap.started && reference.started) {
    return lost;
  }

  const start = lost.find((seconds) => !Number.isNaN(seconds)) ?? 0;

  return lost.map((seconds) => seconds - start);
}
