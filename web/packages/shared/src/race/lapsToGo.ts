import type { RaceCar } from './RaceTracker';

/** What ends the race: a number of laps, or a clock and perhaps one more lap. */
export type RaceEnd =
  { readonly laps: number } | { readonly secondsRemaining: number; readonly extraLap: boolean };

/**
 * How far the driver still has to go, in laps with the part of this one.
 *
 * The race ends for everybody when the leader finishes, so a car that has been lapped does fewer laps.
 */
export function lapsToGo(cars: readonly RaceCar[], driverKey: string, end: RaceEnd): number | null {
  const driver = cars.find((car) => car.row.driverKey === driverKey);
  const leader = cars
    .filter((car) => car.laps !== null)
    .reduce<RaceCar | null>(
      (first, car) => (first === null || car.laps! > first.laps! ? car : first),
      null,
    );
  if (driver === undefined || driver.laps === null || leader === null || leader.laps === null) {
    return null;
  }

  if (driver.pace === null || leader.pace === null) {
    return 'laps' in end && driver === leader ? Math.max(0, end.laps - driver.laps) : null;
  }

  const finish =
    'laps' in end
      ? end.laps
      : Math.ceil(leader.laps + end.secondsRemaining / leader.pace) + (end.extraLap ? 1 : 0);
  const seconds = Math.max(0, finish - leader.laps) * leader.pace;
  const last = Math.min(finish, Math.ceil(driver.laps + seconds / driver.pace));

  return Math.max(0, last - driver.laps);
}
