import type { LapTrace, RecordedLap, RecordedLaps, SimLaps } from '../compare/simLaps';
import type { Track } from '../compare/track';
import { MAX_GAP_SECONDS } from '../lap/lapCurve';

/** How far back it goes. */
export const RECENT_SECONDS = 10;

/** Enough for a simulator that is read 100 times a second. */
const SAMPLES = RECENT_SECONDS * 100;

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

/** The end of some laps in a row as one list per channel. */
function tail(laps: readonly RecordedLap[], channels: readonly string[]) {
  let count = 0;
  const parts: { lap: RecordedLap['lap']; taken: number }[] = [];
  for (const { lap } of laps) {
    const taken = Math.min(lap.sampleCount, SAMPLES - count);
    parts.unshift({ lap, taken });
    count += taken;
  }

  const columns = Object.fromEntries(
    channels.map((name) => [
      name,
      parts.flatMap(({ lap, taken }) =>
        taken === 0
          ? []
          : (lap.channels[name]?.slice(lap.sampleCount - taken, lap.sampleCount) ??
            new Array<null>(taken).fill(null)),
      ),
    ]),
  );

  return { columns, count, inEarlierLap: count - parts.at(-1)!.taken };
}

/**
 * The last seconds against the lap before.
 *
 * Each part is compared with the lap before the one it was driven on, so just after the line there
 * are two of those.
 */
export function recent(
  sim: SimLaps,
  track: Track,
  { running, completed }: RecordedLaps,
  traceOf: (lap: RecordedLap) => LapTrace | null,
): Recent | null {
  if (running === null || running.lap.sampleCount === 0) {
    return null;
  }

  const [previous, earlier] = completed;
  const { columns, count, inEarlierLap } = tail(
    previous === undefined ? [running] : [running, previous],
    sim.channels,
  );
  const reading = sim.read(columns, count);
  const references = [earlier, previous].map((lap) => (lap === undefined ? null : traceOf(lap)));
  const now = reading.time[count - 1]!;

  const time: number[] = [];
  const series = [
    ...Object.entries(reading.lines).map((entry) => [...entry, false] as const),
    ...Object.entries(reading.steps).map((entry) => [...entry, true] as const),
  ].map(([name, read, step]) => ({
    name,
    read,
    step,
    values: [] as number[],
    reference: [] as number[],
  }));

  for (let i = 0; i < count; i++) {
    const at = reading.time[i]! - now;
    const last = time.at(-1);
    // Samples can share a position and its time. The first one is as good as any.
    if (at < -RECENT_SECONDS - MAX_GAP_SECONDS || (last !== undefined && !(at > last))) {
      continue;
    }

    if (last !== undefined && at - last > MAX_GAP_SECONDS) {
      // Nothing is known here, and a line across it would say otherwise.
      time.push(last);
      series.forEach(({ values, reference }) => {
        values.push(Number.NaN);
        reference.push(Number.NaN);
      });
    }

    time.push(at);
    const lap = references[i < inEarlierLap ? 0 : 1] ?? null;
    const place = (reading.fraction[i] ?? Number.NaN) * track.end;
    for (const { name, read, step, values, reference } of series) {
      values.push(read[i]!);
      const other = lap?.values[name];
      reference.push(other === undefined ? Number.NaN : valueAt(other, place, step));
    }
  }

  return {
    time,
    values: Object.fromEntries(series.map(({ name, values }) => [name, values])),
    reference: Object.fromEntries(series.map(({ name, reference }) => [name, reference])),
  };
}
