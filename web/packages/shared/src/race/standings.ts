import type { TowerRow } from '../live/contracts';
import { gapAt } from './gaps';
import type { RaceCar, RaceState } from './RaceTracker';

/** One line of the timing table. */
export interface Standing {
  readonly row: TowerRow;
  /** Null for a car that has finished or retired. */
  readonly car: RaceCar | null;
  /** Seconds behind the leader. */
  readonly toLeader: number | null;
  /** Whole laps behind the leader. */
  readonly lapsDown: number;
  /** Seconds behind the car in front. */
  readonly interval: number | null;
}

const SERVED = 2;

/** Whether a car has made the stop that everybody has to make. */
export const hasServed = ({ pitStopStatus }: TowerRow): boolean => pitStopStatus === SERVED;

const known = (value: number | undefined): number | null =>
  value === undefined || Number.isNaN(value) ? null : value;

const inSeconds = (ms: number | null | undefined): number | null => (ms == null ? null : ms / 1000);

/**
 * The timing in the order it came, with the gaps in a race.
 *
 * The simulator's own gap to the car in front comes first, because it is what the driver sees.
 */
export function standings(rows: readonly TowerRow[], race: RaceState | null): readonly Standing[] {
  const cars = new Map(race?.cars.map((car) => [car.row.driverKey, car]));
  const logOf = (row: TowerRow | undefined) =>
    row === undefined ? undefined : race?.logs.get(row.driverKey);
  const gap = (front: TowerRow | undefined, row: TowerRow): number | null => {
    const ahead = logOf(front);
    const log = logOf(row);
    return race === null || ahead === undefined || log === undefined
      ? null
      : known(gapAt(ahead, log, race.at));
  };

  // Somebody of whom it is not known yet who they are is not in the timing.
  const follows = (front: TowerRow | undefined, row: TowerRow) =>
    front?.position == null || row.position == null || row.position === front.position + 1;
  const leader = (rows[0]?.position ?? 1) > 1 ? undefined : rows[0];
  const leaderLaps = leader === undefined ? null : (cars.get(leader.driverKey)?.laps ?? null);
  // For as long as the leader has not been seen where a car is now.
  let summed: number | null = leader === undefined ? null : 0;

  return rows.map((row, i) => {
    const car = cars.get(row.driverKey) ?? null;
    if (i === 0) {
      const interval = leader === undefined ? inSeconds(row.gapToCarAheadMs) : null;
      return { row, car, toLeader: leader === undefined ? null : 0, lapsDown: 0, interval };
    }

    const next = follows(rows[i - 1], row);
    const interval = inSeconds(row.gapToCarAheadMs) ?? (next ? gap(rows[i - 1], row) : null);
    summed = summed === null || interval === null || !next ? null : summed + interval;

    return {
      row,
      car,
      toLeader: gap(leader, row) ?? summed,
      lapsDown:
        leaderLaps === null || car?.laps == null
          ? 0
          : Math.max(0, Math.floor(leaderLaps - car.laps)),
      interval,
    };
  });
}

/** So far into a lap, a car that has stopped is up to speed again. */
const OUT_OF_THE_PITS = 0.1;

/** Whether the car has been on the track for the whole of its last lap. */
const wasRacing = ({ inPit, stintFrom, laps }: RaceCar): boolean =>
  !inPit && (stintFrom === null || (laps !== null && laps >= stintFrom + OUT_OF_THE_PITS));

/**
 * Seconds that two cars have come closer over the driver's last lap. Below zero is further apart.
 *
 * Null until both have been seen for a lap, and for a lap with a stop in it, which says nothing about
 * their pace.
 */
export function closing(race: RaceState, driverKey: string, otherKey: string): number | null {
  const driver = race.logs.get(driverKey);
  const other = race.logs.get(otherKey);
  const both = race.cars.filter(
    ({ row }) => row.driverKey === driverKey || row.driverKey === otherKey,
  );
  const pace = both.find(({ row }) => row.driverKey === driverKey)?.pace ?? null;
  if (driver === undefined || other === undefined || pace === null || !both.every(wasRacing)) {
    return null;
  }

  return known(
    Math.abs(gapAt(driver, other, race.at - pace)) - Math.abs(gapAt(driver, other, race.at)),
  );
}

/**
 * The lap on which two cars are level, if they keep coming closer like on the driver's last lap.
 *
 * Null when they do not, or not before the end. The gap is measured like {@link closing} is, because
 * the simulator's can be to a lapped car in between.
 */
export function levelOn(
  race: RaceState,
  driverKey: string,
  otherKey: string,
  lapsToGo: number | null,
): number | null {
  const closer = closing(race, driverKey, otherKey);
  const laps = race.cars.find(({ row }) => row.driverKey === driverKey)?.laps ?? null;
  if (closer === null || closer <= 0 || laps === null || lapsToGo === null) {
    return null;
  }

  // Both have been seen, or it would not be known how much closer they have come.
  const gap = gapAt(race.logs.get(driverKey)!, race.logs.get(otherKey)!, race.at);
  const more = Math.abs(gap) / closer;
  return more >= lapsToGo ? null : Math.floor(laps + more) + 1;
}
