import type { CarTiming } from '../history/contracts';
import { ownTiming, stints, type Stint } from '../stored/raceReport';
import type { StoredSessionData } from './storedSession';
import type { WantedLaps } from './useLapSamples';

/** Which laps the charts are about, when it is not only the chosen one. */
export type Over = 'stint' | 'all';

export const readOver = (text: string | undefined): Over | null =>
  text === 'stint' || text === 'all' ? text : null;

/** The stints of a driver. Null when nobody knows when they were in the pits. */
export function stintsOf(
  { entryNumber }: Pick<StoredSessionData, 'entryNumber'>,
  cars: readonly CarTiming[],
): readonly Stint[] | null {
  const car = cars.find((one) => one.entryNumber === entryNumber);
  return car === undefined || car.laps.length === 0 ? null : stints(car);
}

/**
 * The laps to count, and only those with telemetry. Without those from the grid, into the pits and out of
 * them, because a car is not itself there. Null when the stints are not known.
 */
export function lapsOver(
  over: Over,
  { entryNumber, laps, sampledLapNumbers }: StoredSessionData,
  known: readonly Stint[] | null,
  lap: number,
): readonly number[] | null {
  if (over === 'stint' && known === null) {
    return null;
  }

  const every =
    known ??
    stints(ownTiming({ entryNumber, recordingIds: [], driverId: '', displayName: '' }, laps));
  // The lap that was not finished comes after the last stint.
  const own = every.findLast(({ from }) => from <= lap) ?? every[0];
  const chosen = over === 'all' ? every : own === undefined ? [] : [own];

  return chosen
    .flatMap((stint) => stint.laps)
    .filter((number) => sampledLapNumbers.includes(number));
}

/** The most that a simulator is read. */
const SAMPLES_PER_SECOND = 60;
/** About so many are enough for every chart, and one lap can have half as many. */
const ENOUGH = 20_000;
const USUAL_LAP_MS = 120_000;

/** How to ask for these laps, so that they are a reasonable amount of data however many there are. */
export function wantedLaps(
  { laps, recordingOf }: Pick<StoredSessionData, 'laps' | 'recordingOf'>,
  numbers: readonly number[],
): WantedLaps {
  const times = laps.flatMap(({ lapNumber, lapTimeMs }) =>
    lapTimeMs !== undefined && numbers.includes(lapNumber) ? [lapTimeMs] : [],
  );
  const usual =
    times.length === 0 ? USUAL_LAP_MS : times.reduce((sum, time) => sum + time, 0) / times.length;
  const samples = (numbers.length * usual * SAMPLES_PER_SECOND) / 1000;
  const byRecording = Map.groupBy(numbers, (number) => recordingOf.get(number)!.recordingId);

  return {
    from: [...byRecording].map(([recordingId, laps]) => ({ recordingId, laps })),
    // The same for all of them, or some laps would count more than others.
    every: Math.max(1, Math.ceil(samples / ENOUGH)),
  };
}

const span = (laps: readonly number[]) =>
  laps.length === 1 ? `lap ${laps[0]}` : `laps ${laps[0]} to ${laps.at(-1)}`;

/** Which laps are counted. `same` is when the reference is one of them. */
export function rangeInWords(
  lap: readonly number[],
  reference: readonly number[] | 'same' | null,
): string {
  const words = span(lap);
  const own = `L${words.slice(1)}`;
  if (reference === null) {
    return own;
  }

  return reference === 'same'
    ? `${own}, and the reference is from the same laps`
    : reference.length === 0
      ? `${own}, and no laps of the reference count`
      : `${own} against ${span(reference)}`;
}
