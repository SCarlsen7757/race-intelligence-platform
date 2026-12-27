import { SECTOR_COUNT, toPerSector } from '../format/sectors';
import type { CarTiming, LapTiming, StoredLap, StoredSession } from '../history/contracts';
import { least } from '../race/least';
import { median } from '../race/median';
import { together } from '../race/together';

const FINISHED = 1;

/** The laps between two stops. */
export interface Stint {
  readonly from: number;
  /** With the lap on which it came in. */
  readonly to: number;
  /** Those that say how fast the car was: without the laps from the grid, into the pits and out of them. */
  readonly laps: readonly number[];
  /** The middle time of those laps, in milliseconds. */
  readonly paceMs: number | null;
}

/** What a session was for one driver, worked out from the laps. */
export interface CarReport extends CarTiming {
  readonly key: string;
  readonly finished: boolean;
  /** Also those from before the recording began. */
  readonly lapsDone: number;
  /** Of the valid laps. */
  readonly bestLapMs: number | null;
  /** The best of each sector, whichever valid laps they are from. */
  readonly bestSectors: readonly (number | null)[];
  /** The lap that those would make together. */
  readonly possibleMs: number | null;
  readonly stints: readonly Stint[];
}

/** The cars without the recordings that nothing but the timing came from. */
export function withTelemetry(
  cars: readonly CarTiming[],
  { recordings }: StoredSession,
): readonly CarTiming[] {
  const empty = new Set(
    recordings.filter(({ hasTelemetry }) => !hasTelemetry).map(({ recordingId }) => recordingId),
  );

  return cars.map((car) => ({
    ...car,
    recordingIds: car.recordingIds.filter((id) => !empty.has(id)),
  }));
}

export const hasTelemetry = ({ recordingIds }: CarTiming) => recordingIds.length > 0;

/** The driver's own laps, for a session that was stored without the timing. */
export const ownTiming = (
  car: Pick<CarTiming, 'entryNumber' | 'recordingIds' | 'driverId' | 'displayName'>,
  laps: readonly StoredLap[],
): CarTiming => ({
  ...car,
  // Whoever sends data is a player.
  isComputer: false,
  finishStatus: -1,
  completedLaps: laps.at(-1)?.lapNumber ?? 0,
  laps: laps.map(({ lapNumber, lapTimeMs, isValid }) => ({
    lapNumber,
    isValid,
    sectorMs: [],
    ...(lapTimeMs !== undefined && { lapTimeMs }),
  })),
  pitVisits: [],
});

function report(car: CarTiming): CarReport {
  const valid = car.laps.filter(({ isValid }) => isValid !== false);
  const sectors = valid.map(({ sectorMs }) => toPerSector(sectorMs));
  const bestSectors = Array.from({ length: SECTOR_COUNT }, (_, i) =>
    least(...sectors.map((times) => times[i])),
  );

  return {
    ...car,
    key: String(car.entryNumber),
    finished: car.finishStatus === FINISHED,
    lapsDone: car.completedLaps ?? 0,
    bestLapMs: least(...valid.map(({ lapTimeMs }) => lapTimeMs)),
    bestSectors,
    possibleMs: together(bestSectors),
    stints: stints(car),
  };
}

export function stints({ laps, pitVisits }: CarTiming): readonly Stint[] {
  // Whether it stopped before the recording began is not known.
  const first = laps[0]?.lapNumber ?? 1;
  const last = laps.at(-1)?.lapNumber ?? 0;
  const ends = pitVisits
    .filter(({ stopped, inLap }) => stopped && inLap < last)
    .map(({ inLap }) => inLap);
  const inPits = pitVisits.flatMap(({ inLap, outLap }) => [inLap, outLap]);

  return [...ends, last].flatMap((to, i) => {
    const from = i === 0 ? first : ends[i - 1]! + 1;
    const counted = laps.flatMap(({ lapNumber, lapTimeMs }) =>
      lapTimeMs !== undefined &&
      lapNumber >= Math.max(from, 2) &&
      lapNumber <= to &&
      !inPits.includes(lapNumber)
        ? [{ lapNumber, lapTimeMs }]
        : [],
    );
    return to < from
      ? []
      : [
          {
            from,
            to,
            laps: counted.map(({ lapNumber }) => lapNumber),
            paceMs: median(counted.map(({ lapTimeMs }) => lapTimeMs)),
          },
        ];
  });
}

const crossing = (car: CarTiming, lap: number): number | undefined =>
  car.laps.find(({ lapNumber }) => lapNumber === lap)?.crossedAt;

/**
 * Everybody in the order of the result.
 *
 * In a race those who finished come first. A place is only up to date until its driver leaves, so two
 * can have the same one, and then who was first over the line decides.
 */
export function raceReport(cars: readonly CarTiming[], isRace: boolean): readonly CarReport[] {
  const place = ({ position }: CarReport) => position ?? Infinity;
  const end = (car: CarReport) => crossing(car, car.lapsDone) ?? Infinity;
  const inRace = (a: CarReport, b: CarReport) =>
    Number(b.finished) - Number(a.finished) ||
    (a.finished ? 0 : b.lapsDone - a.lapsDone) ||
    compare(place(a), place(b)) ||
    compare(end(a), end(b));
  const byBestLap = (a: CarReport, b: CarReport) =>
    compare(a.bestLapMs ?? Infinity, b.bestLapMs ?? Infinity) || compare(place(a), place(b));

  return cars.map(report).sort(isRace ? inRace : byBestLap);
}

/** Two that are both infinite are the same, which a subtraction would not say. */
const compare = (a: number, b: number) => (a === b ? 0 : a - b);

/** How far behind the winner a car finished: laps when there are any, and otherwise seconds. */
export function behindWinner(
  winner: CarReport,
  car: CarReport,
): { readonly laps: number } | { readonly seconds: number } | null {
  const laps = winner.lapsDone - car.lapsDone;
  if (laps > 0) {
    return { laps };
  }

  const first = crossing(winner, car.lapsDone);
  const own = crossing(car, car.lapsDone);
  return first === undefined || own === undefined ? null : { seconds: own - first };
}

/** Seconds between two cars at the end of every lap that both did. Below zero is ahead of the driver. */
export function raceGaps(
  driver: CarTiming,
  other: CarTiming,
): readonly { readonly lap: number; readonly value: number }[] {
  const own = crossings(driver.laps);

  return other.laps.flatMap(({ lapNumber: lap, crossedAt }) => {
    const at = own.get(lap);
    return at === undefined || crossedAt === undefined ? [] : [{ lap, value: crossedAt - at }];
  });
}

const crossings = (laps: readonly LapTiming[]) =>
  new Map(laps.map(({ lapNumber, crossedAt }) => [lapNumber, crossedAt]));
