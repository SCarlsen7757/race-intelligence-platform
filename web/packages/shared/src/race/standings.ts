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

const known = (value: number | undefined): number | null =>
  value === undefined || Number.isNaN(value) ? null : value;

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

  const leader = rows[0];
  const leaderLaps = leader === undefined ? null : (cars.get(leader.driverKey)?.laps ?? null);
  // For as long as the leader has not been seen where a car is now.
  let summed: number | null = 0;

  return rows.map((row, i) => {
    const car = cars.get(row.driverKey) ?? null;
    if (i === 0) {
      return { row, car, toLeader: 0, lapsDown: 0, interval: null };
    }

    const interval =
      row.gapToCarAheadMs == null ? gap(rows[i - 1], row) : row.gapToCarAheadMs / 1000;
    summed = summed === null || interval === null ? null : summed + interval;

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

/**
 * Seconds that two cars have come closer over the driver's last lap. Below zero is further apart.
 * Null until both have been seen for a lap.
 */
export function closing(race: RaceState, driverKey: string, otherKey: string): number | null {
  const driver = race.logs.get(driverKey);
  const other = race.logs.get(otherKey);
  const pace = race.cars.find((car) => car.row.driverKey === driverKey)?.pace ?? null;
  if (driver === undefined || other === undefined || pace === null) {
    return null;
  }

  return known(
    Math.abs(gapAt(driver, other, race.at - pace)) - Math.abs(gapAt(driver, other, race.at)),
  );
}
